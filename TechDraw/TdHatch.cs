using System.Globalization;
using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// Hatch patterns in the PAT format (as FreeCAD's TechDraw uses for geometric hatches,
/// PAT/FCPAT.pat): each line family is "angle, x-origin, y-origin, delta-x, delta-y[, dash, …]",
/// a dash positive for a line, negative for a gap, 0 for a dot.
/// </summary>
public sealed class TdPattern
{
    public string Name, Description;
    public readonly List<Family> Lines = new();

    public sealed record Family(double Angle, double X, double Y, double Dx, double Dy, double[] Dashes);

    /// <summary>Some of the standard patterns, written out here.</summary>
    public const string BuiltIn = """
*ANSI31, ANSI Iron, Brick, Stone masonry
45, 0,0, 0,3.175
*ANSI32, ANSI Steel
45, 0,0, 0,9.525
45, 4.490128,0, 0,9.525
*ANSI33, ANSI Bronze, Brass, Copper
45, 0,0, 0,6.35
45, 4.490128,0, 0,6.35, 3.175,-1.5875
*ANSI34, ANSI Plastic, Rubber
45, 0,0, 0,19.05
45, 4.490128,0, 0,19.05
45, 8.980256,0, 0,19.05
45, 13.470384,0, 0,19.05
*ANSI37, ANSI Lead, Zinc, Magnesium, Sound/Heat/Elec Insulation
45, 0,0, 0,3.175
135, 0,0, 0,3.175
*ANSI38, ANSI Aluminum
45, 0,0, 0,3.175
135, 0,0, 6.35,3.175, 7.9375,-4.7625
*Diagonal2, 45 degree lines, 2 mm
45, 0,0, 0,2
*Diagonal4, 45 degree lines, 4 mm
45, 0,0, 0,4
*Diamond2, 45 degree cross, 2 mm
45, 0,0, 0,2
-45, 0,0, 0,2
*Horizontal3, horizontal lines, 3 mm
0, 0,0, 0,3
*Square5, square grid, 5 mm
0, 0,0, 0,5
90, 0,0, 0,5
*Earth, earth (dashed cross)
0, 0,0, 6.35,6.35, 6.35,-6.35
90, 0,0, 6.35,6.35, 6.35,-6.35
""";

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static List<TdPattern> Parse(string text)
    {
        var list = new List<TdPattern>();
        TdPattern cur = null;
        foreach(string raw in text.Split('\n')) {
            string line = raw.Trim();
            int sc = line.IndexOf(';');
            if(sc >= 0) line = line[..sc].Trim();
            if(line.Length == 0) continue;
            if(line[0] == '*') {
                string[] h = line[1..].Split(',', 2);
                cur = new TdPattern { Name = h[0].Trim(), Description = h.Length > 1 ? h[1].Trim() : "" };
                list.Add(cur);
                continue;
            }
            if(cur == null) continue;
            double[] n = line.Split(',').Select(s => double.TryParse(s.Trim(), NumberStyles.Float, Inv, out double v) ? v : double.NaN).ToArray();
            if(n.Length < 5 || n.Take(5).Any(double.IsNaN)) continue;
            cur.Lines.Add(new Family(n[0], n[1], n[2], n[3], n[4], n.Skip(5).Where(v => !double.IsNaN(v)).ToArray()));
        }
        return list;
    }

    static List<TdPattern> _all;

