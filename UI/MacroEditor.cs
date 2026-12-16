using System.Reflection;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.CodeCompletion;
using AvaloniaEdit.Document;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Indentation.CSharp;
using AvaloniaEdit.Search;
using SolveSpaceCad.Macros;

namespace SolveSpaceCad.UI;

/// <summary>
/// The macro editor: a C# editor (highlighting, line numbers, search, Ctrl+Space completion of
/// the macro API) with the output of the runs below it. Click an error to go to its line.
/// One editor is open at a time, beside the main window.
/// </summary>
public sealed class MacroEditor : Window
{
    static MacroEditor _open;

    readonly TextEditor _editor;
    readonly ListBox _output = new() { FontFamily = MonoFont, FontSize = 12, Background = new SolidColorBrush(Color.Parse("#181818")) };
    readonly TextBlock _status = new() { Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _caret = new() { Opacity = 0.8, VerticalAlignment = VerticalAlignment.Center };
    readonly Button _run = ToolButton("▶ Run", "Run the macro (F5)");
    readonly Button _stop = ToolButton("■ Stop", "Stop the macro (Shift+F5). A macro is stopped at its next call of the macro API or await Yield().");
    CompletionWindow _completion;
    CancellationTokenSource _cts;
    string _file;
    bool _dirty, _closingConfirmed;

    static readonly FontFamily MonoFont = new("Cascadia Mono, Consolas, Courier New, monospace");
    static readonly FilePickerFileType CsxType = new("C# macros") { Patterns = new[] { "*.csx", "*.cs" } };
    const int MaxOutputLines = 5000;

    public bool IsRunning => _cts != null;

    /// <summary>Show the editor (opening <paramref name="file"/> in it if given), and run the macro
    /// if <paramref name="run"/>.</summary>
    public static async void Open(Window owner, string file = null, bool run = false)
    {
        if(_open == null) {
            _open = new MacroEditor();
            _open.Closed += (_, _) => _open = null;
            _open.Show(owner);
        } else {
            _open.Activate();
        }
        if(file != null && !string.Equals(file, _open._file, StringComparison.OrdinalIgnoreCase)) {
            if(_open.IsRunning || !await _open.ConfirmDiscard()) return;
            _open.Load(file);
        }
        if(run) await _open.RunAsync();
    }

    MacroEditor()
    {
        Title = "Macro Editor";
        Width = 900;
        Height = 720;
        MinWidth = 480;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        MacroRunner.Warmup();

        _editor = new TextEditor {
            FontFamily = MonoFont, FontSize = 13, ShowLineNumbers = true,
            Background = new SolidColorBrush(Color.Parse("#1E1E1E")), Foreground = new SolidColorBrush(Color.Parse("#D4D4D4")),
            LineNumbersForeground = new SolidColorBrush(Color.Parse("#858585")),
            SyntaxHighlighting = DarkCSharp(), HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Padding = new Thickness(4, 2),
        };
        _editor.Options.ConvertTabsToSpaces = true;
        _editor.Options.IndentationSize = 4;
        _editor.Options.HighlightCurrentLine = true;
        _editor.Options.EnableHyperlinks = false;
        _editor.TextArea.IndentationStrategy = new CSharpIndentationStrategy(_editor.Options);
        _editor.TextArea.TextView.CurrentLineBackground = new SolidColorBrush(Color.Parse("#282828"));
        _editor.TextArea.TextView.CurrentLineBorder = new Pen(new SolidColorBrush(Color.Parse("#303030")));
        _editor.TextArea.SelectionBrush = new SolidColorBrush(Color.Parse("#264F78"));
        SearchPanel.Install(_editor);
        _editor.Document = new TextDocument(MacroLibrary.Template);
        _editor.TextChanged += (_, _) => { if(!_dirty) { _dirty = true; UpdateTitle(); } };
        _editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaret();
        _editor.TextArea.TextEntered += OnTextEntered;
        _editor.TextArea.TextEntering += OnTextEntering;

        // Output lines close together, as in a console.
        _output.Styles.Add(new Avalonia.Styling.Style(x => Avalonia.Styling.Selectors.OfType<ListBoxItem>(x)) {
            Setters = {
                new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(8, 1)),
                new Avalonia.Styling.Setter(ListBoxItem.MinHeightProperty, 0.0),
            },
        });
        _output.SelectionChanged += (_, _) => GoTo(_output.SelectedItem as Control);

        // The tool bar.
        Button newB = ToolButton("New", "A new macro (Ctrl+N)"), openB = ToolButton("Open…", "Open a macro (Ctrl+O)");
        Button saveB = ToolButton("Save", "Save the macro (Ctrl+S)"), saveAsB = ToolButton("Save As…", "Save the macro as a new file");
        Button clearB = ToolButton("Clear Output", "Clear the output"), folderB = ToolButton("Macros Folder", "Open the macros folder");
        newB.Click += async (_, _) => await NewMacro();
        openB.Click += async (_, _) => await OpenMacro();
        saveB.Click += async (_, _) => await Save(false);
        saveAsB.Click += async (_, _) => await Save(true);
        _run.Click += async (_, _) => await RunAsync();
        _stop.Click += (_, _) => Stop();
        clearB.Click += (_, _) => ClearOutput();
        folderB.Click += (_, _) => OpenFolder(MacroLibrary.EnsureFolder());
        _stop.IsEnabled = false;
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(6, 4) };
        foreach(Control c in new Control[] { newB, openB, saveB, saveAsB, Sep(), _run, _stop, Sep(), clearB, folderB }) bar.Children.Add(c);

