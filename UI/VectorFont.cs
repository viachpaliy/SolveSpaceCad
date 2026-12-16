using System.Globalization;
using System.IO.Compression;
using System.Text;
using SolveSpace.Geometry;
using SolveSpace.Sketch;

namespace SolveSpaceCad.UI;

/// <summary>
/// The built-in vector font of the original (res/fonts/unicode.lff.gz, LibreCAD LFF format),
/// parsed as VectorFont in src/resource.cpp. Used for constraint labels and for text.
/// </summary>
public sealed class VectorFont
{
    public sealed class Glyph
    {
        public List<List<Point2d>> Contours = new();
        public double LeftSideBearing, BoundingWidth, AdvanceWidth;
    }

    static VectorFont _instance;
    public static VectorFont Instance => _instance ??= Load();

    readonly Dictionary<int, string[]> _raw = new();
    readonly Dictionary<int, Glyph> _glyphs = new();
    double _rightSideBearing;
    double _capHeight = 1, _ascender = 1, _descender;

    static VectorFont Load()
    {
        var f = new VectorFont();
        string path = Path.Combine(AppContext.BaseDirectory, "res", "fonts", "unicode.lff.gz");
        string text = "";
        try {
            using var fs = File.OpenRead(path);
            using var gz = new GZipStream(fs, CompressionMode.Decompress);
            using var sr = new StreamReader(gz, Encoding.UTF8);
            text = sr.ReadToEnd();
        } catch(Exception) { }
        f.Parse(text);
        return f;
    }

