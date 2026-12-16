using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SolveSpace.Geometry;
using SolveSpaceCad.Model;
using AColor = Avalonia.Media.Color;
using Vector = SolveSpace.Geometry.Vector;

namespace SolveSpaceCad.UI;

/// <summary>
/// The Property Browser on screen: the character grid of <see cref="TextWindow"/>, painted with the
/// original bitmap font (unifont), the show/hide icons at its top, and a scroll bar.
/// </summary>
public sealed class TextView : Panel
{
    readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
    readonly Surface _surface;
    readonly ScrollBar _scroll;
    readonly TextBox _editor;
    Action<string> _editorDone;

    static TextWindow TW => SS.TW;
    static GraphicsWindow GW => SS.GW;

    public TextView()
    {
        Background = Brushes.Black;
        _surface = new Surface(this) { Focusable = false };
        _scroll = new ScrollBar { Orientation = Avalonia.Layout.Orientation.Vertical, Minimum = 0, SmallChange = 1, LargeChange = 10 };
        _scroll.Scroll += (_, e) => { TW.ScrollPos = (int)Math.Round(e.NewValue); _surface.InvalidateVisual(); };
        Grid.SetColumn(_surface, 0);
        Grid.SetColumn(_scroll, 1);
        _grid.Children.Add(_surface);
        _grid.Children.Add(_scroll);
        Children.Add(_grid);

        _editor = new TextBox {
            IsVisible = false, FontFamily = new FontFamily("Consolas, DejaVu Sans Mono, monospace"),
            FontSize = 13, Padding = new Thickness(2, 0), MinHeight = 0, Height = TextWindow.LineHeight + 2,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        };
        _editor.KeyDown += (_, e) => {
            if(e.Key == Key.Enter) {
                e.Handled = true;
                Action<string> done = _editorDone;
                string s = _editor.Text ?? "";
                HideEditor();
                done?.Invoke(s);
                SS.ScheduleShowTW();
            } else if(e.Key == Key.Escape) {
                e.Handled = true;
                HideEditor();
            }
        };
        _editor.LostFocus += (_, _) => HideEditor();
        Children.Add(_editor);

        TW.InvalidateFn = () => Dispatcher.UIThread.Post(UpdateScroll, DispatcherPriority.Render);
        TW.ShowEditorFn = ShowEditor;
        TW.HideEditorFn = HideEditor;
    }

    void UpdateScroll()
    {
        int visible = (int)(_surface.Bounds.Height / (TextWindow.LineHeight / 2));
        int total = TW.HalfRowsTotal + 2;
        int max = Math.Max(0, total - visible);
        if(TW.ScrollPos > max) TW.ScrollPos = max;
        _scroll.Maximum = max;
        _scroll.ViewportSize = visible;
        _scroll.LargeChange = Math.Max(1, visible - 2);
        _scroll.Value = TW.ScrollPos;
        _scroll.IsVisible = max > 0;
        _surface.InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Size s = base.ArrangeOverride(finalSize);
        Dispatcher.UIThread.Post(UpdateScroll, DispatcherPriority.Render);
        return s;
    }

    void ShowEditor(int col, int halfRow, string text, Action<string> done)
    {
        _editorDone = done;
        _editor.Text = text;
        double x = TextWindow.LeftMargin + col * TextWindow.CharWidth;
        double y = halfRow * (TextWindow.LineHeight / 2) + 2;
        _editor.Margin = new Thickness(x - 3, y, 0, 0);
        _editor.Width = Math.Max(120, _surface.Bounds.Width - x - 10);
        _editor.IsVisible = true;
        Dispatcher.UIThread.Post(() => { _editor.Focus(); _editor.SelectAll(); });
    }

    void HideEditor()
    {
        if(!_editor.IsVisible) return;
        _editor.IsVisible = false;
        _editorDone = null;
    }

    // ---- the header icons ---------------------------------------------------------------------
    sealed record HeaderButton(Func<string> Icon, Func<bool> On, Action Toggle, Func<string> Tooltip, bool TwoState);

    static string ShowHide(bool on, string what) => (on ? I18n.T("Hide ") : I18n.T("Show ")) + I18n.T(what);