        var statusBar = new DockPanel { Margin = new Thickness(8, 2), LastChildFill = true };
        DockPanel.SetDock(_caret, Dock.Right);
        statusBar.Children.Add(_caret);
        statusBar.Children.Add(_status);

        var split = new Grid { RowDefinitions = new RowDefinitions("*,4,180") };
        Grid.SetRow(_editor, 0);
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = new SolidColorBrush(Color.Parse("#333337")) };
        Grid.SetRow(splitter, 1);
        Grid.SetRow(_output, 2);
        split.Children.Add(_editor);
        split.Children.Add(splitter);
        split.Children.Add(_output);

        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(statusBar);
        root.Children.Add(split);
        Content = root;

        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        Opened += (_, _) => _editor.Focus();
        UpdateTitle();
        UpdateCaret();
        Status("Ctrl+Space: the macro API.  F5: run.  The changes of a run are undone with one Undo.");
    }

    static Button ToolButton(string label, string tip)
    {
        var b = new Button { Content = label, Padding = new Thickness(10, 3), FontSize = 12 };
        ToolTip.SetTip(b, tip);
        return b;
    }

    static Control Sep() => new Border { Width = 1, Margin = new Thickness(4, 2), Background = new SolidColorBrush(Color.Parse("#555")) };

    // ---- the dark C# highlighting ---------------------------------------------------------------
    static IHighlightingDefinition _dark;

    /// <summary>AvaloniaEdit's C# highlighting, in colors for a dark background.</summary>
    static IHighlightingDefinition DarkCSharp()
    {
        if(_dark != null) return _dark;
        var colors = new Dictionary<string, string> {
            ["Comment"] = "#6A9955", ["String"] = "#CE9178", ["Char"] = "#CE9178", ["Preprocessor"] = "#9B9B9B",
            ["Punctuation"] = "#D4D4D4", ["MethodCall"] = "#DCDCAA", ["NumberLiteral"] = "#B5CEA8",
            ["GotoKeywords"] = "#C586C0", ["ExceptionKeywords"] = "#C586C0", ["Keywords"] = "#C586C0",
            ["ValueTypeKeywords"] = "#569CD6", ["ReferenceTypeKeywords"] = "#569CD6", ["TypeKeywords"] = "#569CD6",
            ["ThisOrBaseReference"] = "#569CD6", ["NullOrValueKeywords"] = "#569CD6", ["TrueFalse"] = "#569CD6",
        };
        try {
            Assembly asm = typeof(TextEditor).Assembly;
            string res = asm.GetManifestResourceNames().First(n => n.EndsWith("CSharp-Mode.xshd", StringComparison.Ordinal));
            XDocument doc;
            using(Stream s = asm.GetManifestResourceStream(res)!) doc = XDocument.Load(s);
            foreach(XElement c in doc.Descendants().Where(e => e.Name.LocalName == "Color")) {
                string name = (string)c.Attribute("name");
                c.SetAttributeValue("foreground", name != null && colors.TryGetValue(name, out string col) ? col : "#569CD6");
                c.SetAttributeValue("background", null);
            }
            using var reader = XmlReader.Create(new StringReader(doc.ToString()));
            _dark = HighlightingLoader.Load(reader, HighlightingManager.Instance);
        } catch(Exception) {
            _dark = HighlightingManager.Instance.GetDefinition("C#");
        }
        return _dark;
    }

    // ---- files -------------------------------------------------------------------------------------
    void UpdateTitle() => Title = $"{(_file != null ? Path.GetFileName(_file) : "untitled.csx")}{(_dirty ? " *" : "")} — Macro Editor";

    void UpdateCaret() => _caret.Text = $"Ln {_editor.TextArea.Caret.Line}, Col {_editor.TextArea.Caret.Column}";

    void Status(string s) => _status.Text = s;

    void Load(string file)
    {
        try {
            _editor.Document = new TextDocument(File.ReadAllText(file));
            _file = Path.GetFullPath(file);
            _dirty = false;
            UpdateTitle();
            Status("Opened " + _file);
        } catch(Exception ex) {
            Status("Couldn't open " + file + ": " + ex.Message);
        }
    }

    async Task NewMacro()
    {
        if(IsRunning || !await ConfirmDiscard()) return;
        _editor.Document = new TextDocument(MacroLibrary.Template);
        _file = null;
        _dirty = false;
        UpdateTitle();
    }

    async Task OpenMacro()
    {
        if(IsRunning || !await ConfirmDiscard()) return;
        IStorageFolder start = await StorageProvider.TryGetFolderFromPathAsync(MacroLibrary.EnsureFolder());
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions {
            Title = "Open Macro", AllowMultiple = false, FileTypeFilter = new[] { CsxType, FilePickerFileTypes.All },
            SuggestedStartLocation = start,
        });
        string f = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if(f != null) Load(f);
    }

    async Task<bool> Save(bool saveAs)
    {
        string f = _file;
        if(saveAs || f == null) {
            IStorageFolder start = await StorageProvider.TryGetFolderFromPathAsync(
                _file != null ? Path.GetDirectoryName(_file) : MacroLibrary.EnsureFolder());
            IStorageFile picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions {
                Title = "Save Macro", DefaultExtension = "csx", FileTypeChoices = new[] { CsxType },
                SuggestedFileName = _file != null ? Path.GetFileName(_file) : "macro.csx", SuggestedStartLocation = start,
            });
            f = picked?.TryGetLocalPath();
            if(f == null) return false;
        }
        try {
            File.WriteAllText(f, _editor.Text, new UTF8Encoding(false));
        } catch(Exception ex) {
            Status("Couldn't save " + f + ": " + ex.Message);
            return false;
        }
        _file = Path.GetFullPath(f);
        _dirty = false;
        UpdateTitle();
        Status("Saved " + _file);
        SS.Main?.UpdateMenuState();
        return true;
    }

    /// <summary>True once the macro may be replaced: saved, or its changes may be dropped.</summary>
    async Task<bool> ConfirmDiscard()
    {
        if(!_dirty) return true;
        var dlg = new Window {
            Title = "Macro Editor", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        int choice = 2;
        Button B(string label, int c, bool isDefault = false)
        {
            var b = new Button { Content = label, MinWidth = 90, IsDefault = isDefault, IsCancel = c == 2 };
            b.Click += (_, _) => { choice = c; dlg.Close(); };
            return b;
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(B("Save", 0, true));
        buttons.Children.Add(B("Don't Save", 1));
        buttons.Children.Add(B("Cancel", 2));
        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 16 };
        panel.Children.Add(new TextBlock {
            Text = $"Do you want to save the changes to the macro “{(_file != null ? Path.GetFileName(_file) : "untitled.csx")}”?",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 420,
        });
        panel.Children.Add(buttons);
        dlg.Content = panel;
        await dlg.ShowDialog(this);
        return choice switch { 0 => await Save(false), 1 => true, _ => false };
    }

    async void OnClosing(object sender, WindowClosingEventArgs e)
    {
        if(_closingConfirmed) return;
        if(IsRunning) Stop();
        if(!_dirty) return;
        e.Cancel = true;
        if(await ConfirmDiscard()) {
            _closingConfirmed = true;
            Close();
        }
    }

    public static void OpenFolder(string dir)
    {
        try {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dir) { UseShellExecute = true });
        } catch(Exception ex) {
            SS.Error("Couldn't open " + dir + ": " + ex.Message);
        }
    }

    // ---- running -------------------------------------------------------------------------------------
    public async Task RunAsync()
    {
        if(IsRunning) return;
        _cts = new CancellationTokenSource();
        _run.IsEnabled = false;
        _stop.IsEnabled = true;
        ClearOutput();
        Status("Compiling…");
        Append($"Running {(_file != null ? Path.GetFileName(_file) : "untitled.csx")} at {DateTime.Now:HH:mm:ss}", Kind.Info);
        try {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            MacroRunResult r = await MacroRunner.RunAsync(_editor.Text, _file, s => Append(s, Kind.Output), _cts.Token);
            foreach(MacroDiagnostic d in r.Diagnostics) Append(d.ToString(), d.IsError ? Kind.Error : Kind.Warning, d);
            if(r.Ok && r.Value != null) Append("=> " + r.Value, Kind.Output);
            if(r.Ok) Status($"Done in {r.RunTime.TotalSeconds:0.00} s.");
            else if(r.Cancelled) Status("Stopped.");
            else if(r.Exception == null) Status($"{r.Diagnostics.Count(d => d.IsError)} error(s): the macro was not run.");
            else Status("The macro failed: " + r.Diagnostics.LastOrDefault()?.Message);
            Append(r.Ok ? $"Done in {r.RunTime.TotalSeconds:0.00} s (compiled in {r.CompileTime.TotalSeconds:0.00} s)."
                 : r.Cancelled ? "Stopped." : "Failed.", Kind.Info);
            // The first error: go there.
            MacroDiagnostic first = r.Diagnostics.FirstOrDefault(d => d.IsError && d.Line > 0 && IsThisFile(d.File));
            if(first != null) GoToLine(first.Line, first.Column);
        } catch(Exception ex) {
            Append("Error: " + ex.Message, Kind.Error);
        } finally {
            _cts.Dispose();
            _cts = null;
            _run.IsEnabled = true;
            _stop.IsEnabled = false;
            SS.GW.Invalidate(true);
            SS.ScheduleShowTW();
        }
    }

    void Stop()
    {
        if(_cts == null) return;
        _cts.Cancel();
        Status("Stopping…");
    }

    // ---- output -----------------------------------------------------------------------------------
    enum Kind { Output, Info, Warning, Error }

    void ClearOutput()
    {
        _output.Items.Clear();
    }

    void Append(string text, Kind kind, MacroDiagnostic d = null)
    {
        if(!Dispatcher.UIThread.CheckAccess()) {
            Dispatcher.UIThread.Post(() => Append(text, kind, d));
            return;
        }
        if(_output.Items.Count >= MaxOutputLines) {
            if(_output.Items.Count == MaxOutputLines)
                _output.Items.Add(new TextBlock { Text = "… (more output is not shown)", Foreground = Brushes.Gray });
            return;
        }
        var tb = new TextBlock {
            Text = text, Tag = d, TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.Parse(kind switch {
                Kind.Error => "#F48771", Kind.Warning => "#CCA700", Kind.Info => "#808080", _ => "#D4D4D4",
            })),
            Cursor = d is { Line: > 0 } ? new Cursor(StandardCursorType.Hand) : null,
        };
        _output.Items.Add(tb);
        _output.ScrollIntoView(tb);
    }

    bool IsThisFile(string f) => f == null || string.Equals(Path.GetFullPath(f), _file ?? Path.Combine(MacroLibrary.Folder, "untitled.csx"),
                                                            StringComparison.OrdinalIgnoreCase);

    void GoTo(Control item)
    {
        if(item?.Tag is not MacroDiagnostic { Line: > 0 } d) return;
        if(IsThisFile(d.File)) GoToLine(d.Line, d.Column);
        else Status($"The error is in {d.File}, line {d.Line}.");
    }

    void GoToLine(int line, int col)
    {
        if(line < 1 || line > _editor.Document.LineCount) return;
        DocumentLine l = _editor.Document.GetLineByNumber(line);
        _editor.TextArea.Caret.Position = new TextViewPosition(line, Math.Clamp(col, 1, l.Length + 1));
        _editor.Select(l.Offset, l.Length);
        _editor.ScrollToLine(line);
        _editor.Focus();
    }

    // ---- keys ---------------------------------------------------------------------------------------
    async void OnKey(object sender, KeyEventArgs e)
    {
        bool ctrl = (e.KeyModifiers & KeyModifiers.Control) != 0, shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        switch(e.Key) {
            case Key.F5 when shift: e.Handled = true; Stop(); break;
            case Key.F5: e.Handled = true; await RunAsync(); break;
            case Key.S when ctrl: e.Handled = true; await Save(shift); break;
            case Key.O when ctrl: e.Handled = true; await OpenMacro(); break;
            case Key.N when ctrl: e.Handled = true; await NewMacro(); break;
            case Key.Space when ctrl: e.Handled = true; ShowCompletion(); break;
        }
    }

    // ---- completion ---------------------------------------------------------------------------------
    void OnTextEntering(object sender, TextInputEventArgs e)
    {
        // A character that can't be part of a name completes with the selected item.
        if(_completion != null && e.Text is { Length: > 0 } t && !char.IsLetterOrDigit(t[0]) && t[0] != '_')
            _completion.CompletionList.RequestInsertion(e);
    }

    void OnTextEntered(object sender, TextInputEventArgs e)
    {
        if(_completion == null && e.Text == ".") ShowCompletion(onlyMembers: true);
    }

    void ShowCompletion(bool onlyMembers = false)
    {
        TextDocument doc = _editor.Document;
        int caret = _editor.CaretOffset, start = caret;
        while(start > 0 && IsNameChar(doc.GetCharAt(start - 1))) start--;
        string prefix = doc.GetText(start, caret - start);
        List<MacroCompletion> items;
        if(start > 0 && doc.GetCharAt(start - 1) == '.') {
            int qEnd = start - 1, qStart = qEnd;
            while(qStart > 0 && IsNameChar(doc.GetCharAt(qStart - 1))) qStart--;
            items = MacroCompletion.MembersOf(doc.GetText(qStart, qEnd - qStart));
        } else if(onlyMembers) {
            return;
        } else {
            items = MacroCompletion.Globals;
        }
        if(items.Count == 0) return;

        _completion = new CompletionWindow(_editor.TextArea) { StartOffset = start, MinWidth = 360 };
        foreach(MacroCompletion d in items) _completion.CompletionList.CompletionData.Add(d);
        _completion.Closed += (_, _) => _completion = null;
        _completion.Show();
        if(prefix.Length > 0) _completion.CompletionList.SelectItem(prefix);
    }

    static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c == '_';
}

