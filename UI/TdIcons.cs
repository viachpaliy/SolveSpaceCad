using Avalonia;
using Avalonia.Media;

namespace SolveSpaceCad.UI;

/// <summary>
/// The icons of the TechDraw toolbar: FreeCAD's TechDraw icons (page, view, projection group,
/// section, detail, dimensions, balloon, annotation, symbol, export) redrawn as line art in the
/// style of SolveSpace's toolbar: light strokes on the dark bar, with red and blue accents.
/// Each is drawn in a 24 x 24 box.
/// </summary>
public static class TdIcons
{
    const string W = "#e8e8e8", R = "#ff5050", B = "#5aa0ff", G = "#40d040", Y = "#f0d040";

    sealed record Part(string Data, string Stroke, double Width = 1.5, string Fill = null);

    static readonly Dictionary<string, Part[]> Parts = new() {
        ["page-new"] = new[] {
            new Part("M4,2 H15 L20,7 V22 H4 Z", W),
            new Part("M15,2 V7 H20", W, 1),
            new Part("M7,6 H12 M7,19 H17", W, 1),
            new Part("M14,13 H22 M18,9 V17", G, 2.2),
        },
        ["view"] = new[] {
            new Part("M12,3 L20,7.5 L12,12 L4,7.5 Z", W),
            new Part("M4,7.5 V16.5 L12,21 V12 M20,7.5 V16.5 L12,21", W),
            new Part("M12,3 L20,7.5 L12,12 L4,7.5 Z", null, 0, "#405a7a"),
        },
        ["projgroup"] = new[] {
            new Part("M3,3 H11 V11 H3 Z", B),
            new Part("M3,14 H11 V22 H3 Z", W),
            new Part("M14,3 H22 V11 H14 Z", W),
            new Part("M14,14 L18,12 L22,14 L18,16 Z M14,14 V19 L18,21 V16 M22,14 V19 L18,21", W, 1),
        },
        ["section"] = new[] {
            new Part("M3,6 H21 V20 H3 Z", W),
            new Part("M3,10 L7,6 M3,15 L12,6 M3,20 L17,6 M8,20 L21,7 M13,20 L21,12 M18,20 L21,17", W, 0.8),
            new Part("M12,1.5 V23", R, 1.5),
            new Part("M12,2 H17 M15,0.8 L17.5,2 L15,3.2", R, 1.2),
        },
        ["detail"] = new[] {
            new Part("M3,3 H15 V15 H3 Z", W, 1),
            new Part("M13,12 m-4,0 a4,4 0 1,0 8,0 a4,4 0 1,0 -8,0", B, 1.5),
            new Part("M16,15 L21,20", B, 2.5),
            new Part("M4,10 H9 V6", W, 1.2),
        },
        ["dim-length"] = new[] {
            new Part("M4,20 L9,15 M15,9 L20,4", W, 1),
            new Part("M6,18 L18,6", R),
            new Part("M6,18 l1,-4 l3,3 Z M18,6 l-1,4 l-3,-3 Z", R, 0.8, R),
            new Part("M3,21 l4,-4 M17,7 l4,-4", W, 1.2),
        },
        ["dim-horizontal"] = new[] {
            new Part("M4,10 V22 M20,10 V22", W, 1.2),
            new Part("M4,14 H20", R),
            new Part("M4,14 l4,-2 v4 Z M20,14 l-4,-2 v4 Z", R, 0.8, R),
            new Part("M8,7 H16", W, 1.5),
            new Part("M8,4 H16", W, 1.5),
        },
        ["dim-vertical"] = new[] {
            new Part("M10,4 H22 M10,20 H22", W, 1.2),
            new Part("M14,4 V20", R),
            new Part("M14,4 l-2,4 h4 Z M14,20 l-2,-4 h4 Z", R, 0.8, R),
            new Part("M7,8 V16 M4,8 V16", W, 1.5),
        },
        ["dim-radius"] = new[] {
            new Part("M3,13 a9,9 0 1,0 18,0 a9,9 0 1,0 -18,0", W),
            new Part("M12,13 L18.4,6.6", R),
            new Part("M18.4,6.6 l-1.2,4 l-2.8,-2.8 Z", R, 0.8, R),
            new Part("M12,13 m-1,0 a1,1 0 1,0 2,0 a1,1 0 1,0 -2,0", R, 1, R),
        },
        ["dim-diameter"] = new[] {
            new Part("M3,12 a9,9 0 1,0 18,0 a9,9 0 1,0 -18,0", W),
            new Part("M5.6,18.4 L18.4,5.6", R),
            new Part("M18.4,5.6 l-1.2,4 l-2.8,-2.8 Z M5.6,18.4 l1.2,-4 l2.8,2.8 Z", R, 0.8, R),
        },
        ["dim-angle"] = new[] {
            new Part("M3,21 H22 M3,21 L15,3", W),
            new Part("M14,21 A11,11 0 0,0 9.1,11.9", R),
            new Part("M14,21 l-1.6,-3.6 l3.4,0 Z", R, 0.8, R),
        },
        ["balloon"] = new[] {
            new Part("M10,9 m-7,0 a7,7 0 1,0 14,0 a7,7 0 1,0 -14,0", W),
            new Part("M15,14 L21,21", W, 1.2),
            new Part("M21,21 m-1.3,0 a1.3,1.3 0 1,0 2.6,0 a1.3,1.3 0 1,0 -2.6,0", W, 1, W),
            new Part("M8.5,6.5 L10.5,5 V13", B, 1.5),
        },
        ["annotation"] = new[] {
            new Part("M3,16 L8,3 L13,16 M5,11 H11", W, 1.8),
            new Part("M15,10 H22 M15,14 H22 M3,19 H22 M3,22 H17", B, 1.2),
        },
        ["symbol"] = new[] {
            new Part("M2,13 L6,20 L13,4 H22", W, 1.6),
            new Part("M8,13 H12", W, 1.2),
            new Part("M16,7 h4 m-4,3 h3", B, 1.2),
        },
        ["export"] = new[] {
            new Part("M4,2 H14 L18,6 V22 H4 Z", W),
            new Part("M14,2 V6 H18", W, 1),
            new Part("M8,14 H22 M18,10 L22,14 L18,18", Y, 2),
        },
        ["delete"] = new[] {
            new Part("M5,5 L19,19 M19,5 L5,19", R, 2.5),
        },
        ["recompute"] = new[] {
            new Part("M19,8 A8,8 0 1,0 20,14", W, 1.8),
            new Part("M20,3 V8.5 H14.5", G, 2),
        },
        ["zoom-fit"] = new[] {
            new Part("M3,8 V3 H8 M16,3 H21 V8 M21,16 V21 H16 M8,21 H3 V16", W, 1.8),
            new Part("M8,8 H16 V16 H8 Z", B, 1.2),
        },
        ["hidden"] = new[] {
            new Part("M3,6 H21 V18 H3 Z", W),
            new Part("M9,6 V18 M15,6 V18", W, 1.2),
            new Part("M9,6 V18 M15,6 V18", "#3a3a3a", 1.4),
            new Part("M9,7 V9 M9,11 V13 M9,15 V17 M15,7 V9 M15,11 V13 M15,15 V17", B, 1.2),
        },
    };

