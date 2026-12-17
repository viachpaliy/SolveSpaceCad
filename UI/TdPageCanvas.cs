using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SkiaSharp;
using SolveSpace.Geometry;
using Vector = SolveSpace.Geometry.Vector;
using SolveSpaceCad.TechDraw;
using AColor = Avalonia.Media.Color;
using APoint = Avalonia.Point;

namespace SolveSpaceCad.UI;

/// <summary>What a click on the page does: select and drag (the default), or pick points of the
/// views for a new item, as SolveSpace's pending commands do.</summary>
public enum TdTool { Select, Section, Detail, Length, Horizontal, Vertical, Radius, Diameter, Angle, Balloon, Annotation }

/// <summary>
/// The sheet on the screen: the page drawn by <see cref="TdRender"/> on a dark background, with
/// zoom (wheel), pan (middle or right button drag), selection, dragging of items, and picking of
/// points and edges of views with snapping.
/// </summary>
public sealed class TdPageCanvas : Control
{
    public TdPage Page;
    public TdPageGeom Geom = new();
    public readonly HashSet<string> Selected = new();
    public string Hover;
    public TdTool Tool;
    /// <summary>What has been picked for the current tool.</summary>
    public readonly List<(TdItem View, Point2d UV, Vector P, TdEdge Edge)> Picks = new();
    (TdItem View, Point2d UV, Vector P, TdEdge Edge)? _snap;

    public event Action SelectionChanged;
    /// <summary>An item was moved or a tool finished: the page changed.</summary>
    public event Action PageEdited;
    /// <summary>A pick was made for the tool; the window decides when it has enough.</summary>
    public event Action Picked;
    public event Action<string> Status;

    // Page millimeters to the screen: x = ox + X * zoom, y = oy - Y * zoom.
    double _zoom = 3, _ox = 40, _oy = 700;
    bool _fitted;
    APoint? _panFrom, _dragFrom;
    Point2d _dragStartPage;
    bool _dragged;
    readonly Dictionary<string, (double X, double Y, double A, double B)> _dragOrig = new();

    public TdPageCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    public Point2d ToPage(APoint p) => new((p.X - _ox) / _zoom, (_oy - p.Y) / _zoom);
    public APoint ToScreen(Point2d p) => new(_ox + p.X * _zoom, _oy - p.Y * _zoom);

    public void ZoomToFit()
    {
        if(Page == null || Bounds.Width < 10) return;
        var (w, h) = TdRender.PageSize(Page);
        _zoom = Math.Min((Bounds.Width - 40) / w, (Bounds.Height - 40) / h);
        _ox = (Bounds.Width - w * _zoom) / 2;
        _oy = (Bounds.Height + h * _zoom) / 2;
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if(!_fitted && e.NewSize.Width > 10) { _fitted = true; ZoomToFit(); }
    }

    // ---- drawing ------------------------------------------------------------------------------------
    public override void Render(DrawingContext dc)
    {
        dc.FillRectangle(new SolidColorBrush(AColor.FromRgb(40, 40, 44)), new Rect(Bounds.Size));
        if(Page == null) return;
        var (w, h) = TdRender.PageSize(Page);
        APoint a = ToScreen(new Point2d(0, h)), b = ToScreen(new Point2d(w, 0));
        var sheet = new Rect(a, b);
        dc.FillRectangle(new SolidColorBrush(AColor.FromArgb(90, 0, 0, 0)), sheet.Translate(new Avalonia.Vector(4, 4)));
        dc.FillRectangle(Brushes.White, sheet);
        TdCompute.Layout(Page, Geom);
        var painter = new TdAvaloniaPainter(dc, this);
        TdRender.Page(painter, Page, Geom, new TdRenderOptions { Selected = Selected, Hover = Hover, Screen = true });

        // What the tool has picked, and what it would pick.
        var mark = new SolidColorBrush(AColor.FromRgb(230, 0, 160));
        foreach(var p in Picks) DrawPick(dc, p, mark);
        if(_snap is { } s) DrawPick(dc, s, new SolidColorBrush(AColor.FromRgb(255, 170, 0)));
    }