    /// <summary>The built-in patterns, and those of FreeCAD's FCPAT.pat when FreeCAD is installed.</summary>
    public static List<TdPattern> All
    {
        get {
            if(_all != null) return _all;
            _all = Parse(BuiltIn);
            try {
                string pat = TdResources.ResourceFile("PAT", "FCPAT.pat");
                if(pat != null)
                    foreach(TdPattern p in Parse(File.ReadAllText(pat)))
                        if(!_all.Any(a => a.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) _all.Add(p);
            } catch(Exception) { }
            return _all;
        }
    }

    public static TdPattern Find(string name) =>
        All.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>The hatch lines inside the loops (even-odd), scaled and turned.</summary>
    public List<(Point2d A, Point2d B)> Generate(IReadOnlyList<IReadOnlyList<Point2d>> loops, double scale, double rotationDeg)
    {
        var result = new List<(Point2d, Point2d)>();
        if(loops.Count == 0 || scale <= 0) return result;
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach(var l in loops) foreach(Point2d p in l) { minX = Math.Min(minX, p.X); maxX = Math.Max(maxX, p.X); minY = Math.Min(minY, p.Y); maxY = Math.Max(maxY, p.Y); }
        Point2d[] corners = { new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY) };

        foreach(Family fam in Lines) {
            double ang = (fam.Angle + rotationDeg) * Math.PI / 180;
            Point2d dir = new(Math.Cos(ang), Math.Sin(ang)), nrm = new(-dir.Y, dir.X);
            double rot = rotationDeg * Math.PI / 180;
            Point2d origin = new((fam.X * Math.Cos(rot) - fam.Y * Math.Sin(rot)) * scale, (fam.X * Math.Sin(rot) + fam.Y * Math.Cos(rot)) * scale);
            double dx = fam.Dx * scale, dy = fam.Dy * scale;
            if(Math.Abs(dy) < 1e-9) continue;
            // The offset between successive lines, along and across them.
            Point2d step = dir.ScaledBy(dx).Plus(nrm.ScaledBy(dy));
            double c0 = double.MaxValue, c1 = double.MinValue;
            foreach(Point2d c in corners) { double v = c.Minus(origin).Dot(nrm); c0 = Math.Min(c0, v); c1 = Math.Max(c1, v); }
            long k0 = (long)Math.Floor(Math.Min(c0 / dy, c1 / dy)) - 1, k1 = (long)Math.Ceiling(Math.Max(c0 / dy, c1 / dy)) + 1;
            if(k1 - k0 > 20000) continue;   // far too dense to draw
            double[] dashes = fam.Dashes.Select(d => d * scale).ToArray();
            double period = dashes.Sum(Math.Abs);

            for(long k = k0; k <= k1; k++) {
                Point2d o = origin.Plus(step.ScaledBy(k));
                // Where the line crosses the loops.
                var ts = new List<double>();
                foreach(var l in loops) {
                    for(int i = 0; i < l.Count; i++) {
                        Point2d a = l[i], b = l[(i + 1) % l.Count];
                        double sa = a.Minus(o).Dot(nrm), sb = b.Minus(o).Dot(nrm);
                        if((sa > 0) == (sb > 0)) continue;
                        Point2d x = a.Plus(b.Minus(a).ScaledBy(sa / (sa - sb)));
                        ts.Add(x.Minus(o).Dot(dir));
                    }
                }
                if(ts.Count < 2) continue;
                ts.Sort();
                for(int i = 0; i + 1 < ts.Count; i += 2) {
                    double t0 = ts[i], t1 = ts[i + 1];
                    if(dashes.Length == 0 || period < 1e-9) {
                        result.Add((o.Plus(dir.ScaledBy(t0)), o.Plus(dir.ScaledBy(t1))));
                        continue;
                    }
                    // The dashes, counted from the line's origin.
                    double t = Math.Floor(t0 / period) * period;
                    while(t < t1) {
                        foreach(double d in dashes) {
                            double len = Math.Abs(d);
                            if(d >= 0) {
                                double a = Math.Max(t, t0), b = Math.Min(t + Math.Max(len, 1e-3 * scale), t1);
                                if(b > a) result.Add((o.Plus(dir.ScaledBy(a)), o.Plus(dir.ScaledBy(b))));
                            }
                            t += len;
                            if(t >= t1) break;
                        }
                    }
                }
            }
        }
        return result;
    }
}

