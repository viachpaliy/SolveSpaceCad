using System.Text.Json;
using SolveSpace.Geometry;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.TechDraw;

/// <summary>The triangles of a group's solid, copied from the model (on the UI thread) so that
/// views can be computed on another thread.</summary>
public sealed class TdMeshSnap
{
    public uint Group;
    public string Name;
    public List<TdTri> Tris = new();
    public long Fingerprint;
    public double Size;
}

/// <summary>What a view shows, computed from the model: its edges in view coordinates (model
/// millimeters on the view's plane), the cut face and its hatching for a section.</summary>
public sealed class TdViewGeom
{
    public TdFrame Frame;
    public double Scale = 1;
    public List<TdEdge> Edges = new();
    public double MinU, MaxU, MinV, MaxV;
    /// <summary>The point of the view that is at the item's X, Y on the page.</summary>
    public double CenterU, CenterV;
    public List<List<Point2d>> Cut = new();
    public List<(Point2d A, Point2d B)> Hatch = new();
    /// <summary>For a detail view: the circle that bounds it, in view coordinates.</summary>
    public Point2d? ClipCenter;
    public double ClipRadius;
    /// <summary>The points dimensions can be attached to: ends of edges and centers of circles.</summary>
    public List<(Point2d UV, Vector P)> Points = new();
    public string Error;
    public string Key;

    public bool IsEmpty => Edges.Count == 0;
    public double Width => (MaxU - MinU) * Scale;
    public double Height => (MaxV - MinV) * Scale;

    public Point2d Project(Vector p) => Frame.Project(p);
    public Point2d ToPage(TdItem at, Point2d uv) => new(at.X + (uv.X - CenterU) * Scale, at.Y + (uv.Y - CenterV) * Scale);
    public Point2d FromPage(TdItem at, Point2d p) => new((p.X - at.X) / Scale + CenterU, (p.Y - at.Y) / Scale + CenterV);
    public Vector UnProject(Point2d uv, double depth = 0) =>
        Frame.R.ScaledBy(uv.X).Plus(Frame.U.ScaledBy(uv.Y)).Plus(Frame.D.ScaledBy(depth));

    /// <summary>The page rectangle the view covers.</summary>
    public (Point2d Min, Point2d Max) PageBounds(TdItem at)
    {
        if(ClipCenter is Point2d c) {
            Point2d m = ToPage(at, c);
            double r = ClipRadius * Scale;
            return (new(m.X - r, m.Y - r), new(m.X + r, m.Y + r));
        }
        return (ToPage(at, new(MinU, MinV)), ToPage(at, new(MaxU, MaxV)));
    }

    void Bound()
    {
        MinU = MinV = double.MaxValue; MaxU = MaxV = double.MinValue;
        foreach(TdEdge e in Edges) foreach(Point2d p in e.P) {
            MinU = Math.Min(MinU, p.X); MaxU = Math.Max(MaxU, p.X);
            MinV = Math.Min(MinV, p.Y); MaxV = Math.Max(MaxV, p.Y);
        }
        if(MinU > MaxU) { MinU = MaxU = MinV = MaxV = 0; }
        CenterU = (MinU + MaxU) / 2; CenterV = (MinV + MaxV) / 2;
    }

    internal void Finish()
    {
        Bound();
        Points.Clear();
        foreach(TdEdge e in Edges) {
            if(e.Kind is TdLine.Hatch) continue;
            if(e.IsCircle) Points.Add((e.Center, e.Center3));
            if(e.P3.Count == e.P.Count) {
                if(e.IsCircle && e.Closed) {
                    // Four quadrant points of a circle.
                    for(int k = 0; k < 4; k++) {
                        double a = k * Math.PI / 2;
                        Point2d uv = new(e.Center.X + e.Radius * Math.Cos(a), e.Center.Y + e.Radius * Math.Sin(a));
                        Points.Add((uv, UnProject(uv, Frame.Depth(e.Center3))));
                    }
                } else if(e.IsStraight || e.IsCircle || !e.Closed) {
                    Points.Add((e.P[0], e.P3[0]));
                    Points.Add((e.P[^1], e.P3[^1]));
                } else {
                    for(int i = 0; i < e.P.Count; i++) Points.Add((e.P[i], e.P3[i]));
                }
            }
        }
    }