    void DrawPick(DrawingContext dc, (TdItem View, Point2d UV, Vector P, TdEdge Edge) p, IBrush brush)
    {
        TdViewGeom g = Geom.Get(p.View.Id);
        if(g == null) return;
        if(p.Edge != null) {
            var pen = new Pen(brush, 3);
            var pts = TdRender.Smooth(p.Edge);
            for(int i = 0; i + 1 < pts.Count + (p.Edge.Closed ? 1 : 0); i++)
                dc.DrawLine(pen, ToScreen(g.ToPage(p.View, pts[i])), ToScreen(g.ToPage(p.View, pts[(i + 1) % pts.Count])));
        } else {
            APoint c = ToScreen(g.ToPage(p.View, p.UV));
            dc.FillRectangle(brush, new Rect(c.X - 4, c.Y - 4, 8, 8));
        }
    }

    // ---- the mouse -------------------------------------------------------------------------------------
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        APoint m = e.GetPosition(this);
        Point2d before = ToPage(m);
        _zoom = Math.Clamp(_zoom * Math.Pow(1.2, e.Delta.Y), 0.2, 200);
        _ox = m.X - before.X * _zoom;
        _oy = m.Y + before.Y * _zoom;
        InvalidateVisual();
        e.Handled = true;
    }

    double Tol => 6 / _zoom;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var pp = e.GetCurrentPoint(this);
        APoint m = e.GetPosition(this);
        if(pp.Properties.IsMiddleButtonPressed || pp.Properties.IsRightButtonPressed) {
            if(pp.Properties.IsRightButtonPressed && Tool != TdTool.Select) { CancelTool(); return; }
            _panFrom = m;
            e.Pointer.Capture(this);
            return;
        }
        if(!pp.Properties.IsLeftButtonPressed || Page == null) return;
        Point2d at = ToPage(m);

        if(Tool != TdTool.Select) {
            if(Tool == TdTool.Annotation) {
                Picks.Add((null, at, Vector.Zero, null));
                Picked?.Invoke();
                return;
            }
            if(_snap is { } s) {
                Picks.Add(s);
                _snap = null;
                Picked?.Invoke();
                InvalidateVisual();
            }
            return;
        }

        TdItem hit = TdRender.HitTest(Page, Geom, at, Tol);
        // (Dragging a member of a projection group moves the group: see DragTargets.)
        if(!e.KeyModifiers.HasFlag(KeyModifiers.Control)) Selected.Clear();
        if(hit != null) {
            if(Selected.Contains(hit.Id) && e.KeyModifiers.HasFlag(KeyModifiers.Control)) Selected.Remove(hit.Id);
            else Selected.Add(hit.Id);
        }
        SelectionChanged?.Invoke();
        if(hit != null) {
            _dragFrom = m;
            _dragStartPage = at;
            _dragged = false;
            _dragOrig.Clear();
            foreach(TdItem it in DragTargets()) _dragOrig[it.Id] = Orig(it);
            e.Pointer.Capture(this);
        }
        InvalidateVisual();
    }

    /// <summary>What dragging the selection moves: a group's member moves the group.</summary>
    IEnumerable<TdItem> DragTargets()
    {
        var set = new HashSet<TdItem>();
        foreach(string id in Selected) {
            TdItem it = Page.Find(id);
            if(it is TdView { Parent: not null } v && v is not TdSection && Page.Find(v.Parent) is TdProjGroup pg) set.Add(pg);
            else if(it != null) set.Add(it);
        }
        return set;
    }

    static (double, double, double, double) Orig(TdItem it) => it switch {
        TdDimension d => (d.X, d.Y, d.TextU, d.TextV),
        TdBalloon b => (b.X, b.Y, b.BU, b.BV),
        _ => (it.X, it.Y, 0, 0),
    };

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        APoint m = e.GetPosition(this);
        if(_panFrom is APoint pf) {
            _ox += m.X - pf.X; _oy += m.Y - pf.Y;
            _panFrom = m;
            InvalidateVisual();
            return;
        }
        if(Page == null) return;
        Point2d at = ToPage(m);
        if(_dragFrom is APoint df) {
            if(!_dragged && Math.Abs(m.X - df.X) + Math.Abs(m.Y - df.Y) < 4) return;
            _dragged = true;
            double dx = at.X - _dragStartPage.X, dy = at.Y - _dragStartPage.Y;
            foreach(var (id, o) in _dragOrig) {
                TdItem it = Page.Find(id);
                switch(it) {
                    case TdDimension d when Geom.Get(d.View) is TdViewGeom g:
                        d.TextU = o.A + dx / g.Scale; d.TextV = o.B + dy / g.Scale;
                        break;
                    case TdBalloon b when Geom.Get(b.View) is TdViewGeom g:
                        b.BU = o.A + dx / g.Scale; b.BV = o.B + dy / g.Scale;
                        break;
                    case null: break;
                    default:
                        it.X = o.X + dx; it.Y = o.Y + dy;
                        break;
                }
            }
            InvalidateVisual();
            return;
        }
        if(Tool == TdTool.Select) {
            string h = TdRender.HitTest(Page, Geom, at, Tol)?.Id;
            if(h != Hover) { Hover = h; InvalidateVisual(); }
        } else {
            _snap = Snap(at);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if(_dragFrom != null && _dragged) PageEdited?.Invoke();
        _dragFrom = null;
        _panFrom = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if(Hover != null || _snap != null) { Hover = null; _snap = null; InvalidateVisual(); }
    }

    public void CancelTool()
    {
        Tool = TdTool.Select;
        Picks.Clear();
        _snap = null;
        Status?.Invoke("");
        InvalidateVisual();
    }

    // ---- picking --------------------------------------------------------------------------------------
    bool WantsEdge => Tool is TdTool.Radius or TdTool.Diameter or TdTool.Angle;

    /// <summary>The view under a page point (a view of the model or a detail).</summary>
    public TdItem ViewAt(Point2d at)
    {
        foreach(TdItem it in Page.Items.AsEnumerable().Reverse()) {
            if(it is not (TdView or TdDetail)) continue;
            if(Geom.Get(it.Id) is not TdViewGeom g || g.IsEmpty) continue;
            var (min, max) = g.PageBounds(it);
            if(at.X >= min.X - Tol && at.X <= max.X + Tol && at.Y >= min.Y - Tol && at.Y <= max.Y + Tol) return it;
        }
        return null;
    }

    (TdItem, Point2d, Vector, TdEdge)? Snap(Point2d at)
    {
        // Once a view is picked, the rest of the picks are on it.
        TdItem view = Picks.Count > 0 && Picks[0].View != null ? Picks[0].View : ViewAt(at);
        if(view == null || Geom.Get(view.Id) is not TdViewGeom g) return null;
        Point2d uv = g.FromPage(view, at);
        double tol = 8 / _zoom / g.Scale;
        if(WantsEdge) {
            TdEdge e = g.NearestEdge(uv, tol);
            if(e == null) return null;
            if(Tool is TdTool.Radius or TdTool.Diameter && !e.IsCircle) return null;
            if(Tool == TdTool.Angle && !(e.IsStraight || e.P.Count == 2 || IsLine(e))) return null;
            return (view, uv, Vector.Zero, e);
        }
        if(g.Nearest(uv, tol) is { } p) return (view, p.UV, p.P, null);
        if(Tool is TdTool.Section or TdTool.Detail or TdTool.Balloon) {
            // Anywhere on the view: the point in the model is on the view's middle plane.
            double depth = g.Points.Count > 0 ? g.Points.Average(q => g.Frame.Depth(q.P)) : 0;
            return (view, uv, g.UnProject(uv, depth), null);
        }
        return null;
    }

    static bool IsLine(TdEdge e)
    {
        if(e.P.Count < 2) return false;
        Point2d a = e.P[0], b = e.P[^1];
        return e.P.All(p => TdViewGeom.DistanceToPolyline(new[] { a, b }, false, p) < 1e-6 * Math.Max(1, a.DistanceTo(b)));
    }

    // ---- keys ------------------------------------------------------------------------------------------------
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if(e.Key == Key.Escape) {
            if(Tool != TdTool.Select) CancelTool();
            else { Selected.Clear(); SelectionChanged?.Invoke(); InvalidateVisual(); }
            e.Handled = true;
        } else if(e.Key == Key.F && e.KeyModifiers == KeyModifiers.None) {
            ZoomToFit();
            e.Handled = true;
        }
    }

    // ---- the painter -------------------------------------------------------------------------------------
    /// <summary>Draws on the screen through the canvas's page-to-screen mapping. Text is drawn as
    /// the outlines of the drawing font, so it looks as it will in the PDF.</summary>
    sealed class TdAvaloniaPainter : ITdPainter
    {
        readonly DrawingContext _dc;
        readonly TdPageCanvas _c;
        public TdAvaloniaPainter(DrawingContext dc, TdPageCanvas c) { _dc = dc; _c = c; }

        static IBrush Brush(RgbaColor c) => new SolidColorBrush(AColor.FromRgb(c.Red, c.Green, c.Blue));

        public void Polyline(IReadOnlyList<Point2d> points, bool closed, TdPen pen)
        {
            if(points.Count < 2) return;
            double w = Math.Max(pen.Width * _c._zoom, 1);
            var p = new Pen(Brush(pen.Color), w, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
            if(pen.Dash is { Length: > 0 } d) {
                // Avalonia's dashes are in line widths.
                p.DashStyle = new DashStyle(d.Select(x => Math.Max(x * _c._zoom / w, 0.01)).ToArray(), 0);
                p.LineCap = PenLineCap.Flat;
            }
            var geo = new StreamGeometry();
            using(var ctx = geo.Open()) {
                ctx.BeginFigure(_c.ToScreen(points[0]), false);
                for(int i = 1; i < points.Count; i++) ctx.LineTo(_c.ToScreen(points[i]));
                ctx.EndFigure(closed);
            }
            _dc.DrawGeometry(null, p, geo);
        }

        public void Fill(IReadOnlyList<IReadOnlyList<Point2d>> contours, RgbaColor color)
        {
            var geo = new StreamGeometry();
            using(var ctx = geo.Open()) {
                ctx.SetFillRule(FillRule.EvenOdd);
                foreach(var c in contours) {
                    if(c.Count < 3) continue;
                    ctx.BeginFigure(_c.ToScreen(c[0]), true);
                    for(int i = 1; i < c.Count; i++) ctx.LineTo(_c.ToScreen(c[i]));
                    ctx.EndFigure(true);
                }
            }
            _dc.DrawGeometry(Brush(color), null, geo);
        }

        public void Text(string text, Point2d at, TdFont font, double angleDeg, TdHAlign h, TdVAlign v, RgbaColor color)
        {
            if(string.IsNullOrEmpty(text) || font.Size * _c._zoom < 1.5) return;
            double w = TextWidth(text, font);
            Point2d s = TdTextLayout.BaselineStart(at, w, font.Size, angleDeg, h, v);
            Geometry g = TdTextOutlines.Get(text);
            if(g == null) return;
            APoint sp = _c.ToScreen(s);
            double k = font.Size * _c._zoom / TdTextOutlines.Em;
            var m = Matrix.CreateScale(k, k) * Matrix.CreateRotation(-angleDeg * Math.PI / 180) * Matrix.CreateTranslation(sp.X, sp.Y);
            using(_dc.PushTransform(m)) _dc.DrawGeometry(Brush(color), null, g);
        }

        public double TextWidth(string text, TdFont font) => TdTextOutlines.Width(text) * font.Size / TdTextOutlines.Em;
    }
}