/// <summary>
/// TechDraw's templates, fonts, hatch patterns and symbols: those that come with SolveSpaceCad
/// (res/techdraw, copied from FreeCAD, see its NOTICE.md), then those of an installed FreeCAD.
/// A file of res/techdraw is referred to as "res:relative/path", so that drawings that use it
/// open on any computer.
/// </summary>
public static class TdResources
{
    public const string Prefix = "res:";
    static string _bundled;

    /// <summary>res/techdraw beside the program, or null.</summary>
    public static string BundledRoot
    {
        get {
            if(_bundled == null) {
                string d = Path.Combine(AppContext.BaseDirectory, "res", "techdraw");
                _bundled = Directory.Exists(d) ? d : "";
            }
            return _bundled == "" ? null : _bundled;
        }
    }

    /// <summary>Where to look, the program's own resources first.</summary>
    public static IEnumerable<string> Roots => new[] { BundledRoot, FreeCadRoot }.Where(r => r != null);

    /// <summary>The first of the roots that has the file.</summary>
    public static string ResourceFile(params string[] parts)
    {
        foreach(string r in Roots) {
            string f = Path.Combine(new[] { r }.Concat(parts).ToArray());
            if(File.Exists(f)) return f;
        }
        return null;
    }

    /// <summary>The first of the roots that has the folder.</summary>
    public static string ResourceDir(string name) => ResourceDirs(name).FirstOrDefault();

    public static IEnumerable<string> ResourceDirs(string name) =>
        Roots.Select(r => Path.Combine(r, name)).Where(Directory.Exists);

    /// <summary>A file as it is stored in a drawing: "res:…" for the program's own files.</summary>
    public static string ToReference(string file)
    {
        if(file == null || BundledRoot == null) return file;
        string full = Path.GetFullPath(file), root = Path.GetFullPath(BundledRoot) + Path.DirectorySeparatorChar;
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? Prefix + full[root.Length..].Replace('\\', '/') : file;
    }

    /// <summary>The file a stored reference names. A "res:" file missing here (an older or a
    /// trimmed install) is looked for in FreeCAD's folder too.</summary>
    public static string Resolve(string reference)
    {
        if(reference == null || !reference.StartsWith(Prefix, StringComparison.Ordinal)) return reference;
        string[] parts = reference[Prefix.Length..].Split('/', StringSplitOptions.RemoveEmptyEntries);
        return ResourceFile(parts) ?? Path.Combine(new[] { BundledRoot ?? "" }.Concat(parts).ToArray());
    }

    static string _root;
    static bool _searched;

    /// <summary>data\Mod\TechDraw of the newest FreeCAD found, or null.</summary>
    public static string FreeCadRoot
    {
        get {
            if(_searched) return _root;
            _searched = true;
            var dirs = new List<string>();
            foreach(string pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                                         Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                                         Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") }) {
                if(string.IsNullOrEmpty(pf) || !Directory.Exists(pf)) continue;
                try { dirs.AddRange(Directory.GetDirectories(pf, "FreeCAD*")); } catch(Exception) { }
            }
            dirs.AddRange(new[] { "/usr/share/freecad", "/usr/lib/freecad", "/Applications/FreeCAD.app/Contents/Resources" });
            foreach(string d in dirs.OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)) {
                string td = Path.Combine(d, "data", "Mod", "TechDraw");
                if(Directory.Exists(td)) { _root = td; break; }
                td = Path.Combine(d, "Mod", "TechDraw");
                if(Directory.Exists(Path.Combine(td, "Templates"))) { _root = td; break; }
            }
            return _root;
        }
    }

    public static string FreeCadFile(params string[] parts)
    {
        if(FreeCadRoot == null) return null;
        string f = Path.Combine(new[] { FreeCadRoot }.Concat(parts).ToArray());
        return File.Exists(f) ? f : null;
    }

    public static string FreeCadDir(string name)
    {
        if(FreeCadRoot == null) return null;
        string d = Path.Combine(FreeCadRoot, name);
        return Directory.Exists(d) ? d : null;
    }
}