    /// <summary>The nearest attachable point to <paramref name="uv"/>, within <paramref name="tol"/>.</summary>
    public (Point2d UV, Vector P)? Nearest(Point2d uv, double tol)
    {
        (Point2d, Vector)? best = null;
        double bd = tol;
        foreach(var p in Points) {
            double d = p.UV.DistanceTo(uv);
            if(d < bd) { bd = d; best = p; }
        }
        return best;
    }

    /// <summary>The nearest drawn edge to <paramref name="uv"/>, within <paramref name="tol"/>.</summary>
    public TdEdge NearestEdge(Point2d uv, double tol)
    {
        TdEdge best = null;
        double bd = tol;
        foreach(TdEdge e in Edges) {
            if(e.Kind == TdLine.Hatch) continue;
            double d = DistanceToPolyline(e.P, e.Closed, uv);
            if(d < bd) { bd = d; best = e; }
        }
        return best;
    }

    public static double DistanceToPolyline(IReadOnlyList<Point2d> p, bool closed, Point2d at)
    {
        double best = double.MaxValue;
        int n = p.Count;
        if(n == 1) return p[0].DistanceTo(at);
        for(int i = 0; i + 1 < n + (closed ? 1 : 0); i++) {
            Point2d a = p[i], b = p[(i + 1) % n], d = b.Minus(a);
            double m2 = d.Dot(d);
            double t = m2 < 1e-24 ? 0 : Math.Clamp(at.Minus(a).Dot(d) / m2, 0, 1);
            best = Math.Min(best, a.Plus(d.ScaledBy(t)).DistanceTo(at));
        }
        return best;
    }
}

/// <summary>The computed views of a page, by item id.</summary>
public sealed class TdPageGeom
{
    public readonly Dictionary<string, TdViewGeom> Views = new();
    public TdViewGeom Get(string id) => id != null && Views.TryGetValue(id, out var g) ? g : null;
}

/// <summary>
/// Computing views (what DrawViewPart::execute, DrawProjGroup, DrawViewSection and
/// DrawViewDetail do in FreeCAD's TechDraw): the solid seen from a direction, hidden lines
/// removed; projection groups placed by first or third angle; sections cut and hatched;
/// details clipped and magnified.
/// </summary>
public static class TdCompute
{
    // ---- the model (UI thread) -------------------------------------------------------------------------
    /// <summary>The groups whose solids can be drawn, last first.</summary>
    public static List<Group> SolidGroups(Sketch sk)
    {
        var l = new List<Group>();
        if(sk == null) return l;
        foreach(Group g in sk.GroupsInOrder.AsEnumerable().Reverse()) {
            if(g.Suppress) continue;
            try { g.GenerateDisplayItems(sk); } catch(Exception) { continue; }
            if(g.DisplayMesh != null && !g.DisplayMesh.IsEmpty) l.Add(g);
        }
        return l;
    }

    /// <summary>The group a view shows: its own, or the last group with a solid.</summary>
    public static Group ResolveGroup(Sketch sk, uint h)
    {
        if(sk == null) return null;
        if(h != 0) {
            Group g = sk.GetGroupOrNull(h);
            if(g != null) {
                try { g.GenerateDisplayItems(sk); } catch(Exception) { }
                if(g.DisplayMesh != null && !g.DisplayMesh.IsEmpty) return g;
            }
        }
        return SolidGroups(sk).FirstOrDefault();
    }

