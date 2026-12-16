using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SolveSpaceCad.Relief;

namespace SolveSpaceCad.UI;

/// <summary>The values chosen in the relief dialog.</summary>
public sealed record ReliefSize(double Length, double Width, double Height, double Base, int Resolution,
                                bool Invert, bool Closed, bool KeepAspect);

/// <summary>
/// The dimensions of a relief: length (X), width (Y), height (Z), base thickness, resolution and
/// options, with a preview of the image (ReliefSizeDialog of the FreeCAD workbench).
/// </summary>
public sealed class ReliefDialog : Window
{
    readonly int _imgW, _imgH;
    readonly double _aspect;                 // width / length
    readonly NumericUpDown _length, _width, _height, _base, _res;
    readonly CheckBox _keepAspect, _invert, _closed;
    readonly TextBlock _tris = new();
    bool _lock;

    public ReliefSize Result { get; private set; }

    ReliefDialog(string imagePath, ReliefSizeSettings d)
    {
        Title = "Image Relief - dimensions";
        SizeToContent = SizeToContent.WidthAndHeight;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;

        (_imgW, _imgH) = ReliefMesh.ImageSize(imagePath);
        _imgW = Math.Max(1, _imgW); _imgH = Math.Max(1, _imgH);
        _aspect = _imgH / (double)_imgW;

        var panel = new StackPanel { Margin = new Thickness(18), Spacing = 10 };

        // The preview.
        try {
            using var fs = File.OpenRead(imagePath);
            var bmp = Bitmap.DecodeToWidth(fs, 260);
            panel.Children.Add(new Image {
                Source = bmp, MaxWidth = 260, MaxHeight = 260, Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
        } catch(Exception) { }
        panel.Children.Add(new TextBlock {
            Text = $"{Path.GetFileName(imagePath)}  ({_imgW} x {_imgH} px)", HorizontalAlignment = HorizontalAlignment.Center,
        });

        // The dimensions.
        var dims = Form(out Grid dg);
        _length = Spin(100.0);
        _width = Spin(100.0 * _aspect);
        _height = Spin(d.Height);
        _base = Spin(d.Base, minimum: 0.0);
        Row(dg, "Length (X):", _length);
        Row(dg, "Width (Y):", _width);
        Row(dg, "Relief height (Z):", _height);
        Row(dg, "Base thickness:", _base);
        _keepAspect = new CheckBox { Content = "Keep image aspect ratio", IsChecked = d.KeepAspect };
        Row(dg, null, _keepAspect);
        panel.Children.Add(Group("Relief size (mm)", dims));

        // The options.
        var opts = Form(out Grid og);
        _res = new NumericUpDown {
            Minimum = 2, Maximum = 4000, Increment = 10, FormatString = "0", MinWidth = 160,
            Value = Math.Min(300, Math.Max(_imgW, _imgH)),
        };
        ToolTip.SetTip(_res, "Number of mesh points along the longest image side");
        Row(og, "Resolution (points):", _res);
        Row(og, "Triangles:", _tris);
        _invert = new CheckBox { Content = "Invert (dark = high)", IsChecked = d.Invert };
        _closed = new CheckBox { Content = "Closed solid (walls + bottom)", IsChecked = d.Closed };
        Row(og, null, _invert);
        Row(og, null, _closed);
        panel.Children.Add(Group("Options", opts));

        var ok = new Button { Content = "OK", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, IsCancel = true };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        panel.Children.Add(buttons);
        Content = panel;
        KeyDown += (_, e) => { if(e.Key == Key.Escape) Close(); };

        _length.ValueChanged += (_, _) => LengthChanged();
        _width.ValueChanged += (_, _) => WidthChanged();
        _keepAspect.IsCheckedChanged += (_, _) => { if(_keepAspect.IsChecked == true) LengthChanged(); };
        _res.ValueChanged += (_, _) => UpdateTris();
        _closed.IsCheckedChanged += (_, _) => { UpdateTris(); _base.IsEnabled = _closed.IsChecked == true; };
        _base.IsEnabled = _closed.IsChecked == true;
        if(_keepAspect.IsChecked == true) LengthChanged();
        UpdateTris();
    }

    /// <summary>Show the dialog for the image; the chosen dimensions, or null if cancelled.</summary>
    public static async Task<ReliefSize> Run(Window owner, string imagePath, ReliefSizeSettings defaults)
    {
        var dlg = new ReliefDialog(imagePath, defaults);
        await dlg.ShowDialog(owner);
        return dlg.Result;
    }

    static NumericUpDown Spin(double value, double minimum = 0.01) => new() {
        Minimum = (decimal)minimum, Maximum = 100000, Increment = 1, FormatString = "0.00", MinWidth = 160,
        Value = (decimal)Math.Round(Math.Clamp(value, minimum, 100000), 2),
    };

    static Control Form(out Grid g)
    {
        g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(10, 6) };
        return g;
    }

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
        field.Margin = new Thickness(0, 2);
        field.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(field, r);
        g.Children.Add(field);
    }

    static Control Group(string title, Control content)
    {
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold });
        sp.Children.Add(content);
        return new Border {
            Child = sp, BorderBrush = new SolidColorBrush(Color.FromRgb(70, 70, 70)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4), Padding = new Thickness(8),
        };
    }

    static double V(NumericUpDown n) => (double)(n.Value ?? 0);

    void LengthChanged()
    {
        if(_lock || _keepAspect.IsChecked != true) return;
        _lock = true;
        _width.Value = (decimal)Math.Round(Math.Clamp(V(_length) * _aspect, 0.01, 100000), 2);
        _lock = false;
    }

    void WidthChanged()
    {
        if(_lock || _keepAspect.IsChecked != true) return;
        _lock = true;
        _length.Value = (decimal)Math.Round(Math.Clamp(V(_width) / _aspect, 0.01, 100000), 2);
        _lock = false;
    }

    (int cols, int rows) GridSize() => ReliefMesh.GridSize(_imgW, _imgH, (int)V(_res));

    void UpdateTris()
    {
        var (cols, rows) = GridSize();
        _tris.Text = $"{ReliefMesh.TriangleCount(cols, rows, _closed.IsChecked == true)}  (grid {cols} x {rows})";
    }

    void Accept()
    {
        if(V(_length) <= 0 || V(_width) <= 0 || V(_height) <= 0) return;
        Result = new ReliefSize(V(_length), V(_width), V(_height), V(_base), (int)V(_res),
            _invert.IsChecked == true, _closed.IsChecked == true, _keepAspect.IsChecked == true);
        Close();
    }
}
