using System.Globalization;
using System.Text;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// Drawing templates: built-in ISO 5457 sheets (A4 to A0) with an ISO 7200 style title block,
/// written as SVG, and the SVG templates of FreeCAD's TechDraw when FreeCAD is installed. The
/// fields of the title block are the texts marked freecad:editable; the names are FreeCAD's, so
/// the same values fill both kinds.
/// </summary>
public static class TdTemplates
{
    public const string Default = "builtin:A4 Landscape";

    static readonly (string Name, double W, double H)[] Sizes = {
        ("A4", 297, 210), ("A3", 420, 297), ("A2", 594, 420), ("A1", 841, 594), ("A0", 1189, 841),
    };

    /// <summary>The templates to choose from: (name shown, reference stored in the page).</summary>
    public static List<(string Name, string Ref)> Available()
    {
        var list = new List<(string, string)>();
        foreach(var (n, _, _) in Sizes) {
            list.Add(($"{n} Landscape", $"builtin:{n} Landscape"));
            list.Add(($"{n} Portrait", $"builtin:{n} Portrait"));
        }
        // FreeCAD's templates: those that come with SolveSpaceCad, then the rest of an installed FreeCAD's.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string root in TdResources.Roots) {
            string dir = Path.Combine(root, "Templates");
            if(!Directory.Exists(dir)) continue;
            try {
                foreach(string f in Directory.GetFiles(dir, "*.svg", SearchOption.AllDirectories)
                                             .Where(f => !f.Contains("localized") && !f.Contains("titleblocks"))
                                             .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)) {
                    if(!seen.Add(Path.GetRelativePath(dir, f))) continue;
                    list.Add((Pretty(f), TdResources.ToReference(f)));
                }
            } catch(Exception) { }
        }
        return list;
    }

    public static string DisplayName(string reference) =>
        reference == null ? "" : reference.StartsWith("builtin:", StringComparison.Ordinal) ? reference[8..] : Pretty(TdResources.Resolve(reference));

    /// <summary>"A4_Landscape_ISO5457_advanced.svg" as "A4 Landscape ISO 5457 advanced".</summary>
    static string Pretty(string file) =>
        Path.GetFileNameWithoutExtension(file).Replace("ISO5457", "ISO 5457").Replace('_', ' ');

    static readonly Dictionary<string, (DateTime, SvgDrawing)> _cache = new();

    /// <summary>The template's drawing; a built-in A4 sheet if the reference can't be read.</summary>
    public static SvgDrawing Load(string reference)
    {
        reference ??= Default;
        DateTime stamp = DateTime.MinValue;
        string file = TdResources.Resolve(reference);
        if(!reference.StartsWith("builtin:", StringComparison.Ordinal)) {
            try { stamp = File.GetLastWriteTimeUtc(file); } catch(Exception) { }
        }
        if(_cache.TryGetValue(reference, out var c) && c.Item1 == stamp) return c.Item2;
        SvgDrawing d;
        try {
            d = reference.StartsWith("builtin:", StringComparison.Ordinal) ? SvgDrawing.Parse(BuiltIn(reference[8..])) : SvgDrawing.Load(file);
        } catch(Exception) {
            d = SvgDrawing.Parse(BuiltIn("A4 Landscape"));
        }
        _cache[reference] = (stamp, d);
        return d;
    }

    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>The SVG of a built-in sheet, "A3 Landscape" for example.</summary>
    public static string BuiltIn(string name)
    {
        string[] parts = name.Split(' ');
        var size = Sizes.FirstOrDefault(s => s.Name == parts[0]);
        if(size.Name == null) size = Sizes[0];
        bool portrait = parts.Length > 1 && parts[1].StartsWith("P", StringComparison.OrdinalIgnoreCase);
        double w = portrait ? size.H : size.W, h = portrait ? size.W : size.H;

        var sb = new StringBuilder();
        sb.Append($"""
<svg xmlns="http://www.w3.org/2000/svg" xmlns:freecad="https://www.freecad.org/wiki/index.php?title=Svg_Namespace"
     width="{F(w)}mm" height="{F(h)}mm" viewBox="0 0 {F(w)} {F(h)}">
""");
        // The frame of the drawing space (20 mm on the left for binding, 10 mm elsewhere) and the
        // centring marks.
        double fx0 = 20, fy0 = 10, fx1 = w - 10, fy1 = h - 10;
        sb.Append($"""<rect x="{F(fx0)}" y="{F(fy0)}" width="{F(fx1 - fx0)}" height="{F(fy1 - fy0)}" style="fill:none;stroke:#000;stroke-width:0.7"/>""");
        sb.Append($"""<g style="fill:none;stroke:#000;stroke-width:0.7"><path d="M {F(w / 2)},5 V {F(fy0)} M {F(w / 2)},{F(h - 5)} V {F(fy1)} M 10,{F(h / 2)} H {F(fx0)} M {F(w - 5)},{F(h / 2)} H {F(fx1)}"/></g>""");
        // The grid reference zones, every 50 mm from the centre.
        sb.Append("""<g style="fill:none;stroke:#000;stroke-width:0.35">""");
        sb.Append($"""<rect x="10" y="5" width="{F(w - 15)}" height="{F(h - 10)}"/>""");
        var zx = Zones(fx0, fx1, w / 2);
        var zy = Zones(fy0, fy1, h / 2);
        foreach(double x in zx.Inner) sb.Append($"""<path d="M {F(x)},5 V {F(fy0)} M {F(x)},{F(h - 5)} V {F(fy1)}"/>""");
        foreach(double y in zy.Inner) sb.Append($"""<path d="M 10,{F(y)} H {F(fx0)} M {F(w - 5)},{F(y)} H {F(fx1)}"/>""");
        sb.Append("</g>");
        sb.Append("""<g style="font-size:3.5px;font-family:osifont;text-anchor:middle;fill:#000;stroke:none">""");
        for(int i = 0; i < zx.Mids.Count; i++) {
            sb.Append($"""<text x="{F(zx.Mids[i])}" y="8.8">{i + 1}</text>""");
            sb.Append($"""<text x="{F(zx.Mids[i])}" y="{F(h - 6.2)}">{i + 1}</text>""");
        }
        for(int i = 0; i < zy.Mids.Count; i++) {
            char c = (char)('A' + i);
            sb.Append($"""<text x="15" y="{F(zy.Mids[i] + 1.3)}">{c}</text>""");
            sb.Append($"""<text x="{F(w - 7.5)}" y="{F(zy.Mids[i] + 1.3)}">{c}</text>""");
        }
        sb.Append("</g>");

        // The title block: 180 x 32 mm in the lower right corner of the frame.
        double bw = Math.Min(180, fx1 - fx0), bh = 32, x0 = fx1 - bw, y0 = fy1 - bh;
        double k = bw / 180;
        sb.Append("""<g style="fill:none;stroke:#000;stroke-width:0.35">""");
        sb.Append($"""<rect x="{F(x0)}" y="{F(y0)}" width="{F(bw)}" height="{F(bh)}" style="stroke-width:0.7"/>""");
        sb.Append($"""<path d="M {F(x0)},{F(y0 + 16)} H {F(fx1)} M {F(x0)},{F(y0 + 24)} H {F(fx1)} M {F(x0 + 60 * k)},{F(y0)} V {F(y0 + 16)}"/>""");
        foreach(double cx in new[] { 40, 80, 140, 160 })
            sb.Append($"""<path d="M {F(x0 + cx * k)},{F(y0 + 16)} V {F(fy1)}"/>""");
        sb.Append("</g>");
        void Cell(double cx, double cy, double cw, string label, string key, string value, double size = 3.5)
        {
            double x = x0 + cx * k, y = y0 + cy;
            sb.Append($"""<text x="{F(x + 1)}" y="{F(y + 2.4)}" style="font-size:1.8px;font-family:osifont;fill:#000">{label}</text>""");
            sb.Append($"""<text freecad:editable="{key}" x="{F(x + 1.5)}" y="{F(y + (cy == 0 ? 12 : 6.8))}" style="font-size:{F(size)}px;font-family:osifont;fill:#000">{System.Security.SecurityElement.Escape(value)}</text>""");
        }
        Cell(0, 0, 60, "Owner", "legal_owner_1", "", 3.5);
        Cell(60, 0, 120, "Title", "title", "Title", 5);
        Cell(0, 16, 40, "Created by", "creator", "");
        Cell(40, 16, 40, "Approved by", "approval_person", "");
        Cell(80, 16, 60, "Material", "part_material", "");
        Cell(140, 16, 20, "Scale", "scale", "1:1");
        Cell(160, 16, 20, "General tolerances", "general_tolerances", "ISO 2768-m", 2.2);
        Cell(0, 24, 40, "Document type", "document_type", "Part drawing", 3);
        Cell(40, 24, 40, "Date of issue", "date_of_issue", DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Cell(80, 24, 60, "Drawing number", "drawing_number", "");
        Cell(140, 24, 20, "Revision", "revision_index", "A");
        Cell(160, 24, 20, "Sheet", "sheet_number", "1/1");
        sb.Append("</svg>");
        return sb.ToString();
    }

    /// <summary>The zones of a side of the frame, 50 mm wide from the middle outward: the lines
    /// between them and the middles where their letters or numbers go.</summary>
    static (List<double> Inner, List<double> Mids) Zones(double a, double b, double mid)
    {
        var lines = new List<double> { mid };
        for(double x = mid - 50; x > a + 10; x -= 50) lines.Insert(0, x);
        for(double x = mid + 50; x < b - 10; x += 50) lines.Add(x);
        var all = new List<double> { a };
        all.AddRange(lines);
        all.Add(b);
        var mids = new List<double>();
        for(int i = 0; i + 1 < all.Count; i++) mids.Add((all[i] + all[i + 1]) / 2);
        return (lines, mids);
    }
}
