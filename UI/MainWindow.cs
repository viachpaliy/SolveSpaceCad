using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using SolveSpaceCad.Cam;
using SolveSpaceCad.Export;
using SolveSpaceCad.Model;
using SolveSpaceCad.Relief;

namespace SolveSpaceCad.UI;

/// <summary>
/// The main window: the menu of the original, the graphics window, and the Property Browser docked
/// at its right.
/// </summary>
public sealed class MainWindow : Window
{
    readonly GraphicsView _graphics;
    readonly TextView _text;
    readonly Grid _body;
    readonly Menu _menu;
    readonly Dictionary<Command, MenuItem> _items = new();
    MenuItem _openRecent, _linkRecent, _macroList;
    readonly string _initialFile;
    bool _closingConfirmed;

    const double TextWindowWidth = 470;

    public MainWindow(string file)
    {
        _initialFile = file;
        SS.Main = this;
        SS.LoadSettings();

        Title = "SolveSpace";
        Width = 1280;
        Height = 800;
        Background = Brushes.Black;
        try { Icon = new WindowIcon(Path.Combine(AppContext.BaseDirectory, "res", "icon.ico")); } catch(Exception) { }

        _graphics = new GraphicsView();
        _graphics.ShowContextMenu = ShowContextMenu;
        _text = new TextView();

        _menu = BuildMenu();

        _body = new Grid { ColumnDefinitions = new ColumnDefinitions($"*,4,{TextWindowWidth}") };
        Grid.SetColumn(_graphics, 0);
        var splitter = new GridSplitter { Background = new SolidColorBrush(Color.FromRgb(40, 40, 40)), ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(splitter, 1);
        Grid.SetColumn(_text, 2);
        _body.Children.Add(_graphics);
        _body.Children.Add(splitter);
        _body.Children.Add(_text);

        var dock = new DockPanel();
        DockPanel.SetDock(_menu, Dock.Top);
        dock.Children.Add(_menu);
        dock.Children.Add(_body);
        Content = dock;

        ApplyTextWindowShown();
        AddHandler(KeyDownEvent, OnKeyDownTunnel, RoutingStrategies.Tunnel);
        Opened += (_, _) => {
            if(_initialFile != null && File.Exists(_initialFile)) {
                if(!SS.LoadFile(_initialFile)) SS.NewFile();
            } else {
                SS.NewFile();
            }
            UpdateTitle();
            UpdateMenuState();
            _graphics.Focus();
            if(SnapshotFile != null) TakeSnapshotAndExit();
        };
        Closing += OnClosing;
    }

    /// <summary>Set by --snapshot: once the sketch is shown, render the window to this file and exit.</summary>
    public string SnapshotFile;
    public List<Command> SnapshotCommands = new();
    public bool SnapshotLastGroup, SnapshotDemo;
    public List<CamOp> SnapshotCam = new();
    public string SnapshotExportDir;

    /// <summary>--export-dir: save the sketch and export it in every format, then read the files back.</summary>
    static void ExportForTest(string dir)
    {
        Directory.CreateDirectory(dir);
        var log = new List<string>();
        void Try(string what, Action a)
        {
            try { a(); log.Add("ok   " + what); }
            catch(Exception ex) { log.Add("FAIL " + what + ": " + ex.GetType().Name + ": " + ex.Message); }
        }
        string P(string f) => Path.Combine(dir, f);
        Try("save slvs", () => SlvsFile.Save(SS.SK, P("demo.slvs")));
        Try("export view dxf", () => CadIO.ExportView(P("view.dxf")));
        Try("export view dwg", () => CadIO.ExportView(P("view.dwg")));
        Try("export view svg", () => CadIO.ExportView(P("view.svg")));
        Try("export view pdf", () => CadIO.ExportView(P("view.pdf")));
        Try("export wireframe dxf", () => CadIO.ExportWireframe(P("wire.dxf")));
        Try("export mesh stl", () => CadIO.ExportMesh(P("mesh.stl")));
        Try("export mesh obj", () => CadIO.ExportMesh(P("mesh.obj")));
        Try("reload slvs", () => {
            var r = SlvsFile.Load(P("demo.slvs"));
            if(r.LoadError) throw new Exception("load error");
            log.Add($"     groups={r.Sketch.Groups.Count} requests={r.Sketch.Requests.Count} constraints={r.Sketch.Constraints.Count}");
        });
        foreach(string f in new[] { "view.dxf", "view.dwg" }) {
            Try("import " + f, () => {
                SS.NewFile();
                int n = CadIO.Import(P(f));
                log.Add($"     {f}: {n} requests, {SS.SK.Constraints.Count} constraints, dof {SS.SK.GetGroup(SS.SK.ActiveGroup).SolvedDof}");
            });
        }
        foreach(string f in Directory.GetFiles(dir)) log.Add($"     {Path.GetFileName(f)} {new FileInfo(f).Length} bytes");
        File.WriteAllLines(P("log.txt"), log);
    }


    async void TakeSnapshotAndExit()
    {
        await Task.Delay(500);
        if(SnapshotLastGroup) {
            // Activate the last group, as clicking its radio button does.
            SS.SK.RegenerateGroupOrder();
            SS.SK.ActiveGroup = SS.SK.GroupsInOrder[^1].H;
            SS.GW.ShowFaces = true;
            SS.GenerateAll(Sketch.Gen.All);
        }
        if(SnapshotDemo) {
            // Draw a rectangle with the mouse, as a user would, then dimension one side and a circle.
            GraphicsWindow gw = SS.GW;
            void Click(double x, double y)
            {
                gw.MouseMoved(x, y, false, false, false, false, false);
                gw.MouseLeftDown(x, y, false, false);
                gw.MouseLeftUp(x, y, false, false);
            }
            SS.ActivateCommand(Command.Rectangle);
            Click(-150, -90);
            gw.MouseMoved(120, 100, false, false, false, false, false);
            Click(120, 100);
            SS.ActivateCommand(Command.Circle);
            Click(0, 0);
            gw.MouseMoved(50, 0, false, false, false, false, false);
            Click(50, 0);
            gw.ClearSelection();
            gw.MouseMoved(-15, 100, false, false, false, false, false);   // the top side
            gw.MouseLeftDown(-15, 100, false, false);
            gw.MouseLeftUp(-15, 100, false, false);
            SS.ActivateCommand(Command.DistanceDia);
            await Task.Delay(300);
            if(SnapshotCommands.Count > 0) {
                // Type a new value into the dimension's editor, then go on with the commands.
                uint hc = SS.SK.Constraints[^1].H;
                SS.HideEditors();
                gw.EditConstraintDone(hc, "60");
            }
            await Task.Delay(300);
        }
        foreach(Command c in SnapshotCommands) {
            SS.ActivateCommand(c);
            await Task.Delay(300);
        }
        foreach(CamOp op in SnapshotCam) {
            try {
                CamInput input = CamJob.CollectInput();
                CamJob.SetCurrent(CamJob.Generate(CamJob.SettingsFor(op, input), input));
            } catch(Exception ex) {
                Console.Error.WriteLine($"cam {op}: {ex.Message}");
            }
            SS.GW.Invalidate(true);
        }
        await Task.Delay(1500);
        if(SnapshotExportDir != null) ExportForTest(SnapshotExportDir);
        try {
            var size = new PixelSize((int)Bounds.Width, (int)Bounds.Height);
            using var bmp = new RenderTargetBitmap(size, new Vector(96, 96));
            bmp.Render(this);
            bmp.Save(SnapshotFile);
        } catch(Exception ex) {
            Console.Error.WriteLine("snapshot: " + ex);
        }
        _closingConfirmed = true;
        Close();
    }

    // ---- the menu ---------------------------------------------------------------------------
    static string MenuLabel(string label) => I18n.T(label).Replace("_", "__").Replace("&", "_");

    static KeyGesture GestureFor(Accel a)
    {
        if(a.IsEmpty) return null;
        var mods = (a.Ctrl ? KeyModifiers.Control : 0) | (a.Shift ? KeyModifiers.Shift : 0);
        Key key;
        if(a.Fn != 0) key = Key.F1 + (a.Fn - 1);
        else {
            char c = a.Chr;
            if(c >= 'a' && c <= 'z') key = Key.A + (c - 'a');
            else if(c >= '0' && c <= '9') key = Key.D0 + (c - '0');
            else switch(c) {
                case '\t': key = Key.Tab; break;
                case ' ': key = Key.Space; break;
                case '\x1b': key = Key.Escape; break;
                case '\x7f': key = Key.Delete; break;
                case '+': key = Key.OemPlus; break;
                case '-': key = Key.OemMinus; break;
                case '.': key = Key.OemPeriod; break;
                case '>': key = Key.OemPeriod; mods |= KeyModifiers.Shift; break;
                case '`': key = Key.OemTilde; break;
                case '\\': key = Key.OemPipe; break;
                case '[': key = Key.OemOpenBrackets; break;
                case ']': key = Key.OemCloseBrackets; break;
                case ';': key = Key.OemSemicolon; break;
                case '/': key = Key.OemQuestion; break;
                default: return null;
            }
        }
        return new KeyGesture(key, mods);
    }

    Menu BuildMenu()
    {
        var menu = new Menu { Background = new SolidColorBrush(Color.FromRgb(45, 45, 48)) };
        MenuItem lastAtLevel1 = null;
        MenuItem currentTop = null;
        foreach(MenuEntry m in Menus.Main) {
            if(m.Level == 0) {
                currentTop = new MenuItem { Header = MenuLabel(m.Label) };
                currentTop.SubmenuOpened += (_, _) => UpdateMenuState();
                menu.Items.Add(currentTop);
                lastAtLevel1 = null;
                continue;
            }
            ItemsControl parent = m.Level == 2 && lastAtLevel1 != null ? lastAtLevel1 : currentTop;
            if(m.Label == null) {
                parent.Items.Add(new Separator());
                continue;
            }
            var item = new MenuItem { Header = MenuLabel(m.Label), InputGesture = GestureFor(m.Accel) };
            if(m.Kind == MenuKind.Check) item.ToggleType = MenuItemToggleType.CheckBox;
            else if(m.Kind == MenuKind.Radio) item.ToggleType = MenuItemToggleType.Radio;
            Command cmd = m.Cmd;
            if(cmd == Command.OpenRecent) _openRecent = item;
            else if(cmd == Command.GroupRecent) _linkRecent = item;
            else if(cmd == Command.MacroList) _macroList = item;
            else if(cmd != Command.None) item.Click += (_, _) => SS.ActivateCommand(cmd);
            if(cmd != Command.None) _items[cmd] = item;
            parent.Items.Add(item);
            if(m.Level == 1) lastAtLevel1 = item;
        }
        return menu;
    }

    void Check(Command c, bool on)
    {
        if(_items.TryGetValue(c, out MenuItem mi)) mi.IsChecked = on;
    }

    void Enable(Command c, bool on)
    {
        if(_items.TryGetValue(c, out MenuItem mi)) mi.IsEnabled = on;
    }

    public void UpdateMenuState()
    {
        GraphicsWindow gw = SS.GW;
        Check(Command.ShowGrid, gw.ShowSnapGrid);
        Check(Command.DimSolidModel, gw.DimSolidModel);
        Check(Command.PerspectiveProj, false);
        Check(Command.ExplodeSketch, false);
        Check(Command.UnitsMm, SS.ViewUnits == Unit.Mm);
        Check(Command.UnitsMeters, SS.ViewUnits == Unit.Meters);
        Check(Command.UnitsInches, SS.ViewUnits == Unit.Inches);
        Check(Command.UnitsFeetInches, SS.ViewUnits == Unit.FeetInches);
        Check(Command.ShowToolbar, gw.ShowToolbar);
        Check(Command.ShowTextWnd, gw.ShowTextWindow);
        Check(Command.FullScreen, WindowState == WindowState.FullScreen);
        if(SS.SK != null) {
            bool inWp = gw.LockedInWorkplane();
            Check(Command.SelWorkplane, inWp);
            Check(Command.FreeIn3d, !inWp);
        }
        Check(Command.CamShowToolpath, CamJob.ShowToolpath);
        Enable(Command.CamClearToolpath, CamJob.Current != null);
        Enable(Command.CamExportGCode, CamJob.Current != null);
        Enable(Command.ReliefGCode, ReliefJob.MeshSources().Count > 0);
        Enable(Command.Undo, SS.CanUndo);
        Enable(Command.Redo, SS.CanRedo);
        RebuildRecent(_openRecent, f => _ = ConfirmDiscardThen(() => SS.LoadFile(f)));
        RebuildRecent(_linkRecent, f => SS.GW.MenuGroup(Command.GroupLink, f));
        RebuildMacroList();
    }

    /// <summary>The Macro → Run Macro from Library submenu: the .csx files of the macros folder.</summary>
    void RebuildMacroList()
    {
        if(_macroList == null) return;
        _macroList.Items.Clear();
        List<string> macros = Macros.MacroLibrary.List();
        if(macros.Count == 0) {
            _macroList.Items.Add(new MenuItem { Header = "(no macros)", IsEnabled = false });
            return;
        }
        foreach(string f in macros) {
            string file = f;
            var mi = new MenuItem { Header = Path.GetFileNameWithoutExtension(file).Replace("_", "__") };
            mi.Click += (_, _) => MacroEditor.Open(this, file, run: true);
            _macroList.Items.Add(mi);
        }
    }

    void RebuildRecent(MenuItem parent, Action<string> act)
    {
        if(parent == null) return;
        parent.Items.Clear();
        if(SS.RecentFiles.Count == 0) {
            parent.Items.Add(new MenuItem { Header = I18n.T("(no recent files)"), IsEnabled = false });
            return;
        }
        foreach(string f in SS.RecentFiles) {
            string file = f;
            var mi = new MenuItem { Header = file.Replace("_", "__") };
            mi.Click += (_, _) => {
                if(!File.Exists(file)) { SS.Error(string.Format(I18n.T("File '{0}' does not exist."), file)); return; }
                act(file);
                UpdateTitle();
            };
            parent.Items.Add(mi);
        }
    }

    public void UpdateTitle()
    {
        string name = SS.SaveFile != null ? Path.GetFileName(SS.SaveFile) : I18n.T("(new sketch)");
        Title = $"{name}{(SS.Unsaved ? " *" : "")} — SolveSpace";
    }

    void ApplyTextWindowShown()
    {
        bool shown = SS.GW.ShowTextWindow;
        _body.ColumnDefinitions[1].Width = new GridLength(shown ? 4 : 0);
        _body.ColumnDefinitions[2].Width = shown ? new GridLength(TextWindowWidth) : new GridLength(0);
        _text.IsVisible = shown;
    }

    // ---- the keyboard ------------------------------------------------------------------------
    void OnKeyDownTunnel(object sender, KeyEventArgs e)
    {
        if(FocusManager?.GetFocusedElement() is TextBox) return;
        if(_menu.IsOpen) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift), ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        char chr = '\0';
        int fn = 0;
        Key k = e.Key;
        if(k >= Key.A && k <= Key.Z) chr = (char)('a' + (k - Key.A));
        else if(k >= Key.D0 && k <= Key.D9) chr = (char)('0' + (k - Key.D0));
        else if(k >= Key.NumPad0 && k <= Key.NumPad9) chr = (char)('0' + (k - Key.NumPad0));
        else if(k >= Key.F1 && k <= Key.F12) fn = k - Key.F1 + 1;
        else switch(k) {
            case Key.Tab: chr = '\t'; break;
            case Key.Space: chr = ' '; break;
            case Key.Escape: chr = '\x1b'; break;
            case Key.Delete: case Key.Back: chr = '\x7f'; break;
            case Key.OemPlus: case Key.Add: chr = '+'; shift = false; break;
            case Key.OemMinus: case Key.Subtract: chr = '-'; shift = false; break;
            case Key.OemPeriod: case Key.Decimal: chr = shift ? '>' : '.'; shift = false; break;
            case Key.OemTilde: chr = '`'; shift = false; break;
            case Key.OemPipe: case Key.OemBackslash: chr = '\\'; shift = false; break;
            case Key.OemOpenBrackets: chr = '['; shift = false; break;
            case Key.OemCloseBrackets: chr = ']'; shift = false; break;
            case Key.OemSemicolon: chr = ';'; shift = false; break;
            case Key.OemQuestion: case Key.Divide: chr = '/'; shift = false; break;
            default: return;
        }
        foreach(MenuEntry m in Menus.Main) {
            if(m.Cmd == Command.None || m.Accel.IsEmpty) continue;
            Accel a = m.Accel;
            if(a.Chr == chr && a.Fn == fn && a.Shift == shift && a.Ctrl == ctrl) {
                e.Handled = true;
                SS.ActivateCommand(m.Cmd);
                return;
            }
        }
    }