/// <summary>An item of the completion list: a member of the macro API, a type or a keyword.</summary>
public sealed class MacroCompletion : ICompletionData
{
    public MacroCompletion(string text, string description, double priority = 0)
    {
        Text = text;
        Description = description;
        Priority = priority;
    }

    public Avalonia.Media.IImage Image => null;
    public string Text { get; }
    public object Content => Text;
    public object Description { get; }
    public double Priority { get; }

    public void Complete(TextArea textArea, ISegment completionSegment, EventArgs insertionRequestEventArgs) =>
        textArea.Document.Replace(completionSegment, Text);

    // ---- what is listed ------------------------------------------------------------------------------
    static readonly string[] Keywords = {
        "var", "double", "int", "bool", "string", "new", "for", "foreach", "in", "if", "else", "while", "return",
        "await", "true", "false", "null", "try", "catch", "finally", "throw", "using", "void", "break", "continue",
    };

    /// <summary>The types a macro uses most, by name.</summary>
    static readonly Type[] Types = {
        typeof(SolveSpace.Geometry.Vector), typeof(SolveSpace.Geometry.Quaternion), typeof(Math), typeof(Path), typeof(File),
        typeof(Directory), typeof(Command), typeof(Model.CombineAs), typeof(Model.GroupType), typeof(Model.Group),
        typeof(Model.Sketch), typeof(Cam.CamOp), typeof(Cam.CamJob), typeof(Cam.CamSettings), typeof(Cam.ToolShape),
        typeof(Relief.ReliefJob), typeof(Relief.ReliefGCodeSettings), typeof(SS), typeof(MacroLibrary),
        typeof(SketchPoint), typeof(SketchLine), typeof(SketchCircle), typeof(SketchArc), typeof(SketchRectangle),
        typeof(Task), typeof(Console),
    };

