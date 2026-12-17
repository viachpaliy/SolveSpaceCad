using System.Globalization;
using System.Security;
using System.Text;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;
using SkiaSharp;
using SolveSpace.Geometry;
using AcColor = ACadSharp.Color;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// Writing a page to a file (TechDraw's Export Page as SVG / PDF / DXF, and DWG): the same
/// drawing as on the screen, through a painter for each format.
/// </summary>
public static class TdExport
{
    public static readonly string[] Extensions = { ".svg", ".pdf", ".dxf", ".dwg", ".png" };

    public static void Export(TdPage page, TdPageGeom geom, string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        switch(ext) {
            case ".svg": {
                var p = new TdSvgPainter(page);
                TdRender.Page(p, page, geom);
                File.WriteAllText(file, p.Finish(), new UTF8Encoding(false));
                break;
            }
            case ".pdf":
                TdPdf.Write(file, new[] { (page, geom) });
                break;
            case ".png":
                TdPdf.WritePng(file, page, geom, 200);
                break;
            case ".dwg":
            case ".dxf": {
                var p = new TdCadPainter(page);
                TdRender.Page(p, page, geom);
                if(ext == ".dwg") DwgWriter.Write(file, p.Doc);
                else DxfWriter.Write(file, p.Doc, false);
                break;
            }
            default:
                throw new NotSupportedException($"Can't export a page as \"{ext}\".");
        }
    }
}

// ---- SVG ------------------------------------------------------------------------------------------------
/// <summary>An SVG file in millimeters (y down, as SVG has it).</summary>
public sealed class TdSvgPainter : ITdPainter
{
    readonly StringBuilder _sb = new();
    readonly double _w, _h;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public TdSvgPainter(TdPage page)
    {
        (_w, _h) = TdRender.PageSize(page);
        _sb.Append(Inv, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<svg xmlns=\"http://www.w3.org/2000/svg\" version=\"1.1\" width=\"{F(_w)}mm\" height=\"{F(_h)}mm\" viewBox=\"0 0 {F(_w)} {F(_h)}\">\n");
        _sb.Append($"<title>{SecurityElement.Escape(page.Name)}</title>\n");
        _sb.Append($"<rect x=\"0\" y=\"0\" width=\"{F(_w)}\" height=\"{F(_h)}\" fill=\"#ffffff\"/>\n");
    }

    static string F(double v) => Math.Round(v, 4).ToString("0.####", Inv);
    static string C(RgbaColor c) => $"#{c.Red:x2}{c.Green:x2}{c.Blue:x2}";
    string P(Point2d p) => $"{F(p.X)},{F(_h - p.Y)}";

    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen)
    {
        if(points.Count < 2) return;
        string dash = pen.Dash is { Length: > 0 } d ? $" stroke-dasharray=\"{string.Join(",", d.Select(F))}\"" : "";
        string pts = string.Join(" ", points.Select(P));
        _sb.Append(Inv, $"<{(closed ? "polygon" : "polyline")} points=\"{pts}\" fill=\"none\" stroke=\"{C(pen.Color)}\" stroke-width=\"{F(Math.Max(pen.Width, 0.05))}\" stroke-linecap=\"round\" stroke-linejoin=\"round\"{dash}/>\n");
    }

    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color)
    {
        var d = new StringBuilder();
        foreach(var c in contours) {
            if(c.Count < 3) continue;
            d.Append('M').Append(P(c[0]));
            for(int i = 1; i < c.Count; i++) d.Append(" L").Append(P(c[i]));
            d.Append(" Z ");
        }
        if(d.Length > 0) _sb.Append($"<path d=\"{d}\" fill=\"{C(color)}\" fill-rule=\"evenodd\" stroke=\"none\"/>\n");
    }

    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
    {
        if(string.IsNullOrEmpty(text)) return;
        // Placed by the baseline's left end with the estimated width, like the other painters,
        // but anchored by alignment so that a real font's width keeps it in place.
        double w = TextWidth(text, font);
        Point2d s = TdTextLayout.BaselineStart(at, w, font.Size, angleDeg, h, v);
        double a = angleDeg * Math.PI / 180;
        double k = h switch { TdHAlign.Center => 0.5, TdHAlign.Right => 1, _ => 0 };
        Point2d anchor = s.Plus(new Point2d(Math.Cos(a), Math.Sin(a)).ScaledBy(w * k));
        string anchorName = h switch { TdHAlign.Center => "middle", TdHAlign.Right => "end", _ => "start" };
        string rot = Math.Abs(angleDeg) > 1e-6 ? $" transform=\"rotate({F(-angleDeg)} {F(anchor.X)} {F(_h - anchor.Y)})\"" : "";
        string weight = font.Bold ? " font-weight=\"bold\"" : "", style = font.Italic ? " font-style=\"italic\"" : "";
        _sb.Append($"<text x=\"{F(anchor.X)}\" y=\"{F(_h - anchor.Y)}\" font-family=\"{SecurityElement.Escape(font.FamilyOrDefault)}\" font-size=\"{F(font.Size)}\" fill=\"{C(color)}\" text-anchor=\"{anchorName}\"{weight}{style}{rot}>{SecurityElement.Escape(text)}</text>\n");
    }

    public double TextWidth(string text, TdFont font) => TdFontMetrics.Width(text, font);

    public string Finish() => _sb.Append("</svg>\n").ToString();
}

