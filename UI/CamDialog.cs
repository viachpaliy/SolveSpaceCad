using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SolveSpace.CAM;
using SolveSpaceCad.Cam;

namespace SolveSpaceCad.UI;

/// <summary>
/// The settings of a CAM operation: tool, heights, feeds and the operation's options. Generate
/// builds the toolpath on a worker thread and closes the dialog with the result.
/// </summary>
public sealed class CamDialog : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    readonly CamSettings _s;
    readonly CamInput _input;
    readonly Grid _grid = new() { ColumnDefinitions = new ColumnDefinitions("Auto,160"), Margin = new Thickness(0, 4) };
    readonly List<Func<bool>> _apply = new();
    readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Foreground = Brushes.OrangeRed };
    readonly Button _generate = new() { Content = "Generate", MinWidth = 100, IsDefault = true };
    readonly List<Control> _vAngleRow = new();
    int _row;
    bool _busy;

    public CamResult Result { get; private set; }

    CamDialog(CamSettings s, CamInput input)
    {
        _s = s;
        _input = input;
        Title = "CAM: " + CamSettings.Title(s.Op);
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        BuildFields();

        var info = new TextBlock { Text = InputDescription(), TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Opacity = 0.8 };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        cancel.Click += (_, _) => Close();
        _generate.Click += async (_, _) => await GenerateAsync();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_generate);
        buttons.Children.Add(cancel);

        // The fields scroll on a small screen; the buttons stay in view.
        var bottom = new StackPanel { Spacing = 10, Margin = new Thickness(18, 8, 18, 18) };
        bottom.Children.Add(_status);
        bottom.Children.Add(buttons);
        var fields = new StackPanel { Margin = new Thickness(18, 18, 18, 0), Spacing = 10 };
        fields.Children.Add(info);
        fields.Children.Add(_grid);
        var root = new DockPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer { Content = fields, MaxHeight = 600 });
        Content = root;
        KeyDown += (_, e) => { if(e.Key == Key.Escape && !_busy) Close(); };
    }

    /// <summary>Show the settings of <paramref name="op"/>; the generated toolpath, or null if cancelled.</summary>
    public static async Task<CamResult> Run(Window owner, CamOp op, CamInput input)
    {
        var dlg = new CamDialog(CamJob.SettingsFor(op, input), input);
        await dlg.ShowDialog(owner);
        return dlg.Result;
    }

    string InputDescription()
    {
        var lines = new List<string>();
        if(_s.Is3d) {
            lines.Add(_input.HasModel
                ? string.Format(Inv, "Machining the solid of the active group: {0} triangles, Z {1:0.###} to {2:0.###}.",
                    _input.Triangles.Count, _input.ModelZMin, _input.ModelZMax)
                : "The active group has no solid model.");
        } else {
            lines.Add(_input.Curves.L.Count == 0
                ? "There are no curves to machine."
                : string.Format(Inv, "Machining {0} curves from {1}.", _input.Curves.L.Count,
                    _input.FromSelection ? "the selection" : "the sketch of the active group"));
            if(_s.Op == CamOp.Drilling) lines.Add("Every full circle is drilled at its center.");
        }
        lines.Add(_input.WorkplaneName != null
            ? $"Machine axes: workplane {_input.WorkplaneName} (Z along its normal, 0 on the plane)."
            : "Machine axes: the model's X, Y and Z.");
        return string.Join("\n", lines);
    }

    // ---- fields ----------------------------------------------------------------------------------
    void BuildFields()
    {
        CamSettings s = _s;
        bool drilling = s.Op == CamOp.Drilling;

        Header("Tool");
        if(!drilling && s.Op != CamOp.VCarving) {
            Choice("Shape", new[] { "Flat end mill", "Ball end mill", "V-bit" }, (int)s.Tool, i => {
                s.Tool = (ToolShape)i;
                foreach(Control c in _vAngleRow) c.IsVisible = s.Tool == ToolShape.VBit;
            });
        }
        Num("Diameter (mm)", () => s.ToolDiameter, v => s.ToolDiameter = v);
        if(!drilling) {
            int before = _grid.Children.Count;
            Num("V-bit angle (°)", () => s.VAngle, v => s.VAngle = v);
            for(int i = before; i < _grid.Children.Count; i++) {
                _grid.Children[i].IsVisible = s.Tool == ToolShape.VBit;
                _vAngleRow.Add(_grid.Children[i]);
            }
        }
        if(s.Is3d) Num("Flute length (mm)", () => s.ToolLength, v => s.ToolLength = v);

        Header("Heights (Z, mm)");
        Num("Top", () => s.Top, v => s.Top = v);
        Num(s.Op is CamOp.Engraving or CamOp.VCarving ? "Bottom (deepest)" : "Bottom", () => s.Bottom, v => s.Bottom = v);
        if(!drilling && s.Op != CamOp.DropCutter) Num("Step down (0 = one pass)", () => s.StepDown, v => s.StepDown = v);
        Num("Safe height", () => s.SafeHeight, v => s.SafeHeight = v);

        Header("Feeds and speeds");
        Num("Feed (mm/min)", () => s.Feed, v => s.Feed = v);
        if(!drilling) Num("Plunge feed (mm/min)", () => s.PlungeFeed, v => s.PlungeFeed = v);
        Num("Spindle speed (rpm)", () => s.SpindleSpeed, v => s.SpindleSpeed = v);

        Header("Operation");
        switch(s.Op) {
            case CamOp.FaceMilling:
                Num("Stepover (mm)", () => s.Stepover, v => s.Stepover = v);
                Num("Angle (°)", () => s.Angle, v => s.Angle = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
            case CamOp.Pocket:
                Choice("Pattern", new[] { "Offset rings", "Zigzag" }, s.Zigzag ? 1 : 0, i => s.Zigzag = i == 1);
                Num("Stepover (mm)", () => s.Stepover, v => s.Stepover = v);
                Num("Zigzag angle (°)", () => s.Angle, v => s.Angle = v);
                Num("Allowance (mm)", () => s.Allowance, v => s.Allowance = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
            case CamOp.Adaptive:
                Num("Width of cut (mm)", () => s.Stepover, v => s.Stepover = v);
                Num("Allowance (mm)", () => s.Allowance, v => s.Allowance = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
            case CamOp.Contour:
                Choice("Side", new[] { "Outside", "Inside" }, s.OutsideOfShape ? 0 : 1,
                    i => s.OutsideOfShape = i == 0);
                Num("Allowance (mm)", () => s.Allowance, v => s.Allowance = v);
                Num("Tabs", () => s.TabCount, v => s.TabCount = (int)Math.Round(v));
                Num("Tab height (mm)", () => s.TabHeight, v => s.TabHeight = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
            case CamOp.Drilling: {
                var cycles = new[] {
                    (DrillCycle.Drill, "Drill (G81)"), (DrillCycle.Dwell, "Drill with dwell (G82)"),
                    (DrillCycle.Peck, "Peck (G83)"), (DrillCycle.ChipBreak, "Chip break (G73)"),
                    (DrillCycle.Bore, "Bore (G85)"),
                };
                int sel = Math.Max(0, Array.FindIndex(cycles, c => c.Item1 == s.Cycle));
                Choice("Cycle", cycles.Select(c => c.Item2).ToArray(), sel, i => s.Cycle = cycles[i].Item1);
                Num("Peck depth (mm)", () => s.PeckDepth, v => s.PeckDepth = v);
                break;
            }
            case CamOp.Engraving:
                Note("The tool tip follows the curves.");
                break;
            case CamOp.VCarving:
                Num("Flat bottom stepover (mm)", () => s.Stepover, v => s.Stepover = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
            case CamOp.DropCutter:
                Num("Stepover (mm)", () => s.Stepover, v => s.Stepover = v);
                Num("Raster angle (°)", () => s.Angle, v => s.Angle = v);
                Num("Sampling (mm)", () => s.Sampling, v => s.Sampling = v);
                break;
            case CamOp.Waterline:
                Num("Sampling (mm)", () => s.Sampling, v => s.Sampling = v);
                Check("Climb milling", s.Climb, v => s.Climb = v);
                break;
        }
    }

    void AddRow(Control label, Control field)
    {
        _grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        if(label != null) {
            Grid.SetRow(label, _row); Grid.SetColumn(label, 0);
            _grid.Children.Add(label);
        }
        if(field != null) {
            Grid.SetRow(field, _row); Grid.SetColumn(field, 1);
            _grid.Children.Add(field);
        }
        _row++;
    }

    static TextBlock Label(string text) => new() {
        Text = text, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 14, 3),
    };

    void Header(string text)
    {
        var t = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, _row == 0 ? 0 : 10, 0, 2) };
        Grid.SetColumnSpan(t, 2);
        AddRow(t, null);
    }

    void Note(string text)
    {
        var t = new TextBlock { Text = text, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
        Grid.SetColumnSpan(t, 2);
        AddRow(t, null);
    }

    void Num(string label, Func<double> get, Action<double> set)
    {
        var box = new TextBox { Text = get().ToString("0.####", Inv), Margin = new Thickness(0, 2) };
        _apply.Add(() => {
            if(double.TryParse(box.Text?.Trim(), NumberStyles.Float, Inv, out double v) && double.IsFinite(v)) {
                set(v);
                box.ClearValue(TextBox.BorderBrushProperty);
                return true;
            }
            box.BorderBrush = Brushes.OrangeRed;
            return false;
        });
        AddRow(Label(label), box);
    }

    void Choice(string label, string[] items, int selected, Action<int> set)
    {
        var cb = new ComboBox { ItemsSource = items, SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 2) };
        cb.SelectionChanged += (_, _) => { if(cb.SelectedIndex >= 0) set(cb.SelectedIndex); };
        AddRow(Label(label), cb);
    }

    void Check(string label, bool value, Action<bool> set)
    {
        var c = new CheckBox { Content = label, IsChecked = value };
        c.IsCheckedChanged += (_, _) => set(c.IsChecked == true);
        Grid.SetColumnSpan(c, 2);
        AddRow(c, null);
    }

    // ---- generation ---------------------------------------------------------------------------
    async Task GenerateAsync()
    {
        if(_busy) return;
        bool ok = true;
        foreach(var a in _apply) ok &= a();
        if(!ok) { _status.Text = "Enter a number in each highlighted field."; return; }
        CamJob.Remember(_s);

        _busy = true;
        _generate.IsEnabled = false;
        _status.Foreground = Brushes.LightSkyBlue;
        _status.Text = "Generating the toolpath…";
        try {
            CamSettings s = _s.Clone();
            Result = await Task.Run(() => CamJob.Generate(s, _input));
            Close();
        } catch(Exception ex) {
            _status.Foreground = Brushes.OrangeRed;
            _status.Text = ex.Message;
        } finally {
            _busy = false;
            _generate.IsEnabled = true;
        }
    }
}
