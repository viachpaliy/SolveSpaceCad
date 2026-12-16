using System.Globalization;
using SolveSpace.CAM;
using SolveSpace.Geometry;
using SolveSpace.Surfaces;

namespace SolveSpaceCad.Relief;

/// <summary>The stock: the mesh's bounding box, and the lowest point of the relief surface.</summary>
public sealed record Stock(double XMin, double XMax, double YMin, double YMax, double ZMin, double ZMax, double SurfMin);

public sealed class ReliefStats
{
    public int Lines, Passes;
    public double CutLength, RapidLength, Minutes, ZMin, Safe;
}

/// <summary>
/// The toolpaths of a relief mesh with SolveSpace.Net.CAM, and their G-code (a port of
/// ImageReliefCAM.py from the FreeCAD Image Relief workbench). The toolpaths are computed in model
/// coordinates and moved to the chosen work zero only when the G-code is written.
/// </summary>
public static class ReliefCam
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly (string key, string text)[] ToolTypes = {
        ("flat", "Flat end mill"),
        ("ball", "Ball end mill"),
        ("bull", "Bull nose (corner radius)"),
        ("vbit", "V-bit / engraving cone"),
    };

    public static readonly (string key, string text)[] Strategies = {
        ("raster_x", "Raster (parallel) along X"),
        ("raster_y", "Raster (parallel) along Y"),
        ("raster_xy", "Raster cross X + Y"),
        ("waterline", "Waterline (Z-level contours)"),
        ("rough", "Roughing (layered raster X)"),
        ("rough_finish", "Roughing + finishing raster X"),
    };

    public static readonly string[] ZeroX = { "left", "center", "right" };
    public static readonly string[] ZeroY = { "front", "center", "back" };

    static string TextOf((string key, string text)[] items, string key) =>
        items.FirstOrDefault(i => i.key == key).text ?? key;

    // ---- geometry ------------------------------------------------------------------------------
    public static STLSurf MeshToStl(SMesh mesh)
    {
        var stl = new STLSurf();
        foreach(STriangle t in mesh.L) stl.AddTriangle(t.A, t.B, t.C);
        return stl;
    }

    /// <summary>The stock box is the mesh's bounding box. The lowest point of the relief surface
    /// leaves out the flat bottom plate of a closed mesh.</summary>
    public static Stock StockInfo(SMesh mesh)
    {
        double xmin = double.MaxValue, ymin = double.MaxValue, zmin = double.MaxValue;
        double xmax = double.MinValue, ymax = double.MinValue, zmax = double.MinValue;
        foreach(STriangle t in mesh.L) {
            foreach(Vector p in new[] { t.A, t.B, t.C }) {
                xmin = Math.Min(xmin, p.X); xmax = Math.Max(xmax, p.X);
                ymin = Math.Min(ymin, p.Y); ymax = Math.Max(ymax, p.Y);
                zmin = Math.Min(zmin, p.Z); zmax = Math.Max(zmax, p.Z);
            }
        }
        if(mesh.L.Count == 0) throw new InvalidOperationException("The mesh is empty.");
        double surfMin = double.MaxValue;
        foreach(STriangle t in mesh.L) {
            foreach(Vector p in new[] { t.A, t.B, t.C })
                if(p.Z > zmin + 1e-6) surfMin = Math.Min(surfMin, p.Z);
        }
        if(surfMin == double.MaxValue) surfMin = zmin;
        return new Stock(xmin, xmax, ymin, ymax, zmin, zmax, surfMin);
    }

    /// <summary>The model coordinates of the work zero (G54 X0 Y0 Z0).</summary>
    public static Vector WorkOrigin(Stock s, ReliefGCodeSettings z)
    {
        int ix = Math.Max(0, Array.IndexOf(ZeroX, z.ZeroX));
        int iy = Math.Max(0, Array.IndexOf(ZeroY, z.ZeroY));
        double ox = new[] { s.XMin, (s.XMin + s.XMax) / 2, s.XMax }[ix];
        double oy = new[] { s.YMin, (s.YMin + s.YMax) / 2, s.YMax }[iy];
        double oz = z.ZeroZ == "top" ? s.ZMax : s.ZMin;
        return new Vector(ox + z.OffX, oy + z.OffY, oz + z.OffZ);
    }

    public static MillingCutter MakeCutter(ReliefGCodeSettings t)
    {
        double d = t.Diameter, length = t.Length;
        switch(t.ToolType) {
            case "flat": return new CylCutter(d, length);
            case "ball": return new BallCutter(d, length);
            case "bull": {
                double r = Math.Min(t.CornerRadius, d / 2.0 - 1e-3);
                if(r <= 1e-3) return new CylCutter(d, length);
                return new BullCutter(d, r, length);
            }
            case "vbit": return new ConeCutter(d, t.Angle / 2.0 * Math.PI / 180.0, length);
            default: throw new ArgumentException("Unknown tool type: " + t.ToolType);
        }
    }

    static List<double> FRange(double a, double b, double step)
    {
        if(step <= 0) throw new ArgumentException("Step must be > 0");
        int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(b - a) / step - 1e-9));
        var l = new List<double>(n + 1);
        for(int i = 0; i <= n; i++) l.Add(a + (b - a) * i / n);
        return l;
    }

    /// <summary>A zigzag XY polyline over the stock rectangle, sampled every <paramref name="sampling"/>
    /// mm, with the moves that connect the lines.</summary>
    public static List<(double x, double y)> Serpentine(Stock s, char axis, double stepover, double sampling)
    {
        List<double> main, cross;
        if(axis == 'x') { main = FRange(s.XMin, s.XMax, sampling); cross = FRange(s.YMin, s.YMax, stepover); }
        else { main = FRange(s.YMin, s.YMax, sampling); cross = FRange(s.XMin, s.XMax, stepover); }
        var reversed = Enumerable.Reverse(main).ToList();
        var uv = new List<(double, double)>();
        for(int i = 0; i < cross.Count; i++) {
            List<double> seq = i % 2 == 0 ? main : reversed;
            double c = cross[i];
            if(i > 0) {
                List<double> link = FRange(cross[i - 1], c, sampling);
                for(int k = 1; k < link.Count - 1; k++) uv.Add((seq[0], link[k]));
            }
            foreach(double m in seq) uv.Add((m, c));
        }
        return axis == 'x' ? uv : uv.Select(p => (p.Item2, p.Item1)).ToList();
    }

    /// <summary>Drop the cutter onto the surface at every XY point.</summary>
    public static List<Vector> DropCut(STLSurf stl, MillingCutter cutter, List<(double x, double y)> xy, double zFloor)
    {
        var bdc = new BatchDropCutter();
        bdc.SetSTL(stl);
        bdc.SetCutter(cutter);
        foreach(var (x, y) in xy) bdc.AppendPoint(new CLPoint(x, y, zFloor));
        bdc.Run();
        return bdc.GetCLPoints().Select(p => new Vector(p.X, p.Y, Math.Max(p.Z, zFloor))).ToList();
    }

    /// <summary>The Z levels from top - stepdown down to bottom, bottom included.</summary>
    public static List<double> Levels(double top, double bottom, double stepdown)
    {
        if(stepdown <= 0) throw new ArgumentException("Step-down must be > 0");
        var lv = new List<double>();
        double z = top - stepdown;
        while(z > bottom + 1e-6) { lv.Add(z); z -= stepdown; }
        lv.Add(bottom);
        return lv;
    }

    // ---- strategies ----------------------------------------------------------------------------
    /// <summary>The passes, each a polyline in model coordinates cut without lifting the tool; the
    /// tool retracts between passes.</summary>
    public static (List<List<Vector>> passes, Stock stock) ComputeToolpaths(SMesh mesh, ReliefGCodeSettings p,
                                                                          Action<string> progress = null)
    {
        void Report(string msg) => progress?.Invoke(msg);

        Stock stock = StockInfo(mesh);
        Report($"Preparing surface ({mesh.L.Count} triangles)...");
        STLSurf stl = MeshToStl(mesh);
        MillingCutter cutter = MakeCutter(p);

        string strategy = p.Strategy;
        double stepover = p.Stepover, sampling = p.Sampling, allowance = p.Allowance, minZ = p.MinZ;
        double zFloor = minZ;
        var passes = new List<List<Vector>>();

        List<Vector> Raster(char axis, double leave = 0.0)
        {
            Report($"Drop-cutter raster along {char.ToUpperInvariant(axis)}...");
            var xy = Serpentine(stock, axis, stepover, sampling);
            var pts = DropCut(stl, cutter, xy, zFloor - leave);
            return pts.Select(v => new Vector(v.X, v.Y, v.Z + leave)).ToList();
        }

        if(strategy is "raster_x" or "raster_xy") passes.Add(Raster('x'));
        if(strategy is "raster_y" or "raster_xy") passes.Add(Raster('y'));

        if(strategy is "rough" or "rough_finish") {
            List<Vector> surf = Raster('x', allowance);
            foreach(double lvl in Levels(stock.ZMax, minZ + allowance, p.StepDown))
                passes.Add(surf.Select(v => new Vector(v.X, v.Y, Math.Max(v.Z, lvl))).ToList());
            if(strategy == "rough_finish") passes.Add(Raster('x'));
        }

        if(strategy == "waterline") {
            List<double> levels = Levels(stock.ZMax, minZ, p.StepDown);
            for(int n = 0; n < levels.Count; n++) {
                double z = levels[n];
                Report(string.Format(Inv, "Waterline {0} / {1}  (Z {2:0.000})...", n + 1, levels.Count, z));
                var wl = new Waterline();
                wl.SetSTL(stl);
                wl.SetCutter(cutter);
                wl.SetSampling(sampling);
                wl.SetZ(z);
                wl.Run();
                foreach(var loop in wl.GetLoops()) {
                    var pts = loop.Select(v => new Vector(v.X, v.Y, z)).ToList();
                    if(pts.Count > 1) {
                        pts.Add(pts[0]);
                        passes.Add(pts);
                    }
                }
            }
        }

        if(passes.Count == 0) throw new InvalidOperationException($"No toolpath generated (strategy: {strategy})");

        if(p.Tolerance > 0) {
            Report("Simplifying toolpath...");
            passes = passes.Select(ps => Simplify(ps, p.Tolerance)).ToList();
        }
        return (passes, stock);
    }

    /// <summary>Leave out the points that are within <paramref name="tol"/> of the straight segment
    /// between the neighbours that are kept.</summary>
    public static List<Vector> Simplify(List<Vector> pts, double tol, int maxRun = 200)
    {
        if(pts.Count < 3) return new List<Vector>(pts);
        var outp = new List<Vector> { pts[0] };
        var run = new List<Vector>();
        foreach(Vector c in pts.Skip(1)) {
            Vector a = outp[^1];
            bool ok = run.Count < maxRun && run.All(b => DistToSeg(b, a, c) <= tol);
            if(ok) run.Add(c);
            else {
                outp.Add(run[^1]);
                run = new List<Vector> { c };
            }
        }
        if(run.Count > 0) outp.Add(run[^1]);
        return outp;
    }

    static double DistToSeg(Vector p, Vector a, Vector b)
    {
        Vector v = b.Minus(a), w = p.Minus(a);
        double vv = v.Dot(v);
        double t = vv == 0 ? 0.0 : Math.Max(0.0, Math.Min(1.0, w.Dot(v) / vv));
        return w.Minus(v.ScaledBy(t)).Magnitude();
    }

    // ---- G-code ----------------------------------------------------------------------------------
    static string F(double v)
    {
        string s = v.ToString("0.000", Inv).TrimEnd('0').TrimEnd('.');
        return s is "-0" or "" ? "0" : s;
    }

    static string CommentText(string s)
    {
        s = s.Replace('(', '[').Replace(')', ']').Replace(';', ',');
        return new string(s.Select(ch => ch >= 32 && ch < 127 ? ch : '_').ToArray());
    }

    /// <summary>The G-code (RS-274: GRBL, LinuxCNC and Mach3 read it), and its statistics.</summary>
    public static (string text, ReliefStats stats) ToGCode(List<List<Vector>> passes, Stock stock, ReliefGCodeSettings s,
                                                           Vector origin, string title = "Relief")
    {
        double ox = origin.X, oy = origin.Y, oz = origin.Z;
        double safe = stock.ZMax + s.SafeHeight - oz;
        double approach = s.Approach, feed = s.Feed, plunge = s.Plunge;
        int rpm = s.Rpm;

        string toolName = TextOf(ToolTypes, s.ToolType);
        string stratName = TextOf(Strategies, s.Strategy);
        var comments = new List<string> {
            $"{title} - generated by SolveSpace CAD Image Relief",
            $"Date: {DateTime.Now:yyyy-MM-dd HH:mm}",
            $"Tool T{s.ToolNumber}: {toolName} D={F(s.Diameter)} L={F(s.Length)}" +
                (s.ToolType == "bull" ? $" R={F(s.CornerRadius)}" : s.ToolType == "vbit" ? $" angle={F(s.Angle)} deg" : ""),
            $"Strategy: {stratName}, stepover {F(s.Stepover)}, sampling {F(s.Sampling)}",
            $"Stock: X {F(stock.XMin - ox)}..{F(stock.XMax - ox)}  Y {F(stock.YMin - oy)}..{F(stock.YMax - oy)}  " +
                $"Z {F(stock.ZMin - oz)}..{F(stock.ZMax - oz)} in work coords",
            $"Work zero: X {s.ZeroX}, Y {s.ZeroY}, Z {s.ZeroZ} of stock",
        };
        // Nested parentheses are not allowed inside G-code comments.
        var L = comments.Select(c => "(" + CommentText(c) + ")").ToList();
        L.Add("G21 G90 G17 G94");
        L.Add("G54");
        if(s.ToolChange) L.Add($"T{s.ToolNumber} M6");
        L.Add("G0 Z" + F(safe));
        L.Add($"S{rpm} {(s.Ccw ? "M4" : "M3")}");
        if(s.Dwell > 0) L.Add("G4 P" + F(s.Dwell));

        double cutLen = 0, plungeLen = 0, rapidLen = 0, zminWc = 1e30;
        Vector? cur = null;
        double? curF = null;

        void G1(double x, double y, double z, double f)
        {
            var words = new List<string> { "G1" };
            if(cur == null || Math.Abs(x - cur.Value.X) > 5e-4) words.Add("X" + F(x));
            if(cur == null || Math.Abs(y - cur.Value.Y) > 5e-4) words.Add("Y" + F(y));
            if(cur == null || Math.Abs(z - cur.Value.Z) > 5e-4) words.Add("Z" + F(z));
            if(words.Count == 1) return;
            if(f != curF) { words.Add("F" + F(f)); curF = f; }
            var to = new Vector(x, y, z);
            if(cur != null) cutLen += to.Minus(cur.Value).Magnitude();
            L.Add(string.Join(" ", words));
            cur = to;
        }

        foreach(List<Vector> pts in passes) {
            var wc = pts.Select(p => new Vector(p.X - ox, p.Y - oy, p.Z - oz)).ToList();
            double x0 = wc[0].X, y0 = wc[0].Y, z0 = wc[0].Z;
            // Retract, rapid above the start, rapid down to the approach height, plunge.
            if(cur != null) {
                if(cur.Value.Z < safe) {
                    L.Add("G0 Z" + F(safe));
                    rapidLen += safe - cur.Value.Z;
                }
                rapidLen += Math.Sqrt((x0 - cur.Value.X) * (x0 - cur.Value.X) + (y0 - cur.Value.Y) * (y0 - cur.Value.Y));
            }
            L.Add($"G0 X{F(x0)} Y{F(y0)}");
            double za = Math.Min(safe, z0 + approach);
            if(za < safe) L.Add("G0 Z" + F(za));
            rapidLen += safe - za;
            cur = new Vector(x0, y0, za);
            double before = cutLen;
            G1(x0, y0, z0, plunge);
            plungeLen += cutLen - before;
            foreach(Vector p in wc.Skip(1)) {
                G1(p.X, p.Y, p.Z, feed);
                if(p.Z < zminWc) zminWc = p.Z;
            }
            zminWc = Math.Min(zminWc, z0);
        }

        L.Add("G0 Z" + F(safe));
        L.Add("M5");
        if(s.ReturnHome) L.Add("G0 X0 Y0");
        L.Add("M30");
        L.Add("%");

        var stats = new ReliefStats {
            Lines = L.Count, Passes = passes.Count, CutLength = cutLen, RapidLength = rapidLen,
            Minutes = (cutLen - plungeLen) / feed + plungeLen / plunge, ZMin = zminWc, Safe = safe,
        };
        return (string.Join("\n", L) + "\n", stats);
    }
}