    static readonly HeaderButton[] Buttons = {
        new(() => "workplane", () => GW.ShowWorkplanes, () => GW.ShowWorkplanes = !GW.ShowWorkplanes,
            () => ShowHide(GW.ShowWorkplanes, "workplanes from inactive groups"), true),
        new(() => "normal", () => GW.ShowNormals, () => GW.ShowNormals = !GW.ShowNormals,
            () => ShowHide(GW.ShowNormals, "normals"), true),
        new(() => "point", () => GW.ShowPoints, () => GW.ShowPoints = !GW.ShowPoints,
            () => ShowHide(GW.ShowPoints, "points"), true),
        new(() => "construction", () => GW.ShowConstruction, () => GW.ShowConstruction = !GW.ShowConstruction,
            () => ShowHide(GW.ShowConstruction, "construction entities"), true),
        new(() => GW.ShowConstraints switch {
                ShowConstraintMode.ShowAll => "constraint", ShowConstraintMode.ShowDim => "constraint-dimo", _ => "constraint-wo" },
            () => true,
            () => GW.ShowConstraints = GW.ShowConstraints switch {
                ShowConstraintMode.ShowAll => ShowConstraintMode.ShowDim,
                ShowConstraintMode.ShowDim => ShowConstraintMode.NoShow, _ => ShowConstraintMode.ShowAll },
            () => GW.ShowConstraints switch {
                ShowConstraintMode.ShowAll => I18n.T("Show only dimensions"),
                ShowConstraintMode.ShowDim => I18n.T("Hide constraints and dimensions"),
                _ => I18n.T("Show constraints and dimensions") }, false),
        new(() => "faces", () => GW.ShowFaces, () => GW.ShowFaces = !GW.ShowFaces,
            () => ShowHide(GW.ShowFaces, "XY faces"), true),
        null,
        new(() => "shaded", () => GW.ShowShaded, () => GW.ShowShaded = !GW.ShowShaded,
            () => ShowHide(GW.ShowShaded, "shaded view of solid model"), true),
        new(() => "edges", () => GW.ShowEdges, () => GW.ShowEdges = !GW.ShowEdges,
            () => ShowHide(GW.ShowEdges, "edges of solid model"), true),
        new(() => "outlines", () => GW.ShowOutlines, () => GW.ShowOutlines = !GW.ShowOutlines,
            () => ShowHide(GW.ShowOutlines, "outline of solid model"), true),
        new(() => "mesh", () => GW.ShowMesh, () => GW.ShowMesh = !GW.ShowMesh,
            () => ShowHide(GW.ShowMesh, "triangle mesh of solid model"), true),
        null,
        new(() => GW.DrawOccludedAs switch {
                DrawOccludedAs.Invisible => "occluded-invisible", DrawOccludedAs.Stippled => "occluded-stippled", _ => "occluded-visible" },
            () => true,
            () => GW.DrawOccludedAs = GW.DrawOccludedAs switch {
                DrawOccludedAs.Invisible => DrawOccludedAs.Stippled,
                DrawOccludedAs.Stippled => DrawOccludedAs.Visible, _ => DrawOccludedAs.Invisible },
            () => GW.DrawOccludedAs switch {
                DrawOccludedAs.Invisible => I18n.T("Stipple occluded lines"),
                DrawOccludedAs.Stippled => I18n.T("Draw occluded lines"),
                _ => I18n.T("Don't draw occluded lines") }, false),
    };

    const int IconY = 33 + TextWindow.LineHeight;   // the bottom of the icons, before scrolling

    /// <summary>The header button at (x, y), from the top left of the text.</summary>
    static int HeaderButtonAt(double x, double y)
    {
        double yb = IconY - TW.ScrollPos * (TextWindow.LineHeight / 2);
        if(y < yb - 24 || y > yb) return -1;
        double bx = 20;
        for(int i = 0; i < Buttons.Length; i++) {
            if(Buttons[i] == null) { bx += 12; continue; }
            if(x >= bx - 2 && x < bx + 26) return i;
            bx += 32;
        }
        return -1;
    }

    // ---- painting ------------------------------------------------------------------------------
    sealed class Surface : Control
    {
        readonly TextView _owner;
        WriteableBitmap _bmp;
        int _hoveredButton = -1;
        readonly ToolTip _tip = new();

        public Surface(TextView owner)
        {
            _owner = owner;
            ClipToBounds = true;
        }

