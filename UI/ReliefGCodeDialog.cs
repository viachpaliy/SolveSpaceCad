using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Vector = SolveSpace.Geometry.Vector;
using SolveSpace.Surfaces;
using SolveSpaceCad.Relief;

namespace SolveSpaceCad.UI;

/// <summary>A mesh that G-code can be made for: a linked relief, or the solid of the active group.</summary>
public sealed record ReliefMeshSource(string Label, SMesh Mesh, string Title);

/// <summary>What "G-code for Relief" made: the program, written to File, and its statistics.</summary>
public sealed record ReliefGCodeResult(string Text, ReliefStats Stats, Vector Origin, string File, bool Preview, string Title);

/// <summary>
/// The settings of the relief G-code (GCodeDialog of the FreeCAD workbench): work zero, tool,
/// toolpath, speeds and feeds, and the output file. Generate computes the toolpath on a worker
/// thread and writes the file.
/// </summary>
public sealed class ReliefGCodeDialog : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly IReadOnlyList<ReliefMeshSource> _meshes;
    Stock _stock;

    readonly ComboBox _mesh;
    readonly TextBlock _stockLabel = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
    readonly RadioButton[] _zero = new RadioButton[9];
    readonly (string x, string y)[] _zeroKeys = new (string, string)[9];
    ComboBox _zeroZ, _tool, _strategy, _dir;
    NumericUpDown _offX, _offY, _offZ, _diam, _corner, _angle, _len, _toolNo;
    NumericUpDown _stepover, _sampling, _stepdown, _allow, _minZ, _safe, _tol;
    NumericUpDown _rpm, _feed, _plunge, _approach, _dwell;
    CheckBox _minZAuto, _toolChange, _home;
    readonly TextBlock _stepoverPct = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 440, Foreground = Brushes.Gray };
    readonly TextBox _file = new() { MinWidth = 320 };
    readonly CheckBox _preview = new() { Content = "Show toolpath in 3D view" };
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 480 };
    readonly Button _generate = new() { Content = "Generate", MinWidth = 100, IsDefault = true };
    bool _busy;

    public ReliefGCodeResult Result { get; private set; }

    static readonly (string key, string text)[] ZeroZ = { ("top", "Top of stock (highest point)"), ("bottom", "Bottom of stock (table)") };
    static readonly (string key, string text)[] Dirs = { ("cw", "Clockwise (M3)"), ("ccw", "Counter-clockwise (M4)") };

    ReliefGCodeDialog(IReadOnlyList<ReliefMeshSource> meshes, int selected, ReliefGCodeSettings d)
    {
        _meshes = meshes;
        Title = "Image Relief - G-code generation";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        var root = new StackPanel { Margin = new Thickness(18), Spacing = 10 };

        // The source mesh.
        var top = NewForm();
        _mesh = new ComboBox { ItemsSource = meshes.Select(m => m.Label).ToList(), SelectedIndex = selected, MinWidth = 320 };
        Row(top, "Relief mesh:", _mesh);
        Row(top, "Stock (bounding box):", _stockLabel);
        root.Children.Add(top);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Work zero", Content = TabZero(d) });
        tabs.Items.Add(new TabItem { Header = "Tool", Content = TabTool(d) });
        tabs.Items.Add(new TabItem { Header = "Toolpath", Content = TabPath(d) });
        tabs.Items.Add(new TabItem { Header = "Speeds & feeds", Content = TabFeeds(d) });
        foreach(TabItem ti in tabs.Items.Cast<TabItem>()) ti.FontSize = 14;
        root.Children.Add(tabs);

        // The output.
        var output = NewForm();
        _file.Text = d.File;
        var browse = new Button { Content = "Browse..." };
        browse.Click += async (_, _) => await Browse();
        var fileRow = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        browse.Margin = new Thickness(6, 0, 0, 0);
        fileRow.Children.Add(browse);
        fileRow.Children.Add(_file);
        Row(output, "G-code file:", fileRow);
        _preview.IsChecked = d.Preview;
        Row(output, null, _preview);
        root.Children.Add(Group("Output", output));

        root.Children.Add(_status);
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        cancel.Click += (_, _) => { if(!_busy) Close(); };
        _generate.Click += async (_, _) => await AcceptAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_generate);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        KeyDown += (_, e) => { if(e.Key == Key.Escape && !_busy) Close(); };
        Closing += (_, e) => { if(_busy) e.Cancel = true; };

        _mesh.SelectionChanged += (_, _) => MeshChanged(false, true);
        MeshChanged(true, d.MinZAuto);
    }

    /// <summary>Show the dialog; what it made, or null if cancelled.</summary>
    public static async Task<ReliefGCodeResult> Run(Window owner, IReadOnlyList<ReliefMeshSource> meshes, int selected,
                                                    ReliefGCodeSettings defaults)
    {
        var dlg = new ReliefGCodeDialog(meshes, selected, defaults);
        await dlg.ShowDialog(owner);
        return dlg.Result;
    }

    // ---- tabs -------------------------------------------------------------------------------------
    Control TabZero(ReliefGCodeSettings d)
    {
        var v = new StackPanel { Spacing = 10, Margin = new Thickness(10) };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto") };
        var names = new Dictionary<(string, string), string> {
            [("left", "back")] = "Back left", [("center", "back")] = "Back", [("right", "back")] = "Back right",
            [("left", "center")] = "Left", [("center", "center")] = "Center", [("right", "center")] = "Right",
            [("left", "front")] = "Front left", [("center", "front")] = "Front", [("right", "front")] = "Front right",
        };
        int k = 0;
        string[] ys = { "back", "center", "front" }, xs = { "left", "center", "right" };
        for(int r = 0; r < 3; r++) {
            for(int c = 0; c < 3; c++) {
                var key = (xs[c], ys[r]);
                var rb = new RadioButton { Content = names[key], GroupName = "relief-zero", IsChecked = key == (d.ZeroX, d.ZeroY), Margin = new Thickness(0, 2, 16, 2) };
                Grid.SetRow(rb, r); Grid.SetColumn(rb, c);
                grid.Children.Add(rb);
                _zero[k] = rb; _zeroKeys[k] = key; k++;
            }
        }
        if(!_zero.Any(z => z.IsChecked == true)) _zero[6].IsChecked = true;
        var note = new TextBlock { Text = "+Y is back, +X is right", Foreground = Brushes.Gray };
        Grid.SetRow(note, 3); Grid.SetColumnSpan(note, 3);
        grid.Children.Add(note);
        v.Children.Add(Group("XY zero position (top view of the stock)", grid));

        var f = NewForm();
        _zeroZ = Combo(ZeroZ, d.ZeroZ);
        Row(f, "Z zero:", _zeroZ);
        _offX = Spin(d.OffX, -100000); _offY = Spin(d.OffY, -100000); _offZ = Spin(d.OffZ, -100000);
        Row(f, "Additional offset X (mm):", _offX);
        Row(f, "Additional offset Y (mm):", _offY);
        Row(f, "Additional offset Z (mm):", _offZ);
        v.Children.Add(f);
        return v;
    }

    Control TabTool(ReliefGCodeSettings d)
    {
        var f = NewForm(10);
        _tool = Combo(ReliefCam.ToolTypes, d.ToolType);
        Row(f, "Cutter type:", _tool);
        _diam = Spin(d.Diameter, 0.01, 100);
        Row(f, "Diameter (mm):", _diam);
        _corner = Spin(d.CornerRadius, 0.0, 50);
        Row(f, "Corner radius (mm):", _corner);
        _angle = Spin(d.Angle, 1.0, 179.0, 1, 1.0);
        Row(f, "V angle, included (°):", _angle);
        _len = Spin(d.Length, 0.1, 500);
        ToolTip.SetTip(_len, "Cutting (flute) length - must exceed the relief depth");
        Row(f, "Cutting length (mm):", _len);
        _toolNo = Spin(d.ToolNumber, 0, 999, 0, 1);
        Row(f, "Tool number:", _toolNo);
        _tool.SelectionChanged += (_, _) => ToolChanged();
        ToolChanged();
        return f;
    }

    Control TabPath(ReliefGCodeSettings d)
    {
        var f = NewForm(10);
        _strategy = Combo(ReliefCam.Strategies, d.Strategy);
        Row(f, "Strategy:", _strategy);
        _stepover = Spin(d.Stepover, 0.001, 100);
        var so = new StackPanel { Orientation = Orientation.Horizontal };
        so.Children.Add(_stepover);
        so.Children.Add(_stepoverPct);
        Row(f, "Stepover (mm):", so);
        _sampling = Spin(d.Sampling, 0.01, 50);
        ToolTip.SetTip(_sampling, "Distance between drop-cutter points along a pass");
        Row(f, "Sampling step (mm):", _sampling);
        _stepdown = Spin(d.StepDown, 0.01, 100);
        Row(f, "Step-down, roughing / waterline (mm):", _stepdown);
        _allow = Spin(d.Allowance, 0.0, 20);
        Row(f, "Stock to leave, roughing (mm):", _allow);
        _minZ = Spin(d.MinZ, -100000);
        ToolTip.SetTip(_minZ, "Lowest cutting depth, in model coordinates");
        _minZAuto = new CheckBox { Content = "Auto (lowest relief point)", IsChecked = d.MinZAuto, Margin = new Thickness(8, 0, 0, 0) };
        var mz = new StackPanel { Orientation = Orientation.Horizontal };
        mz.Children.Add(_minZ);
        mz.Children.Add(_minZAuto);
        Row(f, "Final depth, model Z (mm):", mz);
        _safe = Spin(d.SafeHeight, 0.1, 1000);
        Row(f, "Safe height above stock (mm):", _safe);
        _tol = Spin(d.Tolerance, 0.0, 1, 4, 0.001);
        ToolTip.SetTip(_tol, "Collinear points within this deviation are removed");
        Row(f, "Path tolerance (mm):", _tol);
        Row(f, null, _hint);

        _strategy.SelectionChanged += (_, _) => StrategyChanged();
        _stepover.ValueChanged += (_, _) => UpdateStepoverLabel();
        _diam.ValueChanged += (_, _) => UpdateStepoverLabel();
        _minZAuto.IsCheckedChanged += (_, _) => MinZAutoToggled();
        StrategyChanged();
        UpdateStepoverLabel();
        return f;
    }

    Control TabFeeds(ReliefGCodeSettings d)
    {
        var f = NewForm(10);
        _rpm = Spin(d.Rpm, 0, 100000, 0, 100);
        Row(f, "Spindle speed (rpm):", _rpm);
        _dir = Combo(Dirs, d.Ccw ? "ccw" : "cw");
        Row(f, "Spindle direction:", _dir);
        _feed = Spin(d.Feed, 1, 100000, 0, 50);
        Row(f, "Feed rate, XY / cutting (mm/min):", _feed);
        _plunge = Spin(d.Plunge, 1, 100000, 0, 50);
        Row(f, "Plunge rate, Z (mm/min):", _plunge);
        _approach = Spin(d.Approach, 0.0, 100);
        ToolTip.SetTip(_approach, "Rapid down to this distance above the cut, then plunge");
        Row(f, "Plunge start above cut (mm):", _approach);
        _dwell = Spin(d.Dwell, 0.0, 60, 1, 0.5);
        Row(f, "Dwell after spindle start (s):", _dwell);
        _toolChange = new CheckBox { Content = "Output tool change (Tn M6)", IsChecked = d.ToolChange };
        Row(f, null, _toolChange);
        _home = new CheckBox { Content = "Return to X0 Y0 at the end", IsChecked = d.ReturnHome };
        Row(f, null, _home);
        return f;
    }

    // ---- building blocks ------------------------------------------------------------------------
    static NumericUpDown Spin(double value, double minimum = 0.0, double maximum = 100000.0, int decimals = 3,
                              double step = 0.1)
    {
        string fmt = decimals == 0 ? "0" : "0." + new string('#', decimals);
        return new NumericUpDown {
            Minimum = (decimal)minimum, Maximum = (decimal)maximum, Increment = (decimal)step,
            FormatString = fmt,
            Value = (decimal)Math.Round(Math.Clamp(value, minimum, maximum), decimals), MinWidth = 170,
        };
    }

    static double V(NumericUpDown n) => (double)(n.Value ?? 0);

    static ComboBox Combo((string key, string text)[] items, string current)
    {
        int i = Math.Max(0, Array.FindIndex(items, it => it.key == current));
        return new ComboBox { ItemsSource = items.Select(it => it.text).ToList(), SelectedIndex = i, MinWidth = 240 };
    }

    static string KeyOf((string key, string text)[] items, ComboBox cb) => items[Math.Max(0, cb.SelectedIndex)].key;

    static Grid NewForm(double margin = 0) =>
        new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(margin) };

    static void Row(Grid g, string label, Control field)
    {
        int r = g.RowDefinitions.Count;
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if(label != null) {
            var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 14, 3) };
            Grid.SetRow(l, r);
            g.Children.Add(l);
            Grid.SetColumn(field, 1);
        } else {
            Grid.SetColumnSpan(field, 2);
        }
        field.Margin = new Thickness(field.Margin.Left, 2, field.Margin.Right, 2);
        field.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(field, r);
        g.Children.Add(field);
    }

    static Control Group(string title, Control content)
    {
        var sp = new StackPanel { Spacing = 4 };
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        sp.Children.Add(content);
        return new Border {
            Child = sp, BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(8),
        };
    }

    // ---- logic -------------------------------------------------------------------------------------
    void ToolChanged()
    {
        string t = KeyOf(ReliefCam.ToolTypes, _tool);
        _corner.IsEnabled = t == "bull";
        _angle.IsEnabled = t == "vbit";
    }

    void StrategyChanged()
    {
        string s = KeyOf(ReliefCam.Strategies, _strategy);
        _stepdown.IsEnabled = s is "waterline" or "rough" or "rough_finish";
        _allow.IsEnabled = s is "rough" or "rough_finish";
        _stepover.IsEnabled = s != "waterline";
        _hint.Text = s switch {
            "raster_x" => "Finishing: zig-zag passes along X, cutter follows the surface.",
            "raster_y" => "Finishing: zig-zag passes along Y, cutter follows the surface.",
            "raster_xy" => "Finishing: X passes, then Y passes - best surface quality, double time.",
            "waterline" => "Contours at constant Z levels (step-down). Good for steep walls.",
            "rough" => "Removes material layer by layer (step-down), leaving 'stock to leave'.",
            "rough_finish" => "Roughing layers followed by a finishing raster along X with the same tool.",
            _ => "",
        };
    }

    void UpdateStepoverLabel()
    {
        double d = V(_diam);
        _stepoverPct.Text = d > 0 ? string.Format(Inv, "{0:0} % of D", 100.0 * V(_stepover) / d) : "";
    }

    void MinZAutoToggled()
    {
        bool on = _minZAuto.IsChecked == true;
        _minZ.IsEnabled = !on;
        if(on && _stock != null) _minZ.Value = (decimal)Math.Round(_stock.SurfMin, 3);
    }

    void MeshChanged(bool first, bool autoMinZ)
    {
        int i = Math.Max(0, _mesh.SelectedIndex);
        _stock = ReliefCam.StockInfo(_meshes[i].Mesh);
        Stock s = _stock;
        _stockLabel.Text = string.Format(Inv, "X {0:0.00}..{1:0.00}   Y {2:0.00}..{3:0.00}   Z {4:0.00}..{5:0.00}   (relief from Z {6:0.00})",
            s.XMin, s.XMax, s.YMin, s.YMax, s.ZMin, s.ZMax, s.SurfMin);
        if(first) _minZAuto.IsChecked = autoMinZ;
        MinZAutoToggled();
    }

    async Task Browse()
    {
        string start = _file.Text?.Trim();
        IStorageFolder folder = null;
        try {
            string dir = !string.IsNullOrEmpty(start) ? Path.GetDirectoryName(start) : null;
            if(!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) folder = await StorageProvider.TryGetFolderFromPathAsync(dir);
        } catch(Exception) { }
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
            Title = "Save G-code", DefaultExtension = "nc", ShowOverwritePrompt = true, SuggestedStartLocation = folder,
            SuggestedFileName = !string.IsNullOrEmpty(start) ? Path.GetFileName(start) : _meshes[Math.Max(0, _mesh.SelectedIndex)].Title + ".nc",
            FileTypeChoices = new[] {
                new FilePickerFileType("G-code") { Patterns = new[] { "*.nc", "*.gcode", "*.ngc", "*.tap", "*.cnc" } },
                FilePickerFileTypes.All,
            },
        });
        string path = f?.TryGetLocalPath();
        if(path == null) return;
        if(Path.GetExtension(path).Length == 0) path += ".nc";
        _file.Text = path;
    }

    ReliefGCodeSettings Values()
    {
        int z = Math.Max(0, Array.FindIndex(_zero, r => r.IsChecked == true));
        return new ReliefGCodeSettings {
            ZeroX = _zeroKeys[z].x, ZeroY = _zeroKeys[z].y, ZeroZ = KeyOf(ZeroZ, _zeroZ),
            OffX = V(_offX), OffY = V(_offY), OffZ = V(_offZ),
            ToolType = KeyOf(ReliefCam.ToolTypes, _tool), Diameter = V(_diam), CornerRadius = V(_corner),
            Angle = V(_angle), Length = V(_len), ToolNumber = (int)V(_toolNo),
            Strategy = KeyOf(ReliefCam.Strategies, _strategy), Stepover = V(_stepover), Sampling = V(_sampling),
            StepDown = V(_stepdown), Allowance = V(_allow), MinZ = V(_minZ), MinZAuto = _minZAuto.IsChecked == true,
            SafeHeight = V(_safe), Tolerance = V(_tol),
            Rpm = (int)V(_rpm), Ccw = KeyOf(Dirs, _dir) == "ccw", Feed = V(_feed), Plunge = V(_plunge),
            Approach = V(_approach), Dwell = V(_dwell), ToolChange = _toolChange.IsChecked == true,
            ReturnHome = _home.IsChecked == true,
            File = _file.Text?.Trim() ?? "", Preview = _preview.IsChecked == true,
        };
    }

    async Task AcceptAsync()
    {
        if(_busy) return;
        if(string.IsNullOrWhiteSpace(_file.Text)) {
            await Browse();
            if(string.IsNullOrWhiteSpace(_file.Text)) return;
        }
        ReliefGCodeSettings v = Values();
        Stock s = _stock;
        double depth = s.ZMax - Math.Min(v.MinZ, s.ZMax);
        if(v.Length < depth) {
            bool go = await Ask(string.Format(Inv,
                "Cutting length ({0:0.00} mm) is shorter than the machining depth ({1:0.00} mm). " +
                "The tool holder may collide.\nContinue anyway?", v.Length, depth));
            if(!go) return;
        }
        if(v.Stepover > v.Diameter && v.Strategy != "waterline") {
            await Tell("Stepover must not exceed the tool diameter.");
            return;
        }
        ReliefPrefs.GCode = v.Clone();
        ReliefPrefs.Save();

        ReliefMeshSource src = _meshes[Math.Max(0, _mesh.SelectedIndex)];
        _busy = true;
        _generate.IsEnabled = false;
        _status.Foreground = Brushes.LightSkyBlue;
        void Progress(string msg) => Dispatcher.UIThread.Post(() => _status.Text = msg);
        try {
            Result = await Task.Run(() => {
                var (passes, stock) = ReliefCam.ComputeToolpaths(src.Mesh, v, Progress);
                Vector origin = ReliefCam.WorkOrigin(stock, v);
                Progress("Writing G-code...");
                var (text, stats) = ReliefCam.ToGCode(passes, stock, v, origin, src.Title);
                File.WriteAllText(v.File, text);
                return new ReliefGCodeResult(text, stats, origin, v.File, v.Preview, src.Title);
            });
            _busy = false;
            Close();
        } catch(Exception ex) {
            _status.Foreground = Brushes.OrangeRed;
            _status.Text = ex.Message;
        } finally {
            _busy = false;
            _generate.IsEnabled = true;
        }
    }

    // ---- small message boxes -------------------------------------------------------------------
    async Task<bool> Ask(string message)
    {
        bool yes = false;
        var dlg = Box(message, out StackPanel buttons);
        var by = new Button { Content = "Yes", MinWidth = 80 };
        var bn = new Button { Content = "No", MinWidth = 80, IsDefault = true };
        by.Click += (_, _) => { yes = true; dlg.Close(); };
        bn.Click += (_, _) => dlg.Close();
        buttons.Children.Add(by);
        buttons.Children.Add(bn);
        await dlg.ShowDialog(this);
        return yes;
    }

    async Task Tell(string message)
    {
        var dlg = Box(message, out StackPanel buttons);
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        ok.Click += (_, _) => dlg.Close();
        buttons.Children.Add(ok);
        await dlg.ShowDialog(this);
    }

    static Window Box(string message, out StackPanel buttons)
    {
        var dlg = new Window {
            Title = "Image Relief", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 16 };
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 });
        panel.Children.Add(buttons);
        dlg.Content = panel;
        return dlg;
    }
}