    // ---- the context menu ---------------------------------------------------------------------
    void ShowContextMenu(double x, double y)
    {
        GraphicsWindow gw = SS.GW;
        // What's hovered counts as selected, as in the original.
        if(!gw.Hover.IsEmpty && !gw.IsSelected(gw.Hover)) gw.MakeSelected(gw.Hover);
        gw.GroupSelection();
        var gs = gw.Gs;
        var cm = new ContextMenu();
        void Add(string label, Command c)
        {
            var mi = new MenuItem { Header = MenuLabel(label), InputGesture = GestureFor(Menus.AcceleratorFor(c)) };
            mi.Click += (_, _) => SS.ActivateCommand(c);
            cm.Items.Add(mi);
        }
        if(gs.Constraints == 1 && gs.N == 0) {
            Constraint c = SS.SK.GetConstraintOrNull(gs.Constraint[0]);
            if(c != null && c.HasLabel && c.Type != ConstraintType.Comment) Add("Toggle Reference Dimension", Command.Reference);
            if(c != null && c.Type is ConstraintType.Angle or ConstraintType.EqualAngle) Add("Other Supplementary Angle", Command.OtherAngle);
        }
        if(gs.ConstraintLabels > 0 || gs.Points > 0) Add("Snap to Grid", Command.SnapToGrid);
        if(gs.Entities > 0) Add("Toggle Construction", Command.Construction);
        if(gs.N + gs.Constraints > 0) {
            if(cm.Items.Count > 0) cm.Items.Add(new Separator());
            Add("Cut", Command.Cut);
            Add("Copy", Command.Copy);
        }
        Add("Paste", Command.Paste);
        if(gs.N + gs.Constraints > 0) {
            Add("Delete", Command.Delete);
            cm.Items.Add(new Separator());
            if(gs.Entities > 0) Add("Select Edge Chain", Command.SelectChain);
            Add("Unselect All", Command.UnselectAll);
        }
        cm.Items.Add(new Separator());
        Add("Zoom to Fit", Command.ZoomToFit);
        cm.Closed += (_, _) => gw.Invalidate();
        cm.Open(_graphics);
    }

