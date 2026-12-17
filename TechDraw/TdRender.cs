using System.Globalization;
using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

public sealed class TdRenderOptions
{
    public ISet<string> Selected;
    public string Hover;
    /// <summary>Draw what is only for the screen: view frames, the "no solid" notes.</summary>
    public bool Screen;
    public static readonly RgbaColor SelectedColor = RgbaColor.From(0, 110, 230);
    public static readonly RgbaColor HoverColor = RgbaColor.From(230, 130, 0);
    public static readonly RgbaColor FrameColor = RgbaColor.From(150, 170, 200);
}

/// <summary>
/// Drawing a page: the template, the views with their lines by type (ISO 128), section lines and
/// detail circles on base views, the cut faces' hatching, dimensions (ISO 129), balloons,
/// annotations and symbols. The same code draws on the screen and into every exported file.
/// </summary>
public static class TdRender
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static SvgDrawing Template(TdPage page) => TdTemplates.Load(page.Template);

    public static (double W, double H) PageSize(TdPage page)
    {
        SvgDrawing t = Template(page);
        return (t.Width, t.Height);
    }

    public static void Page(ITdPainter p, TdPage page, TdPageGeom geom, TdRenderOptions opt = null)
    {
        opt ??= new TdRenderOptions();
        SvgDrawing t = Template(page);
        double h = t.Height;
        t.Draw(p, q => new Point2d(q.X, h - q.Y), 1, 0, page.Fields);
        foreach(TdItem it in page.Items) Item(p, page, geom, it, opt);
    }

    static RgbaColor ColorOf(TdItem it, TdRenderOptions opt) =>
        opt.Selected != null && opt.Selected.Contains(it.Id) ? TdRenderOptions.SelectedColor :
        opt.Hover == it.Id ? TdRenderOptions.HoverColor : TdPen.Black;

    public static void Item(ITdPainter p, TdPage page, TdPageGeom geom, TdItem it, TdRenderOptions opt)
    {
        RgbaColor col = ColorOf(it, opt);
        switch(it) {
            case TdView v: View(p, page, geom, v, col, opt); break;
            case TdDetail d: Detail(p, page, geom, d, col, opt); break;
            case TdDimension d: Dimension(p, page, geom, d, col); break;
            case TdBalloon b: Balloon(p, page, geom, b, col); break;
            case TdAnnotation a: Annotation(p, a, col); break;
            case TdSymbol s: Symbol(p, s, col, opt); break;
            case TdProjGroup g when opt.Screen: {
                // The group itself is only a handle on the screen: a small cross at its front view.
                TdPen pen = new(0.25, col == TdPen.Black ? TdRenderOptions.FrameColor : col);
                p.Line(new(g.X - 3, g.Y), new(g.X + 3, g.Y), pen);
                p.Line(new(g.X, g.Y - 3), new(g.X, g.Y + 3), pen);
                break;
            }
        }
    }

    // ---- views ---------------------------------------------------------------------------------------
    static void Edges(ITdPainter p, TdPage page, TdViewGeom g, TdItem at, RgbaColor col)
    {
        if(g.Hatch.Count > 0) {
            TdPen hp = TdPen.Of(TdLine.Hatch, page.LineGroup).WithColor(col);
            foreach(var (a, b) in g.Hatch) p.Line(g.ToPage(at, a), g.ToPage(at, b), hp);
        }
        foreach(TdEdge e in g.Edges.OrderBy(e => e.Kind == TdLine.Visible ? 1 : 0)) {
            TdPen pen = TdPen.Of(e.Kind, page.LineGroup).WithColor(col);
            p.Polyline(Smooth(e).Select(q => g.ToPage(at, q)).ToList(), e.Closed, pen);
        }
    }

    /// <summary>The points to draw an edge through: a circle or arc found in the mesh's facets is
    /// drawn round.</summary>
    public static IReadOnlyList<Point2d> Smooth(TdEdge e)
    {
        if(!e.IsCircle || e.P.Count < 2) return e.P;
        if(e.Closed) return TdPaint.ArcPoints(e.Center, e.Radius, 0, 2 * Math.PI);
        double sweep = 0;
        for(int i = 0; i + 1 < e.P.Count; i++) {
            Point2d u = e.P[i].Minus(e.Center), v = e.P[i + 1].Minus(e.Center);
            sweep += Math.Atan2(u.X * v.Y - u.Y * v.X, u.Dot(v));
        }
        Point2d s = e.P[0].Minus(e.Center);
        double a0 = Math.Atan2(s.Y, s.X);
        var pts = TdPaint.ArcPoints(e.Center, e.Radius, a0, a0 + sweep);
        // The ends exactly where they were (they may be cut by a detail's circle).
        pts[0] = e.P[0];
        pts[^1] = e.P[^1];
        return pts;
    }

    static void CenterMarks(ITdPainter p, TdPage page, TdViewGeom g, TdItem at, RgbaColor col)
    {
        TdPen pen = TdPen.Of(TdLine.Center, page.LineGroup).WithColor(col);
        var done = new List<Point2d>();
        foreach(TdEdge e in g.Edges) {
            if(!e.IsCircle || !e.Closed || e.Kind == TdLine.Hidden) continue;
            if(done.Any(c => c.DistanceTo(e.Center) < 1e-6)) continue;
            done.Add(e.Center);
            Point2d c = g.ToPage(at, e.Center);
            double r = e.Radius * g.Scale, ext = r + 2.5;
            if(r < 1.5) {
                p.Line(new(c.X - ext, c.Y), new(c.X + ext, c.Y), pen with { Dash = null });
                p.Line(new(c.X, c.Y - ext), new(c.X, c.Y + ext), pen with { Dash = null });
            } else {
                p.Line(new(c.X - ext, c.Y), new(c.X + ext, c.Y), pen);
                p.Line(new(c.X, c.Y - ext), new(c.X, c.Y + ext), pen);
            }
        }
    }

    static TdFont LabelFont(TdPage page) => new(page.FontSize * 1.4);

    static void View(ITdPainter p, TdPage page, TdPageGeom geom, TdView v, RgbaColor col, TdRenderOptions opt)
    {
        TdViewGeom g = geom.Get(v.Id);
        if(g == null || g.IsEmpty) {
            if(opt.Screen) {
                string msg = g?.Error ?? "Computing…";
                p.Text($"{v}: {msg}", new(v.X, v.Y), new TdFont(page.FontSize), 0, TdHAlign.Center, TdVAlign.Middle,
                       col == TdPen.Black ? RgbaColor.From(180, 40, 40) : col);
            }
            return;
        }
        Edges(p, page, g, v, col);
        if(v.CenterMarks) CenterMarks(p, page, g, v, col);
        var (min, max) = g.PageBounds(v);
        if(v is TdSection s) {
            string scale = Math.Abs(g.Scale - geom.Get(s.Base)?.Scale ?? 0) > 1e-9 ? $" ({ScaleText(g.Scale)})" : "";
            p.Text($"SECTION {s.Symbol}-{s.Symbol}{scale}", new((min.X + max.X) / 2, min.Y - 4), LabelFont(page), 0, TdHAlign.Center, TdVAlign.Top, col);
        } else if(v.ShowLabel && !string.IsNullOrEmpty(v.Label)) {
            p.Text(v.Label, new((min.X + max.X) / 2, min.Y - 4), LabelFont(page), 0, TdHAlign.Center, TdVAlign.Top, col);
        }
        if(opt.Screen && col != TdPen.Black) Frame(p, min, max, col);

        // What other views mark on this one: sections and details.
        foreach(TdSection sec in page.Items.OfType<TdSection>().Where(x => x.Base == v.Id))
            SectionLine(p, page, g, v, sec, opt.Selected != null && opt.Selected.Contains(sec.Id) ? TdRenderOptions.SelectedColor : TdPen.Black);
        foreach(TdDetail det in page.Items.OfType<TdDetail>().Where(x => x.Base == v.Id))
            DetailMark(p, page, g, v, det, opt.Selected != null && opt.Selected.Contains(det.Id) ? TdRenderOptions.SelectedColor : TdPen.Black);
    }

    static void Frame(ITdPainter p, Point2d min, Point2d max, RgbaColor col)
    {
        TdPen pen = new(0.2, col, new[] { 1.5, 1.0 });
        p.Polyline(new[] { new Point2d(min.X - 2, min.Y - 2), new Point2d(max.X + 2, min.Y - 2), new Point2d(max.X + 2, max.Y + 2), new Point2d(min.X - 2, max.Y + 2) }, true, pen);
    }

    public static string ScaleText(double s) =>
        s >= 1 ? $"{Num(s, 3)}:1" : $"1:{Num(1 / s, 3)}";

    /// <summary>The cutting line of a section on its base view, with arrows that point the way it is seen.</summary>
    static void SectionLine(ITdPainter p, TdPage page, TdViewGeom g, TdView at, TdSection s, RgbaColor col)
    {
        Point2d c = g.ToPage(at, g.Project(s.Point));
        Point2d look = s.Look switch { "Left" => new(-1, 0), "Up" => new(0, 1), "Down" => new(0, -1), _ => new(1, 0) };
        Point2d along = new(-look.Y, look.X);
        var (min, max) = g.PageBounds(at);
        // From one side of the view to the other, a little beyond.
        double half = Math.Abs(along.X) > 0.5 ? (max.X - min.X) / 2 : (max.Y - min.Y) / 2;
        Point2d mid = Math.Abs(along.X) > 0.5 ? new((min.X + max.X) / 2, c.Y) : new(c.X, (min.Y + max.Y) / 2);
        Point2d a = mid.Minus(along.ScaledBy(half + 4)), b = mid.Plus(along.ScaledBy(half + 4));
        TdPen thin = TdPen.Of(TdLine.Center, page.LineGroup).WithColor(col);
        TdPen thick = TdPen.Of(TdLine.SectionCut, page.LineGroup).WithColor(col);
        p.Line(a, b, thin);
        p.Line(a, a.Plus(along.ScaledBy(5)), thick);
        p.Line(b, b.Minus(along.ScaledBy(5)), thick);
        double arrow = page.FontSize;
        foreach(Point2d e in new[] { a.Plus(along.ScaledBy(1.5)), b.Minus(along.ScaledBy(1.5)) }) {
            Point2d tail = e.Minus(look.ScaledBy(arrow * 2.2));
            p.Line(tail, e.Minus(look.ScaledBy(arrow * 0.9)), TdPen.Of(TdLine.Thin, page.LineGroup).WithColor(col));
            p.Arrow(e, look, arrow, col);
            Point2d lp = tail.Minus(look.ScaledBy(page.FontSize * 0.9));
            p.Text(s.Symbol, lp, LabelFont(page), 0, TdHAlign.Center, TdVAlign.Middle, col);
        }
    }

    static void DetailMark(ITdPainter p, TdPage page, TdViewGeom g, TdView at, TdDetail d, RgbaColor col)
    {
        Point2d c = g.ToPage(at, new(d.U, d.V));
        double r = d.Radius * g.Scale;
        p.Circle(c, r, TdPen.Of(TdLine.Thin, page.LineGroup).WithColor(col));
        Point2d lp = c.Plus(new Point2d(1, 1).ScaledBy((r + page.FontSize) / Math.Sqrt(2)));
        p.Text(d.Symbol, lp, LabelFont(page), 0, TdHAlign.Center, TdVAlign.Middle, col);
    }

    static void Detail(ITdPainter p, TdPage page, TdPageGeom geom, TdDetail d, RgbaColor col, TdRenderOptions opt)
    {
        TdViewGeom g = geom.Get(d.Id);
        if(g == null) {
            if(opt.Screen) p.Text($"{d}: computing…", new(d.X, d.Y), new TdFont(page.FontSize), 0, TdHAlign.Center, TdVAlign.Middle, col);
            return;
        }
        Edges(p, page, g, d, col);
        Point2d c = new(d.X, d.Y);
        double r = d.Radius * g.Scale;
        p.Circle(c, r, TdPen.Of(TdLine.Thin, page.LineGroup).WithColor(col));
        p.Text($"DETAIL {d.Symbol} ({ScaleText(g.Scale)})", new(d.X, d.Y - r - 4), LabelFont(page), 0, TdHAlign.Center, TdVAlign.Top, col);
    }

    // ---- dimensions --------------------------------------------------------------------------------
    public static string Num(double v, int decimals)
    {
        string s = Math.Round(v, Math.Clamp(decimals, 0, 10)).ToString("F" + Math.Clamp(decimals, 0, 10), Inv);
        if(s.Contains('.')) s = s.TrimEnd('0').TrimEnd('.');
        return s == "-0" ? "0" : s;
    }

    /// <summary>What a dimension measures, in model millimeters (degrees for an angle), as it is
    /// seen in its view; NaN if it can't be measured.</summary>
    public static double Measure(TdDimension d, TdViewGeom g)
    {
        if(g == null) return double.NaN;
        var pts = d.Refs.Select(r => g.Project(r)).ToList();
        switch(d.Type) {
            case "DistanceX" when pts.Count >= 2: return Math.Abs(pts[1].X - pts[0].X);
            case "DistanceY" when pts.Count >= 2: return Math.Abs(pts[1].Y - pts[0].Y);
            case "Distance" when pts.Count >= 2: return pts[0].DistanceTo(pts[1]);
            case "Radius" when pts.Count >= 2: return pts[0].DistanceTo(pts[1]);
            case "Diameter" when pts.Count >= 2: return 2 * pts[0].DistanceTo(pts[1]);
            case "Angle" when pts.Count >= 4: {
                Point2d u = pts[1].Minus(pts[0]), v = pts[3].Minus(pts[2]);
                if(u.Magnitude() < 1e-12 || v.Magnitude() < 1e-12) return double.NaN;
                double a = Math.Abs(Math.Atan2(u.X * v.Y - u.Y * v.X, u.Dot(v))) * 180 / Math.PI;
                return a;
            }
        }
        return double.NaN;
    }

    public static string DimText(TdPage page, TdDimension d, TdViewGeom g)
    {
        double v = Measure(d, g);
        if(double.IsNaN(v)) return "?";
        int dec = d.Decimals >= 0 ? d.Decimals : page.Decimals;
        string num = Num(v, dec);
        string text = d.Type switch {
            "Radius" => "R" + num,
            "Diameter" => "⌀" + num,
            "Angle" => num + "°",
            _ => num,
        };
        if(!string.IsNullOrEmpty(d.Override)) text = d.Override.Replace("%", text);
        if(!string.IsNullOrEmpty(d.Tolerance)) text += " " + d.Tolerance;
        return text;
    }

    static double ReadableAngle(Point2d dir)
    {
        double a = Math.Atan2(dir.Y, dir.X) * 180 / Math.PI;
        if(a > 90.001) a -= 180;
        if(a <= -90 + 1e-3) a += 180;
        return a;
    }

    /// <summary>The view a dimension or balloon is on.</summary>
    public static TdItem ViewItem(TdPage page, string id) => page.Find(id);

    static void Dimension(ITdPainter p, TdPage page, TdPageGeom geom, TdDimension d, RgbaColor col)
    {
        TdItem vi = page.Find(d.View);
        TdViewGeom g = geom.Get(d.View);
        if(vi == null || g == null || d.Refs.Count < 2) return;
        TdPen pen = TdPen.Of(TdLine.Thin, page.LineGroup).WithColor(col);
        TdFont font = new(page.FontSize);
        double arrow = page.FontSize * 0.9, gap = 1.0, over = 2.0;
        string text = DimText(page, d, g);
        double tw = p.TextWidth(text, font);
        List<Point2d> P = d.Refs.Select(r => g.ToPage(vi, g.Project(r))).ToList();
        Point2d t = g.ToPage(vi, new Point2d(d.TextU, d.TextV));

        switch(d.Type) {
            case "Distance" or "DistanceX" or "DistanceY": {
                Point2d a = P[0], b = P[1];
                Point2d dir = d.Type switch {
                    "DistanceX" => new(1, 0),
                    "DistanceY" => new(0, 1),
                    _ => b.Minus(a),
                };
                if(dir.Magnitude() < 1e-9) return;
                dir = dir.ScaledBy(1 / dir.Magnitude());
                Point2d n = new(-dir.Y, dir.X);
                // The dimension line, through the text's position.
                double off = t.Minus(a).Dot(n);
                // Both ends at the same offset, so that the line runs along dir.
                Point2d la = a.Plus(n.ScaledBy(off));
                Point2d lb = a.Plus(dir.ScaledBy(b.Minus(a).Dot(dir))).Plus(n.ScaledBy(off));
                // Extension lines, from a small gap to a little beyond.
                foreach(var (from, to) in new[] { (a, la), (b, lb) }) {
                    Point2d e = to.Minus(from);
                    double m = e.Magnitude();
                    if(m < gap + 1e-6) continue;
                    Point2d u = e.ScaledBy(1 / m);
                    p.Line(from.Plus(u.ScaledBy(gap)), to.Plus(u.ScaledBy(over)), pen);
                }
                LinearLine(p, la, lb, t, text, tw, font, arrow, pen, col);
                break;
            }
            case "Radius" or "Diameter": {
                Point2d c = P[0];
                double r = c.DistanceTo(P[1]);
                Point2d dir = t.Minus(c);
                if(dir.Magnitude() < 1e-9) dir = P[1].Minus(c);
                if(dir.Magnitude() < 1e-9) return;
                dir = dir.ScaledBy(1 / dir.Magnitude());
                Point2d q = c.Plus(dir.ScaledBy(r));
                double tdist = t.DistanceTo(c);
                bool outside = tdist > r;
                Point2d start = d.Type == "Diameter" ? c.Minus(dir.ScaledBy(r)) : c;
                Point2d end = outside ? c.Plus(dir.ScaledBy(tdist)) : q;
                p.Line(start, end, pen);
                p.Arrow(q, dir, arrow, col);
                if(d.Type == "Diameter") p.Arrow(c.Minus(dir.ScaledBy(r)), dir.ScaledBy(-1), arrow, col);
                // A horizontal shoulder under the text when it is outside.
                if(outside) {
                    double sgn = dir.X >= 0 ? 1 : -1;
                    Point2d s2 = end.Plus(new Point2d(sgn * (tw + 1), 0));
                    p.Line(end, s2, pen);
                    p.Text(text, new((end.X + s2.X) / 2, end.Y + 0.8), font, 0, TdHAlign.Center, TdVAlign.Bottom, col);
                } else {
                    double ang = ReadableAngle(dir);
                    Point2d nn = new(-Math.Sin(ang * Math.PI / 180), Math.Cos(ang * Math.PI / 180));
                    p.Text(text, t.Plus(nn.ScaledBy(0.8)), font, ang, TdHAlign.Center, TdVAlign.Bottom, col);
                }
                break;
            }
            case "Angle" when P.Count >= 4: {
                if(!LineIntersection(P[0], P[1], P[2], P[3], out Point2d o)) {
                    p.Text(text, t, font, 0, TdHAlign.Center, TdVAlign.Middle, col);
                    return;
                }
                Point2d Far(Point2d x, Point2d y) => x.DistanceTo(o) > y.DistanceTo(o) ? x : y;
                Point2d u1 = Far(P[0], P[1]).Minus(o), u2 = Far(P[2], P[3]).Minus(o);
                double a1 = Math.Atan2(u1.Y, u1.X), a2 = Math.Atan2(u2.Y, u2.X);
                double sweep = a2 - a1;
                while(sweep > Math.PI) sweep -= 2 * Math.PI;
                while(sweep < -Math.PI) sweep += 2 * Math.PI;
                double rr = Math.Max(t.DistanceTo(o), arrow * 2);
                var arc = TdPaint.ArcPoints(o, rr, a1, a1 + sweep);
                p.Polyline(arc, false, pen);
                // Extension lines along the sides, out to the arc.
                foreach(var (u, ends) in new[] { (u1, (P[0], P[1])), (u2, (P[2], P[3])) }) {
                    double m = Math.Max(ends.Item1.Minus(o).Magnitude(), ends.Item2.Minus(o).Magnitude());
                    if(rr > m) {
                        Point2d un = u.ScaledBy(1 / u.Magnitude());
                        p.Line(o.Plus(un.ScaledBy(m + gap)), o.Plus(un.ScaledBy(rr + over)), pen);
                    }
                }
                double s = Math.Sign(sweep);
                Point2d tan1 = new(Math.Sin(a1) * s, -Math.Cos(a1) * s), tan2 = new(-Math.Sin(a1 + sweep) * s, Math.Cos(a1 + sweep) * s);
                p.Arrow(arc[0], tan1, arrow, col);
                p.Arrow(arc[^1], tan2, arrow, col);
                double am = a1 + sweep / 2;
                Point2d tp = o.Plus(new Point2d(Math.Cos(am), Math.Sin(am)).ScaledBy(rr + 0.8));
                double ang = ReadableAngle(new Point2d(-Math.Sin(am), Math.Cos(am)));
                p.Text(text, tp, font, ang, TdHAlign.Center, TdVAlign.Bottom, col);
                break;
            }
        }
    }

    /// <summary>A dimension line from la to lb with arrows at its ends and the text above it,
    /// where it was put; outside the line when it doesn't fit.</summary>
    static void LinearLine(ITdPainter p, Point2d la, Point2d lb, Point2d t, string text, double tw, TdFont font, double arrow, TdPen pen, RgbaColor col)
    {
        Point2d d = lb.Minus(la);
        double len = d.Magnitude();
        if(len < 1e-9) return;
        Point2d dir = d.ScaledBy(1 / len);
        double ang = ReadableAngle(dir);
        double ar = ang * Math.PI / 180;
        Point2d up = new(-Math.Sin(ar), Math.Cos(ar));
        // Along the line, where the text is.
        double s = t.Minus(la).Dot(dir);
        bool inside = len > 2 * arrow + 1;
        Point2d a = la, b = lb;
        if(s < 0) a = la.Plus(dir.ScaledBy(s - tw / 2));
        if(s > len) b = la.Plus(dir.ScaledBy(s + tw / 2));
        if(inside) {
            p.Line(a, b, pen);
            p.Arrow(la, dir.ScaledBy(-1), arrow, col);
            p.Arrow(lb, dir, arrow, col);
        } else {
            // Arrows from outside, pointing in.
            p.Line(Min(a, la.Minus(dir.ScaledBy(arrow * 2)), dir), Max(b, lb.Plus(dir.ScaledBy(arrow * 2)), dir), pen);
            p.Arrow(la, dir, arrow, col);
            p.Arrow(lb, dir.ScaledBy(-1), arrow, col);
        }
        Point2d at = la.Plus(dir.ScaledBy(s)).Plus(up.ScaledBy(0.8));
        p.Text(text, at, font, ang, TdHAlign.Center, TdVAlign.Bottom, col);

        static Point2d Min(Point2d x, Point2d y, Point2d dir) => x.Dot(dir) < y.Dot(dir) ? x : y;
        static Point2d Max(Point2d x, Point2d y, Point2d dir) => x.Dot(dir) > y.Dot(dir) ? x : y;
    }

    public static bool LineIntersection(Point2d a0, Point2d a1, Point2d b0, Point2d b1, out Point2d o)
    {
        Point2d da = a1.Minus(a0), db = b1.Minus(b0);
        double den = da.X * db.Y - da.Y * db.X;
        o = default;
        if(Math.Abs(den) < 1e-12 * Math.Max(1, da.Magnitude() * db.Magnitude())) return false;
        double t = ((b0.X - a0.X) * db.Y - (b0.Y - a0.Y) * db.X) / den;
        o = a0.Plus(da.ScaledBy(t));
        return true;
    }

    // ---- annotations ---------------------------------------------------------------------------------------
    static void Balloon(ITdPainter p, TdPage page, TdPageGeom geom, TdBalloon b, RgbaColor col)
    {
        TdItem vi = page.Find(b.View);
        TdViewGeom g = geom.Get(b.View);
        if(vi == null || g == null) return;
        Point2d target = g.ToPage(vi, g.Project(b.Target));
        Point2d c = g.ToPage(vi, new Point2d(b.BU, b.BV));
        TdFont font = new(page.FontSize * 1.2);
        double r = Math.Max(p.TextWidth(b.Text, font) / 2 + 1.2, font.Size * 0.9);
        TdPen pen = TdPen.Of(TdLine.Thin, page.LineGroup).WithColor(col);
        p.Circle(c, r, pen);
        Point2d d = target.Minus(c);
        if(d.Magnitude() > r) {
            p.Line(c.Plus(d.ScaledBy(r / d.Magnitude())), target, pen);
            p.Fill(new[] { TdPaint.ArcPoints(target, 0.5, 0, 2 * Math.PI) }, col);
        }
        p.Text(b.Text, c, font, 0, TdHAlign.Center, TdVAlign.Middle, col);
    }

    static void Annotation(ITdPainter p, TdAnnotation a, RgbaColor col)
    {
        string[] lines = (a.Text ?? "").Replace("\r", "").Split('\n');
        TdFont font = new(a.Size);
        for(int i = 0; i < lines.Length; i++)
            p.Text(lines[i], new(a.X, a.Y - i * a.Size * 1.3), font, 0, TdHAlign.Left, TdVAlign.Top, col);
    }

    static readonly Dictionary<string, (DateTime, SvgDrawing)> _symbols = new();

    public static SvgDrawing LoadSymbol(string reference)
    {
        string file = TdResources.Resolve(reference);
        if(string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
        DateTime t = File.GetLastWriteTimeUtc(file);
        lock(_symbols) {
            if(_symbols.TryGetValue(file, out var c) && c.Item1 == t) return c.Item2;
            SvgDrawing d;
            try { d = SvgDrawing.Load(file); } catch(Exception) { d = null; }
            _symbols[file] = (t, d);
            return d;
        }
    }

    /// <summary>From a symbol's own millimeters (y down) to the page: centered on X, Y.</summary>
    public static Func<Point2d, Point2d> SymbolMap(TdSymbol s, SvgDrawing d)
    {
        double a = s.Rotation * Math.PI / 180, ca = Math.Cos(a), sa = Math.Sin(a);
        return q => {
            double x = (q.X - d.Width / 2) * s.Scale, y = -(q.Y - d.Height / 2) * s.Scale;
            return new Point2d(s.X + x * ca - y * sa, s.Y + x * sa + y * ca);
        };
    }

    static void Symbol(ITdPainter p, TdSymbol s, RgbaColor col, TdRenderOptions opt)
    {
        SvgDrawing d = LoadSymbol(s.File);
        if(d == null) {
            if(opt.Screen) p.Text($"{s}: can't read {Path.GetFileName(TdResources.Resolve(s.File))}", new(s.X, s.Y), new TdFont(3), 0, TdHAlign.Center, TdVAlign.Middle, RgbaColor.From(180, 40, 40));
            return;
        }
        var map = SymbolMap(s, d);
        if(col != TdPen.Black) {
            // Selected: the symbol's own colors are kept, with a frame round it.
            var c = new[] { map(new(0, 0)), map(new(d.Width, 0)), map(new(d.Width, d.Height)), map(new(0, d.Height)) };
            p.Polyline(c, true, new TdPen(0.2, col, new[] { 1.5, 1.0 }));
        }
        d.Draw(p, map, s.Scale, s.Rotation, s.Fields);
    }

    // ---- picking ---------------------------------------------------------------------------------------------
    /// <summary>The item at a point of the page (the topmost one), within <paramref name="tol"/> millimeters.</summary>
    public static TdItem HitTest(TdPage page, TdPageGeom geom, Point2d at, double tol)
    {
        // Small things first: dimensions, balloons, annotations, symbols, then views.
        foreach(TdItem it in page.Items.AsEnumerable().Reverse().OrderBy(i => i is TdView or TdDetail or TdProjGroup ? 1 : 0)) {
            if(Hits(page, geom, it, at, tol)) return it;
        }
        return null;
    }

    public static bool Hits(TdPage page, TdPageGeom geom, TdItem it, Point2d at, double tol)
    {
        switch(it) {
            case TdView or TdDetail: {
                TdViewGeom g = geom.Get(it.Id);
                if(g == null || (g.IsEmpty && g.ClipCenter == null)) return at.DistanceTo(new Point2d(it.X, it.Y)) < 5 + tol;
                var (min, max) = g.PageBounds(it);
                return at.X >= min.X - tol - 2 && at.X <= max.X + tol + 2 && at.Y >= min.Y - tol - 2 && at.Y <= max.Y + tol + 2;
            }
            case TdProjGroup g:
                return at.DistanceTo(new Point2d(g.X, g.Y)) < 3 + tol;
            default: {
                var hp = new TdHitPainter(at, tol);
                Item(hp, page, geom, it, new TdRenderOptions());
                return hp.Hit;
            }
        }
    }

    /// <summary>Where on the page an item is drawn, roughly.</summary>
    public static (Point2d Min, Point2d Max)? Bounds(TdPage page, TdPageGeom geom, TdItem it)
    {
        if(it is TdView or TdDetail && geom.Get(it.Id) is TdViewGeom g && !(g.IsEmpty && g.ClipCenter == null)) return g.PageBounds(it);
        var bp = new TdBoundsPainter();
        Item(bp, page, geom, it, new TdRenderOptions());
        return bp.Empty ? null : (bp.Min, bp.Max);
    }
}

