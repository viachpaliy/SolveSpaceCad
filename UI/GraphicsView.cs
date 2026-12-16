using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ProgRender.Avalonia3D.Controls;
using ProgRender.Avalonia3D.Media3D;
using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;
using AColor = Avalonia.Media.Color;
using Vector = SolveSpace.Geometry.Vector;
using APoint = Avalonia.Point;

namespace SolveSpaceCad.UI;

/// <summary>
/// The graphics window: the solid model, shaded by ProgRender.Avalonia3D's Viewport3D, with the
/// sketch, the constraints and the toolbar painted over it.
/// </summary>
public sealed class GraphicsView : Panel
{
    readonly Viewport3D _viewport;
    readonly Overlay _overlay;
    readonly TextBox _editor;
    Action<string> _editorDone;

    readonly MatrixCamera _camera = new();
    readonly ModelVisual3D _meshVisual = new();
    readonly AmbientLight _ambient = new(AColor.FromRgb(77, 77, 77));
    readonly DirectionalLight _light0 = new(AColor.FromRgb(255, 255, 255), new Vector3D(0, 0, -1));
    readonly DirectionalLight _light1 = new(AColor.FromRgb(128, 128, 128), new Vector3D(0, 0, -1));
    double _sceneRadius = 100;
    Vector _sceneCenter = Vector.Zero;

    public Action<double, double> ShowContextMenu;

    static GraphicsWindow GW => SS.GW;
    static Sketch SK => SS.SK;