    void Parse(string text)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        int cur = -1;
        var body = new List<string>();
        foreach(string line in lines) {
            if(line.StartsWith('#')) {
                int c = line.IndexOf(':');
                if(c > 0) {
                    string name = line[1..c].Trim().ToLowerInvariant(), value = line[(c + 1)..].Trim();
                    if(name == "letterspacing") _rightSideBearing = ParseD(value);
                    else if(name == "wordspacing") _glyphs[' '] = new Glyph { AdvanceWidth = ParseD(value) };
                }
                continue;
            }
            if(line.StartsWith('[')) {
                if(cur >= 0) _raw[cur] = body.ToArray();
                body.Clear();
                int close = line.IndexOf(']');
                cur = close > 1 && int.TryParse(line[1..close], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp) ? cp : -1;
                continue;
            }
            if(cur >= 0 && line.Length > 0) body.Add(line);
        }
        if(cur >= 0) _raw[cur] = body.ToArray();
        GetBBox(GetGlyph('A'), out _, out _, out _, out _capHeight);
        GetBBox(GetGlyph('h'), out _, out _, out _, out _ascender);
        GetBBox(GetGlyph('p'), out _, out _, out _descender, out _);
        if(_capHeight <= 0) _capHeight = 1;
    }

    static double ParseD(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : 0;

    static void GetBBox(Glyph g, out double minx, out double maxx, out double miny, out double maxy)
    {
        minx = maxx = miny = maxy = 0;
        bool first = true;
        foreach(var c in g.Contours) foreach(var p in c) {
            if(first) { minx = maxx = p.X; miny = maxy = p.Y; first = false; continue; }
            minx = Math.Min(minx, p.X); maxx = Math.Max(maxx, p.X);
            miny = Math.Min(miny, p.Y); maxy = Math.Max(maxy, p.Y);
        }
    }

    const int ArcPoints = 8;

    static void MakePwlArc(List<Point2d> contour, bool isReversed, Point2d cp, double radius, double a1, double a2)
    {
        if(radius < Eps.Length) return;
        double aSign = 1.0;
        if(isReversed) { if(a1 <= a2 + Eps.Length) a1 += 2.0 * Math.PI; aSign = -1.0; }
        else { if(a2 <= a1 + Eps.Length) a2 += 2.0 * Math.PI; }
        double aStep = aSign * Math.Abs(a2 - a1) / ArcPoints;
        for(int i = 0; i <= ArcPoints; i++) contour.Add(cp.Plus(Point2d.FromPolar(radius, a1 + aStep * i)));
    }

    static double AngleTo(Point2d a, Point2d b) => Math.Atan2(b.Y - a.Y, b.X - a.X);

    static void MakePwlBulge(List<Point2d> contour, Point2d v, double bulge)
    {
        bool reversed = bulge < 0.0;
        double alpha = Math.Atan(bulge) * 4.0;
        Point2d point = contour[^1];
        Point2d middle = point.Plus(v).ScaledBy(0.5);
        double dist = point.DistanceTo(v) / 2.0;
        double angle = AngleTo(point, v);
        double radius = Math.Abs(dist / Math.Sin(alpha / 2.0));
        double h = Math.Sqrt(Math.Abs(radius * radius - dist * dist));
        angle += bulge > 0.0 ? Math.PI / 2 : -Math.PI / 2;
        if(Math.Abs(alpha) > Math.PI) h = -h;
        Point2d center = Point2d.FromPolar(h, angle).Plus(middle);
        MakePwlArc(contour, reversed, center, radius, AngleTo(center, point), AngleTo(center, v));
    }

    public Glyph GetGlyph(int codepoint, int depth = 0)
    {
        if(_glyphs.TryGetValue(codepoint, out var g)) return g;
        if(!_raw.TryGetValue(codepoint, out var body) || depth > 8) {
            if(codepoint == 0xfffd || depth > 8) return _glyphs[codepoint] = new Glyph { AdvanceWidth = 6 };
            return GetGlyph(0xfffd, depth + 1);
        }
        g = new Glyph();
        foreach(string line in body) {
            if(line.StartsWith('C')) {
                if(int.TryParse(line[1..].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int bcp))
                    g.Contours.AddRange(GetGlyph(bcp, depth + 1).Contours);
                continue;
            }
            var contour = new List<Point2d>();
            foreach(string item in line.Split(';')) {
                string[] parts = item.Split(',');
                if(parts.Length < 2) continue;
                var p = new Point2d(ParseD(parts[0]), ParseD(parts[1]));
                if(parts.Length >= 3 && parts[2].StartsWith('A') && contour.Count > 0) {
                    MakePwlBulge(contour, p, ParseD(parts[2][1..]));
                } else contour.Add(p);
            }
            if(contour.Count > 0) g.Contours.Add(contour);
        }
        GetBBox(g, out double minx, out double maxx, out _, out _);
        g.LeftSideBearing = minx;
        g.BoundingWidth = maxx;
        g.AdvanceWidth = g.LeftSideBearing + g.BoundingWidth + _rightSideBearing;
        _glyphs[codepoint] = g;
        return g;
    }

    static IEnumerable<int> Codepoints(string s)
    {
        for(int i = 0; i < s.Length; i++) {
            if(char.IsHighSurrogate(s[i]) && i + 1 < s.Length) { yield return char.ConvertToUtf32(s[i], s[i + 1]); i++; }
            else yield return s[i];
        }
    }

    public double GetCapHeight(double forCapHeight) => forCapHeight;
    public double GetHeight(double forCapHeight) => (_ascender - _descender) * (forCapHeight / _capHeight);

    public double GetWidth(double forCapHeight, string str)
    {
        double w = 0;
        foreach(int cp in Codepoints(str)) w += GetGlyph(cp).AdvanceWidth;
        w -= _rightSideBearing;
        return w * (forCapHeight / _capHeight);
    }

    public Vector GetExtents(double forCapHeight, string str) =>
        new(GetWidth(forCapHeight, str), GetHeight(forCapHeight), 0);

    /// <summary>VectorFont::Trace: call traceEdge for each segment of the text.</summary>
    public void Trace(double forCapHeight, Vector o, Vector u, Vector v, string str, Action<Vector, Vector> traceEdge)
    {
        double scale = forCapHeight / _capHeight;
        u = u.ScaledBy(scale);
        v = v.ScaledBy(scale);
        foreach(int cp in Codepoints(str ?? "")) {
            Glyph glyph = GetGlyph(cp);
            foreach(var contour in glyph.Contours) {
                Vector prev = default;
                bool penUp = true;
                foreach(Point2d pt in contour) {
                    Vector p = o.Plus(u.ScaledBy(pt.X)).Plus(v.ScaledBy(pt.Y));
                    if(!penUp) traceEdge(prev, p);
                    prev = p; penUp = false;
                }
            }
            o = o.Plus(u.ScaledBy(glyph.AdvanceWidth));
        }
    }

    /// <summary>Text entities (TTF_TEXT) drawn with the vector font, as line segments, into a box u × v.</summary>
    public void PlotString(string str, SBezierList sbl, Vector origin, Vector u, Vector v)
    {
        if(string.IsNullOrEmpty(str)) return;
        // The original scales the TrueType text so that its cap height spans v.
        double h = v.Magnitude();
        if(h < Eps.Length) return;
        Vector un = u.WithMagnitude(1), vn = v.WithMagnitude(1);
        Trace(h, origin, un, vn, str, (a, b) => sbl.L.Add(SBezier.From(a, b)));
    }
}
