using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SolveSpace.Geometry;
using Vector = SolveSpace.Geometry.Vector;
using SolveSpaceCad.Model;
using SolveSpaceCad.TechDraw;
using AColor = Avalonia.Media.Color;

namespace SolveSpaceCad.UI;

/// <summary>
/// The TechDraw window (FreeCAD's TechDraw workbench): the drawing pages of the model. The
/// toolbar on the left inserts views, projection groups, sections, details, dimensions,
/// balloons, annotations and symbols; the sheet is in the middle; on the right are the pages,
/// the items of the page and the properties of the selected one.
/// </summary>
public sealed class TechDrawWindow : Window
{
    static TechDrawWindow _open;

    readonly TdPageCanvas _canvas = new();
    readonly ComboBox _pages = new() { HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 120 };
    readonly ListBox _items = new() { MinHeight = 160, FontSize = 12.5 };
    readonly StackPanel _props = new() { Spacing = 4, Margin = new Thickness(0, 4, 8, 8) };
    readonly TextBlock _propsTitle = new() { FontWeight = FontWeight.Bold, Margin = new Thickness(0, 6, 0, 2) };
    readonly TextBlock _status = new() { Opacity = 0.85, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 2) };
    readonly Dictionary<TdTool, Button> _toolButtons = new();
    CancellationTokenSource _computeCts;
    DispatcherTimer _recomputeTimer;
    bool _syncing;
    string _lastTemplate = TdTemplates.Default;
    Task _computing = Task.CompletedTask;

    static TdDocument Doc => TdDocument.Current;
    TdPage Page => _canvas.Page;

    public static TechDrawWindow Open(Window owner)
    {
        if(_open == null) {
            _open = new TechDrawWindow();
            _open.Closed += (_, _) => _open = null;
            _open.Show(owner);
        } else {
            if(_open.WindowState == WindowState.Minimized) _open.WindowState = WindowState.Normal;
            _open.Activate();
        }
        return _open;
    }

    TechDrawWindow()
    {
        Title = "TechDraw";
        Width = 1280;
        Height = 820;
        MinWidth = 720;
        MinHeight = 480;
        Background = new SolidColorBrush(AColor.FromRgb(30, 30, 30));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // ---- the toolbar ----
        var bar = new StackPanel { Orientation = Orientation.Vertical, Spacing = 1, Margin = new Thickness(3) };
        void Tool(string icon, string tip, Action a, TdTool? tool = null)
        {
            Button b = IconButton(icon, tip, a);
            if(tool is TdTool t) _toolButtons[t] = b;
            bar.Children.Add(b);
        }
        void Sep() => bar.Children.Add(new Border { Height = 4, Margin = new Thickness(4, 3), Background = new SolidColorBrush(AColor.FromRgb(45, 45, 45)) });
        Tool("page-new", "New page (default template)", () => NewPage(_lastTemplate));
        Sep();
        Tool("view", "Insert view: the solid as seen in the main window", InsertView);
        Tool("projgroup", "Insert projection group: front, top and right views", InsertProjGroup);
        Tool("section", "Section view: click the point of the cutting plane on a view", () => StartTool(TdTool.Section), TdTool.Section);
        Tool("detail", "Detail view: click the middle of the detail on a view", () => StartTool(TdTool.Detail), TdTool.Detail);
        Sep();
        Tool("dim-length", "Length dimension: click two points of a view", () => StartTool(TdTool.Length), TdTool.Length);
        Tool("dim-horizontal", "Horizontal dimension: click two points of a view", () => StartTool(TdTool.Horizontal), TdTool.Horizontal);
        Tool("dim-vertical", "Vertical dimension: click two points of a view", () => StartTool(TdTool.Vertical), TdTool.Vertical);
        Tool("dim-radius", "Radius dimension: click a circle or arc", () => StartTool(TdTool.Radius), TdTool.Radius);
        Tool("dim-diameter", "Diameter dimension: click a circle or arc", () => StartTool(TdTool.Diameter), TdTool.Diameter);
        Tool("dim-angle", "Angle dimension: click two straight edges", () => StartTool(TdTool.Angle), TdTool.Angle);
        Sep();
        Tool("balloon", "Balloon: click the point of a view it points to", () => StartTool(TdTool.Balloon), TdTool.Balloon);
        Tool("annotation", "Annotation: click where the text goes", () => StartTool(TdTool.Annotation), TdTool.Annotation);
        Tool("symbol", "Insert an SVG symbol (welding, surface finish, GD&T…)", InsertSymbol);
        Sep();
        Tool("hidden", "Show or hide hidden lines of the selected views", ToggleHidden);
        Tool("recompute", "Recompute the views from the model (F5)", () => Recompute(true));
        Tool("zoom-fit", "Zoom to fit the sheet (F)", () => _canvas.ZoomToFit());
        Tool("export", "Export the page as SVG, PDF, DXF, DWG or PNG", () => _ = ExportPage());
        Tool("delete", "Delete the selected items (Del)", DeleteSelected);
        var toolbar = new Border {
            Child = new ScrollViewer { Content = bar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = new SolidColorBrush(AColor.FromRgb(30, 30, 30)),
            BorderBrush = new SolidColorBrush(AColor.FromRgb(70, 70, 70)), BorderThickness = new Thickness(0, 0, 1, 0),
        };

        // ---- the side panel ----
        var addPage = SmallButton("+", "New page (default template)", () => NewPage(_lastTemplate));
        var delPage = SmallButton("−", "Delete this page", () => _ = DeletePage());
        var pageRow = new DockPanel { Margin = new Thickness(0, 0, 8, 4) };
        DockPanel.SetDock(addPage, Dock.Right); DockPanel.SetDock(delPage, Dock.Right);
        pageRow.Children.Add(delPage); pageRow.Children.Add(addPage);
        pageRow.Children.Add(_pages);
        _pages.SelectionChanged += (_, _) => { if(!_syncing && _pages.SelectedIndex >= 0 && _pages.SelectedIndex < Doc.Pages.Count) ShowPage(Doc.Pages[_pages.SelectedIndex]); };
        _items.SelectionMode = SelectionMode.Multiple;
        _items.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x)) {
            Setters = { new Avalonia.Styling.Setter(TemplatedControl.PaddingProperty, new Thickness(6, 3)) },
        });
        _items.SelectionChanged += (_, _) => ItemsSelectionChanged();
        var side = new DockPanel { Margin = new Thickness(8, 6, 0, 6) };
        var top = new StackPanel { Spacing = 2 };
        top.Children.Add(Heading("Pages"));
        top.Children.Add(pageRow);
        top.Children.Add(Heading("Items"));
        top.Children.Add(new Border { Child = _items, Height = 220, Margin = new Thickness(0, 0, 8, 0) });
        top.Children.Add(_propsTitle);
        DockPanel.SetDock(top, Dock.Top);
        side.Children.Add(top);
        side.Children.Add(new ScrollViewer { Content = _props, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var sideBorder = new Border {
            Child = side, Width = 330, Background = new SolidColorBrush(AColor.FromRgb(36, 36, 38)),
            BorderBrush = new SolidColorBrush(AColor.FromRgb(70, 70, 70)), BorderThickness = new Thickness(1, 0, 0, 0),
        };

        // ---- the canvas and the rest ----
        _canvas.SelectionChanged += CanvasSelectionChanged;
        _canvas.PageEdited += () => { MarkChanged(); ShowProperties(); };
        _canvas.Picked += ToolPicked;
        _canvas.Status += s => SetStatus(s);

        var statusBar = new Border { Child = _status, Background = new SolidColorBrush(AColor.FromRgb(24, 24, 24)), Height = 24 };
        var root = new DockPanel();
        Menu menu = BuildMenu();
        DockPanel.SetDock(menu, Dock.Top);
        root.Children.Add(menu);
        DockPanel.SetDock(statusBar, Dock.Bottom); root.Children.Add(statusBar);
        DockPanel.SetDock(toolbar, Dock.Left); root.Children.Add(toolbar);
        DockPanel.SetDock(sideBorder, Dock.Right); root.Children.Add(sideBorder);
        root.Children.Add(_canvas);
        Content = root;

        KeyDown += OnKey;
        Activated += (_, _) => { if(Page != null) Recompute(false); };
        TdDocument.CurrentChanged += DocumentReplaced;
        Closed += (_, _) => { TdDocument.CurrentChanged -= DocumentReplaced; _computeCts?.Cancel(); };

        if(Doc.Pages.Count == 0) Doc.AddPage(_lastTemplate);
        RefreshPages(Doc.Pages[0]);
    }

    // ---- building blocks ------------------------------------------------------------------------------
    sealed class IconView : Control
    {
        public string Icon;
        public override void Render(DrawingContext dc) => TdIcons.Draw(dc, Icon, new Rect(Bounds.Size), IsEffectivelyEnabled);
    }

    static readonly IBrush HoverBrush = new SolidColorBrush(AColor.FromArgb(75, 255, 255, 0));
    static readonly IBrush ActiveBrush = new SolidColorBrush(AColor.FromArgb(120, 255, 255, 0));

    static Button IconButton(string icon, string tip, Action a)
    {
        var b = new Button {
            Content = new IconView { Icon = icon, Width = 24, Height = 24 },
            Padding = new Thickness(5), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0), Focusable = false,
        };
        ToolTip.SetTip(b, tip);
        ToolTip.SetShowDelay(b, 300);
        b.Click += (_, _) => a();
        return b;
    }

    static Button SmallButton(string text, string tip, Action a)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2), Margin = new Thickness(3, 0, 0, 0), MinWidth = 28, HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => a();
        return b;
    }

    static TextBlock Heading(string s) => new() { Text = s, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 4, 0, 2) };

    Menu BuildMenu()
    {
        MenuItem Item(string header, Action a, string gesture = null)
        {
            var mi = new MenuItem { Header = header };
            if(gesture != null) mi.InputGesture = KeyGesture.Parse(gesture);
            mi.Click += (_, _) => a();
            return mi;
        }
        var templates = new MenuItem { Header = "New Page from _Template" };
        foreach(var (name, reference) in TdTemplates.Available()) templates.Items.Add(Item(name, () => NewPage(reference)));
        return new Menu {
            Items = {
                new MenuItem { Header = "_File", Items = {
                    Item("_Export Page...", () => _ = ExportPage(), "Ctrl+E"),
                    Item("Export All Pages as _PDF...", () => _ = ExportAllPdf()),
                    new Separator(),
                    Item("_Close", Close, "Ctrl+W"),
                } },
                new MenuItem { Header = "_Page", Items = {
                    Item("_New Page", () => NewPage(_lastTemplate)),
                    templates,
                    Item("_Delete Page", () => _ = DeletePage()),
                    new Separator(),
                    Item("_Recompute Views", () => Recompute(true), "F5"),
                    Item("_Zoom to Fit", () => _canvas.ZoomToFit()),
                } },
                new MenuItem { Header = "_Views", Items = {
                    Item("Insert _View", InsertView),
                    Item("Insert _Projection Group", InsertProjGroup),
                    Item("_Section View", () => StartTool(TdTool.Section)),
                    Item("_Detail View", () => StartTool(TdTool.Detail)),
                    new Separator(),
                    Item("Toggle _Hidden Lines", ToggleHidden),
                } },
                new MenuItem { Header = "_Dimensions", Items = {
                    Item("_Length", () => StartTool(TdTool.Length)),
                    Item("_Horizontal", () => StartTool(TdTool.Horizontal)),
                    Item("_Vertical", () => StartTool(TdTool.Vertical)),
                    Item("_Radius", () => StartTool(TdTool.Radius)),
                    Item("_Diameter", () => StartTool(TdTool.Diameter)),
                    Item("_Angle", () => StartTool(TdTool.Angle)),
                } },
                new MenuItem { Header = "_Annotations", Items = {
                    Item("_Balloon", () => StartTool(TdTool.Balloon)),
                    Item("_Text", () => StartTool(TdTool.Annotation)),
                    Item("_Symbol...", InsertSymbol),
                } },
                new MenuItem { Header = "_Edit", Items = {
                    Item("_Delete", DeleteSelected),
                    Item("Select _All", () => { foreach(TdItem i in Page.Items) _canvas.Selected.Add(i.Id); CanvasSelectionChanged(); _canvas.InvalidateVisual(); }, "Ctrl+A"),
                } },
            },
        };
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        if(e.Source is TextBox) return;
        if(e.Key == Key.Delete) { DeleteSelected(); e.Handled = true; }
        else if(e.Key == Key.F5) { Recompute(true); e.Handled = true; }
        else if(e.Key == Key.Escape) { _canvas.CancelTool(); UpdateToolButtons(); }
    }

    void SetStatus(string s) => _status.Text = s ?? "";

    // ---- pages -----------------------------------------------------------------------------------------------
    void DocumentReplaced()
    {
        _computeCts?.Cancel();
        if(Doc.Pages.Count == 0) Doc.AddPage(_lastTemplate);
        RefreshPages(Doc.Pages[0]);
    }

    void RefreshPages(TdPage show)
    {
        _syncing = true;
        _pages.ItemsSource = Doc.Pages.Select(p => p.Name).ToList();
        _pages.SelectedIndex = Math.Max(0, Doc.Pages.IndexOf(show));
        _syncing = false;
        ShowPage(show);
    }

    void ShowPage(TdPage page)
    {
        if(page == null) return;
        bool other = !ReferenceEquals(page, _canvas.Page);
        _canvas.Page = page;
        if(other) {
            _canvas.Geom = new TdPageGeom();
            _canvas.Selected.Clear();
            _canvas.CancelTool();
            _canvas.ZoomToFit();
        }
        UpdateTitle();
        RefreshItems();
        ShowProperties();
        Recompute(false);
    }

    void UpdateTitle()
    {
        string model = SS.SaveFile != null ? Path.GetFileName(SS.SaveFile) : "(new model)";
        Title = $"TechDraw — {Page?.Name} — {model}";
    }

    void NewPage(string template)
    {
        _lastTemplate = template ?? TdTemplates.Default;
        TdPage p = Doc.AddPage(_lastTemplate);
        p.Fields["date_of_issue"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if(SS.SaveFile != null) p.Fields["title"] = Path.GetFileNameWithoutExtension(SS.SaveFile);
        MarkChanged();
        RefreshPages(p);
    }

    async Task DeletePage()
    {
        if(Page == null) return;
        if(Page.Items.Count > 0 && !await Confirm($"Delete the page \"{Page.Name}\" and the {Page.Items.Count} items on it?")) return;
        int i = Doc.Pages.IndexOf(Page);
        Doc.Pages.Remove(Page);
        if(Doc.Pages.Count == 0) Doc.AddPage(_lastTemplate);
        MarkChanged();
        RefreshPages(Doc.Pages[Math.Clamp(i, 0, Doc.Pages.Count - 1)]);
    }

    async Task<bool> Confirm(string question)
    {
        var tcs = new TaskCompletionSource<bool>();
        var w = new Window {
            Title = "TechDraw", Width = 420, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var yes = new Button { Content = "Yes", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center };
        var no = new Button { Content = "No", MinWidth = 80, HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        yes.Click += (_, _) => { tcs.TrySetResult(true); w.Close(); };
        no.Click += (_, _) => { tcs.TrySetResult(false); w.Close(); };
        w.Closed += (_, _) => tcs.TrySetResult(false);
        w.Content = new StackPanel {
            Margin = new Thickness(16), Spacing = 16,
            Children = {
                new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap },
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
            },
        };
        await w.ShowDialog(this);
        return await tcs.Task;
    }

    // ---- changes and recomputing -----------------------------------------------------------------------
    /// <summary>The drawings changed: they are saved with the model.</summary>
    static void MarkChanged()
    {
        SS.Unsaved = true;
        SS.Main?.UpdateTitle();
        TdDocument.NotifyChanged();
    }

    void Changed(bool geometry = true)
    {
        MarkChanged();
        RefreshItems();
        _canvas.InvalidateVisual();
        if(geometry) {
            _recomputeTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _recomputeTimer.Stop(); Recompute(false); });
            _recomputeTimer.Stop();
            _recomputeTimer.Start();
        }
    }

    /// <summary>Compute the views of the page on a worker thread, reusing the views whose model
    /// and settings have not changed (all of them when <paramref name="force"/>).</summary>
    void Recompute(bool force)
    {
        TdPage page = Page;
        if(page == null) return;
        _computeCts?.Cancel();
        var cts = _computeCts = new CancellationTokenSource();
        Dictionary<uint, TdMeshSnap> meshes;
        TdPage copy;
        try {
            TdCompute.SyncProjGroups(page);
            meshes = TdCompute.SnapshotFor(page, SS.SK);
            copy = TdCompute.Clone(page);
        } catch(Exception ex) {
            SetStatus("Can't read the model: " + ex.Message);
            return;
        }
        RefreshItems();
        TdPageGeom previous = force ? null : _canvas.Geom;
        int n = copy.Items.Count(i => i is TdView or TdDetail);
        if(n == 0) { _canvas.Geom = new TdPageGeom(); _canvas.InvalidateVisual(); SetStatus(Hint()); return; }
        SetStatus("Computing views…");
        var sw = Stopwatch.StartNew();
        _computing = Task.Run(() => TdCompute.Compute(copy, meshes, previous, cts.Token), cts.Token).ContinueWith(t => {
            if(cts.IsCancellationRequested || !ReferenceEquals(page, Page)) return;
            if(t.IsFaulted) { SetStatus("Computing the views failed: " + t.Exception?.InnerException?.Message); return; }
            _canvas.Geom = t.Result;
            TdCompute.Layout(page, t.Result);
            _canvas.InvalidateVisual();
            RefreshItems();
            ShowProperties();
            string errors = string.Join("; ", t.Result.Views.Values.Where(g => g.Error != null).Select(g => g.Error).Distinct());
            SetStatus(errors.Length > 0 ? errors : $"{n} view(s) up to date ({sw.ElapsedMilliseconds} ms). {Hint()}");
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    string Hint() => _canvas.Tool != TdTool.Select ? "" :
        Page.Items.Count == 0 ? "Insert a view or a projection group of the model with the toolbar on the left."
        : "Drag to move; wheel to zoom; middle or right button to pan.";

    // ---- inserting -----------------------------------------------------------------------------------------
    Point2d PageMiddle()
    {
        var (w, h) = TdRender.PageSize(Page);
        return new Point2d(w * 0.42, h * 0.55);
    }

    TdMeshSnap ModelSolid(out uint group)
    {
        group = 0;
        Group ag = SS.SK.GetGroupOrNull(SS.SK.ActiveGroup);
        Group g = TdCompute.ResolveGroup(SS.SK, 0);
        if(ag != null && TdCompute.SolidGroups(SS.SK).Contains(ag) && ag != g) { group = ag.H; g = ag; }
        if(g == null) {
            SS.Error("The model has no solid to draw yet: extrude, lathe or revolve a sketch first, or link a mesh.");
            return null;
        }
        return TdCompute.Snapshot(g);
    }

    static readonly double[] StdScales = { 50, 20, 10, 5, 2, 1, 0.5, 0.2, 0.1, 0.05, 0.02, 0.01, 0.005, 0.002, 0.001 };

    /// <summary>A standard scale at which something of this size fits in that much paper.</summary>
    static double FitScale(double size, double room) => StdScales.FirstOrDefault(s => size * s <= room, StdScales[^1]);

    /// <summary>On an empty page the first view sets the page's scale (and the title block's).</summary>
    void AutoScale(double size, double room)
    {
        if(Page.Items.Any(i => i is TdView or TdProjGroup)) return;
        Page.Scale = FitScale(size, room);
        Page.Fields["scale"] = TdRender.ScaleText(Page.Scale);
    }

    void Select(TdItem it)
    {
        _canvas.Selected.Clear();
        _canvas.Selected.Add(it.Id);
        CanvasSelectionChanged();
    }

    void InsertView()
    {
        TdMeshSnap solid = ModelSolid(out uint group);
        if(solid == null) return;
        var (w, h) = TdRender.PageSize(Page);
        AutoScale(solid.Size, Math.Min(w, h) * 0.55);
        Vector r = SS.GW.Cam.ProjRight, u = SS.GW.Cam.ProjUp;
        Point2d at = PageMiddle();
        var v = new TdView {
            Id = Page.NewId("View"), Group = group, Dir = r.Cross(u), Up = u, X = at.X, Y = at.Y,
            Label = "View", ShowLabel = false,
        };
        Page.Items.Add(v);
        Select(v);
        Changed();
    }

    void InsertProjGroup()
    {
        TdMeshSnap solid = ModelSolid(out uint group);
        if(solid == null) return;
        var (w, h) = TdRender.PageSize(Page);
        AutoScale(solid.Size, Math.Min(w * 0.42, h * 0.48));
        Point2d at = PageMiddle();
        var pg = new TdProjGroup { Id = Page.NewId("ProjGroup"), Label = "Projection group", Group = group, X = at.X, Y = at.Y };
        Page.Items.Add(pg);
        TdCompute.SyncProjGroups(Page);
        Select(pg);
        Changed();
        SetStatus("Projection group inserted: choose its views and front direction in the properties on the right.");
    }

    async void InsertSymbol()
    {
        IStorageFolder start = null;
        string dir = TdResources.ResourceDir("Symbols");
        if(dir != null) start = await StorageProvider.TryGetFolderFromPathAsync(dir);
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Insert SVG Symbol", AllowMultiple = false, SuggestedStartLocation = start,
            FileTypeFilter = new[] { new FilePickerFileType("SVG symbols") { Patterns = new[] { "*.svg" } } },
        });
        string f = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if(f == null) return;
        if(TdRender.LoadSymbol(f) == null) { SS.Error($"Can't read the symbol \"{f}\"."); return; }
        Point2d at = PageMiddle();
        var s = new TdSymbol { Id = Page.NewId("Symbol"), Label = Path.GetFileNameWithoutExtension(f), File = TdResources.ToReference(f), X = at.X, Y = at.Y };
        Page.Items.Add(s);
        Select(s);
        Changed(false);
    }

    void ToggleHidden()
    {
        var items = _canvas.Selected.Select(Page.Find).ToList();
        if(items.Count == 0) items = Page.Items.Where(i => i is TdView { Parent: null } or TdProjGroup).ToList();
        bool any = false;
        foreach(TdItem it in items) {
            switch(it) {
                case TdProjGroup g: g.HiddenLines = !g.HiddenLines; any = true; break;
                case TdView { Parent: not null } m when Page.Find(m.Parent) is TdProjGroup g2: g2.HiddenLines = !g2.HiddenLines; any = true; break;
                case TdView v: v.HiddenLines = !v.HiddenLines; any = true; break;
            }
        }
        if(any) { Changed(); ShowProperties(); }
    }

    void DeleteSelected()
    {
        var items = _canvas.Selected.Select(Page.Find).Where(i => i != null).ToList();
        if(items.Count == 0) return;
        foreach(TdItem it in items) {
            // A member of a projection group is removed from the group's list of views.
            if(it is TdView { Parent: not null } m && it is not TdSection && Page.Find(m.Parent) is TdProjGroup g) {
                if(m.Role == "Front") { Page.Remove(g); continue; }
                g.Views.Remove(m.Role);
            }
            if(Page.Items.Contains(it)) Page.Remove(it);
        }
        _canvas.Selected.Clear();
        CanvasSelectionChanged();
        Changed();
    }

    // ---- tools that pick on the views ---------------------------------------------------------------------
    static readonly Dictionary<TdTool, string> ToolPrompt = new() {
        [TdTool.Section] = "Section: click the point of a view the cutting plane goes through.",
        [TdTool.Detail] = "Detail: click the middle of the detail on a view.",
        [TdTool.Length] = "Length: click the first point.",
        [TdTool.Horizontal] = "Horizontal distance: click the first point.",
        [TdTool.Vertical] = "Vertical distance: click the first point.",
        [TdTool.Radius] = "Radius: click a circle or an arc.",
        [TdTool.Diameter] = "Diameter: click a circle or an arc.",
        [TdTool.Angle] = "Angle: click the first straight edge.",
        [TdTool.Balloon] = "Balloon: click the point it points to.",
        [TdTool.Annotation] = "Text: click where it goes.",
    };

    void StartTool(TdTool t)
    {
        if(Page.Items.All(i => i is not (TdView or TdDetail)) && t != TdTool.Annotation) {
            SS.Error("Insert a view of the model first.");
            return;
        }
        _canvas.CancelTool();
        _canvas.Tool = t;
        SetStatus(ToolPrompt[t] + "  (Esc or right click: cancel)");
        UpdateToolButtons();
        _canvas.Focus();
    }

    void UpdateToolButtons()
    {
        foreach(var (t, b) in _toolButtons) b.Background = _canvas.Tool == t ? ActiveBrush : Brushes.Transparent;
    }

    void ToolPicked()
    {
        var picks = _canvas.Picks;
        TdTool tool = _canvas.Tool;
        int need = tool is TdTool.Length or TdTool.Horizontal or TdTool.Vertical or TdTool.Angle ? 2 : 1;
        if(picks.Count < need) {
            SetStatus(tool == TdTool.Angle ? "Angle: click the second straight edge." : "Click the second point.");
            return;
        }
        var p = picks.ToList();
        _canvas.CancelTool();
        UpdateToolButtons();
        TdItem made = null;
        try {
            made = tool switch {
                TdTool.Section => MakeSection(p[0].View, p[0].P),
                TdTool.Detail => MakeDetail(p[0].View, p[0].UV),
                TdTool.Annotation => new TdAnnotation { Id = Page.NewId("Annotation"), Label = "Text", Text = "Text", Size = 5, X = p[0].UV.X, Y = p[0].UV.Y },
                TdTool.Balloon => MakeBalloon(p[0].View, p[0].UV, p[0].P),
                _ => MakeDimension(tool, p),
            };
        } catch(Exception ex) {
            SS.Error(ex.Message);
        }
        if(made == null) return;
        Page.Items.Add(made);
        Select(made);
        Changed(made is TdSection or TdDetail);
        SetStatus($"{made.Kind} added. Change it in the properties on the right; drag it to move it.");
    }

    TdItem MakeSection(TdItem view, Vector point)
    {
        if(view is not TdView bv) throw new InvalidOperationException("A section is made from a view of the model, not from a detail.");
        TdViewGeom g = _canvas.Geom.Get(bv.Id);
        var (min, max) = g.PageBounds(bv);
        return new TdSection {
            Id = Page.NewId("Section"), Label = "Section", Base = bv.Id, Point = point, Look = "Right",
            Symbol = Page.NextSectionSymbol(), Scale = 0, Group = bv.Group, HiddenLines = false,
            X = max.X + (max.X - min.X) / 2 + 25, Y = bv.Y,
        };
    }

    TdItem MakeDetail(TdItem view, Point2d uv)
    {
        TdViewGeom g = _canvas.Geom.Get(view.Id);
        double r = Math.Max(Math.Min(g.MaxU - g.MinU, g.MaxV - g.MinV) * 0.2, 1e-3);
        var (min, max) = g.PageBounds(view);
        return new TdDetail {
            Id = Page.NewId("Detail"), Label = "Detail", Base = view.Id, U = uv.X, V = uv.Y, Radius = Math.Round(r, 1),
            Symbol = Page.NextSectionSymbol(), X = max.X + r * g.Scale * 2 + 25, Y = min.Y,
        };
    }

    TdItem MakeBalloon(TdItem view, Point2d uv, Vector p)
    {
        TdViewGeom g = _canvas.Geom.Get(view.Id);
        int n = Page.Items.OfType<TdBalloon>().Select(b => int.TryParse(b.Text, out int k) ? k : 0).DefaultIfEmpty(0).Max() + 1;
        double off = 15 / g.Scale;
        return new TdBalloon {
            Id = Page.NewId("Balloon"), Label = "Balloon " + n, View = view.Id, Target = p, Text = n.ToString(CultureInfo.InvariantCulture),
            BU = uv.X + off, BV = uv.Y + off,
        };
    }

    TdItem MakeDimension(TdTool tool, List<(TdItem View, Point2d UV, Vector P, TdEdge Edge)> p)
    {
        TdItem view = p[0].View;
        TdViewGeom g = _canvas.Geom.Get(view.Id);
        double off = 10 / g.Scale;
        Point2d mid = new(g.CenterU, g.CenterV);
        var d = new TdDimension { Id = Page.NewId("Dimension"), View = view.Id };
        switch(tool) {
            case TdTool.Length or TdTool.Horizontal or TdTool.Vertical: {
                Point2d a = p[0].UV, b = p[1].UV;
                if(a.DistanceTo(b) < 1e-9) throw new InvalidOperationException("Click two different points.");
                d.Type = tool == TdTool.Horizontal ? "DistanceX" : tool == TdTool.Vertical ? "DistanceY" : "Distance";
                d.Refs.Add(p[0].P); d.Refs.Add(p[1].P);
                Point2d c = new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
                Point2d n = tool switch {
                    TdTool.Horizontal => new(0, c.Y >= mid.Y ? 1 : -1),
                    TdTool.Vertical => new(c.X >= mid.X ? 1 : -1, 0),
                    _ => new Point2d(-(b.Y - a.Y), b.X - a.X).ScaledBy(1 / a.DistanceTo(b)),
                };
                if(tool == TdTool.Length && n.Dot(c.Minus(mid)) < 0) n = n.ScaledBy(-1);
                // Outside the view's outline, a little beyond.
                double edge = tool == TdTool.Horizontal ? (n.Y > 0 ? g.MaxV - c.Y : c.Y - g.MinV)
                            : tool == TdTool.Vertical ? (n.X > 0 ? g.MaxU - c.X : c.X - g.MinU) : 0;
                Point2d t = c.Plus(n.ScaledBy(Math.Max(edge, 0) + off));
                d.TextU = t.X; d.TextV = t.Y;
                break;
            }
            case TdTool.Radius or TdTool.Diameter: {
                TdEdge e = p[0].Edge;
                d.Type = tool == TdTool.Radius ? "Radius" : "Diameter";
                Vector c3 = e.Center3;
                Vector on = c3.Plus(g.Frame.R.ScaledBy(e.Radius));
                // A point of the arc itself, if it is not a whole circle.
                if(!e.Closed && e.P3.Count > 0) on = e.P3[e.P3.Count / 2];
                d.Refs.Add(c3); d.Refs.Add(on);
                Point2d dir = new(Math.Cos(Math.PI / 4), Math.Sin(Math.PI / 4));
                if(!e.Closed) { Point2d m = g.Project(on).Minus(e.Center); dir = m.ScaledBy(1 / Math.Max(m.Magnitude(), 1e-12)); }
                Point2d t = e.Center.Plus(dir.ScaledBy(e.Radius + off));
                d.TextU = t.X; d.TextV = t.Y;
                break;
            }
            case TdTool.Angle: {
                TdEdge e1 = p[0].Edge, e2 = p[1].Edge;
                if(ReferenceEquals(e1, e2)) throw new InvalidOperationException("Click two different edges.");
                d.Type = "Angle";
                d.Refs.AddRange(new V3[] { e1.P3[0], e1.P3[^1], e2.P3[0], e2.P3[^1] });
                Point2d t = p[0].UV.Plus(p[1].UV).ScaledBy(0.5);
                if(TdRender.LineIntersection(e1.P[0], e1.P[^1], e2.P[0], e2.P[^1], out Point2d o)) {
                    Point2d m = t.Minus(o);
                    double len = Math.Max(m.Magnitude(), 1e-9);
                    t = o.Plus(m.ScaledBy(Math.Max(len, off * 1.5) / len));
                } else throw new InvalidOperationException("The edges are parallel: there is no angle between them.");
                d.TextU = t.X; d.TextV = t.Y;
                break;
            }
        }
        d.Label = d.Kind;
        return d;
    }

    // ---- the list of items -------------------------------------------------------------------------------
    sealed record Row(TdItem Item, string Text)
    {
        public override string ToString() => Text;
    }

    void RefreshItems()
    {
        if(Page == null) return;
        _syncing = true;
        var rows = new List<Row>();
        foreach(TdItem it in Page.Items) {
            if(it is TdView { Parent: not null } m && m is not TdSection) continue;
            string text = it is TdDimension dim && Page.Find(dim.View) is TdItem dv && _canvas.Geom.Get(dim.View) is TdViewGeom dg
                ? $"{TdRender.DimText(Page, dim, dg)}  ({dim.Type} on {dv})"
                : string.IsNullOrEmpty(it.Label) || it.Label == it.Kind ? it.Kind : $"{it}  ·  {it.Kind}";
            rows.Add(new Row(it, $"{ItemIcon(it)}  {text}"));
            if(it is TdProjGroup pg)
                foreach(TdView v in Page.Items.OfType<TdView>().Where(v => v.Parent == pg.Id && v is not TdSection).OrderBy(v => Array.IndexOf(TdOrient.Names, v.Role)))
                    rows.Add(new Row(v, $"      {v.Role}"));
        }
        _items.ItemsSource = rows;
        _items.SelectedItems?.Clear();
        foreach(Row r in rows) if(_canvas.Selected.Contains(r.Item.Id)) _items.SelectedItems?.Add(r);
        _syncing = false;
    }

    static string ItemIcon(TdItem it) => it switch {
        TdSection => "⊘", TdView => "▣", TdProjGroup => "⊞", TdDetail => "◎", TdDimension => "↔",
        TdBalloon => "①", TdAnnotation => "T", TdSymbol => "✓", _ => "•",
    };

    void ItemsSelectionChanged()
    {
        if(_syncing) return;
        _canvas.Selected.Clear();
        foreach(Row r in _items.SelectedItems?.OfType<Row>() ?? Enumerable.Empty<Row>()) _canvas.Selected.Add(r.Item.Id);
        _canvas.InvalidateVisual();
        ShowProperties();
    }

    void CanvasSelectionChanged()
    {
        _syncing = true;
        _items.SelectedItems?.Clear();
        if(_items.ItemsSource is List<Row> rows)
            foreach(Row r in rows) if(_canvas.Selected.Contains(r.Item.Id)) _items.SelectedItems?.Add(r);
        _syncing = false;
        ShowProperties();
    }

    // ---- properties -----------------------------------------------------------------------------------------
    void ShowProperties()
    {
        _props.Children.Clear();
        if(Page == null) return;
        var sel = _canvas.Selected.Select(Page.Find).Where(i => i != null).ToList();
        if(sel.Count == 0) {
            _propsTitle.Text = "Page";
            PageProperties();
        } else if(sel.Count == 1) {
            _propsTitle.Text = $"{sel[0].Kind}  ({sel[0].Id})";
            ItemProperties(sel[0]);
        } else {
            _propsTitle.Text = $"{sel.Count} items selected";
        }
    }

    void AddRow(string label, Control editor, string tip = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
        var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85, TextTrimming = TextTrimming.CharacterEllipsis };
        if(tip != null) ToolTip.SetTip(l, tip);
        g.Children.Add(l);
        Grid.SetColumn(editor, 1);
        g.Children.Add(editor);
        _props.Children.Add(g);
    }

    void Note(string text) => _props.Children.Add(new TextBlock { Text = text, Opacity = 0.65, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string F(double v) => v.ToString("0.######", Inv);

    /// <summary>A text box that commits on Enter or when it loses focus.</summary>
    TextBox Text(string value, Func<string, bool> commit, bool multiline = false)
    {
        var tb = new TextBox { Text = value ?? "", AcceptsReturn = multiline, TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap, MinHeight = multiline ? 60 : 0 };
        string last = tb.Text;
        void Commit()
        {
            if(tb.Text == last) return;
            if(commit(tb.Text)) { last = tb.Text; tb.BorderBrush = null; }
            else tb.BorderBrush = Brushes.IndianRed;
        }
        tb.LostFocus += (_, _) => Commit();
        tb.KeyDown += (_, e) => { if(e.Key == Key.Enter && !multiline) { Commit(); e.Handled = true; } };
        return tb;
    }

    TextBox Number(double value, Action<double> set, bool geometry = true, double min = double.NegativeInfinity) =>
        Text(F(value), s => {
            if(!TryNumber(s, out double v) || v < min) return false;
            set(v); Changed(geometry); return true;
        });

    /// <summary>A number, or a scale such as "1:2" or "2:1".</summary>
    static bool TryNumber(string s, out double v)
    {
        s = s.Trim().Replace(',', '.');
        int colon = s.IndexOf(':');
        if(colon > 0 && double.TryParse(s[..colon], NumberStyles.Float, Inv, out double a) && double.TryParse(s[(colon + 1)..], NumberStyles.Float, Inv, out double b) && b != 0) {
            v = a / b; return true;
        }
        return double.TryParse(s, NumberStyles.Float, Inv, out v);
    }

    CheckBox Check(bool value, Action<bool> set, string text = null, bool geometry = true)
    {
        var c = new CheckBox { IsChecked = value, Content = text };
        c.IsCheckedChanged += (_, _) => { set(c.IsChecked == true); Changed(geometry); };
        return c;
    }

    ComboBox Choice(IReadOnlyList<string> options, string value, Action<string> set, bool geometry = true)
    {
        var c = new ComboBox { ItemsSource = options, SelectedItem = options.Contains(value) ? value : null, HorizontalAlignment = HorizontalAlignment.Stretch };
        c.SelectionChanged += (_, _) => { if(c.SelectedItem is string s && s != value) { value = s; set(s); Changed(geometry); } };
        return c;
    }

    static bool TryV3(string s, out V3 v)
    {
        var parts = s.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        v = default;
        if(parts.Length != 3) return false;
        var n = new double[3];
        for(int i = 0; i < 3; i++) if(!double.TryParse(parts[i], NumberStyles.Float, Inv, out n[i])) return false;
        v = new V3(n[0], n[1], n[2]);
        return true;
    }

    static string FV3(V3 v) => $"{F(v.X)}, {F(v.Y)}, {F(v.Z)}";

    TextBox Vec(V3 value, Action<V3> set, bool direction = false) =>
        Text(FV3(value), s => {
            if(!TryV3(s, out V3 v)) return false;
            if(direction && ((Vector)v).Magnitude() < 1e-9) return false;
            set(v); Changed(); return true;
        });

    void PageProperties()
    {
        TdPage p = Page;
        AddRow("Name", Text(p.Name, s => {
            if(string.IsNullOrWhiteSpace(s)) return false;
            p.Name = s.Trim(); MarkChanged(); RefreshPages(p); return true;
        }));
        var templates = TdTemplates.Available();
        var names = templates.Select(t => t.Name).ToList();
        string current = templates.FirstOrDefault(t => t.Ref == p.Template).Name ?? TdTemplates.DisplayName(p.Template);
        if(!names.Contains(current)) names.Add(current);
        AddRow("Template", Choice(names, current, s => {
            var t = templates.FirstOrDefault(x => x.Name == s);
            if(t.Ref != null) { p.Template = t.Ref; _lastTemplate = t.Ref; _canvas.ZoomToFit(); ShowProperties(); }
        }, false));
        AddRow("Scale", Number(p.Scale, v => { p.Scale = v; p.Fields["scale"] = TdRender.ScaleText(v); ShowProperties(); }, true, 1e-6), "The scale of views that have none of their own: 0.5 or 1:2");
        AddRow("Projection", Choice(new[] { "First angle (ISO)", "Third angle (ASME)" }, p.FirstAngle ? "First angle (ISO)" : "Third angle (ASME)",
            s => { p.FirstAngle = s.StartsWith("First"); }, false));
        AddRow("Line group", Choice(new[] { "0.25", "0.35", "0.5", "0.7", "1" }, F(p.LineGroup), s => p.LineGroup = double.Parse(s, Inv), false),
            "ISO 128 line group: thick lines are 0.7 of it, thin lines 0.35");
        AddRow("Text height", Number(p.FontSize, v => p.FontSize = v, false, 0.5), "Of dimensions and labels, in millimeters");
        AddRow("Decimals", Number(p.Decimals, v => p.Decimals = (int)Math.Round(v), false, 0));

        SvgDrawing t = TdTemplates.Load(p.Template);
        if(t.Fields.Count > 0) _props.Children.Add(Heading("Title block"));
        foreach(var (key, dflt) in t.Fields) {
            string label = char.ToUpper(key[0]) + key[1..].Replace('_', ' ');
            p.Fields.TryGetValue(key, out string v);
            AddRow(label, Text(v ?? dflt, s => { p.Fields[key] = s; Changed(false); return true; }, false));
        }
    }

    void ItemProperties(TdItem it)
    {
        AddRow("Label", Text(it.Label, s => { it.Label = s; Changed(false); return true; }));
        bool member = it is TdView { Parent: not null } && it is not TdSection;
        if(it is not (TdDimension or TdBalloon) && !member) {
            AddRow("X", Number(it.X, v => it.X = v, false), "Millimeters from the left of the sheet");
            AddRow("Y", Number(it.Y, v => it.Y = v, false), "Millimeters from the bottom of the sheet");
        }
        var groups = TdCompute.SolidGroups(SS.SK);
        var groupNames = new List<string> { "(last solid)" };
        groupNames.AddRange(groups.Select(g => g.DescriptionString()));
        string GroupName(uint h) => h == 0 ? "(last solid)" : groups.FirstOrDefault(g => g.H == h)?.DescriptionString() ?? "(last solid)";
        uint GroupOf(string s) => groups.FirstOrDefault(g => g.DescriptionString() == s)?.H ?? 0;
        TdViewGeom geom = _canvas.Geom.Get(it.Id);

        switch(it) {
            case TdProjGroup pg: {
                AddRow("Solid", Choice(groupNames, GroupName(pg.Group), s => pg.Group = GroupOf(s)));
                OrientationRows(pg.Dir, pg.Up, (d, u) => { pg.Dir = d; pg.Up = u; }, "Front from");
                AddRow("Scale", Number(pg.Scale, v => pg.Scale = v, true, 0), "0 for the page's scale; 0.5 or 1:2");
                AddRow("Spacing", Number(pg.Spacing, v => pg.Spacing = v, false, 0), "Between the views, millimeters");
                AddRow("", Check(pg.HiddenLines, v => pg.HiddenLines = v, "Hidden lines"));
                AddRow("", Check(pg.SmoothLines, v => pg.SmoothLines = v, "Smooth (tangent) edges"));
                _props.Children.Add(Heading("Views"));
                var wrap = new WrapPanel();
                foreach(string role in TdOrient.Names) {
                    var c = new CheckBox { Content = role, IsChecked = pg.Views.Contains(role), IsEnabled = role != "Front", Margin = new Thickness(0, 0, 10, 0), MinWidth = 140 };
                    c.IsCheckedChanged += (_, _) => {
                        if(c.IsChecked == true) { if(!pg.Views.Contains(role)) pg.Views.Add(role); } else pg.Views.Remove(role);
                        TdCompute.SyncProjGroups(Page);
                        Changed();
                    };
                    wrap.Children.Add(c);
                }
                _props.Children.Add(wrap);
                break;
            }
            case TdSection s: {
                AddRow("Symbol", Text(s.Symbol, v => { s.Symbol = v; Changed(false); return true; }));
                AddRow("Looking", Choice(new[] { "Right", "Left", "Up", "Down" }, s.Look, v => s.Look = v), "The way the arrows on the base view point");
                AddRow("Through point", Vec(s.Point, v => s.Point = v), "A point of the cutting plane, in the model");
                AddRow("Scale", Number(s.Scale, v => s.Scale = v, true, 0), "0 for the base view's");
                AddRow("Hatch", Choice(TdPattern.All.Select(p => p.Name).ToList(), s.Pattern, v => s.Pattern = v));
                AddRow("Hatch scale", Number(s.HatchScale, v => s.HatchScale = v, true, 1e-3));
                AddRow("Hatch angle", Number(s.HatchRotation, v => s.HatchRotation = v));
                AddRow("", Check(s.HiddenLines, v => s.HiddenLines = v, "Hidden lines"));
                AddRow("", Check(s.CenterMarks, v => s.CenterMarks = v, "Center marks", false));
                break;
            }
            case TdView v: {
                if(member) {
                    Note($"The {v.Role} view of a projection group: its direction, scale and lines are set on the group.");
                    AddRow("", Check(v.CenterMarks, x => v.CenterMarks = x, "Center marks", false));
                    AddRow("", Check(v.ShowLabel, x => v.ShowLabel = x, "Show the label", false));
                    break;
                }
                AddRow("Solid", Choice(groupNames, GroupName(v.Group), s => v.Group = GroupOf(s)));
                OrientationRows(v.Dir, v.Up, (d, u) => { v.Dir = d; v.Up = u; }, "Seen from");
                AddRow("Scale", Number(v.Scale, x => v.Scale = x, true, 0), "0 for the page's scale; 0.5 or 1:2");
                AddRow("", Check(v.HiddenLines, x => v.HiddenLines = x, "Hidden lines"));
                AddRow("", Check(v.SmoothLines, x => v.SmoothLines = x, "Smooth (tangent) edges"));
                AddRow("", Check(v.CenterMarks, x => v.CenterMarks = x, "Center marks", false));
                AddRow("", Check(v.ShowLabel, x => v.ShowLabel = x, "Show the label", false));
                break;
            }
            case TdDetail d: {
                AddRow("Symbol", Text(d.Symbol, v => { d.Symbol = v; Changed(false); return true; }));
                AddRow("Middle U", Number(d.U, v => d.U = v), "On the base view, model millimeters");
                AddRow("Middle V", Number(d.V, v => d.V = v));
                AddRow("Radius", Number(d.Radius, v => d.Radius = v, true, 1e-6), "Model millimeters");
                AddRow("Scale", Number(d.Scale, v => d.Scale = v, true, 0), "0 for twice the base view's");
                break;
            }
            case TdDimension d: {
                TdViewGeom g = _canvas.Geom.Get(d.View);
                AddRow("Value", new TextBlock { Text = TdRender.DimText(Page, d, g), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.Bold });
                var types = d.Type is "Distance" or "DistanceX" or "DistanceY" ? new[] { "Distance", "DistanceX", "DistanceY" }
                          : d.Type is "Radius" or "Diameter" ? new[] { "Radius", "Diameter" } : new[] { d.Type };
                AddRow("Type", Choice(types, d.Type, v => { d.Type = v; ShowProperties(); }, false));
                AddRow("Text", Text(d.Override, v => { d.Override = string.IsNullOrEmpty(v) ? null : v; Changed(false); return true; }), "Instead of the value; % stands for the value, as in \"4x %\"");
                AddRow("Tolerance", Text(d.Tolerance, v => { d.Tolerance = string.IsNullOrEmpty(v) ? null : v; Changed(false); return true; }), "Such as ±0.1 or H7");
                AddRow("Decimals", Number(d.Decimals, v => d.Decimals = (int)Math.Round(v), false, -1), "-1 for the page's");
                Note("Drag the dimension to move its text.");
                break;
            }
            case TdBalloon b:
                AddRow("Text", Text(b.Text, v => { b.Text = v; Changed(false); return true; }));
                Note("Drag the balloon to move it.");
                break;
            case TdAnnotation a:
                AddRow("Text", Text(a.Text, v => { a.Text = v; Changed(false); return true; }, true));
                AddRow("Height", Number(a.Size, v => a.Size = v, false, 0.5));
                break;
            case TdSymbol s: {
                AddRow("File", new TextBlock { Text = Path.GetFileName(TdResources.Resolve(s.File)), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                AddRow("Scale", Number(s.Scale, v => s.Scale = v, false, 1e-3));
                AddRow("Rotation", Number(s.Rotation, v => s.Rotation = v, false));
                SvgDrawing svg = TdRender.LoadSymbol(s.File);
                if(svg != null) {
                    foreach(var (key, dflt) in svg.Fields) {
                        s.Fields.TryGetValue(key, out string v);
                        AddRow(key, Text(v ?? dflt, x => { s.Fields[key] = x; Changed(false); return true; }));
                    }
                }
                break;
            }
        }
        if(geom?.Error != null) Note("⚠ " + geom.Error);
    }

    /// <summary>The direction a view is seen from: one of the model's, the main window's view, or typed.</summary>
    void OrientationRows(V3 dir, V3 up, Action<V3, V3> set, string label)
    {
        var options = TdOrient.Model.Select(m => m.Name).Append("The main window's view").Append("(custom)").ToList();
        string current = TdOrient.Model.FirstOrDefault(m => ((Vector)dir).WithMagnitude(1).Minus(m.Dir.WithMagnitude(1)).Magnitude() < 1e-6
                                                        && ((Vector)up).WithMagnitude(1).Minus(m.Up.WithMagnitude(1)).Magnitude() < 1e-6).Name ?? "(custom)";
        AddRow(label, Choice(options, current, s => {
            if(s == "(custom)") return;
            if(s == "The main window's view") {
                Vector r = SS.GW.Cam.ProjRight, u = SS.GW.Cam.ProjUp;
                set(r.Cross(u), u);
            } else {
                var m = TdOrient.Model.First(x => x.Name == s);
                set(m.Dir, m.Up);
            }
            ShowProperties();
        }));
        AddRow("Direction", Vec(dir, v => set(v, up), true), "Toward the viewer, in the model");
        AddRow("Up", Vec(up, v => set(dir, v), true), "Up on the paper, in the model");
    }

    // ---- export -------------------------------------------------------------------------------------------------
    async Task ExportPage()
    {
        if(Page == null) return;
        await _computing;
        string name = SS.SaveFile != null ? Path.GetFileNameWithoutExtension(SS.SaveFile) + "-" + Page.Name : Page.Name;
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = "Export Page", SuggestedFileName = name, DefaultExtension = "pdf",
            FileTypeChoices = new[] {
                new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } },
                new FilePickerFileType("SVG") { Patterns = new[] { "*.svg" } },
                new FilePickerFileType("DXF") { Patterns = new[] { "*.dxf" } },
                new FilePickerFileType("DWG") { Patterns = new[] { "*.dwg" } },
                new FilePickerFileType("PNG picture") { Patterns = new[] { "*.png" } },
            },
        });
        string file = f?.TryGetLocalPath();
        if(file == null) return;
        try {
            TdCompute.Layout(Page, _canvas.Geom);
            TdExport.Export(Page, _canvas.Geom, file);
            SetStatus("Exported " + file);
        } catch(Exception ex) {
            SS.Error($"Couldn't export the page to \"{file}\":\n{ex.Message}");
        }
    }

    async Task ExportAllPdf()
    {
        await _computing;
        string name = SS.SaveFile != null ? Path.GetFileNameWithoutExtension(SS.SaveFile) : "drawings";
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = "Export All Pages as PDF", SuggestedFileName = name, DefaultExtension = "pdf",
            FileTypeChoices = new[] { new FilePickerFileType("PDF") { Patterns = new[] { "*.pdf" } } },
        });
        string file = f?.TryGetLocalPath();
        if(file == null) return;
        try {
            SetStatus("Computing all pages…");
            var pages = new List<(TdPage, TdPageGeom)>();
            foreach(TdPage p in Doc.Pages) {
                TdCompute.SyncProjGroups(p);
                var meshes = TdCompute.SnapshotFor(p, SS.SK);
                TdPage copy = TdCompute.Clone(p);
                TdPageGeom g = ReferenceEquals(p, Page) ? _canvas.Geom : await Task.Run(() => TdCompute.Compute(copy, meshes));
                TdCompute.Layout(p, g);
                pages.Add((p, g));
            }
            TdPdf.Write(file, pages);
            SetStatus($"Exported {pages.Count} page(s) to {file}");
        } catch(Exception ex) {
            SS.Error($"Couldn't export to \"{file}\":\n{ex.Message}");
        }
    }

    // ---- what the main window asks for ------------------------------------------------------------------
    public void CommandNewPage() => NewPage(_lastTemplate);
    public void CommandInsertView() => InsertView();
    public void CommandInsertProjGroup() => InsertProjGroup();
    public void CommandExport() => _ = ExportPage();
}