        public override void Render(DrawingContext dc)
        {
            int w = Math.Max(1, (int)Bounds.Width), h = Math.Max(1, (int)Bounds.Height);
            if(_bmp == null || _bmp.PixelSize.Width != w || _bmp.PixelSize.Height != h) {
                _bmp?.Dispose();
                _bmp = new WriteableBitmap(new PixelSize(w, h), new Avalonia.Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
            }
            using(ILockedFramebuffer fb = _bmp.Lock()) PaintText(fb, w, h);
            dc.DrawImage(_bmp, new Rect(0, 0, w, h));
            PaintHeader(dc);
        }

        unsafe void PaintText(ILockedFramebuffer fb, int w, int h)
        {
            uint* px = (uint*)fb.Address;
            int stride = fb.RowBytes / 4;
            for(int y = 0; y < h; y++) {
                uint* row = px + y * stride;
                for(int x = 0; x < w; x++) row[x] = 0xff000000;
            }

            void Fill(int x0, int y0, int x1, int y1, RgbaColor c)
            {
                x0 = Math.Max(0, x0); y0 = Math.Max(0, y0); x1 = Math.Min(w, x1); y1 = Math.Min(h, y1);
                uint v = 0xff000000u | ((uint)c.Red << 16) | ((uint)c.Green << 8) | c.Blue;
                for(int y = y0; y < y1; y++) {
                    uint* row = px + y * stride;
                    for(int x = x0; x < x1; x++) row[x] = v;
                }
            }

            TextWindow tw = TW;
            int scroll = tw.ScrollPos;
            BitmapFont font = BitmapFont.Instance;

            // The backgrounds, then the text over them.
            for(int pass = 0; pass < 2; pass++) {
                for(int r = 0; r < tw.Rows; r++) {
                    int y = (tw.Top[r] - scroll) * (TextWindow.LineHeight / 2) + 4;
                    if(y > h || y + TextWindow.LineHeight < 0) continue;
                    for(int c = 0; c < TextWindow.MaxCols; c++) {
                        int x = TextWindow.LeftMargin + c * TextWindow.CharWidth;
                        if(x >= w) break;
                        TextWindow.Meta m = tw.Metas[r][c];
                        if(pass == 0) {
                            if(m.Bg == 'z') {
                                Fill(x, y, x + TextWindow.CharWidth, y + TextWindow.CharHeight, m.BgRgb);
                            } else if(m.Bg != 'd' && TextWindow.BgColors.TryGetValue(m.Bg, out RgbaColor bg)) {
                                // Rows printed in half-line steps would overlap; a background covers its own line.
                                int bh = TextWindow.LineHeight;
                                if(r + 1 < tw.Rows && tw.Top[r + 1] - tw.Top[r] < 2) bh = TextWindow.LineHeight / 2;
                                Fill(x, y - 2, x + TextWindow.CharWidth, y - 2 + bh, bg);
                            }
                            continue;
                        }
                        int cp = tw.Text[r][c];
                        if(cp == ' ' || cp == 0) goto underline;
                        RgbaColor fg = TextWindow.FgColors.TryGetValue(m.Fg, out RgbaColor fc) ? fc : TextWindow.FgColors['d'];
                        BitmapFont.Glyph g = font.GetGlyph(cp);
                        if(g?.Pixels != null) {
                            uint v = 0xff000000u | ((uint)fg.Red << 16) | ((uint)fg.Green << 8) | fg.Blue;
                            for(int gy = 0; gy < BitmapFont.GlyphHeight; gy++) {
                                int yy = y + gy;
                                if(yy < 0 || yy >= h) continue;
                                uint* row = px + yy * stride;
                                for(int gx = 0; gx < g.Width; gx++) {
                                    int xx = x + gx;
                                    if(xx >= w) break;
                                    if(g.Pixels[gy * g.Width + gx]) row[xx] = v;
                                }
                            }
                        }
                    underline:
                        // A hovered link is underlined, except for the check boxes and radio buttons.
                        if(m.Link != 0 && m.Link != 'n' && tw.HoveredRow == r && tw.HoveredCol >= 0) {
                            TextWindow.Meta hm = tw.Metas[r][tw.HoveredCol];
                            if(hm.Link == m.Link && hm.Data == m.Data && hm.F == m.F && SameLinkRun(tw, r, c, tw.HoveredCol)
                               && !(cp >= 0xE000 && cp <= 0xE0FF)) {
                                RgbaColor fg2 = TextWindow.FgColors.TryGetValue(m.Fg, out RgbaColor f2) ? f2 : TextWindow.FgColors['d'];
                                int x1 = x + TextWindow.CharWidth;
                                if(c + 1 >= TextWindow.MaxCols || !SameLinkRun(tw, r, c + 1, tw.HoveredCol)) x1 = x + 8;
                                Fill(x, y + TextWindow.CharHeight - 1, x1, y + TextWindow.CharHeight, fg2);
                            }
                        }
                    }
                }
            }
        }

        /// <summary>Whether cells a and b of a row are in one link, with no break between them.</summary>
        static bool SameLinkRun(TextWindow tw, int r, int a, int b)
        {
            int lo = Math.Min(a, b), hi = Math.Max(a, b);
            TextWindow.Meta m0 = tw.Metas[r][b];
            for(int c = lo; c <= hi; c++) {
                TextWindow.Meta m = tw.Metas[r][c];
                if(m.Link != m0.Link || m.Data != m0.Data || m.F != m0.F) return false;
            }
            return true;
        }

        void PaintHeader(DrawingContext dc)
        {
            if(TW.Rows < 3) return;
            double yb = IconY - TW.ScrollPos * (TextWindow.LineHeight / 2);
            if(yb < -10) return;
            dc.FillRectangle(new SolidColorBrush(AColor.FromRgb(30, 30, 30)), new Rect(0, yb - 28, Bounds.Width, 32));
            double x = 20;
            var hover = new SolidColorBrush(AColor.FromArgb(75, 255, 255, 0));
            var offPen = new Pen(new SolidColorBrush(AColor.FromArgb(150, 255, 0, 0)), 2);
            for(int i = 0; i < Buttons.Length; i++) {
                HeaderButton b = Buttons[i];
                if(b == null) { x += 12; continue; }
                Bitmap icon = GraphicsView.Icon("text-window", b.Icon());
                if(i == _hoveredButton) dc.FillRectangle(hover, new Rect(x - 2, yb - 26, 28, 28));
                if(icon != null) dc.DrawImage(icon, new Rect(x, yb - 24, 24, 24));
                if(b.TwoState && !b.On()) {
                    dc.DrawLine(offPen, new Point(x, yb - 24), new Point(x + 24, yb));
                    dc.DrawLine(offPen, new Point(x, yb), new Point(x + 24, yb - 24));
                }
                x += 32;
            }
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            Point p = e.GetPosition(this);
            int hb = TW.Rows >= 3 ? HeaderButtonAt(p.X, p.Y) : -1;
            if(hb != _hoveredButton) {
                _hoveredButton = hb;
                if(hb >= 0) {
                    ToolTip.SetTip(this, Buttons[hb].Tooltip());
                    ToolTip.SetIsOpen(this, true);
                } else {
                    ToolTip.SetIsOpen(this, false);
                    ToolTip.SetTip(this, null);
                }
                InvalidateVisual();
            }
            if(hb >= 0) return;
            int oldRow = TW.HoveredRow, oldCol = TW.HoveredCol;
            TW.MouseEvent(p.X, p.Y, false, false);
            string tip = TW.TooltipAt(p.X, p.Y);
            if(tip != null) { ToolTip.SetTip(this, tip); ToolTip.SetIsOpen(this, true); }
            else if(hb < 0 && ToolTip.GetIsOpen(this)) { ToolTip.SetIsOpen(this, false); ToolTip.SetTip(this, null); }
            if(oldRow != TW.HoveredRow || oldCol != TW.HoveredCol) {
                Cursor = TW.HoveredRow >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
                InvalidateVisual();
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            Point p = e.GetPosition(this);
            int hb = TW.Rows >= 3 ? HeaderButtonAt(p.X, p.Y) : -1;
            if(hb >= 0) {
                Buttons[hb].Toggle();
                ToolTip.SetTip(this, Buttons[hb].Tooltip());
                SS.GenerateAll(Sketch.Gen.Regen);
                GW.Invalidate(true);
                SS.ScheduleShowTW();
                InvalidateVisual();
                return;
            }
            SS.HideEditors();
            TW.MouseEvent(p.X, p.Y, true, true);
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            _hoveredButton = -1;
            TW.HoveredRow = TW.HoveredCol = -1;
            ToolTip.SetIsOpen(this, false);
            // Hovering a link in the text window highlights in the graphics window; stop that.
            GW.Hover = default;
            GW.Invalidate();
            InvalidateVisual();
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            int max = (int)_owner._scroll.Maximum;
            TW.ScrollPos = Math.Clamp(TW.ScrollPos - (int)Math.Round(e.Delta.Y * 3), 0, max);
            _owner._scroll.Value = TW.ScrollPos;
            e.Handled = true;
            InvalidateVisual();
        }
    }
}