    static readonly Dictionary<string, (Geometry, IPen, IBrush)[]> _built = new();

    static (Geometry, IPen, IBrush)[] Build(string name)
    {
        if(_built.TryGetValue(name, out var b)) return b;
        var l = new List<(Geometry, IPen, IBrush)>();
        if(Parts.TryGetValue(name, out Part[] parts)) {
            foreach(Part p in parts) {
                Geometry g = Geometry.Parse(p.Data);
                IPen pen = p.Stroke == null || p.Width <= 0 ? null
                    : new Pen(new SolidColorBrush(Color.Parse(p.Stroke)), p.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
                IBrush fill = p.Fill == null ? null : new SolidColorBrush(Color.Parse(p.Fill));
                l.Add((g, pen, fill));
            }
        }
        // Fills first, so that strokes stay on top.
        return _built[name] = l.OrderBy(x => x.Item3 != null && x.Item2 == null ? 0 : 1).ToArray();
    }

    public static void Draw(DrawingContext dc, string name, Rect box, bool enabled = true)
    {
        double k = Math.Min(box.Width, box.Height) / 24;
        var m = Matrix.CreateScale(k, k) * Matrix.CreateTranslation(box.X + (box.Width - 24 * k) / 2, box.Y + (box.Height - 24 * k) / 2);
        using(dc.PushOpacity(enabled ? 1 : 0.35))
        using(dc.PushTransform(m)) {
            foreach(var (g, pen, fill) in Build(name)) dc.DrawGeometry(fill, pen, g);
        }
    }
}
