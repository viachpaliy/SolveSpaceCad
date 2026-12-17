using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// A small SVG reader for drawing templates and symbols: paths (all commands, curves flattened),
/// rect, circle, ellipse, line, polyline, polygon and text, with transforms and inherited styles.
/// Coordinates come out in millimeters, y down as in SVG. Texts marked freecad:editable (as in
/// FreeCAD's templates) are the fields of a title block.
/// </summary>
public sealed class SvgDrawing
{
    public double Width = 297, Height = 210;
    public readonly List<SvgShape> Shapes = new();
    public readonly List<SvgText> Texts = new();
    /// <summary>The editable fields and their text in the file, in order.</summary>
    public readonly List<(string Key, string Default)> Fields = new();

    public sealed class SvgShape
    {
        public readonly List<(List<Point2d> Points, bool Closed)> Paths = new();
        public TdPen? Stroke;
        public RgbaColor? Fill;
    }

    public sealed class SvgText
    {
        public string Text, Editable;
        public Point2d At;
        public TdFont Font;
        public double Angle;
        public TdHAlign Align;
        public RgbaColor Color;
    }

    const string FreeCadNs = "https://www.freecad.org/wiki/index.php?title=Svg_Namespace";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static SvgDrawing Load(string file) => Parse(File.ReadAllText(file));

    public static SvgDrawing Parse(string xml)
    {
        XDocument doc = XDocument.Parse(xml, LoadOptions.None);
        XElement root = doc.Root ?? throw new InvalidDataException("Not an SVG file.");
        var d = new SvgDrawing();
        double[] vb = Numbers((string)root.Attribute("viewBox"));
        double w = RootLength((string)root.Attribute("width")), h = RootLength((string)root.Attribute("height"));
        if(vb.Length < 4) vb = new[] { 0.0, 0.0, double.IsNaN(w) ? 100 : w / Px, double.IsNaN(h) ? 100 : h / Px };
        // Without a size, a user unit is a CSS pixel.
        if(double.IsNaN(w)) w = vb[2] * Px;
        if(double.IsNaN(h)) h = vb[3] * Px;
        d.Width = w;
        d.Height = h;
        // User units to millimeters, with the view box's origin at the corner.
        var m = Matrix.Scale(w / vb[2], h / vb[3]).Times(Matrix.Translate(-vb[0], -vb[1]));
        d.Walk(root, m, new Style());
        return d;
    }

    /// <summary>A CSS pixel in millimeters.</summary>
    const double Px = 25.4 / 96;

    /// <summary>The page size of an SVG in millimeters: lengths without a unit are CSS pixels.</summary>
    static double RootLength(string v)
    {
        if(string.IsNullOrWhiteSpace(v)) return double.NaN;
        v = v.Trim();
        if(v.EndsWith("%")) return double.NaN;
        bool pixels = v.EndsWith("px") || char.IsDigit(v[^1]) || v[^1] == '.';
        double l = Length(v, double.NaN);
        return pixels ? l * Px : l;
    }

    // ---- styles ---------------------------------------------------------------------------------
    sealed class Style
    {
        public RgbaColor? Stroke, Fill = TdPen.Black;
        public double StrokeWidth = 1, FontSize = 4;
        public string FontFamily;
        public TdHAlign Anchor;
        public bool Bold, Hidden;
        public double[] Dash;
        public Style Clone() => (Style)MemberwiseClone();
    }