/// <summary>Text placement shared by the painters: where the left end of the baseline is.</summary>
public static class TdTextLayout
{
    public static Point2d BaselineStart(Point2d at, double width, double size, double angleDeg, TdHAlign h, TdVAlign v)
    {
        double a = angleDeg * Math.PI / 180;
        Point2d dir = new(Math.Cos(a), Math.Sin(a)), up = new(-dir.Y, dir.X);
        double dx = h switch { TdHAlign.Center => -width / 2, TdHAlign.Right => -width, _ => 0 };
        double dy = v switch { TdVAlign.Middle => -0.35 * size, TdVAlign.Top => -0.72 * size, TdVAlign.Bottom => 0.22 * size, _ => 0 };
        return at.Plus(dir.ScaledBy(dx)).Plus(up.ScaledBy(dy));
    }

    /// <summary>The corners of a text's box.</summary>
    public static Point2d[] Box(Point2d at, double width, double size, double angleDeg, TdHAlign h, TdVAlign v)
    {
        Point2d s = BaselineStart(at, width, size, angleDeg, h, v);
        double a = angleDeg * Math.PI / 180;
        Point2d dir = new(Math.Cos(a), Math.Sin(a)), up = new(-dir.Y, dir.X);
        Point2d b0 = s.Minus(up.ScaledBy(0.22 * size)), b1 = b0.Plus(dir.ScaledBy(width));
        return new[] { b0, b1, b1.Plus(up.ScaledBy(0.94 * size)), b0.Plus(up.ScaledBy(0.94 * size)) };
    }
}