// ---- PDF (and the screen's text measurement) ----------------------------------------------------------
/// <summary>The drawing font: osifont from FreeCAD's TechDraw when it is installed (ISO 3098
/// lettering), else a sans-serif font of the system.</summary>
public static class TdFonts
{
    static SKTypeface _face;
    static string _file;

    public static string File
    {
        get {
            if(_file == null) {
                string dir = TdResources.ResourceDir(Path.Combine("Resources", "fonts"));
                _file = dir == null ? "" : Directory.GetFiles(dir, "osifont*.ttf").FirstOrDefault() ?? "";
            }
            return _file;
        }
    }

    public static SKTypeface Face
    {
        get {
            if(_face == null) {
                try { if(File != "") _face = SKTypeface.FromFile(File); } catch(Exception) { }
                _face ??= SKTypeface.FromFamilyName("Arial") ?? SKTypeface.Default;
            }
            return _face;
        }
    }

    /// <summary>The text with what the font can't show replaced (⌀ by Ø).</summary>
    public static string Showable(string text, SKFont font)
    {
        if(text.Contains('⌀') && !font.ContainsGlyph(0x2300)) text = text.Replace('⌀', 'Ø');
        return text;
    }
}

/// <summary>A PDF file, one page per drawing page, through Skia.</summary>
public sealed class TdPdf : ITdPainter
{
    const double K = 72 / 25.4;   // points per millimeter
    readonly SKCanvas _c;
    readonly double _h;
    readonly SKFont _font;

    TdPdf(SKCanvas c, double h) { _c = c; _h = h; _font = new SKFont(TdFonts.Face, 10); }

    public static void Write(string file, IEnumerable<(TdPage Page, TdPageGeom Geom)> pages)
    {
        using var stream = new SKFileWStream(file);
        using var doc = SKDocument.CreatePdf(stream);
        foreach(var (page, geom) in pages) {
            var (w, h) = TdRender.PageSize(page);
            SKCanvas c = doc.BeginPage((float)(w * K), (float)(h * K));
            var p = new TdPdf(c, h);
            TdRender.Page(p, page, geom);
            doc.EndPage();
        }
        doc.Close();
    }