    // ---- CAM ---------------------------------------------------------------------------------
    async Task RunCam(CamOp op)
    {
        CamInput input = CamJob.CollectInput();
        CamResult r = await CamDialog.Run(this, op, input);
        if(r == null) return;
        CamJob.SetCurrent(r);
        CamJob.ShowToolpath = true;
        SS.GW.Invalidate(true);
        SS.Message(CamJob.Summary(r) + "\n\nUse CAM → Export G-code to save the program.");
    }

    // ---- Image Relief ------------------------------------------------------------------------
    static bool _reliefPrefsLoaded;

    static void LoadReliefPrefs()
    {
        if(_reliefPrefsLoaded) return;
        ReliefPrefs.Load();
        _reliefPrefsLoaded = true;
    }

    /// <summary>Image Relief → Relief from Image: a grayscale image becomes a relief mesh, saved as
    /// an STL file and linked into the sketch as a new group.</summary>
    async Task ReliefFromImage()
    {
        LoadReliefPrefs();
        ReliefSizeSettings prefs = ReliefPrefs.Size;

        // 1. The image.
        IStorageFolder start = null;
        try {
            if(Directory.Exists(prefs.LastDir)) start = await StorageProvider.TryGetFolderFromPathAsync(prefs.LastDir);
        } catch(Exception) { }
        var picked = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Select grayscale image", AllowMultiple = false, SuggestedStartLocation = start,
            FileTypeFilter = new[] { Type("Images", "png", "jpg", "jpeg", "bmp", "gif", "webp"), FilePickerFileTypes.All },
        });
        string image = picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
        if(image == null) return;

        // 2. The dimensions.
        ReliefSize v;
        try {
            v = await ReliefDialog.Run(this, image, prefs);
        } catch(Exception ex) {
            SS.Error("Image Relief: " + ex.Message);
            return;
        }
        if(v == null) return;
        prefs.LastDir = Path.GetDirectoryName(image) ?? "";
        prefs.Height = v.Height; prefs.Base = v.Base; prefs.Invert = v.Invert;
        prefs.Closed = v.Closed; prefs.KeepAspect = v.KeepAspect;
        ReliefPrefs.Save();
        await CreateRelief(image, v);
    }

    /// <summary>The relief of the image, saved as STL and linked into the sketch.</summary>
    async Task CreateRelief(string image, ReliefSize v)
    {
        // 3. The mesh, saved next to the sketch (or the image, while the sketch is unsaved).
        string stl = ReliefJob.StlPathFor(image);
        int triangles;
        Cursor = new Cursor(StandardCursorType.Wait);
        try {
            triangles = await Task.Run(() => ReliefJob.WriteStl(image, v, stl));
        } catch(Exception ex) {
            SS.Error("Image Relief: " + ex.Message);
            return;
        } finally {
            Cursor = Cursor.Default;
        }

        // 4. Linked into the sketch, as File → Link does it.
        ReliefJob.Link(stl);
        SS.ActivateCommand(Command.NearestIso);
        SS.ActivateCommand(Command.ZoomToFit);
        SS.Message($"Relief: {triangles} triangles, {v.Length:0.##} x {v.Width:0.##} x {(v.Closed ? v.Base : 0) + v.Height:0.##} mm.\n\n" +
                   $"The mesh is saved as\n{stl}\nand linked into the sketch as a new group.");
    }

    /// <summary>Image Relief → G-code for Relief: drop-cutter, waterline or roughing toolpaths for a
    /// relief mesh, written as G-code and shown in the model.</summary>
    async Task ReliefGCode()
    {
        LoadReliefPrefs();
        List<ReliefMeshSource> meshes = ReliefJob.MeshSources();
        if(meshes.Count == 0) { SS.Message("The sketch contains no mesh. Make one with Image Relief → Relief from Image."); return; }
        // The selected linked group, or the active one, or the last relief.
        int index = meshes.Count - 1;
        Group ag = SS.SK.GetGroupOrNull(SS.SK.ActiveGroup);
        int act = ag != null && ag.IsLinkedMesh ? meshes.FindIndex(m => ReferenceEquals(m.Mesh, ag.ThisMesh)) : -1;
        if(act >= 0) index = act;
        else {
            int lastRelief = meshes.FindLastIndex(m => !m.Label.StartsWith("Solid model", StringComparison.Ordinal));
            if(lastRelief >= 0) index = lastRelief;
        }

        ReliefGCodeResult r = await ReliefGCodeDialog.Run(this, meshes, index, ReliefPrefs.GCode);
        if(r == null) return;
        if(r.Preview) {
            CamJob.SetCurrent(CamJob.FromProgram(r.Text, r.Origin, r.Stats.Safe, ReliefPrefs.GCode.Feed, CamOp.DropCutter));
            CamJob.ShowToolpath = true;
            SS.GW.Invalidate(true);
        }
        int minutes = (int)Math.Round(r.Stats.Minutes);
        SS.Message(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "G-code saved to:\n{0}\n\nLines: {1}\nPasses: {2}\nCutting length: {3:0} mm\n" +
            "Lowest Z: {4:0.000}   Safe Z: {5:0.000} (work coords)\nEstimated cutting time: {6} h {7:00} min",
            r.File, r.Stats.Lines, r.Stats.Passes, r.Stats.CutLength, r.Stats.ZMin, r.Stats.Safe, minutes / 60, minutes % 60));
    }

    // ---- messages ----------------------------------------------------------------------------
    public void ShowMessage(string title, string message, bool isError)
    {
        var dlg = new Window {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            MaxWidth = 640,
        };
        var ok = new Button { Content = I18n.T("OK"), HorizontalAlignment = HorizontalAlignment.Right, MinWidth = 80, IsDefault = true };
        ok.Click += (_, _) => dlg.Close();
        var text = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 580 };
        var head = new TextBlock {
            Text = isError ? "⚠" : "ⓘ", FontSize = 28, Margin = new Thickness(0, 0, 14, 0),
            Foreground = isError ? Brushes.OrangeRed : Brushes.LightSkyBlue,
        };
        var row = new DockPanel();
        DockPanel.SetDock(head, Dock.Left);
        row.Children.Add(head);
        row.Children.Add(text);
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 16 };
        panel.Children.Add(row);
        panel.Children.Add(ok);
        dlg.Content = panel;
        dlg.KeyDown += (_, e) => { if(e.Key is Key.Escape or Key.Enter) dlg.Close(); };
        if(IsVisible) dlg.ShowDialog(this);
        else dlg.Show();
    }

    enum SaveChoice { Save, Discard, Cancel }

    async Task<SaveChoice> AskSave()
    {
        var dlg = new Window {
            Title = "SolveSpace", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        string name = SS.SaveFile != null ? Path.GetFileName(SS.SaveFile) : I18n.T("(new sketch)");
        var msg = new TextBlock {
            Text = string.Format(I18n.T("Do you want to save the changes you made to the sketch “{0}”?"), name) +
                   "\n\n" + I18n.T("Your changes will be lost if you don't save them."),
            TextWrapping = TextWrapping.Wrap, MaxWidth = 460,
        };
        SaveChoice result = SaveChoice.Cancel;
        Button B(string label, SaveChoice c, bool isDefault = false)
        {
            var b = new Button { Content = I18n.T(label), MinWidth = 90, IsDefault = isDefault };
            b.Click += (_, _) => { result = c; dlg.Close(); };
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(B("Save", SaveChoice.Save, true));
        buttons.Children.Add(B("Don't Save", SaveChoice.Discard));
        buttons.Children.Add(B("Cancel", SaveChoice.Cancel));
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 16 };
        panel.Children.Add(msg);
        panel.Children.Add(buttons);
        dlg.Content = panel;
        await dlg.ShowDialog(this);
        return result;
    }

    /// <summary>Run <paramref name="then"/> once the sketch may be replaced: it's saved, or the user
    /// agreed to lose the changes. False if the user cancelled.</summary>
    async Task<bool> ConfirmDiscardThen(Action then)
    {
        if(!SS.Unsaved) { then(); return true; }
        switch(await AskSave()) {
            case SaveChoice.Save:
                if(!await Save(false)) return false;
                break;
            case SaveChoice.Cancel:
                return false;
        }
        then();
        return true;
    }

    async void OnClosing(object sender, WindowClosingEventArgs e)
    {
        if(_closingConfirmed || !SS.Unsaved) { SS.SaveSettings(); return; }
        e.Cancel = true;
        if(await ConfirmDiscardThen(() => { })) {
            _closingConfirmed = true;
            SS.SaveSettings();
            Close();
        }
    }

    // ---- files -------------------------------------------------------------------------------
    static readonly FilePickerFileType SlvsType = new("SolveSpace models") { Patterns = new[] { "*.slvs" } };
    static FilePickerFileType Type(string name, params string[] exts) => new(name) { Patterns = exts.Select(x => "*." + x).ToArray() };

    async Task<string> PickOpen(string title, params FilePickerFileType[] types)
    {
        var res = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = title, AllowMultiple = false, FileTypeFilter = types,
        });
        return res.Count > 0 ? res[0].TryGetLocalPath() : null;
    }

    async Task<string> PickSave(string title, string defaultExt, params FilePickerFileType[] types)
    {
        string suggested = SS.SaveFile != null ? Path.GetFileNameWithoutExtension(SS.SaveFile) : "untitled";
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = title, DefaultExtension = defaultExt, FileTypeChoices = types, SuggestedFileName = suggested,
            ShowOverwritePrompt = true,
        });
        string path = f?.TryGetLocalPath();
        if(path != null && Path.GetExtension(path).Length == 0) path += "." + defaultExt;
        return path;
    }

    async Task<bool> Save(bool saveAs)
    {
        string file = SS.SaveFile;
        if(saveAs || file == null) {
            file = await PickSave(I18n.T("Save File"), "slvs", SlvsType);
            if(file == null) return false;
        }
        return SS.SaveTo(file);
    }

    /// <summary>The commands that need a dialog or the window: files, export, and the like.</summary>
    public async void ActivateCommand(Command id)
    {
        try {
            await ActivateCommandAsync(id);
        } catch(Exception ex) {
            SS.Error(ex.Message);
        }
        UpdateTitle();
        UpdateMenuState();
        SS.GW.Invalidate(true);
        SS.ScheduleShowTW();
    }

    async Task ActivateCommandAsync(Command id)
    {
        switch(id) {
            case Command.New:
                await ConfirmDiscardThen(SS.NewFile);
                break;
            case Command.Open: {
                if(SS.Unsaved && !await ConfirmDiscardThen(() => { })) break;
                string f = await PickOpen(I18n.T("Open File"), SlvsType, FilePickerFileTypes.All);
                if(f != null) SS.LoadFile(f);
                break;
            }
            case Command.Save: await Save(false); break;
            case Command.SaveAs: await Save(true); break;
            case Command.Exit: Close(); break;

            case Command.ExportImage: {
                string f = await PickSave(I18n.T("Export Image"), "png", Type("PNG image", "png"));
                if(f == null) break;
                using RenderTargetBitmap bmp = _graphics.Snapshot();
                bmp.Save(f);
                break;
            }
            case Command.ExportView: {
                string f = await PickSave(I18n.T("Export 2d View"), "dxf",
                    Type("AutoCAD DXF", "dxf"), Type("AutoCAD DWG", "dwg"), Type("Scalable Vector Graphics", "svg"), Type("PDF", "pdf"));
                if(f == null) break;
                CadIO.ExportView(f);
                break;
            }
            case Command.ExportWireframe: {
                string f = await PickSave(I18n.T("Export 3d Wireframe"), "dxf", Type("AutoCAD DXF", "dxf"), Type("AutoCAD DWG", "dwg"));
                if(f == null) break;
                CadIO.ExportWireframe(f);
                break;
            }
            case Command.ExportMesh: {
                string f = await PickSave(I18n.T("Export Triangle Mesh"), "stl", Type("STL mesh", "stl"), Type("Wavefront OBJ mesh", "obj"));
                if(f == null) break;
                CadIO.ExportMesh(f);
                break;
            }
            case Command.ExportSection:
            case Command.ExportSurfaces:
                SS.Message(I18n.T("This export is not available in this build. Export the 2d view or the triangle mesh instead."));
                break;
            case Command.Import: {
                string f = await PickOpen(I18n.T("Import File"), Type("AutoCAD DXF and DWG", "dxf", "dwg"));
                if(f == null) break;
                int n = CadIO.Import(f);
                if(n == 0) SS.Message(I18n.T("Nothing was imported: the file has no lines, arcs, circles or curves."));
                break;
            }

            case Command.GroupLink: {
                string f = await PickOpen(I18n.T("Link / Assemble"), SlvsType, Type("STL mesh", "stl"));
                if(f == null) break;
                SS.AddToRecent(f);
                SS.GW.MenuGroup(Command.GroupLink, f);
                break;
            }
            case Command.GroupRecent:
                break;
            case Command.Image:
                SS.Message(I18n.T("Images in sketches are not available in this build."));
                break;
            case Command.FullScreen:
                WindowState = WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen;
                break;
            case Command.ShowTextWnd:
                SS.GW.ShowTextWindow = !SS.GW.ShowTextWindow;
                ApplyTextWindowShown();
                SS.SaveSettings();
                break;
            case Command.Locale:
                SS.Message("The interface language is English.");
                break;

            // CAM
            case Command.CamFaceMill: await RunCam(CamOp.FaceMilling); break;
            case Command.CamPocket: await RunCam(CamOp.Pocket); break;
            case Command.CamAdaptive: await RunCam(CamOp.Adaptive); break;
            case Command.CamContour: await RunCam(CamOp.Contour); break;
            case Command.CamDrill: await RunCam(CamOp.Drilling); break;
            case Command.CamEngrave: await RunCam(CamOp.Engraving); break;
            case Command.CamVCarve: await RunCam(CamOp.VCarving); break;
            case Command.CamDropCutter: await RunCam(CamOp.DropCutter); break;
            case Command.CamWaterline: await RunCam(CamOp.Waterline); break;
            case Command.CamShowToolpath:
                CamJob.ShowToolpath = !CamJob.ShowToolpath;
                break;
            case Command.CamClearToolpath:
                CamJob.Clear();
                break;
            case Command.ReliefCreate: await ReliefFromImage(); break;
            case Command.ReliefGCode: await ReliefGCode(); break;

            // Macros
            case Command.MacroEditor:
                MacroEditor.Open(this);
                break;
            case Command.MacroRunFile: {
                IStorageFolder start = await StorageProvider.TryGetFolderFromPathAsync(Macros.MacroLibrary.EnsureFolder());
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
                    Title = "Run Macro File", AllowMultiple = false, SuggestedStartLocation = start,
                    FileTypeFilter = new[] { Type("C# macros", "csx", "cs"), FilePickerFileTypes.All },
                });
                string f = files.Count > 0 ? files[0].TryGetLocalPath() : null;
                if(f != null) MacroEditor.Open(this, f, run: true);
                break;
            }
            case Command.MacroList:
                break;
            // TechDraw
            case Command.TechDrawWindow: TechDrawWindow.Open(this); break;
            case Command.TechDrawNewPage: TechDrawWindow.Open(this).CommandNewPage(); break;
            case Command.TechDrawView: TechDrawWindow.Open(this).CommandInsertView(); break;
            case Command.TechDrawProjGroup: TechDrawWindow.Open(this).CommandInsertProjGroup(); break;
            case Command.TechDrawExport: TechDrawWindow.Open(this).CommandExport(); break;
            case Command.MacroFolder:
                MacroEditor.OpenFolder(Macros.MacroLibrary.EnsureFolder());
                break;
            case Command.CamExportGCode: {
                CamResult r = CamJob.Current;
                if(r == null) { SS.Error("There is no toolpath to export. Generate one from the CAM menu first."); break; }
                string f = await PickSave("Export G-code", "nc", Type("G-code", "nc", "ngc", "gcode", "tap"));
                if(f == null) break;
                CamJob.WriteGCode(r, f);
                break;
            }
        }
    }
}