/// <summary>Text as the outlines of the drawing font (osifont when FreeCAD is installed), at an
/// em size of <see cref="Em"/>, cached.</summary>
public static class TdTextOutlines
{
    public const float Em = 100;
    static readonly Dictionary<string, (Geometry G, double W)> _cache = new();
    static SKFont _font;

    static (Geometry, double) Make(string text)
    {
        _font ??= new SKFont(TdFonts.Face, Em);
        text = TdFonts.Showable(text, _font);
        using var paint = new SKPaint { Typeface = TdFonts.Face, TextSize = Em };
        double w = paint.MeasureText(text);
        using SKPath path = paint.GetTextPath(text, 0, 0);
        Geometry g = null;
        try {
            string data = path.ToSvgPathData();
            if(!string.IsNullOrEmpty(data)) g = Geometry.Parse(data);
        } catch(Exception) { }
        return (g, w);
    }

    static (Geometry G, double W) Entry(string text)
    {
        if(_cache.TryGetValue(text, out var e)) return e;
        if(_cache.Count > 4000) _cache.Clear();
        return _cache[text] = Make(text);
    }

    public static Geometry Get(string text) => Entry(text).G;
    public static double Width(string text) => string.IsNullOrEmpty(text) ? 0 : Entry(text).W;
}
