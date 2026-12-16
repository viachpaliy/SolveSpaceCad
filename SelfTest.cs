using SolveSpaceCad.Model;

namespace SolveSpaceCad;

/// <summary>
/// A command-line check of the model against the original's files:
///   SolveSpaceCad --selftest &lt;file or folder of .slvs&gt; [out folder]
/// Each file is loaded, regenerated and solved; the solved parameters are compared with the
/// values that the original saved, and the file is saved again and reloaded.
/// </summary>
internal static class SelfTest
{
    public static int Run(string[] args)
    {
        if(args.Length < 1) { Console.WriteLine("usage: --selftest <file|dir> [outdir]"); return 2; }
        var files = Directory.Exists(args[0])
            ? Directory.GetFiles(args[0], "*.slvs", SearchOption.AllDirectories).OrderBy(f => f).ToArray()
            : new[] { args[0] };
        string outDir = args.Length > 1 ? args[1] : null;
        if(outDir != null) Directory.CreateDirectory(outDir);
        int ok = 0, bad = 0;
        foreach(string f in files) {
            try {
                var res = SlvsFile.Load(f);
                Sketch sk = res.Sketch;
                var stored = new Dictionary<uint, double>(sk.StoredParams);
                sk.RegenerateGroupOrder();
                sk.ActiveGroup = sk.GroupsInOrder.Last().H;
                sk.GenerateAll(Sketch.Gen.All);
                int mism = 0; double maxErr = 0; uint worst = 0;
                foreach(var kv in sk.AllParams) {
                    if(!stored.TryGetValue(kv.Key, out double v)) continue;
                    double err = Math.Abs(v - kv.Value.Value);
                    if(err > 1e-4 * Math.Max(1, Math.Abs(v))) { mism++; if(err > maxErr) { maxErr = err; worst = kv.Key; } }
                }
                int missing = stored.Keys.Count(k => sk.GetParamOrNull(k) == null);
                var solve = string.Join(",", sk.GroupsInOrder.Select(g => g.SolvedHow.ToString()[0]));
                int tris = 0;
                Group last = sk.GroupsInOrder.Last();
                last.GenerateDisplayItems(sk);
                tris = last.DisplayMesh?.Count ?? 0;
                string again = SlvsFile.SaveToString(sk, f);
                var re = SlvsFile.LoadFromString(again);
                bool roundOk = re.Sketch.Groups.Count == sk.Groups.Count && re.Sketch.Requests.Count == sk.Requests.Count &&
                               re.Sketch.Constraints.Count == sk.Constraints.Count && !re.LoadError;
                if(outDir != null) SlvsFile.Save(sk, Path.Combine(outDir, Path.GetFileName(f)));
                bool good = mism == 0 && missing == 0 && roundOk && !res.LoadError;
                if(good) ok++; else bad++;
                Console.WriteLine($"{(good ? "ok  " : "BAD ")} {Path.GetRelativePath(Path.GetDirectoryName(args[0]) ?? ".", f)}  " +
                    $"params={stored.Count} mismatch={mism} (max {maxErr:g3} @{worst:x8}) missing={missing} solve={solve} tris={tris}" +
                    $"{(res.LoadError ? " loadError" : "")}{(roundOk ? "" : " roundtrip!")}");
            } catch(Exception ex) {
                bad++;
                Console.WriteLine($"EXC  {f}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace?.Split('\n').FirstOrDefault()}");
            }
        }
        Console.WriteLine($"{ok} ok, {bad} bad");
        return bad == 0 ? 0 : 1;
    }
}