    static Style Apply(XElement e, Style parent)
    {
        Style s = parent.Clone();
        s.Hidden = false;
        var props = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach(string p in new[] { "stroke", "fill", "stroke-width", "font-size", "font-family", "text-anchor", "font-weight", "display", "visibility", "stroke-dasharray" }) {
            string v = (string)e.Attribute(p);
            if(v != null) props[p] = v;
        }
        string style = (string)e.Attribute("style");
        if(style != null) {
            foreach(string decl in style.Split(';')) {
                int c = decl.IndexOf(':');
                if(c > 0) props[decl[..c].Trim()] = decl[(c + 1)..].Trim();
            }
        }
        foreach(var (k, v) in props) {
            switch(k.ToLowerInvariant()) {
                case "stroke": s.Stroke = Color(v); break;
                case "fill": s.Fill = Color(v); break;
                case "stroke-width": s.StrokeWidth = Length(v, s.StrokeWidth); break;
                case "font-size": s.FontSize = Length(v, s.FontSize); break;
                case "font-family": s.FontFamily = v.Trim('\'', '"'); break;
                case "text-anchor": s.Anchor = v == "middle" ? TdHAlign.Center : v == "end" ? TdHAlign.Right : TdHAlign.Left; break;
                case "font-weight": s.Bold = v is "bold" or "bolder" or "600" or "700" or "800" or "900"; break;
                case "display": if(v == "none") s.Hidden = true; break;
                case "visibility": if(v is "hidden" or "collapse") s.Hidden = true; break;
                case "stroke-dasharray": s.Dash = v == "none" ? null : Numbers(v); break;
            }
        }
        return s;
    }