    /// <summary>The page as a picture, <paramref name="dpi"/> pixels to the inch.</summary>
    public static void WritePng(string file, TdPage page, TdPageGeom geom, double dpi)
    {
        var (w, h) = TdRender.PageSize(page);
        double k = dpi / 72;
        using var bmp = new SKBitmap((int)Math.Ceiling(w * K * k), (int)Math.Ceiling(h * K * k));
        using(var c = new SKCanvas(bmp)) {
            c.Clear(SKColors.White);
            c.Scale((float)k);
            TdRender.Page(new TdPdf(c, h), page, geom);
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        using var fs = File.Create(file);
        data.SaveTo(fs);
    }

    SKPoint P(Point2d p) => new((float)(p.X * K), (float)((_h - p.Y) * K));

    static SKColor Col(RgbaColor c) => new(c.Red, c.Green, c.Blue, c.Alpha == 0 ? (byte)255 : c.Alpha);

    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen)
    {
        if(points.Count < 2) return;
        using var path = new SKPath();
        path.MoveTo(P(points[0]));
        for(int i = 1; i < points.Count; i++) path.LineTo(P(points[i]));
        if(closed) path.Close();
        using var paint = new SKPaint {
            IsAntialias = true, Style = SKPaintStyle.Stroke, Color = Col(pen.Color),
            StrokeWidth = (float)(Math.Max(pen.Width, 0.05) * K), StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        };
        if(pen.Dash is { Length: > 0 } d) {
            float[] iv = d.Select(x => (float)(Math.Max(x, 0.01) * K)).ToArray();
            if(iv.Length % 2 == 1) iv = iv.Concat(iv).ToArray();
            paint.PathEffect = SKPathEffect.CreateDash(iv, 0);
        }
        _c.DrawPath(path, paint);
    }

    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color)
    {
        using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        foreach(var c in contours) {
            if(c.Count < 3) continue;
            path.MoveTo(P(c[0]));
            for(int i = 1; i < c.Count; i++) path.LineTo(P(c[i]));
            path.Close();
        }
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Fill, Color = Col(color) };
        _c.DrawPath(path, paint);
    }

    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
    {
        if(string.IsNullOrEmpty(text)) return;
        _font.Size = (float)(font.Size * K);
        text = TdFonts.Showable(text, _font);
        double w = TextWidth(text, font);
        Point2d s = TdTextLayout.BaselineStart(at, w, font.Size, angleDeg, h, v);
        using var paint = new SKPaint { IsAntialias = true, Color = Col(color) };
        _c.Save();
        SKPoint sp = P(s);
        _c.Translate(sp.X, sp.Y);
        _c.RotateDegrees((float)-angleDeg);
        _c.DrawText(text, 0, 0, _font, paint);
        _c.Restore();
    }

    public double TextWidth(string text, TdFont font)
    {
        _font.Size = (float)(font.Size * K);
        using var paint = new SKPaint { Typeface = TdFonts.Face, TextSize = _font.Size };
        return paint.MeasureText(TdFonts.Showable(text ?? "", _font)) / K;
    }
}

// ---- DXF / DWG ------------------------------------------------------------------------------------
/// <summary>A CAD document in millimeters: lines on layers by line type (with the HIDDEN and
/// CENTER line types and ISO line weights), texts, and filled areas as solids.</summary>
public sealed class TdCadPainter : ITdPainter
{
    public readonly CadDocument Doc = new();
    readonly Dictionary<TdLine, Layer> _layers = new();
    readonly Layer _text, _fill, _template;
    readonly LineType _hidden, _center;
    public bool InTemplate;

    public TdCadPainter(TdPage page)
    {
        Doc.Header.InsUnits = ACadSharp.Types.Units.UnitsType.Millimeters;
        _hidden = MakeLineType("HIDDEN", "Hidden __ __ __", 3, -1.5);
        _center = MakeLineType("CENTER", "Center ____ _ ____", 8, -1.5, 1, -1.5);
        foreach(TdLine k in Enum.GetValues<TdLine>()) {
            var l = new Layer(k switch {
                TdLine.Visible => "VISIBLE", TdLine.Hidden => "HIDDEN", TdLine.Smooth => "SMOOTH", TdLine.Center => "CENTER",
                TdLine.Thin => "THIN", TdLine.SectionCut => "SECTION", TdLine.Frame => "FRAME", _ => "HATCH",
            });
            TdPen pen = TdPen.Of(k, page.LineGroup);
            l.LineWeight = Weight(pen.Width);
            if(k == TdLine.Hidden) l.LineType = _hidden;
            if(k == TdLine.Center) l.LineType = _center;
            Doc.Layers.Add(l);
            _layers[k] = l;
        }
        _text = new Layer("TEXT"); Doc.Layers.Add(_text);
        _fill = new Layer("FILL"); Doc.Layers.Add(_fill);
        _template = new Layer("TEMPLATE"); Doc.Layers.Add(_template);
    }

    LineType MakeLineType(string name, string description, params double[] segs)
    {
        var lt = new LineType(name) { Description = description };
        foreach(double s in segs) lt.AddSegment(new LineType.Segment { Length = s });
        Doc.LineTypes.Add(lt);
        return lt;
    }