/// <summary>A painter that tells whether anything is drawn near a point.</summary>
public sealed class TdHitPainter : ITdPainter
{
    readonly Point2d _at;
    readonly double _tol;
    public bool Hit;
    public TdHitPainter(Point2d at, double tol) { _at = at; _tol = tol; }

    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen)
    {
        if(!Hit && points.Count > 0 && TdViewGeom.DistanceToPolyline(points, closed, _at) <= _tol + pen.Width / 2) Hit = true;
    }

    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color)
    {
        if(!Hit && TdCut.Inside(contours, _at)) Hit = true;
        foreach(var c in contours) Polyline(c, true, new TdPen(0, color));
    }

    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
    {
        if(Hit) return;
        var box = TdTextLayout.Box(at, TextWidth(text, font), font.Size, angleDeg, h, v);
        if(TdCut.Inside(new[] { box }, _at) || TdViewGeom.DistanceToPolyline(box, true, _at) <= _tol) Hit = true;
    }

    public double TextWidth(string text, TdFont font) => TdFontMetrics.Width(text, font);
}

/// <summary>A painter that only finds the extent of what is drawn.</summary>
public sealed class TdBoundsPainter : ITdPainter
{
    public Point2d Min = new(double.MaxValue, double.MaxValue), Max = new(double.MinValue, double.MinValue);
    public bool Empty => Min.X > Max.X;

    void Add(Point2d p)
    {
        Min = new(Math.Min(Min.X, p.X), Math.Min(Min.Y, p.Y));
        Max = new(Math.Max(Max.X, p.X), Math.Max(Max.Y, p.Y));
    }

    public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen) { foreach(Point2d p in points) Add(p); }
    public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color) { foreach(var c in contours) foreach(Point2d p in c) Add(p); }
    public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
    {
        foreach(Point2d p in TdTextLayout.Box(at, TextWidth(text, font), font.Size, angleDeg, h, v)) Add(p);
    }
    public double TextWidth(string text, TdFont font) => TdFontMetrics.Width(text, font);
}