    public static TdMeshSnap Snapshot(Group g)
    {
        var s = new TdMeshSnap { Group = g.H, Name = g.DescriptionString() };
        SMesh m = g.DisplayMesh;
        if(m == null) return s;
        long fp = m.L.Count;
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach(STriangle t in m.L) {
            s.Tris.Add(new TdTri(t.A, t.B, t.C, t.An, t.Bn, t.Cn, t.Meta.Face));
            foreach(Vector p in new[] { t.A, t.B, t.C }) {
                fp = fp * 31 + BitConverter.DoubleToInt64Bits(Math.Round(p.X + 2 * p.Y + 3 * p.Z, 6));
                minX = Math.Min(minX, p.X); minY = Math.Min(minY, p.Y); minZ = Math.Min(minZ, p.Z);
                maxX = Math.Max(maxX, p.X); maxY = Math.Max(maxY, p.Y); maxZ = Math.Max(maxZ, p.Z);
            }
        }
        s.Fingerprint = fp;
        s.Size = s.Tris.Count == 0 ? 1 : Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY) + (maxZ - minZ) * (maxZ - minZ));
        return s;
    }

    /// <summary>The solids the views of a page show, by the group handle the views name (0 too).</summary>
    public static Dictionary<uint, TdMeshSnap> SnapshotFor(TdPage page, Sketch sk)
    {
        var r = new Dictionary<uint, TdMeshSnap>();
        var wanted = new HashSet<uint>(page.Items.OfType<TdView>().Select(v => v.Group).Concat(page.Items.OfType<TdProjGroup>().Select(p => p.Group)));
        var byHandle = new Dictionary<uint, TdMeshSnap>();
        foreach(uint h in wanted) {
            Group g = ResolveGroup(sk, h);
            if(g == null) continue;
            if(!byHandle.TryGetValue(g.H, out var s)) byHandle[g.H] = s = Snapshot(g);
            r[h] = s;
        }
        return r;
    }

    // ---- projection groups ------------------------------------------------------------------------------
    /// <summary>Make the member views of each projection group match it: one view for each of its
    /// directions, with its settings.</summary>
    public static void SyncProjGroups(TdPage page)
    {
        foreach(TdProjGroup pg in page.Items.OfType<TdProjGroup>().ToList()) {
            if(!pg.Views.Contains("Front")) pg.Views.Insert(0, "Front");
            var members = page.Items.OfType<TdView>().Where(v => v.Parent == pg.Id && v is not TdSection).ToList();
            foreach(TdView v in members.Where(v => !pg.Views.Contains(v.Role))) page.Remove(v);
            TdFrame front = pg.Frame;
            foreach(string role in pg.Views) {
                TdView v = members.FirstOrDefault(m => m.Role == role);
                if(v == null) {
                    v = new TdView { Id = page.NewId("View"), Parent = pg.Id, Role = role, Label = role, X = pg.X, Y = pg.Y };
                    page.Items.Insert(page.Items.IndexOf(pg) + 1, v);
                }
                TdFrame f = TdOrient.Of(role, front);
                v.Dir = f.D; v.Up = f.U;
                v.Group = pg.Group; v.Scale = pg.Scale;
                v.HiddenLines = pg.HiddenLines && !TdOrient.IsIso(role);
                v.SmoothLines = pg.SmoothLines;
            }
        }
    }

    /// <summary>Place the members of projection groups around their front views (and sections
    /// whose base moved stay where they are).</summary>
    public static void Layout(TdPage page, TdPageGeom geom)
    {
        foreach(TdProjGroup pg in page.Items.OfType<TdProjGroup>()) {
            var members = page.Items.OfType<TdView>().Where(v => v.Parent == pg.Id && v is not TdSection).ToDictionary(v => v.Role ?? "", v => v);
            (double W, double H) Size(string role) =>
                members.TryGetValue(role, out var v) && geom.Get(v.Id) is TdViewGeom g && !g.IsEmpty ? (g.Width, g.Height) : (0, 0);
            bool Has(string role) => members.ContainsKey(role);
            var (fw, fh) = Size("Front");
            double sp = pg.Spacing;
            // First angle: what is seen from the right is drawn on the left, from above below.
            double side = page.FirstAngle ? -1 : 1;
            double maxColW = Math.Max(Math.Max(Size("Left").W, Size("Right").W), 0);
            double maxRowH = Math.Max(Math.Max(Size("Top").H, Size("Bottom").H), 0);
            foreach(var (role, v) in members) {
                var (w, h) = Size(role);
                double x = pg.X, y = pg.Y;
                switch(role) {
                    case "Top": y += side * (fh / 2 + sp + h / 2); break;
                    case "Bottom": y -= side * (fh / 2 + sp + h / 2); break;
                    case "Right": x += side * (fw / 2 + sp + w / 2); break;
                    case "Left": x -= side * (fw / 2 + sp + w / 2); break;
                    case "Rear": {
                        string beside = page.FirstAngle ? "Left" : "Right";
                        double bw = Has(beside) ? Size(beside).W + sp : 0;
                        x += fw / 2 + sp + bw + w / 2;
                        break;
                    }
                    case "Front": break;
                    default: {
                        // The isometric views, in the corners.
                        bool right = role.EndsWith("Right", StringComparison.Ordinal);
                        bool top = role.Contains("Top", StringComparison.Ordinal);
                        double sx = (right ? 1 : -1) * side, sy = (top ? 1 : -1) * side;
                        x += sx * (fw / 2 + sp + Math.Max(maxColW, w) / 2);
                        y += sy * (fh / 2 + sp + Math.Max(maxRowH, h) / 2);
                        break;
                    }
                }
                v.X = x; v.Y = y;
            }
        }
    }

    // ---- views (any thread) -------------------------------------------------------------------------------
    static readonly JsonSerializerOptions KeyJson = new();

    static string ItemKey(TdItem it)
    {
        // What the geometry depends on: all but where the item is and what it is called.
        double x = it.X, y = it.Y; string label = it.Label;
        it.X = 0; it.Y = 0; it.Label = null;
        try { return JsonSerializer.Serialize(it, typeof(TdItem), KeyJson); } finally { it.X = x; it.Y = y; it.Label = label; }
    }

    /// <summary>Compute the views of a page. Views whose inputs have not changed since
    /// <paramref name="previous"/> are reused. <paramref name="page"/> should be a copy that
    /// nothing else changes meanwhile.</summary>
    public static TdPageGeom Compute(TdPage page, IReadOnlyDictionary<uint, TdMeshSnap> meshes, TdPageGeom previous = null, CancellationToken cancel = default)
    {
        var geom = new TdPageGeom();
        // Plain views first, then the sections of them, then details of either.
        var order = page.Items.Where(i => i is TdView and not TdSection)
            .Concat(page.Items.OfType<TdSection>())
            .Concat(page.Items.OfType<TdDetail>()).ToList();
        foreach(TdItem it in order) {
            cancel.ThrowIfCancellationRequested();
            TdViewGeom g;
            try {
                g = it switch {
                    TdSection s => Section(page, s, meshes, geom, previous),
                    TdView v => View(page, v, meshes, previous),
                    TdDetail d => Detail(page, d, geom, previous),
                    _ => null,
                };
            } catch(OperationCanceledException) {
                throw;
            } catch(Exception ex) {
                g = new TdViewGeom { Error = ex.Message, Key = "" };
            }
            if(g != null) geom.Views[it.Id] = g;
        }
        return geom;
    }

    static double ScaleOf(TdPage page, double s) => s > 0 ? s : page.Scale > 0 ? page.Scale : 1;

    static TdViewGeom Reuse(TdPageGeom previous, TdItem it, string key) =>
        previous?.Get(it.Id) is TdViewGeom g && g.Key == key ? g : null;

    static TdViewGeom View(TdPage page, TdView v, IReadOnlyDictionary<uint, TdMeshSnap> meshes, TdPageGeom previous)
    {
        meshes.TryGetValue(v.Group, out TdMeshSnap mesh);
        double scale = ScaleOf(page, v.Scale);
        string key = $"{ItemKey(v)}|{mesh?.Fingerprint}|{scale}";
        if(Reuse(previous, v, key) is TdViewGeom old) return old;
        var g = new TdViewGeom { Frame = v.Frame, Scale = scale, Key = key };
        if(mesh == null || mesh.Tris.Count == 0) {
            g.Error = "There is no solid to draw.";
        } else {
            g.Edges = TdHlr.Run(mesh.Tris, g.Frame, new TdHlr.Options { Hidden = v.HiddenLines, Smooth = v.SmoothLines });
        }
        g.Finish();
        return g;
    }

    /// <summary>The direction the arrows of a section point, in the model.</summary>
    public static Vector LookDir(TdFrame bf, string look) => look switch {
        "Left" => bf.R.ScaledBy(-1),
        "Up" => bf.U,
        "Down" => bf.U.ScaledBy(-1),
        _ => bf.R,
    };

    public static TdFrame SectionFrame(TdFrame bf, string look)
    {
        Vector l = LookDir(bf, look);
        Vector up = look switch { "Up" => bf.D, "Down" => bf.D.ScaledBy(-1), _ => bf.U };
        return TdFrame.From(l.ScaledBy(-1), up);
    }

    static TdViewGeom Section(TdPage page, TdSection s, IReadOnlyDictionary<uint, TdMeshSnap> meshes, TdPageGeom geom, TdPageGeom previous)
    {
        TdView bv = page.Find<TdView>(s.Base);
        TdViewGeom bg = geom.Get(s.Base);
        if(bv == null || bg == null) return new TdViewGeom { Error = "The section has no base view.", Key = "" };
        meshes.TryGetValue(bv.Group, out TdMeshSnap mesh);
        double scale = s.Scale > 0 ? s.Scale : bg.Scale;
        TdFrame bf = bv.Frame;
        string key = $"{ItemKey(s)}|{ItemKey(bv)}|{mesh?.Fingerprint}|{scale}";
        if(Reuse(previous, s, key) is TdViewGeom old) return old;

        TdFrame f = SectionFrame(bf, s.Look);
        var g = new TdViewGeom { Frame = f, Scale = scale, Key = key };
        if(mesh == null || mesh.Tris.Count == 0) { g.Error = "There is no solid to draw."; g.Finish(); return g; }
        Vector l = LookDir(bf, s.Look), p0 = s.Point;
        double size = mesh.Size, eps = size * 1e-6;
        List<TdTri> kept = TdCut.Clip(mesh.Tris, p0, l);
        List<List<Point2d>> loops = TdCut.Loops(mesh.Tris, p0, l, f, size);
        var loopsRO = loops.Select(x => (IReadOnlyList<Point2d>)x).ToList();
        bool OnPlane(Vector p) => Math.Abs(p.Minus(p0).Dot(l)) < eps * 10;
        var opt = new TdHlr.Options {
            Hidden = s.HiddenLines, Smooth = s.SmoothLines,
            // The cut face hides what is behind it.
            Occluder = p => p.Minus(p0).Dot(l) > eps * 20 && TdCut.Inside(loopsRO, f.Project(p)),
            Skip = (a, b) => OnPlane(a) && OnPlane(b),
        };
        g.Edges = kept.Count == 0 ? new List<TdEdge>() : TdHlr.Run(kept, f, opt);
        double depth = f.Depth(p0);
        foreach(var loop in loops) {
            var e = new TdEdge { Kind = TdLine.Visible, Closed = true, P = loop };
            e.P3 = loop.Select(uv => g.UnProject(uv, depth)).ToList();
            g.Edges.Add(e);
        }
        g.Cut = loops;
        // The hatching is in paper millimeters.
        TdPattern pat = TdPattern.Find(s.Pattern ?? "ANSI31");
        var paper = loops.Select(x => (IReadOnlyList<Point2d>)x.Select(p => p.ScaledBy(scale)).ToList()).ToList();
        g.Hatch = pat.Generate(paper, s.HatchScale > 0 ? s.HatchScale : 1, s.HatchRotation)
            .Select(h => (h.A.ScaledBy(1 / scale), h.B.ScaledBy(1 / scale))).ToList();
        g.Finish();
        return g;
    }

    static TdViewGeom Detail(TdPage page, TdDetail d, TdPageGeom geom, TdPageGeom previous)
    {
        TdViewGeom bg = geom.Get(d.Base);
        if(bg == null) return new TdViewGeom { Error = "The detail has no base view.", Key = "" };
        double scale = d.Scale > 0 ? d.Scale : bg.Scale * 2;
        string key = $"{ItemKey(d)}|{bg.Key}|{scale}";
        if(Reuse(previous, d, key) is TdViewGeom old) return old;
        var g = new TdViewGeom { Frame = bg.Frame, Scale = scale, Key = key };
        Point2d c = new(d.U, d.V);
        double r = Math.Max(d.Radius, 1e-6);
        foreach(TdEdge e in bg.Edges) {
            foreach(var piece in ClipToCircle(e.P, e.P3, e.Closed, c, r)) {
                var ne = new TdEdge { Kind = e.Kind, P = piece.P, P3 = piece.P3, Closed = piece.Closed };
                if(e.IsCircle) { ne.IsCircle = true; ne.Center = e.Center; ne.Radius = e.Radius; ne.Center3 = e.Center3; }
                g.Edges.Add(ne);
            }
        }
        g.Cut = bg.Cut;
        foreach(var (a, b) in bg.Hatch) {
            foreach(var piece in ClipToCircle(new[] { a, b }, null, false, c, r))
                g.Hatch.Add((piece.P[0], piece.P[^1]));
        }
        g.Finish();
        // The detail is centered on its circle, which bounds it.
        g.ClipCenter = c; g.ClipRadius = r;
        g.MinU = c.X - r; g.MaxU = c.X + r; g.MinV = c.Y - r; g.MaxV = c.Y + r;
        g.CenterU = c.X; g.CenterV = c.Y;
        return g;
    }

    /// <summary>The pieces of a polyline inside a circle.</summary>
    public static List<(List<Point2d> P, List<Vector> P3, bool Closed)> ClipToCircle(IReadOnlyList<Point2d> p, IReadOnlyList<Vector> p3, bool closed, Point2d c, double r)
    {
        var result = new List<(List<Point2d>, List<Vector>, bool)>();
        int n = p.Count;
        if(n == 0) return result;
        bool has3 = p3 != null && p3.Count == n;
        bool In(Point2d q) => q.DistanceTo(c) <= r;
        if(Enumerable.Range(0, n).All(i => In(p[i]))) {
            result.Add((p.ToList(), has3 ? p3.ToList() : new List<Vector>(), closed));
            return result;
        }
        List<Point2d> cur = null; List<Vector> cur3 = null;
        int segs = closed ? n : n - 1;
        for(int i = 0; i < segs; i++) {
            Point2d a = p[i], b = p[(i + 1) % n];
            Vector a3 = has3 ? p3[i] : Vector.Zero, b3 = has3 ? p3[(i + 1) % n] : Vector.Zero;
            // Where the segment is inside: solve |a + t (b - a) - c| = r.
            Point2d d = b.Minus(a), m = a.Minus(c);
            double A = d.Dot(d), B = 2 * m.Dot(d), C = m.Dot(m) - r * r;
            double t0, t1;
            if(A < 1e-24) { if(C > 0) continue; t0 = 0; t1 = 1; } else {
                double disc = B * B - 4 * A * C;
                if(disc <= 0) { Flush(); continue; }
                double sq = Math.Sqrt(disc);
                t0 = Math.Max(0, (-B - sq) / (2 * A)); t1 = Math.Min(1, (-B + sq) / (2 * A));
                if(t1 <= t0) { Flush(); continue; }
            }
            Point2d pa = a.Plus(d.ScaledBy(t0)), pb = a.Plus(d.ScaledBy(t1));
            Vector qa = a3.Plus(b3.Minus(a3).ScaledBy(t0)), qb = a3.Plus(b3.Minus(a3).ScaledBy(t1));
            if(cur == null || t0 > 1e-12) {
                Flush();
                cur = new List<Point2d> { pa }; cur3 = new List<Vector> { qa };
            }
            cur.Add(pb); cur3.Add(qb);
            if(t1 < 1 - 1e-12) Flush();
        }
        Flush();
        // A closed polyline that was cut where it started: join its first and last pieces.
        if(closed && result.Count >= 2 && result[0].Item1[0].DistanceTo(result[^1].Item1[^1]) < 1e-9 * Math.Max(r, 1)) {
            var last = result[^1];
            last.Item1.AddRange(result[0].Item1.Skip(1));
            last.Item2.AddRange(result[0].Item2.Skip(1));
            result.RemoveAt(0);
        }
        return result;

        void Flush()
        {
            if(cur != null && cur.Count >= 2) result.Add((cur, has3 ? cur3 : new List<Vector>(), false));
            cur = null; cur3 = null;
        }
    }

    /// <summary>A copy of a page, to compute while the original may change.</summary>
    public static TdPage Clone(TdPage page)
    {
        var d = new TdDocument();
        d.Pages.Add(page);
        string json = JsonSerializer.Serialize(d);
        return JsonSerializer.Deserialize<TdDocument>(json).Pages[0];
    }
}
