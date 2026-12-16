using SolveSpace.Geometry;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.Relief;

/// <summary>The size and options of a relief, as the relief dialog sets them.</summary>
public sealed record ReliefSize(double Length, double Width, double Height, double Base, int Resolution,
                                bool Invert, bool Closed, bool KeepAspect);

/// <summary>Relief from Image without the dialogs: used by the menu command and by macros.</summary>
public static class ReliefJob
{
    /// <summary>Where the STL of a relief of <paramref name="image"/> goes: next to the sketch, or
    /// next to the image while the sketch is unsaved; a new name, never an existing file.</summary>
    public static string StlPathFor(string image)
    {
        string dir = SS.SaveFile != null ? Path.GetDirectoryName(SS.SaveFile) : Path.GetDirectoryName(Path.GetFullPath(image));
        string name = "Relief_" + Path.GetFileNameWithoutExtension(image);
        string f = Path.Combine(dir!, name + ".stl");
        for(int i = 2; File.Exists(f); i++) f = Path.Combine(dir!, $"{name}-{i}.stl");
        return f;
    }

    /// <summary>Build the relief mesh of the image and write it as a binary STL; the number of
    /// triangles. Touches no sketch state, so it may run on a worker thread.</summary>
    public static int WriteStl(string image, ReliefSize v, string stl)
    {
        double[,] gray = ReliefMesh.LoadGrayscale(image, v.Resolution);
        var mesh = ReliefMesh.Build(gray, v.Length, v.Width, v.Height, v.Base, v.Invert, v.Closed);
        ReliefMesh.WriteBinaryStl(mesh, stl, "Relief " + Path.GetFileName(image));
        return mesh.L.Count;
    }

    /// <summary>Link the STL into the sketch as a new group at the origin, as File → Link does it;
    /// the new group, which becomes the active one.</summary>
    public static Group Link(string stl)
    {
        SS.GW.MenuGroup(Command.GroupLink, stl);
        // A new linked group is placed beside the model; the relief belongs at the origin, as made.
        Group rg = SS.SK.GetGroupOrNull(SS.SK.ActiveGroup);
        if(rg != null && rg.IsLinkedMesh) {
            for(int i = 0; i < 3; i++) SS.SK.GetParam(rg.Param(i)).Value = 0;
            foreach(Group gi in SS.SK.Groups) gi.Clean = false;
            SS.GenerateAll(Sketch.Gen.All);
        }
        return rg;
    }

    /// <summary>The meshes that relief G-code can be made for: every linked STL group, then the
    /// solid of the active group.</summary>
    public static List<ReliefMeshSource> MeshSources()
    {
        var l = new List<ReliefMeshSource>();
        if(SS.SK == null) return l;
        foreach(Group g in SS.SK.GroupsInOrder) {
            if(!g.IsLinkedMesh || g.ThisMesh.IsEmpty || g.Suppress) continue;
            l.Add(new ReliefMeshSource($"{g.DescriptionString()} ({Path.GetFileName(g.ImpFile)})", g.ThisMesh, g.Name));
        }
        Group ag = SS.SK.GetGroupOrNull(SS.SK.ActiveGroup);
        if(ag != null) {
            ag.GenerateDisplayItems(SS.SK);
            // Left out when it is just the active relief again.
            bool sameAsRelief = ag.IsLinkedMesh && ag.DisplayMesh?.L.Count == ag.ThisMesh.L.Count;
            if(ag.DisplayMesh != null && !ag.DisplayMesh.IsEmpty && !sameAsRelief)
                l.Add(new ReliefMeshSource($"Solid model of the active group ({ag.DescriptionString()})", ag.DisplayMesh,
                    SS.SaveFile != null ? Path.GetFileNameWithoutExtension(SS.SaveFile) : "model"));
        }
        return l;
    }

    /// <summary>The relief G-code of <paramref name="mesh"/>, written to <c>s.File</c> when it is set.
    /// Touches no sketch state, so it may run on a worker thread.</summary>
    public static ReliefGCodeResult GenerateGCode(SMesh mesh, ReliefGCodeSettings s, string title, Action<string> progress = null)
    {
        if(s.MinZAuto) s.MinZ = ReliefCam.StockInfo(mesh).SurfMin;
        var (passes, stock) = ReliefCam.ComputeToolpaths(mesh, s, progress);
        Vector origin = ReliefCam.WorkOrigin(stock, s);
        progress?.Invoke("Writing G-code...");
        var (text, stats) = ReliefCam.ToGCode(passes, stock, s, origin, title);
        if(!string.IsNullOrEmpty(s.File)) File.WriteAllText(s.File, text);
        return new ReliefGCodeResult(text, stats, origin, s.File, s.Preview, title);
    }
}
