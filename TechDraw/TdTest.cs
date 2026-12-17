using System.Diagnostics;
using ACadSharp.Entities;
using ACadSharp.IO;
using SolveSpace.Geometry;
using SolveSpaceCad.Macros;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// A command-line check of the TechDraw module:
///   SolveSpaceCad --techdrawtest &lt;out folder&gt;
/// Models a 60 x 40 x 20 mm block with a 16 mm hole through it, draws it on a page (projection
/// group, section, detail, dimensions, balloon, annotation, symbol), checks the views and writes
/// the page as SVG, PDF, DXF and DWG.
/// </summary>
internal static class TdTest
{
    static int _bad;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "BAD ")} {what}");
        if(!ok) _bad++;
    }

    public static int Run(string[] args)
    {
        if(args.Length < 1) { Console.WriteLine("usage: --techdrawtest <outdir>"); return 2; }
        string outDir = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(outDir);

        // ---- the model ----
        var m = new MacroHost(Console.WriteLine, CancellationToken.None);
        m.New(discardChanges: true);
        m.NewSketch(m.XY);
        m.Rectangle(0, 0, 60, 40);
        m.Circle(30, 20, 8);
        m.Regenerate();
        m.Extrude(20);
        Console.WriteLine($"model volume {m.Volume:0.0} mm³ (expected {60 * 40 * 20 - Math.PI * 64 * 20:0.0})");

        // ---- the page ----
        var doc = new TdDocument();
        TdPage page = doc.AddPage(TdTemplates.Default);
        page.Fields["title"] = "Block with hole";
        page.Scale = 1;
        var pg = new TdProjGroup { Id = page.NewId("ProjGroup"), Label = "ProjGroup", X = 150, Y = 140, Views = { "FrontTopRight" } };
        page.Items.Add(pg);
        TdCompute.SyncProjGroups(page);
        TdView front = page.Items.OfType<TdView>().First(v => v.Role == "Front");
        TdView top = page.Items.OfType<TdView>().First(v => v.Role == "Top");
        TdView right = page.Items.OfType<TdView>().First(v => v.Role == "Right");
        Check(page.Items.OfType<TdView>().Count(v => v.Parent == pg.Id) == 4, "projection group has Front, Top, Right and an isometric view");
        front.HiddenLines = true;

        var sec = new TdSection {
            Id = page.NewId("Section"), Label = "Section A-A", Base = top.Id, Point = new V3(30, 20, 10), Look = "Up",
            Symbol = page.NextSectionSymbol(), X = 230, Y = 150,
        };
        page.Items.Add(sec);
        var det = new TdDetail { Id = page.NewId("Detail"), Base = top.Id, U = 38, V = 20, Radius = 6, Symbol = page.NextSectionSymbol(), X = 230, Y = 80 };
        page.Items.Add(det);

        var sw = Stopwatch.StartNew();
        var meshes = TdCompute.SnapshotFor(page, SS.SK);
        Check(meshes.TryGetValue(0, out var snap) && snap.Tris.Count > 0, $"solid snapshot: {snap?.Tris.Count} triangles");
        TdPageGeom geom = TdCompute.Compute(TdCompute.Clone(page), meshes);
        TdCompute.Layout(page, geom);
        Console.WriteLine($"computed {geom.Views.Count} views in {sw.ElapsedMilliseconds} ms");

        // Front: the outline, and the hole's sides hidden.
        TdViewGeom gf = geom.Get(front.Id);
        Check(gf != null && gf.Error == null, "front view computed");
        Check(Near(gf.MinU, 0) && Near(gf.MaxU, 60) && Near(gf.MinV, 0) && Near(gf.MaxV, 20), $"front view is 60 x 20 ({gf.MinU:0.##}..{gf.MaxU:0.##}, {gf.MinV:0.##}..{gf.MaxV:0.##})");
        var hidden = gf.Edges.Where(e => e.Kind == TdLine.Hidden).ToList();
        bool Vertical(TdEdge e, double x) => e.P.All(p => Math.Abs(p.X - x) < 0.05) && e.P.Max(p => p.Y) - e.P.Min(p => p.Y) > 19.9;
        Check(hidden.Any(e => Vertical(e, 22)) && hidden.Any(e => Vertical(e, 38)), $"front view shows the hole's sides as hidden lines ({hidden.Count} hidden edges)");
        double visLen = gf.Edges.Where(e => e.Kind == TdLine.Visible).Sum(e => Length(e));
        Check(Math.Abs(visLen - 160) < 0.5, $"front view's visible lines are the 160 mm outline ({visLen:0.##})");

        // Top: the hole is a circle.
        TdViewGeom gt = geom.Get(top.Id);
        var circles = gt.Edges.Where(e => e.IsCircle && e.Closed && e.Kind == TdLine.Visible).ToList();
        Check(circles.Count >= 1 && circles.All(c => Math.Abs(c.Radius - 8) < 0.05), $"top view shows the hole as a circle of radius {circles.FirstOrDefault()?.Radius:0.###}");
        Check(circles.Any(c => c.Center3.Minus(new Vector(30, 20, 20)).Magnitude() < 0.05), "the circle's center in the model is (30, 20, 20)");

        // Layout: first angle puts the top view under the front view, the right view on its left.
        Check(top.Y < front.Y && Near(top.X, front.X), $"top view is below the front view (first angle): {top.Y:0.#} < {front.Y:0.#}");
        Check(right.X < front.X && Near(right.Y, front.Y), "right view is left of the front view (first angle)");
        double gap = (gf.MinV - gf.CenterV) * gf.Scale + front.Y - ((gt.MaxV - gt.CenterV) * gt.Scale + top.Y);
        Check(Near(gap, pg.Spacing), $"views are {gap:0.##} mm apart (spacing {pg.Spacing})");

        // Section: the cut through the hole is two rectangles, hatched.
        TdViewGeom gs = geom.Get(sec.Id);
        Check(gs != null && gs.Error == null, "section computed");
        double area = gs.Cut.Sum(l => Math.Abs(Area(l)));
        Check(gs.Cut.Count == 2 && Math.Abs(area - 2 * 22 * 20) < 0.5, $"section cut is two loops of {area:0.##} mm² (expected 880)");
        Check(gs.Hatch.Count > 10, $"cut face is hatched ({gs.Hatch.Count} lines)");
        Check(Near(gs.MaxU - gs.MinU, 60) && Near(gs.MaxV - gs.MinV, 20), "section shows the 60 x 20 side");

        // Detail: part of the hole, twice as large.
        TdViewGeom gd = geom.Get(det.Id);
        Check(gd != null && Near(gd.Scale, 2) && gd.Edges.Any(e => e.IsCircle), $"detail at {TdRender.ScaleText(gd.Scale)} has the hole's arc");
        Check(gd.Edges.All(e => e.P.All(p => p.DistanceTo(new Point2d(38, 20)) < 6 + 1e-6)), "detail is clipped to its circle");

        // ---- dimensions ----
        var dx = new TdDimension { Id = page.NewId("Dimension"), Type = "DistanceX", View = front.Id, Refs = { new V3(0, 0, 0), new V3(60, 0, 0) }, TextU = 30, TextV = -8 };
        var dy = new TdDimension { Id = page.NewId("Dimension"), Type = "DistanceY", View = front.Id, Refs = { new V3(60, 0, 0), new V3(60, 0, 20) }, TextU = 68, TextV = 10 };
        var dd = new TdDimension { Id = page.NewId("Dimension"), Type = "Diameter", View = top.Id, Refs = { new V3(30, 20, 20), new V3(38, 20, 20) }, TextU = 48, TextV = 34 };
        var dr = new TdDimension { Id = page.NewId("Dimension"), Type = "Radius", View = det.Id, Refs = { new V3(30, 20, 20), new V3(38, 20, 20) }, TextU = 36, TextV = 22 };
        var da = new TdDimension { Id = page.NewId("Dimension"), Type = "Angle", View = front.Id, Refs = { new V3(0, 0, 0), new V3(60, 0, 0), new V3(0, 0, 0), new V3(0, 0, 20) }, TextU = 10, TextV = 10 };
        page.Items.AddRange(new TdItem[] { dx, dy, dd, dr, da });
        Check(TdRender.DimText(page, dx, gf) == "60", $"horizontal dimension reads {TdRender.DimText(page, dx, gf)}");
        Check(TdRender.DimText(page, dy, gf) == "20", $"vertical dimension reads {TdRender.DimText(page, dy, gf)}");
        Check(TdRender.DimText(page, dd, gt) == "⌀16", $"diameter reads {TdRender.DimText(page, dd, gt)}");
        Check(TdRender.DimText(page, dr, gd) == "R8", $"radius on the detail reads {TdRender.DimText(page, dr, gd)}");
        Check(TdRender.DimText(page, da, gf) == "90°", $"angle reads {TdRender.DimText(page, da, gf)}");

        page.Items.Add(new TdBalloon { Id = page.NewId("Balloon"), View = right.Id, Target = new V3(60, 20, 20), Text = "1", BU = 30, BV = 30 });
        page.Items.Add(new TdAnnotation { Id = page.NewId("Annotation"), Text = "Break all sharp edges\nUnless noted: ISO 2768-m", Size = 3.5, X = 25, Y = 40 });
        string symbol = TdResources.ToReference(TdResources.ResourceFile("Symbols", "surface-roughness-symbols", "Roughness.svg"));
        if(symbol != null) {
            page.Items.Add(new TdSymbol { Id = page.NewId("Symbol"), File = symbol, X = 160, Y = 60 });
            Check(TdRender.LoadSymbol(symbol) != null, "symbol " + Path.GetFileName(symbol) + " read");
        } else Console.WriteLine("(FreeCAD's symbols were not found: no symbol on the page)");

        // Hit testing: the dimension's text is found by clicking on it.
        Point2d dtext = gf.ToPage(front, new Point2d(30, -8));
        Check(TdRender.HitTest(page, geom, dtext.Plus(new Point2d(0, 1.5)), 0.5) == dx, "clicking on a dimension's text selects it");
        Check(TdRender.HitTest(page, geom, new Point2d(front.X, front.Y), 0.5) == front, "clicking in a view selects it");

        // ---- save and load ----
        string tdFile = Path.Combine(outDir, "block.techdraw");
        doc.Save(tdFile);
        TdDocument back = TdDocument.Load(tdFile);
        Check(back.Pages.Count == 1 && back.Pages[0].Items.Count == page.Items.Count
              && back.Pages[0].Items.OfType<TdSection>().Single().Look == "Up"
              && back.Pages[0].Items.OfType<TdDimension>().Count() == 5, $".techdraw saved and read back ({back.Pages[0].Items.Count} items)");

        // ---- export ----
        foreach(string ext in TdExport.Extensions) {
            string f = Path.Combine(outDir, "block" + ext);
            try {
                TdExport.Export(page, geom, f);
                Check(new FileInfo(f).Length > 1000, $"exported {Path.GetFileName(f)} ({new FileInfo(f).Length / 1024.0:0.#} kB)");
            } catch(Exception ex) {
                Check(false, $"export {ext}: {ex.Message}");
            }
        }
        try {
            var cad = DxfReader.Read(Path.Combine(outDir, "block.dxf"));
            int circlesCad = cad.Entities.OfType<Circle>().Count(c => Math.Abs(c.Radius - 8) < 0.05);
            int texts = cad.Entities.OfType<TextEntity>().Count();
            bool layers = cad.Layers.Contains("VISIBLE") && cad.Layers.Contains("HIDDEN") && cad.LineTypes.Contains("HIDDEN");
            Check(circlesCad >= 1 && texts > 10 && layers, $"DXF read back: {cad.Entities.Count()} entities, {circlesCad} hole circles, {texts} texts, layers and line types");
            var t60 = cad.Entities.OfType<TextEntity>().FirstOrDefault(t => t.Value == "60");
            Check(t60 != null && Math.Abs(t60.Rotation) < 1e-6, "DXF has the 60 dimension's text, level");
            var t20 = cad.Entities.OfType<TextEntity>().FirstOrDefault(t => t.Value == "20");
            Check(t20 != null && Math.Abs(t20.Rotation - Math.PI / 2) < 1e-3, $"DXF has the 20 dimension's text, turned a quarter ({t20?.Rotation:0.####})");
        } catch(Exception ex) {
            Check(false, "DXF read back: " + ex.Message);
        }

        // ---- the resources that come with the program ----
        string res = TdResources.BundledRoot;
        Check(res != null, "res/techdraw found beside the program");
        if(res != null) {
            bool Ours(string f) => f != null && Path.GetFullPath(f).StartsWith(Path.GetFullPath(res), StringComparison.OrdinalIgnoreCase);
            Check(Ours(TdResources.ResourceFile("PAT", "FCPAT.pat")) && TdPattern.All.Count > 12, $"FreeCAD's hatch patterns from res/techdraw ({TdPattern.All.Count} patterns)");
            Check(Ours(TdFonts.File), "osifont from res/techdraw: " + Path.GetFileName(TdFonts.File));
            Check(symbol != null && symbol.StartsWith(TdResources.Prefix), "symbol stored as " + symbol);
            var isoRefs = TdTemplates.Available().Where(t => t.Ref.StartsWith("res:Templates/ISO/")).ToList();
            Check(isoRefs.Count == 18, $"{isoRefs.Count} ISO 5457 templates from res/techdraw");
            var iso = isoRefs.FirstOrDefault(t => t.Ref.EndsWith("A4_Landscape_ISO5457_advanced.svg"));
            SvgDrawing tpl = TdTemplates.Load(iso.Ref);
            Check(Near(tpl.Width, 297) && Near(tpl.Height, 210) && tpl.Fields.Count >= 8, $"{iso.Name}: {tpl.Width:0} x {tpl.Height:0} mm, {tpl.Fields.Count} fields ({string.Join(", ", tpl.Fields.Take(6).Select(f => f.Key))}…)");
            page.Template = iso.Ref;
            foreach(var (k, _) in tpl.Fields) if(k.Contains("title", StringComparison.OrdinalIgnoreCase) && !k.Contains("sub")) page.Fields[k] = "Block with hole";
            TdExport.Export(page, geom, Path.Combine(outDir, "block-iso.png"));
            TdExport.Export(page, geom, Path.Combine(outDir, "block-iso.pdf"));
            Check(File.Exists(Path.Combine(outDir, "block-iso.png")), "page drawn on the ISO 5457 template");
        }

        Console.WriteLine(_bad == 0 ? "all checks passed" : $"{_bad} check(s) failed");
        return _bad == 0 ? 0 : 1;
    }

    static bool Near(double a, double b) => Math.Abs(a - b) < 0.05;

    static double Length(TdEdge e)
    {
        double l = 0;
        for(int i = 0; i + 1 < e.P.Count + (e.Closed ? 1 : 0); i++) l += e.P[i].DistanceTo(e.P[(i + 1) % e.P.Count]);
        return l;
    }

    static double Area(List<Point2d> l)
    {
        double a = 0;
        for(int i = 0; i < l.Count; i++) { Point2d p = l[i], q = l[(i + 1) % l.Count]; a += p.X * q.Y - q.X * p.Y; }
        return a / 2;
    }
}
