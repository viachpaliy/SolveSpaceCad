using System.Diagnostics;
using SolveSpace.CAM;
using SolveSpace.Geometry;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.Relief;

/// <summary>
/// A command-line check of the Image Relief module:
///   SolveSpaceCad --relieftest &lt;image&gt; &lt;out folder&gt;
/// Builds the relief of the image, writes it as STL, links it into a new sketch that is saved and
/// loaded again, then runs every strategy and checks and writes its G-code.
/// </summary>
internal static class ReliefTest
{
    static int _bad;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "BAD ")} {what}");
        if(!ok) _bad++;
    }

    public static int Run(string[] args)
    {
        if(args.Length < 2) { Console.WriteLine("usage: --relieftest <image> <outdir>"); return 2; }
        string image = args[0], outDir = Path.GetFullPath(args[1]);
        Directory.CreateDirectory(outDir);

        // The relief.
        var (iw, ih) = ReliefMesh.ImageSize(image);
        var sw = Stopwatch.StartNew();
        double[,] gray = ReliefMesh.LoadGrayscale(image, 150);
        int rows = gray.GetLength(0), cols = gray.GetLength(1);
        double length = 100, width = 100.0 * ih / iw, height = 5, baseT = 1;
        SMesh mesh = ReliefMesh.Build(gray, length, width, height, baseT, invert: false, closed: true);
        Console.WriteLine($"image {iw} x {ih} px, grid {cols} x {rows}, {mesh.L.Count} triangles, {sw.ElapsedMilliseconds} ms");
        Check(mesh.L.Count == ReliefMesh.TriangleCount(cols, rows, true), "triangle count as the dialog predicts");
        Check(mesh.CountNakedEdges() == 0, "closed relief is watertight (no naked edges)");
        double vol = mesh.CalculateVolume();
        Check(vol > length * width * baseT && vol < length * width * (baseT + height), $"volume {vol:0} mm³ between base and full height");
        var mid = new Vector(length / 2, width / 2, 0);
        Check(mesh.L.All(t => t.Normal().Magnitude() == 0 || NormalOutward(t, mid)), "normals point outward");
        Check(Math.Abs(gray[0, cols - 1] - 1) < 1e-9, "transparent pixels count as white");
        SMesh open = ReliefMesh.Build(gray, length, width, height, baseT, invert: true, closed: false);
        Check(open.L.Count == ReliefMesh.TriangleCount(cols, rows, false), "open relief has only the top surface");

        string stl = Path.Combine(outDir, "relief.stl");
        ReliefMesh.WriteBinaryStl(mesh, stl);
        SMesh back = StlReader.ReadMesh(stl);
        Check(back.L.Count == mesh.L.Count, $"STL read back: {back.L.Count} triangles");

        // The relief linked into a sketch, saved and loaded again.
        Sketch sk = Sketch.NewFile();
        sk.RegenerateGroupOrder();
        var g = new Group {
            Type = GroupType.Linked, MeshCombine = CombineAs.Assemble, ImpFile = stl, Name = "relief",
            Order = sk.GroupsInOrder.Last().Order + 1, Color = RgbaColor.From(150, 150, 150),
        };
        g.H = sk.NextHandle(sk.Groups, x => x.H);
        sk.Groups.Add(g);
        sk.RegenerateGroupOrder();
        sk.ActiveGroup = g.H;
        foreach(Group gi in sk.Groups) gi.Clean = false;
        sk.GenerateAll(Sketch.Gen.All);
        g.GenerateDisplayItems(sk);
        Check(g.ThisMesh.L.Count == mesh.L.Count && g.DisplayMesh?.L.Count == mesh.L.Count, "linked group shows the mesh");
        string slvs = Path.Combine(outDir, "relief.slvs");
        SlvsFile.Save(sk, slvs);
        var re = SlvsFile.Load(slvs);
        Group g2 = re.Sketch.Groups.First(x => x.Type == GroupType.Linked);
        Check(g2.ImpFileRel == "relief.stl" && string.Equals(g2.ImpFile, stl, StringComparison.OrdinalIgnoreCase),
              $"link saved relative ('{g2.ImpFileRel}') and resolved on load");
        re.Sketch.RegenerateGroupOrder();
        re.Sketch.ActiveGroup = g2.H;
        foreach(Group gi in re.Sketch.Groups) gi.Clean = false;
        re.Sketch.GenerateAll(Sketch.Gen.All);
        Check(g2.ThisMesh.L.Count == mesh.L.Count, "reloaded sketch has the mesh");

        // G-code for every strategy.
        foreach(var (key, text) in ReliefCam.Strategies) {
            var s = new ReliefGCodeSettings { Strategy = key, Stepover = 1.0, Sampling = 0.5, Tolerance = 0.005 };
            Stock stock = ReliefCam.StockInfo(g2.ThisMesh);
            s.MinZ = stock.SurfMin;
            sw.Restart();
            var (passes, st) = ReliefCam.ComputeToolpaths(g2.ThisMesh, s);
            Vector origin = ReliefCam.WorkOrigin(st, s);
            var (gcode, stats) = ReliefCam.ToGCode(passes, st, s, origin, "relief");
            File.WriteAllText(Path.Combine(outDir, key + ".nc"), gcode);
            Toolpath tp = Toolpath.ParseGCode(gcode);
            double zmin = tp.Commands.Where(c => c.IsMove && c.Z.HasValue).Min(c => c.Z.Value);
            double floor = stock.SurfMin - origin.Z - 1e-3;
            bool ok = zmin >= floor && stats.Lines > 10 && Math.Abs(stats.Safe - s.SafeHeight) < 1e-9;
            Check(ok, $"{key,-12} {stats.Passes,4} passes {stats.Lines,7} lines  cut {stats.CutLength,8:0} mm  " +
                      $"{stats.Minutes,6:0.0} min  Z min {stats.ZMin:0.###} (floor {floor:0.###})  {sw.ElapsedMilliseconds} ms");
        }
        Console.WriteLine(_bad == 0 ? "all ok" : $"{_bad} bad");
        return _bad == 0 ? 0 : 1;
    }

    /// <summary>The top surface faces up, the bottom down, and the walls away from the middle.</summary>
    static bool NormalOutward(STriangle t, Vector mid)
    {
        Vector n = t.Normal();
        if(n.Z > 1e-9) return true;
        Vector c = t.A.Plus(t.B).Plus(t.C).ScaledBy(1.0 / 3);
        if(Math.Abs(n.Z) > 1e-9) return n.Z < 0 && Math.Abs(c.Z) < 1e-9;
        return n.Dot(new Vector(c.X - mid.X, c.Y - mid.Y, 0)) > 0;
    }
}
