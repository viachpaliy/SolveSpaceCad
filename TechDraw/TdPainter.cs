using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// The line types of a drawing (ISO 128-20 / LineGroup.csv of FreeCAD's TechDraw): the line group
/// sets the widths, thick = group, thin = group / 2.
/// </summary>
public enum TdLine { Visible, Hidden, Smooth, Center, Thin, SectionCut, Frame, Hatch }

/// <summary>A pen: the width in millimeters, the color, and a dash pattern in millimeters (dash,
/// gap, dash, …; null for a continuous line).</summary>
public readonly record struct TdPen(double Width, RgbaColor Color, double[] Dash = null, TdLine Kind = TdLine.Visible)
{
    public static RgbaColor Black => RgbaColor.From(0, 0, 0);

    /// <summary>The pen of a line type, for line group <paramref name="group"/> (0.5 mm by default).</summary>
    public static TdPen Of(TdLine kind, double group = 0.5) => kind switch {
        TdLine.Visible => new TdPen(group * 0.7, Black, null, kind),
        TdLine.SectionCut => new TdPen(group * 0.7, Black, null, kind),
        TdLine.Hidden => new TdPen(group * 0.35, Black, new[] { 3.0, 1.5 }, kind),
        TdLine.Smooth => new TdPen(group * 0.35, Black, null, kind),
        TdLine.Center => new TdPen(group * 0.35, Black, new[] { 8.0, 1.5, 1.0, 1.5 }, kind),
        TdLine.Hatch => new TdPen(group * 0.25, Black, null, kind),
        TdLine.Frame => new TdPen(group * 0.35, Black, null, kind),
        _ => new TdPen(group * 0.35, Black, null, kind),
    };

    public TdPen WithColor(RgbaColor c) => this with { Color = c };
    public TdPen WithWidth(double w) => this with { Width = w };
}

public enum TdHAlign { Left, Center, Right }
public enum TdVAlign { Baseline, Middle, Top, Bottom }

/// <summary>A font: the size is the em size (font-size in SVG) in millimeters.</summary>
public readonly record struct TdFont(double Size, string Family = null, bool Bold = false, bool Italic = false)
{
    public const string DefaultFamily = "osifont, Arial, sans-serif";
    public string FamilyOrDefault => string.IsNullOrWhiteSpace(Family) ? DefaultFamily : Family;
}

/// <summary>
/// Where a drawing page is drawn: the screen, an SVG or PDF file, or a DXF/DWG document. Page
/// coordinates are millimeters with the origin at the lower left corner of the sheet, y up.
/// </summary>
public interface ITdPainter
{
    void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen);
    /// <summary>Fill the area inside the contours (even-odd).</summary>
    void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color);
    void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color);
    /// <summary>The width of a text, in millimeters.</summary>
    double TextWidth(string text, TdFont font);
}

public static class TdPaint
{
    public static void Line(this ITdPainter p, Point2d a, Point2d b, TdPen pen) => p.Polyline(new[] { a, b }, false, pen);

    public static void Circle(this ITdPainter p, Point2d c, double r, TdPen pen) =>
        p.Polyline(ArcPoints(c, r, 0, 2 * Math.PI), true, pen);

    /// <summary>Points of an arc from angle a0 to a1 (radians, anti-clockwise when a1 &gt; a0).</summary>
    public static List<Point2d> ArcPoints(Point2d c, double r, double a0, double a1)
    {
        int n = Math.Max(4, (int)Math.Ceiling(Math.Abs(a1 - a0) / (2 * Math.PI) * Math.Clamp(r * 8, 24, 180)));
        var pts = new List<Point2d>(n + 1);
        for(int i = 0; i <= n; i++) {
            double a = a0 + (a1 - a0) * i / n;
            pts.Add(new Point2d(c.X + r * Math.Cos(a), c.Y + r * Math.Sin(a)));
        }
        if(Math.Abs(Math.Abs(a1 - a0) - 2 * Math.PI) < 1e-9) pts.RemoveAt(pts.Count - 1);
        return pts;
    }

    /// <summary>A filled arrowhead with its tip at <paramref name="tip"/>, pointing along <paramref name="dir"/>.</summary>
    public static void Arrow(this ITdPainter p, Point2d tip, Point2d dir, double length, RgbaColor color)
    {
        double m = dir.Magnitude();
        if(m < 1e-12) return;
        Point2d d = dir.ScaledBy(1 / m), n = new Point2d(-d.Y, d.X);
        Point2d b = tip.Minus(d.ScaledBy(length));
        double w = length / 6;
        p.Fill(new[] { new[] { tip, b.Plus(n.ScaledBy(w)), b.Minus(n.ScaledBy(w)) } }, color);
    }
}

/// <summary>A painter that only measures, for the size of things before they are drawn.</summary>
public sealed class TdNullPainter : ITdPainter
{
    public static readonly TdNullPainter Instance = new();
    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen) { }
    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color) { }
    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color) { }
    public double TextWidth(string text, TdFont font) => TdFontMetrics.Width(text, font);
}

/// <summary>An estimate of text widths that does not need a font engine (about the advance of
/// a sans-serif font), used where no real measurement is at hand.</summary>
public static class TdFontMetrics
{
    public static double Width(string text, TdFont font)
    {
        double w = 0;
        foreach(char c in text ?? "") {
            w += c switch {
                ' ' => 0.28, '.' or ',' or ':' or ';' or '!' or '|' or 'i' or 'l' or 'I' or 'j' or '\'' => 0.25,
                'm' or 'w' or 'M' or 'W' => 0.85, '⌀' or 'Ø' => 0.75,
                _ when char.IsUpper(c) => 0.66, _ when char.IsDigit(c) => 0.56, _ => 0.52,
            };
        }
        return w * font.Size;
    }
}