    static readonly (double Mm, LineWeightType W)[] Weights = {
        (0.05, LineWeightType.W5), (0.09, LineWeightType.W9), (0.13, LineWeightType.W13), (0.18, LineWeightType.W18),
        (0.25, LineWeightType.W25), (0.35, LineWeightType.W35), (0.5, LineWeightType.W50), (0.7, LineWeightType.W70),
        (1.0, LineWeightType.W100), (1.4, LineWeightType.W140), (2.0, LineWeightType.W200),
    };

    static LineWeightType Weight(double mm) => Weights.OrderBy(w => Math.Abs(w.Mm - mm)).First().W;

    static AcColor Col(RgbaColor c) =>
        c.Red < 15 && c.Green < 15 && c.Blue < 15 ? AcColor.ByLayer : new AcColor(c.Red, c.Green, c.Blue);

    static XYZ X3(Point2d p) => new(p.X, p.Y, 0);

    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen)
    {
        if(points.Count < 2) return;
        Layer layer = _layers.TryGetValue(pen.Kind, out var l) ? l : _layers[TdLine.Thin];
        Entity e;
        // A circle stays a circle in CAD.
        if(closed && points.Count >= 12 && IsCircle(points, out Point2d c, out double r)) {
            e = new Circle { Center = X3(c), Radius = r };
        } else if(points.Count == 2 && !closed) {
            e = new Line(X3(points[0]), X3(points[1]));
        } else {
            e = new LwPolyline(points.Select(p => new LwPolyline.Vertex(new XY(p.X, p.Y)))) { IsClosed = closed };
        }
        e.Layer = layer;
        e.Color = Col(pen.Color);
        // Dashed lines whose pattern isn't the layer's (template frames, screen-only frames).
        if(pen.Dash is { Length: > 0 } && pen.Kind is not (TdLine.Hidden or TdLine.Center)) e.LineType = _hidden;
        if(Math.Abs(pen.Width - TdPen.Of(pen.Kind).Width) > 1e-9) e.LineWeight = Weight(pen.Width);
        Doc.Entities.Add(e);
    }

    static bool IsCircle(IReadOnlyList<Point2d> p, out Point2d c, out double r)
    {
        int n = p.Count;
        if(!TdHlr.Circumcircle(p[0], p[n / 3], p[2 * n / 3], out c, out r)) return false;
        foreach(Point2d q in p) if(Math.Abs(q.DistanceTo(c) - r) > Math.Max(r * 1e-3, 1e-6)) return false;
        return true;
    }

    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color)
    {
        // Each contour as a fan of solids (the fills drawn here are arrowheads and small marks).
        foreach(var c in contours) {
            for(int i = 1; i + 1 < c.Count; i++) {
                var s = new Solid {
                    FirstCorner = X3(c[0]), SecondCorner = X3(c[i]), ThirdCorner = X3(c[i + 1]), FourthCorner = X3(c[i + 1]),
                    Layer = _fill, Color = Col(color),
                };
                Doc.Entities.Add(s);
            }
        }
    }

    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
    {
        if(string.IsNullOrEmpty(text)) return;
        // CAD fonts write a diameter as %%c.
        string value = text.Replace("⌀", "%%c").Replace("Ø", "%%c").Replace("°", "%%d");
        double w = TextWidth(text, font);
        // Text heights in CAD are the height of capitals, about 0.7 of the em size.
        double ch = font.Size * 0.7;
        var t = new TextEntity(value) {
            Height = ch, Rotation = angleDeg * Math.PI / 180, Layer = _text, Color = Col(color),
        };
        Point2d s = TdTextLayout.BaselineStart(at, w, font.Size, angleDeg, h, v);
        if(h == TdHAlign.Left) {
            t.InsertPoint = X3(s);
        } else {
            double a = angleDeg * Math.PI / 180, k = h == TdHAlign.Center ? 0.5 : 1;
            Point2d al = s.Plus(new Point2d(Math.Cos(a), Math.Sin(a)).ScaledBy(w * k));
            t.HorizontalAlignment = h == TdHAlign.Center ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Right;
            t.InsertPoint = X3(s);
            t.AlignmentPoint = X3(al);
        }
        Doc.Entities.Add(t);
    }

    public double TextWidth(string text, TdFont font) => TdFontMetrics.Width(text, font);
}
