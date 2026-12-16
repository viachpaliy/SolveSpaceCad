using SolveSpace.CAM;
using SolveSpace.Surfaces;

namespace SolveSpaceCad.Model;

/// <summary>
/// The triangle meshes of linked STL files, read with SolveSpace.Net.CAM's STL reader (ASCII and
/// binary). A file is read again only when it changes on disk.
/// </summary>
public static class LinkedMeshes
{
    static readonly Dictionary<string, (DateTime time, long length, SMesh mesh)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object Lock = new();

    public static bool IsMeshFile(string file) =>
        !string.IsNullOrEmpty(file) && Path.GetExtension(file).Equals(".stl", StringComparison.OrdinalIgnoreCase);

    /// <summary>The mesh in the file, or null if it can't be read.</summary>
    public static SMesh Read(string file)
    {
        if(string.IsNullOrEmpty(file)) return null;
        try {
            var fi = new FileInfo(file);
            if(!fi.Exists) return null;
            lock(Lock) {
                if(Cache.TryGetValue(fi.FullName, out var c) && c.time == fi.LastWriteTimeUtc && c.length == fi.Length)
                    return c.mesh;
                SMesh m = StlReader.ReadMesh(fi.FullName);
                Cache[fi.FullName] = (fi.LastWriteTimeUtc, fi.Length, m);
                return m;
            }
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine($"can't read {file}: {ex.Message}");
            return null;
        }
    }
}