    static RgbaColor? Color(string v)
    {
        v = v.Trim();
        if(v.Length == 0 || v == "none" || v == "transparent") return null;
        if(v.StartsWith("url(", StringComparison.Ordinal)) return RgbaColor.From(128, 128, 128);
        if(v[0] == '#') {
            string hex = v[1..];
            if(hex.Length == 3) hex = string.Concat(hex.Select(c => new string(c, 2)));
            if(hex.Length >= 6 && int.TryParse(hex[..6], NumberStyles.HexNumber, Inv, out int rgb))
                return RgbaColor.From((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
            return TdPen.Black;
        }
        if(v.StartsWith("rgb", StringComparison.OrdinalIgnoreCase)) {
            double[] n = Numbers(v[(v.IndexOf('(') + 1)..].TrimEnd(')'));
            if(n.Length >= 3) return RgbaColor.From((int)n[0], (int)n[1], (int)n[2]);
        }
        return v.ToLowerInvariant() switch {
            "white" => RgbaColor.From(255, 255, 255), "red" => RgbaColor.From(255, 0, 0), "green" => RgbaColor.From(0, 128, 0),
            "blue" => RgbaColor.From(0, 0, 255), "gray" or "grey" => RgbaColor.From(128, 128, 128),
            "yellow" => RgbaColor.From(255, 255, 0), _ => TdPen.Black,
        };
    }

    static double Length(string v, double dflt)
    {
        if(string.IsNullOrWhiteSpace(v)) return dflt;
        v = v.Trim();
        double k = 1;
        foreach(var (unit, f) in new[] { ("mm", 1.0), ("cm", 10.0), ("in", 25.4), ("pt", 25.4 / 72), ("px", 1.0), ("%", double.NaN) }) {
            if(v.EndsWith(unit, StringComparison.OrdinalIgnoreCase)) { v = v[..^unit.Length]; k = f; break; }
        }
        if(double.IsNaN(k)) return dflt;
        return double.TryParse(v, NumberStyles.Float, Inv, out double x) ? x * k : dflt;
    }

    static readonly Regex NumberRx = new(@"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?", RegexOptions.Compiled);

    static double[] Numbers(string s) =>
        s == null ? Array.Empty<double>() : NumberRx.Matches(s).Select(m => double.Parse(m.Value, Inv)).ToArray();

    // ---- transforms -------------------------------------------------------------------------------
    /// <summary>An affine map [a c e; b d f].</summary>
    public readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Matrix Identity = new(1, 0, 0, 1, 0, 0);
        public static Matrix Translate(double x, double y) => new(1, 0, 0, 1, x, y);
        public static Matrix Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
        public static Matrix Rotate(double deg)
        {
            double r = deg * Math.PI / 180, c = Math.Cos(r), s = Math.Sin(r);
            return new(c, s, -s, c, 0, 0);
        }
        public Matrix Times(Matrix o) => new(A * o.A + C * o.B, B * o.A + D * o.B, A * o.C + C * o.D, B * o.C + D * o.D,
                                             A * o.E + C * o.F + E, B * o.E + D * o.F + F);
        public Point2d Map(double x, double y) => new(A * x + C * y + E, B * x + D * y + F);
        public double ScaleFactor => Math.Sqrt(Math.Abs(A * D - B * C));
        public double AngleDeg => Math.Atan2(B, A) * 180 / Math.PI;
    }

    static Matrix Transform(string t)
    {
        Matrix m = Matrix.Identity;
        if(string.IsNullOrWhiteSpace(t)) return m;
        foreach(Match f in Regex.Matches(t, @"(\w+)\s*\(([^)]*)\)")) {
            double[] n = Numbers(f.Groups[2].Value);
            Matrix x = f.Groups[1].Value switch {
                "matrix" when n.Length >= 6 => new Matrix(n[0], n[1], n[2], n[3], n[4], n[5]),
                "translate" => Matrix.Translate(n.ElementAtOrDefault(0), n.ElementAtOrDefault(1)),
                "scale" => Matrix.Scale(n.ElementAtOrDefault(0), n.Length > 1 ? n[1] : n.ElementAtOrDefault(0)),
                "rotate" when n.Length >= 3 => Matrix.Translate(n[1], n[2]).Times(Matrix.Rotate(n[0])).Times(Matrix.Translate(-n[1], -n[2])),
                "rotate" => Matrix.Rotate(n.ElementAtOrDefault(0)),
                "skewX" => new Matrix(1, 0, Math.Tan(n.ElementAtOrDefault(0) * Math.PI / 180), 1, 0, 0),
                "skewY" => new Matrix(1, Math.Tan(n.ElementAtOrDefault(0) * Math.PI / 180), 0, 1, 0, 0),
                _ => Matrix.Identity,
            };
            m = m.Times(x);
        }
        return m;
    }

    // ---- elements --------------------------------------------------------------------------------
    void Walk(XElement e, Matrix m, Style parent)
    {
        string name = e.Name.LocalName;
        if(name is "defs" or "metadata" or "title" or "desc" or "clipPath" or "mask" or "symbol" or "pattern"
            or "marker" or "linearGradient" or "radialGradient" or "style" or "script" or "image") return;
        if(e.Name.NamespaceName.Length > 0 && e.Name.NamespaceName != "http://www.w3.org/2000/svg") return;
        Style s = Apply(e, parent);
        if(s.Hidden) return;
        m = m.Times(Transform((string)e.Attribute("transform")));
        double A(string n) => Length((string)e.Attribute(n), 0);

        switch(name) {
            case "svg" when e.Parent != null:
                m = m.Times(Matrix.Translate(A("x"), A("y")));
                goto case "g";
            case "svg":
            case "g":
            case "a":
            case "switch":
                foreach(XElement c in e.Elements()) Walk(c, m, s);
                return;
            case "path":
                AddShape(PathData((string)e.Attribute("d") ?? ""), m, s);
                return;
            case "rect": {
                double x = A("x"), y = A("y"), w = A("width"), h = A("height");
                if(w <= 0 || h <= 0) return;
                AddShape(new() { (new List<Point2d> { new(x, y), new(x + w, y), new(x + w, y + h), new(x, y + h) }, true) }, m, s);
                return;
            }
            case "circle":
            case "ellipse": {
                double cx = A("cx"), cy = A("cy"), rx = name == "circle" ? A("r") : A("rx"), ry = name == "circle" ? A("r") : A("ry");
                if(rx <= 0 || ry <= 0) return;
                var pts = new List<Point2d>();
                int n = 72;
                for(int i = 0; i < n; i++) {
                    double t = 2 * Math.PI * i / n;
                    pts.Add(new Point2d(cx + rx * Math.Cos(t), cy + ry * Math.Sin(t)));
                }
                AddShape(new() { (pts, true) }, m, s);
                return;
            }
            case "line":
                AddShape(new() { (new List<Point2d> { new(A("x1"), A("y1")), new(A("x2"), A("y2")) }, false) }, m, s);
                return;
            case "polyline":
            case "polygon": {
                double[] n = Numbers((string)e.Attribute("points"));
                var pts = new List<Point2d>();
                for(int i = 0; i + 1 < n.Length; i += 2) pts.Add(new Point2d(n[i], n[i + 1]));
                if(pts.Count >= 2) AddShape(new() { (pts, name == "polygon") }, m, s);
                return;
            }
            case "text":
                AddText(e, m, s);
                return;
        }
    }

    void AddShape(List<(List<Point2d> Points, bool Closed)> paths, Matrix m, Style s)
    {
        if(paths.Count == 0 || (s.Stroke == null && s.Fill == null)) return;
        var shape = new SvgShape();
        double k = m.ScaleFactor;
        if(s.Stroke is RgbaColor sc)
            shape.Stroke = new TdPen(Math.Max(0.05, s.StrokeWidth * k), sc, s.Dash?.Select(x => x * k).ToArray(), TdLine.Frame);
        // A fill only where there is an area to fill.
        if(s.Fill is RgbaColor fc && paths.Any(p => p.Closed || p.Points.Count > 2)) shape.Fill = fc;
        foreach(var (pts, closed) in paths) {
            if(pts.Count < 2) continue;
            shape.Paths.Add((pts.Select(p => m.Map(p.X, p.Y)).ToList(), closed));
        }
        if(shape.Paths.Count > 0) Shapes.Add(shape);
    }

    void AddText(XElement e, Matrix m, Style s)
    {
        string key = (string)e.Attribute(XName.Get("editable", FreeCadNs));
        double x = Length((string)e.Attribute("x")?.Value.Split(' ', ',')[0], 0), y = Length((string)e.Attribute("y")?.Value.Split(' ', ',')[0], 0);
        var parts = new List<(double X, double Y, string Text, Style S)>();
        string direct = string.Concat(e.Nodes().OfType<XText>().Select(t => t.Value)).Trim();
        if(direct.Length > 0) parts.Add((x, y, direct, s));
        double lastY = y;
        foreach(XElement span in e.Elements().Where(c => c.Name.LocalName == "tspan")) {
            Style ss = Apply(span, s);
            if(ss.Hidden) continue;
            double sx = Length((string)span.Attribute("x"), x);
            double sy = span.Attribute("y") != null ? Length((string)span.Attribute("y"), lastY) : lastY + Length((string)span.Attribute("dy"), 0);
            lastY = sy;
            parts.Add((sx, sy, span.Value, ss));
        }
        if(key != null) {
            Fields.Add((key, string.Join("\n", parts.Select(p => p.Text))));
            if(parts.Count == 0) parts.Add((x, y, "", s));
        }
        for(int i = 0; i < parts.Count; i++) {
            var (px, py, text, st) = parts[i];
            if(text.Length == 0 && key == null) continue;
            if(st.Fill == null && st.Stroke == null) continue;
            Texts.Add(new SvgText {
                Text = text, Editable = key != null && i == 0 ? key : null,
                At = m.Map(px, py), Font = new TdFont(st.FontSize * m.ScaleFactor, st.FontFamily, st.Bold),
                Angle = -m.AngleDeg, Align = st.Anchor, Color = st.Fill ?? st.Stroke ?? TdPen.Black,
            });
            // All the lines of a field are one text, set again from the field's value.
            if(key != null) break;
        }
    }

    // ---- path data -----------------------------------------------------------------------------------
    static readonly Regex TokenRx = new(@"[MmLlHhVvCcSsQqTtAaZz]|[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?", RegexOptions.Compiled);

    static List<(List<Point2d>, bool)> PathData(string d)
    {
        var result = new List<(List<Point2d>, bool)>();
        var tokens = TokenRx.Matches(d).Select(t => t.Value).ToList();
        int i = 0;
        char cmd = ' ';
        Point2d cur = new(0, 0), start = cur, lastCtrl = cur;
        char lastCmd = ' ';
        List<Point2d> pts = null;
        bool IsCmd(int k) => k < tokens.Count && char.IsLetter(tokens[k][0]) && tokens[k] is not ("e" or "E");
        double N() => i < tokens.Count && !IsCmd(i) ? double.Parse(tokens[i++], Inv) : 0;
        void Flush(bool closed)
        {
            if(pts != null && pts.Count >= 2) result.Add((pts, closed));
            pts = null;
        }
        void Begin(Point2d p) { Flush(false); pts = new List<Point2d> { p }; start = p; }
        void To(Point2d p) { pts ??= new List<Point2d> { cur }; pts.Add(p); }

        while(i < tokens.Count) {
            if(IsCmd(i)) cmd = tokens[i++][0];
            else if(cmd == ' ') { i++; continue; }
            bool rel = char.IsLower(cmd);
            Point2d o = rel ? cur : new Point2d(0, 0);
            switch(char.ToUpperInvariant(cmd)) {
                case 'M': {
                    Point2d p = o.Plus(new Point2d(N(), N()));
                    Begin(p);
                    cur = p;
                    cmd = rel ? 'l' : 'L';   // further pairs are lines
                    break;
                }
                case 'L': { Point2d p = o.Plus(new Point2d(N(), N())); To(p); cur = p; break; }
                case 'H': { double x = N(); Point2d p = new(rel ? cur.X + x : x, cur.Y); To(p); cur = p; break; }
                case 'V': { double y = N(); Point2d p = new(cur.X, rel ? cur.Y + y : y); To(p); cur = p; break; }
                case 'C':
                case 'S': {
                    Point2d c1 = char.ToUpperInvariant(cmd) == 'C' ? o.Plus(new Point2d(N(), N()))
                        : (lastCmd is 'C' or 'S' ? cur.ScaledBy(2).Minus(lastCtrl) : cur);
                    Point2d c2 = o.Plus(new Point2d(N(), N())), p = o.Plus(new Point2d(N(), N()));
                    for(int k = 1; k <= 12; k++) {
                        double t = k / 12.0, u = 1 - t;
                        To(cur.ScaledBy(u * u * u).Plus(c1.ScaledBy(3 * u * u * t)).Plus(c2.ScaledBy(3 * u * t * t)).Plus(p.ScaledBy(t * t * t)));
                    }
                    lastCtrl = c2;
                    cur = p;
                    break;
                }
                case 'Q':
                case 'T': {
                    Point2d c = char.ToUpperInvariant(cmd) == 'Q' ? o.Plus(new Point2d(N(), N()))
                        : (lastCmd is 'Q' or 'T' ? cur.ScaledBy(2).Minus(lastCtrl) : cur);
                    Point2d p = o.Plus(new Point2d(N(), N()));
                    for(int k = 1; k <= 10; k++) {
                        double t = k / 10.0, u = 1 - t;
                        To(cur.ScaledBy(u * u).Plus(c.ScaledBy(2 * u * t)).Plus(p.ScaledBy(t * t)));
                    }
                    lastCtrl = c;
                    cur = p;
                    break;
                }
                case 'A': {
                    double rx = Math.Abs(N()), ry = Math.Abs(N()), rot = N();
                    bool large = N() != 0, sweep = N() != 0;
                    Point2d p = o.Plus(new Point2d(N(), N()));
                    foreach(Point2d q in ArcPoints(cur, p, rx, ry, rot, large, sweep)) To(q);
                    cur = p;
                    break;
                }
                case 'Z':
                    if(pts != null) { Flush(true); }
                    cur = start;
                    break;
                default:
                    i++;
                    break;
            }
            lastCmd = char.ToUpperInvariant(cmd);
            if(lastCmd == 'M') lastCmd = 'L';
        }
        Flush(false);
        return result;
    }

    /// <summary>An elliptical arc in endpoint form (SVG F.6.5), as points after the start.</summary>
    static IEnumerable<Point2d> ArcPoints(Point2d p0, Point2d p1, double rx, double ry, double rotDeg, bool large, bool sweep)
    {
        if(rx < 1e-12 || ry < 1e-12 || p0.Equals(p1, 1e-12)) { yield return p1; yield break; }
        double phi = rotDeg * Math.PI / 180, cp = Math.Cos(phi), sp = Math.Sin(phi);
        double dx = (p0.X - p1.X) / 2, dy = (p0.Y - p1.Y) / 2;
        double x1 = cp * dx + sp * dy, y1 = -sp * dx + cp * dy;
        double lam = x1 * x1 / (rx * rx) + y1 * y1 / (ry * ry);
        if(lam > 1) { rx *= Math.Sqrt(lam); ry *= Math.Sqrt(lam); }
        double num = rx * rx * ry * ry - rx * rx * y1 * y1 - ry * ry * x1 * x1, den = rx * rx * y1 * y1 + ry * ry * x1 * x1;
        double co = Math.Sqrt(Math.Max(0, num / den)) * (large == sweep ? -1 : 1);
        double cxp = co * rx * y1 / ry, cyp = -co * ry * x1 / rx;
        double cx = cp * cxp - sp * cyp + (p0.X + p1.X) / 2, cy = sp * cxp + cp * cyp + (p0.Y + p1.Y) / 2;
        double Ang(double ux, double uy, double vx, double vy) => Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
        double t1 = Ang(1, 0, (x1 - cxp) / rx, (y1 - cyp) / ry);
        double dt = Ang((x1 - cxp) / rx, (y1 - cyp) / ry, (-x1 - cxp) / rx, (-y1 - cyp) / ry);
        if(!sweep && dt > 0) dt -= 2 * Math.PI;
        else if(sweep && dt < 0) dt += 2 * Math.PI;
        int n = Math.Max(4, (int)Math.Ceiling(Math.Abs(dt) / (Math.PI / 24)));
        for(int k = 1; k <= n; k++) {
            double t = t1 + dt * k / n;
            double ex = rx * Math.Cos(t), ey = ry * Math.Sin(t);
            yield return new Point2d(cp * ex - sp * ey + cx, sp * ex + cp * ey + cy);
        }
    }

    // ---- drawing -----------------------------------------------------------------------------------------
    /// <summary>Draw the SVG through <paramref name="map"/> (from SVG millimeters, y down, to the
    /// page), scaling line widths and text by <paramref name="scale"/>. Editable texts take their
    /// value from <paramref name="fields"/> when it has one.</summary>
    public void Draw(ITdPainter p, Func<Point2d, Point2d> map, double scale, double rotationDeg,
                     IReadOnlyDictionary<string, string> fields = null)
    {
        foreach(SvgShape s in Shapes) {
            if(s.Fill is RgbaColor fc && !IsWhite(fc)) {
                var contours = s.Paths.Select(q => (IReadOnlyList<Point2d>)q.Points.Select(map).ToList()).ToList();
                p.Fill(contours, fc);
            }
            if(s.Stroke is TdPen pen) {
                TdPen pp = pen with { Width = pen.Width * scale, Dash = pen.Dash?.Select(x => x * scale).ToArray() };
                foreach(var (pts, closed) in s.Paths) p.Polyline(pts.Select(map).ToList(), closed, pp);
            }
        }
        foreach(SvgText t in Texts) {
            string text = t.Text;
            if(t.Editable != null && fields != null && fields.TryGetValue(t.Editable, out string v)) text = v;
            if(string.IsNullOrEmpty(text)) continue;
            string[] lines = text.Split('\n');
            for(int i = 0; i < lines.Length; i++) {
                // Further lines of a field go down the page, one line height each.
                Point2d at = new(t.At.X, t.At.Y + i * t.Font.Size * 1.25);
                p.Text(lines[i], map(at), t.Font with { Size = t.Font.Size * scale }, t.Angle + rotationDeg, t.Align, TdVAlign.Baseline, t.Color);
            }
        }
    }

    static bool IsWhite(RgbaColor c) => c.Red > 250 && c.Green > 250 && c.Blue > 250;
}
