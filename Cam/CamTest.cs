using System.Diagnostics;
using SolveSpace.Geometry;
using SolveSpaceCad.Model;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.Cam;

/// <summary>
/// A command-line check of the CAM module:
///   SolveSpaceCad --camtest &lt;file.slvs&gt; [out folder]
/// The last group of the file is activated, and every CAM operation is run on it with its
/// default settings. Each result is checked (no move below the bottom, rapids above the top) and,
/// with an out folder, written as G-code.
/// </summary>
internal static class CamTest
{
    public static int Run(string[] args)
    {
        if(args.Length < 1) { Console.WriteLine("usage: --camtest <file.slvs> [outdir]"); return 2; }
        var res = SlvsFile.Load(args[0]);
        if(res.LoadError || res.Sketch == null) { Console.WriteLine("can't load " + args[0]); return 2; }
        string outDir = args.Length > 1 ? args[1] : null;
        if(outDir != null) Directory.CreateDirectory(outDir);

        Sketch sk = res.Sketch;
        SS.SK = sk;
        foreach(Group g in sk.Groups) g.Clean = false;
        sk.RegenerateGroupOrder();
        sk.ActiveGroup = sk.GroupsInOrder.Last().H;
        sk.GenerateAll(Sketch.Gen.All);

        CamInput input = CamJob.CollectInput();
        Console.WriteLine($"{Path.GetFileName(args[0])}: {input.Curves.L.Count} curves, {input.Triangles.Count} triangles" +
                          (input.HasModel ? $", Z {input.ModelZMin:0.###}..{input.ModelZMax:0.###}" : "") +
                          (input.WorkplaneName != null ? $", workplane {input.WorkplaneName}" : ""));
        int bad = 0;
        foreach(CamOp op in Enum.GetValues<CamOp>()) {
            CamSettings s = CamJob.SettingsFor(op, input);
            var sw = Stopwatch.StartNew();
            try {
                CamResult r = CamJob.Generate(s, input);
                sw.Stop();
                string problem = Check(r);
                if(problem != null) bad++;
                Console.WriteLine($"{(problem == null ? "ok  " : "BAD ")} {op,-12} {r.Path.Count,6} moves  cut {r.CutLength,9:0.0} mm  " +
                                  $"{sw.ElapsedMilliseconds,6} ms{(problem != null ? "  " + problem : "")}");
                if(outDir != null) CamJob.WriteGCode(r, Path.Combine(outDir, op + ".nc"));
            } catch(InvalidOperationException ex) {
                // Not applicable to this model, such as drilling without circles.
                Console.WriteLine($"skip {op,-12} {ex.Message}");
            } catch(Exception ex) {
                bad++;
                Console.WriteLine($"EXC  {op,-12} {ex.GetType().Name}: {ex.Message}");
            }
        }
        return bad == 0 ? 0 : 1;
    }

    /// <summary>Null if the toolpath stays within its heights, otherwise what is wrong.</summary>
    static string Check(CamResult r)
    {
        CamSettings s = r.Settings;
        const double eps = 1e-6;
        // A V-bit carves to at most its cone height; drilling may go deeper by the drill's point.
        double floor = s.Op == CamOp.Drilling ? s.Bottom - s.ToolDiameter : s.Bottom;
        foreach(ToolpathSegment seg in r.Segments) {
            foreach(var p in new[] { r.Frame.ToMachine(seg.A), r.Frame.ToMachine(seg.B) }) {
                if(p.Z < floor - 1e-3) return $"move to Z{p.Z:0.###}, below the bottom";
                if(p.Z > s.SafeHeight + 1 + eps) return $"move to Z{p.Z:0.###}, above the safe height";
            }
            if(seg.Rapid) {
                Vector a = r.Frame.ToMachine(seg.A), b = r.Frame.ToMachine(seg.B);
                bool sideways = Math.Abs(a.X - b.X) > eps || Math.Abs(a.Y - b.Y) > eps;
                if(sideways && Math.Min(a.Z, b.Z) < s.Top - eps) return $"sideways rapid at Z{Math.Min(a.Z, b.Z):0.###}, below the top";
            }
        }
        return null;
    }
}