    static List<MacroCompletion> _globals;
    public static List<MacroCompletion> Globals => _globals ??= BuildGlobals();

    static List<MacroCompletion> BuildGlobals()
    {
        var list = Describe(typeof(MacroHost), BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly, 2);
        list.AddRange(Types.Select(t => new MacroCompletion(t.Name, (t.IsEnum ? "enum " : t.IsValueType ? "struct " : "class ") + t.FullName, 1)));
        list.AddRange(Keywords.Select(k => new MacroCompletion(k, "keyword")));
        return list.GroupBy(c => c.Text).Select(g => g.First()).OrderBy(c => c.Text, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The members after "<paramref name="name"/>.": of a known type (its static members,
    /// or an enum's values), or of a property of the macro API (the members of its type).</summary>
    public static List<MacroCompletion> MembersOf(string name)
    {
        Type t = Types.FirstOrDefault(x => x.Name == name);
        if(t != null)
            return t.IsEnum
                ? Enum.GetNames(t).Select(n => new MacroCompletion(n, $"{t.Name}.{n}")).ToList()
                : Describe(t, BindingFlags.Static | BindingFlags.Public, 0);
        PropertyInfo p = typeof(MacroHost).GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
        if(p != null) return Describe(p.PropertyType, BindingFlags.Instance | BindingFlags.Public, 0);
        return new List<MacroCompletion>();
    }

    static List<MacroCompletion> Describe(Type t, BindingFlags flags, double priority)
    {
        var list = new List<MacroCompletion>();
        foreach(var g in t.GetMembers(flags).Where(m => m is MethodInfo { IsSpecialName: false } or PropertyInfo or FieldInfo
                                                         && m.DeclaringType != typeof(object))
                          .GroupBy(m => m.Name)) {
            if(g.Key is "GetHashCode" or "Equals" or "ToString" or "GetType" or "Deconstruct" or "<Clone>$") continue;
            list.Add(new MacroCompletion(g.Key, string.Join("\n", g.Select(Signature).Distinct()), priority));
        }
        return list.OrderBy(c => c.Text, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string Signature(MemberInfo m) => m switch {
        MethodInfo mi => $"{TypeName(mi.ReturnType)} {mi.Name}({string.Join(", ", mi.GetParameters().Select(Parameter))})",
        PropertyInfo pi => $"{TypeName(pi.PropertyType)} {pi.Name} {{ get; {(pi.CanWrite && pi.SetMethod!.IsPublic ? "set; " : "")}}}",
        FieldInfo fi => $"{TypeName(fi.FieldType)} {fi.Name}",
        _ => m.Name,
    };

    static string Parameter(ParameterInfo p)
    {
        var sb = new StringBuilder();
        if(p.GetCustomAttribute<ParamArrayAttribute>() != null) sb.Append("params ");
        sb.Append(TypeName(p.ParameterType)).Append(' ').Append(p.Name);
        if(p.HasDefaultValue) sb.Append(" = ").Append(p.DefaultValue switch {
            null => "null", bool b => b ? "true" : "false", string s => $"\"{s}\"",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture), var v => v.ToString(),
        });
        return sb.ToString();
    }

    static string TypeName(Type t)
    {
        if(t == typeof(void)) return "void";
        if(t == typeof(double)) return "double";
        if(t == typeof(int)) return "int";
        if(t == typeof(uint)) return "uint";
        if(t == typeof(bool)) return "bool";
        if(t == typeof(string)) return "string";
        if(t == typeof(object)) return "object";
        if(t.IsArray) return TypeName(t.GetElementType()) + "[]";
        Type n = Nullable.GetUnderlyingType(t);
        if(n != null) return TypeName(n) + "?";
        if(t.IsGenericType) {
            string name = t.Name[..t.Name.IndexOf('`')];
            if(name == "ValueTuple") return "(" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ")";
            return name + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">";
        }
        return t.Name;
    }
}