    public GraphicsView()
    {
        ClipToBounds = true;
        Focusable = true;
        Background = Brushes.Black;

        _viewport = new Viewport3D {
            Background = Brushes.Black, Camera = _camera, Supersampling = 1, IsHitTestVisible = false,
        };
        _viewport.Children.Add(_meshVisual);
        _viewport.Children.Add(new ModelVisual3D(_ambient));
        _viewport.Children.Add(new ModelVisual3D(_light0));
        _viewport.Children.Add(new ModelVisual3D(_light1));
        Children.Add(_viewport);

        _overlay = new Overlay(this) { IsHitTestVisible = false };
        Children.Add(_overlay);

        _editor = new TextBox {
            IsVisible = false, FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
            Padding = new Thickness(2, 0), MinHeight = 0, BorderThickness = new Thickness(1),
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        _editor.KeyDown += (_, e) => {
            if(e.Key == Key.Enter) { e.Handled = true; CommitEditor(); }
            else if(e.Key == Key.Escape) { e.Handled = true; HideEditor(); }
        };
        _editor.LostFocus += (_, _) => { if(_editor.IsVisible) HideEditor(); };
        Children.Add(_editor);

        GW.InvalidateFn = changed => {
            if(changed) _meshDirty = true;
            ScheduleRepaint();
        };
        GW.ShowEditorFn = ShowEditor;
        GW.HideEditorFn = HideEditor;
    }

    // ---- painting ---------------------------------------------------------------------------
    bool _meshDirty = true, _repaintScheduled;
    Selection _meshHover;
    int _meshSelectionHash;

    void ScheduleRepaint()
    {
        if(_repaintScheduled) return;
        _repaintScheduled = true;
        Dispatcher.UIThread.Post(() => {
            _repaintScheduled = false;
            UpdateScene();
            _overlay.InvalidateVisual();
        }, DispatcherPriority.Render);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size s = base.ArrangeOverride(finalSize);
        GW.Cam.Width = Math.Max(1, finalSize.Width);
        GW.Cam.Height = Math.Max(1, finalSize.Height);
        if(_editor.IsVisible) PositionEditor();
        ScheduleRepaint();
        return s;
    }

    static RgbaColor StyleColor(uint hs) => SK.GetStyle(hs).Color;

    static bool ActiveGroupsOkay()
    {
        foreach(Group g in SK.GroupsInOrder) {
            if(!g.IsSolvedOkay) return false;
            if(g.H == SK.ActiveGroup) break;
        }
        return true;
    }

    /// <summary>The 3d scene: the active group's mesh, the camera and the lights.</summary>
    void UpdateScene()
    {
        if(SK == null) return;
        Camera cam = GW.Cam;

        RgbaColor bg = RgbaColor.From(0, 0, 0);
        if(!ActiveGroupsOkay()) {
            RgbaColor e = StyleColor(Style.DrawError);
            bg = RgbaColor.FromFloat(0.4f * e.RedF, 0.4f * e.GreenF, 0.4f * e.BlueF);
        }
        var bgBrush = new SolidColorBrush(ToAvalonia(bg));
        _viewport.Background = bgBrush;
        Background = bgBrush;

        int selHash = 17;
        foreach(Selection s in GW.SelectionList) selHash = selHash * 31 + (int)s.Entity;
        if(_meshDirty || !_meshHover.SameAs(GW.Hover) || selHash != _meshSelectionHash) {
            _meshDirty = false;
            _meshHover = GW.Hover;
            _meshSelectionHash = selHash;
            RebuildMesh();
        }

        // The camera: identity view; the projection does the orthographic map.
        Vector r = cam.ProjRight, u = cam.ProjUp, n = cam.Normal, o = cam.Offset;
        double kx = 2 * cam.Scale / cam.Width, ky = 2 * cam.Scale / cam.Height;
        double depthOffset = _sceneCenter.Plus(o).Dot(n);
        double kz = 0.5 / Math.Max(_sceneRadius * 1.5, 1e-3);
        // clip.z = 0.5 - ((p + o).n - (c + o).n) * kz, nearer is smaller
        _camera.ViewMatrix = Matrix3D.Identity;
        _camera.ProjectionMatrix = new Matrix3D(
            r.X * kx, u.X * ky, -n.X * kz, 0,
            r.Y * kx, u.Y * ky, -n.Y * kz, 0,
            r.Z * kx, u.Z * ky, -n.Z * kz, 0,
            o.Dot(r) * kx, o.Dot(u) * ky, 0.5 - (o.Dot(n) - depthOffset) * kz, 1);

        // The lights of the original, fixed relative to the view.
        Vector ToWorld(double x, double y, double z) => r.ScaledBy(x).Plus(u.ScaledBy(y)).Plus(n.ScaledBy(z));
        Vector l0 = ToWorld(-1, 1, 0).WithMagnitude(1), l1 = ToWorld(1, 0, 0).WithMagnitude(1);
        // A light shines from its direction toward the model: it travels the other way.
        _light0.Direction = new Vector3D(-l0.X, -l0.Y, -l0.Z);
        _light1.Direction = new Vector3D(-l1.X, -l1.Y, -l1.Z);
    }

    static AColor ToAvalonia(RgbaColor c) => AColor.FromArgb(c.Alpha, c.Red, c.Green, c.Blue);

    void RebuildMesh()
    {
        Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
        SMesh mesh = null;
        if(ag != null) {
            try { ag.GenerateDisplayItems(SK); } catch(Exception) { }
            mesh = ag.DisplayMesh;
        }
        var group = new Model3DGroup();
        _sceneCenter = Vector.Zero;
        _sceneRadius = 100;
        if(mesh != null && !mesh.IsEmpty && GW.ShowShaded) {
            bool dim = ag.Type is GroupType.DrawingWorkplane or GroupType.Drawing3d && GW.DimSolidModel;
            RgbaColor dimColor = StyleColor(Style.DimSolid);
            uint hoverFace = 0;
            if(GW.ShowFaces && GW.Hover.Entity != 0 && SK.GetEntityOrNull(GW.Hover.Entity)?.IsFace == true) hoverFace = GW.Hover.Entity;
            var selFaces = new HashSet<uint>();
            if(GW.ShowFaces) foreach(Selection s in GW.SelectionList) if(s.Entity != 0) selFaces.Add(s.Entity);
            RgbaColor hovered = StyleColor(Style.Hovered), selected = StyleColor(Style.Selected);

            var byColor = new Dictionary<uint, (RgbaColor color, List<Point3D> pos, List<Vector3D> nrm)>();
            Vector min = new(double.MaxValue, double.MaxValue, double.MaxValue), max = min.ScaledBy(-1);
            foreach(STriangle t in mesh.L) {
                RgbaColor c = dim ? dimColor : t.Meta.Color;
                if(t.Meta.Face != 0) {
                    if(selFaces.Contains(t.Meta.Face)) c = selected;
                    else if(t.Meta.Face == hoverFace) c = hovered;
                }
                uint key = c.ToPackedInt();
                if(!byColor.TryGetValue(key, out var lists)) {
                    lists = (c, new List<Point3D>(), new List<Vector3D>());
                    byColor[key] = lists;
                }
                Vector tn = t.Normal();
                foreach(Vector p in new[] { t.A, t.B, t.C }) {
                    lists.pos.Add(new Point3D(p.X, p.Y, p.Z));
                    min = new Vector(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z));
                    max = new Vector(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z));
                }
                Vector an = IsZero(t.An) ? tn : t.An, bn = IsZero(t.Bn) ? tn : t.Bn, cn = IsZero(t.Cn) ? tn : t.Cn;
                lists.nrm.Add(new Vector3D(an.X, an.Y, an.Z));
                lists.nrm.Add(new Vector3D(bn.X, bn.Y, bn.Z));
                lists.nrm.Add(new Vector3D(cn.X, cn.Y, cn.Z));
            }
            _sceneCenter = min.Plus(max).ScaledBy(0.5);
            _sceneRadius = Math.Max(1e-3, max.Minus(min).Magnitude() / 2);
            foreach(var kv in byColor) {
                RgbaColor c = kv.Value.color;
                var geo = new MeshGeometry3D {
                    Positions = new Point3DCollection(kv.Value.pos),
                    Normals = new Vector3DCollection(kv.Value.nrm),
                };
                var mat = new DiffuseMaterial(new SolidColorBrush(ToAvalonia(c)));
                group.Children.Add(new GeometryModel3D(geo, mat) { BackMaterial = mat });
            }
        }
        _meshVisual.Content = group;
    }

    static bool IsZero(Vector v) => v.X == 0 && v.Y == 0 && v.Z == 0;

    // ---- the overlay ------------------------------------------------------------------------
    static readonly Dictionary<string, Bitmap> _icons = new();
    internal static Bitmap Icon(string folder, string name)
    {
        string key = folder + "/" + name;
        if(_icons.TryGetValue(key, out Bitmap b)) return b;
        try {
            string path = Path.Combine(AppContext.BaseDirectory, "res", "icons", folder, name + ".png");
            b = File.Exists(path) ? new Bitmap(path) : null;
        } catch(Exception) { b = null; }
        _icons[key] = b;
        return b;
    }

    sealed class Overlay : Control
    {
        readonly GraphicsView _v;
        public Overlay(GraphicsView v) { _v = v; }

        public override void Render(DrawingContext dc)
        {
            if(SK == null) return;
            var rc = new RenderCanvas();
            try { GW.Draw(rc); }
            catch(Exception ex) { System.Diagnostics.Debug.WriteLine("draw: " + ex); }
            rc.Sort();
            var pens = new Dictionary<(uint, double, StipplePattern, double), Pen>();
            foreach(RenderCanvas.Prim p in rc.Prims) {
                switch(p.Kind) {
                    case RenderCanvas.Kind.Line:
                        dc.DrawLine(PenFor(pens, p.Stroke), p.A, p.B);
                        break;
                    case RenderCanvas.Kind.Point: {
                        double w = p.Stroke.Width;
                        dc.FillRectangle(new SolidColorBrush(ToAvalonia(p.Stroke.Color)),
                            new Rect(p.A.X - w / 2, p.A.Y - w / 2, w, w));
                        break;
                    }
                    case RenderCanvas.Kind.Quad: {
                        var g = new StreamGeometry();
                        using(var ctx = g.Open()) {
                            ctx.BeginFigure(p.A, true);
                            ctx.LineTo(p.B); ctx.LineTo(p.C); ctx.LineTo(p.D);
                            ctx.EndFigure(true);
                        }
                        dc.DrawGeometry(new SolidColorBrush(ToAvalonia(p.Fill)), null, g);
                        break;
                    }
                    case RenderCanvas.Kind.Polygon: {
                        var g = new StreamGeometry();
                        using(var ctx = g.Open()) {
                            ctx.SetFillRule(FillRule.EvenOdd);
                            foreach(APoint[] c in p.Contours) {
                                if(c.Length < 3) continue;
                                ctx.BeginFigure(c[0], true);
                                for(int i = 1; i < c.Length; i++) ctx.LineTo(c[i]);
                                ctx.EndFigure(true);
                            }
                        }
                        dc.DrawGeometry(new SolidColorBrush(ToAvalonia(p.Fill)), null, g);
                        break;
                    }
                }
            }

            DrawMarquee(dc);
            if(GW.ShowToolbar) DrawToolbar(dc);
        }

        static Pen PenFor(Dictionary<(uint, double, StipplePattern, double), Pen> pens, in Stroke s)
        {
            var key = ((uint)s.Color.ToPackedInt(), s.Width, s.Stipple, s.StippleScale);
            if(pens.TryGetValue(key, out Pen pen)) return pen;
            pen = new Pen(new SolidColorBrush(ToAvalonia(s.Color)), s.Width) { LineCap = PenLineCap.Round };
            double[] pattern = s.Stipple switch {
                StipplePattern.ShortDash => new[] { 1.0, 0.5 },
                StipplePattern.Dash => new[] { 1.0, 1.0 },
                StipplePattern.LongDash => new[] { 2.0, 0.5 },
                StipplePattern.DashDot => new[] { 1.0, 0.5, 1e-6, 0.5 },
                StipplePattern.DashDotDot => new[] { 1.0, 0.5, 1e-6, 0.5, 1e-6, 0.5 },
                StipplePattern.Dot => new[] { 1e-6, 0.5 },
                _ => null,
            };
            if(pattern != null) {
                double scale = (s.StippleScale > 0 ? s.StippleScale : 15) / Math.Max(s.Width, 0.5);
                pen.DashStyle = new DashStyle(pattern.Select(d => Math.Max(d * scale, 0.01)), 0);
                pen.LineCap = PenLineCap.Flat;
                if(s.Stipple is StipplePattern.Dot or StipplePattern.DashDot or StipplePattern.DashDotDot) pen.LineCap = PenLineCap.Round;
            }
            pens[key] = pen;
            return pen;
        }

        void DrawMarquee(DrawingContext dc)
        {
            if(GW.Pending.Operation != PendingOp.DraggingMarquee) return;
            Camera cam = GW.Cam;
            APoint a = cam.ToScreen(cam.ProjectPoint(GW.OrigMarqueePoint)), b = cam.ToScreen(GW.OrigMouse);
            RgbaColor h = StyleColor(Style.Hovered);
            var rect = new Rect(a, b).Normalize();
            dc.FillRectangle(new SolidColorBrush(ToAvalonia(h.WithAlpha(25))), rect);
            dc.DrawRectangle(new Pen(new SolidColorBrush(ToAvalonia(h)), 1), rect.Deflate(0.5));
        }

        void DrawToolbar(DrawingContext dc)
        {
            double H = Bounds.Height;
            Toolbar.Layout lay = Toolbar.Compute(H);
            // Window coordinates: y down.
            double Y(double yup) => H - yup;
            var bgRect = new Rect(lay.Left, Y(lay.Top), lay.Right - lay.Left, lay.Top - lay.Bottom);
            dc.FillRectangle(new SolidColorBrush(AColor.FromRgb(30, 30, 30)), bgRect);
            dc.DrawRectangle(new Pen(new SolidColorBrush(AColor.FromRgb(70, 70, 70)), 1), bgRect.Deflate(0.5));

            var sepBrush = new SolidColorBrush(AColor.FromRgb(45, 45, 45));
            var hoverBrush = new SolidColorBrush(AColor.FromArgb(75, 255, 255, 0));
            foreach(Toolbar.Item it in lay.Items) {
                if(it.Separator) {
                    dc.FillRectangle(sepBrush, new Rect(it.X - 30, Y(it.Y + 2), 60, 4));
                    continue;
                }
                bool active = GW.ToolbarHovered == it.Icon.Command ||
                              (GW.Pending.Operation == PendingOp.Command && GW.Pending.Command == it.Icon.Command);
                if(active) {
                    const int boxhw = 15;
                    dc.FillRectangle(hoverBrush, new Rect(it.X - boxhw, Y(it.Y + boxhw), 2 * boxhw, 2 * boxhw));
                }
                Bitmap icon = Icon("graphics-window", it.Icon.Name);
                if(icon != null) {
                    double iw = icon.Size.Width, ih = icon.Size.Height;
                    dc.DrawImage(icon, new Rect(it.X - iw / 2, Y(it.Y + ih / 2), iw, ih));
                }
            }

            if(GW.ToolbarTooltip != null && GW.ToolbarHovered != Command.None) {
                Toolbar.Item it = GW.ToolbarTooltipItem;
                var ft = new FormattedText(GW.ToolbarTooltip, System.Globalization.CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface("Segoe UI, DejaVu Sans, sans-serif"), 12, Brushes.Black);
                double ox = it.X + 20, oy = Y(it.Y) - ft.Height / 2 - 3;
                var r = new Rect(ox, oy, ft.Width + 10, ft.Height + 6);
                dc.FillRectangle(new SolidColorBrush(AColor.FromRgb(255, 255, 150)), r);
                dc.DrawRectangle(new Pen(Brushes.Black, 1), r.Deflate(0.5));
                dc.DrawText(ft, new APoint(ox + 5, oy + 3));
            }
        }
    }

    // ---- the editor ---------------------------------------------------------------------------
    Point2d _editorAt;
    double _editorMinWidth;

    void ShowEditor(Point2d at, double fontHeight, double minWidth, string text, Action<string> done)
    {
        _editorAt = at;
        _editorMinWidth = minWidth;
        _editorDone = done;
        _editor.FontSize = Math.Max(11, fontHeight * 0.9);
        _editor.Text = text;
        _editor.IsVisible = true;
        PositionEditor();
        Dispatcher.UIThread.Post(() => { _editor.Focus(); _editor.SelectAll(); });
    }

    void PositionEditor()
    {
        double w = Math.Max(_editorMinWidth + 16, 80), h = _editor.FontSize + 10;
        APoint p = GW.Cam.ToScreen(_editorAt);
        _editor.Width = w;
        _editor.Height = h;
        _editor.Margin = new Thickness(p.X - w / 2, p.Y - h / 2, 0, 0);
    }

    void CommitEditor()
    {
        Action<string> done = _editorDone;
        string text = _editor.Text ?? "";
        HideEditor();
        done?.Invoke(text);
        GW.Invalidate(true);
    }

    public void HideEditor()
    {
        if(!_editor.IsVisible) return;
        _editor.IsVisible = false;
        _editorDone = null;
        GW.ConstraintBeingEdited = 0;
        Focus();
        GW.Invalidate();
    }

    // ---- the mouse ----------------------------------------------------------------------------
    Point2d ToModel(APoint p) => GW.Cam.FromScreen(p);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pp = e.GetCurrentPoint(this);
        Point2d m = ToModel(pp.Position);
        var k = e.KeyModifiers;
        GW.MouseMoved(m.X, m.Y, pp.Properties.IsLeftButtonPressed, pp.Properties.IsMiddleButtonPressed,
            pp.Properties.IsRightButtonPressed, k.HasFlag(KeyModifiers.Shift), k.HasFlag(KeyModifiers.Control));
        ScheduleRepaint();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if(e.Source == _editor || (e.Source is Visual v && _editor.IsVisualAncestorOf(v))) return;
        Focus();
        var pp = e.GetCurrentPoint(this);
        Point2d m = ToModel(pp.Position);
        var k = e.KeyModifiers;
        if(pp.Properties.IsLeftButtonPressed) {
            if(e.ClickCount == 2) GW.MouseLeftDoubleClick(m.X, m.Y);
            else GW.MouseLeftDown(m.X, m.Y, k.HasFlag(KeyModifiers.Shift), k.HasFlag(KeyModifiers.Control));
        } else if(pp.Properties.IsMiddleButtonPressed || pp.Properties.IsRightButtonPressed) {
            GW.MouseMiddleOrRightDown(m.X, m.Y);
        }
        e.Pointer.Capture(this);
        ScheduleRepaint();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var pp = e.GetCurrentPoint(this);
        Point2d m = ToModel(pp.Position);
        var k = e.KeyModifiers;
        if(e.InitialPressMouseButton == MouseButton.Left) GW.MouseLeftUp(m.X, m.Y, k.HasFlag(KeyModifiers.Shift), k.HasFlag(KeyModifiers.Control));
        else if(e.InitialPressMouseButton == MouseButton.Right) {
            APoint sp = pp.Position;
            GW.MouseRightUp(m.X, m.Y, (_, _) => ShowContextMenu?.Invoke(sp.X, sp.Y));
        }
        e.Pointer.Capture(null);
        ScheduleRepaint();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Point2d m = ToModel(e.GetPosition(this));
        GW.MouseScroll(e.Delta.Y, m);
        e.Handled = true;
        ScheduleRepaint();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        GW.MouseLeave();
    }

    // ---- export ---------------------------------------------------------------------------
    /// <summary>The window as it is on screen, the shaded model with the sketch over it.</summary>
    public RenderTargetBitmap Snapshot()
    {
        UpdateScene();
        var size = new PixelSize((int)Math.Max(1, Bounds.Width), (int)Math.Max(1, Bounds.Height));
        var bmp = new RenderTargetBitmap(size, new Avalonia.Vector(96, 96));
        bool hadToolbar = GW.ShowToolbar;
        GW.ShowToolbar = false;
        try { bmp.Render(this); }
        finally { GW.ShowToolbar = hadToolbar; }
        return bmp;
    }
}
