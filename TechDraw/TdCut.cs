using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>
/// Cutting a mesh with a plane, for section views (DrawViewSection): the part behind the plane,
/// and the loops where the plane cuts the solid (the cut face, which is hatched).
/// </summary>
public static class TdCut
{
    /// <summary>The triangles, clipped to the side of the plane through <paramref name="p0"/> that
    /// <paramref name="keep"/> points to.</summary>
    public static List<TdTri> Clip(IReadOnlyList<TdTri> tris, Vector p0, Vector keep)
    {
        var result = new List<TdTri>(tris.Count);
        var poly = new List<(Vector P, Vector N)>(4);
        var outp = new List<(Vector P, Vector N)>(5);
        foreach(TdTri t in tris) {
            double s0 = t.A.Minus(p0).Dot(keep), s1 = t.B.Minus(p0).Dot(keep), s2 = t.C.Minus(p0).Dot(keep);
            if(s0 >= 0 && s1 >= 0 && s2 >= 0) { result.Add(t); continue; }
            if(s0 < 0 && s1 < 0 && s2 < 0) continue;
            poly.Clear();
            poly.Add((t.A, t.NA)); poly.Add((t.B, t.NB)); poly.Add((t.C, t.NC));
            double[] s = { s0, s1, s2 };
            outp.Clear();
            for(int i = 0; i < 3; i++) {
                int j = (i + 1) % 3;
                if(s[i] >= 0) outp.Add(poly[i]);
                if((s[i] >= 0) != (s[j] >= 0)) {
                    double k = s[i] / (s[i] - s[j]);
                    outp.Add((poly[i].P.Plus(poly[j].P.Minus(poly[i].P).ScaledBy(k)),
                              poly[i].N.Plus(poly[j].N.Minus(poly[i].N).ScaledBy(k))));
                }
            }
            for(int i = 1; i + 1 < outp.Count; i++)
                result.Add(new TdTri(outp[0].P, outp[i].P, outp[i + 1].P, outp[0].N, outp[i].N, outp[i + 1].N, t.Face));
        }
        return result;
    }

    /// <summary>The loops where the plane cuts the triangles, in the view's coordinates.</summary>
    public static List<List<Point2d>> Loops(IReadOnlyList<TdTri> tris, Vector p0, Vector normal, TdFrame f, double size)
    {
        var segs = new List<(Point2d A, Point2d B)>();
        foreach(TdTri t in tris) {
            double[] s = { t.A.Minus(p0).Dot(normal), t.B.Minus(p0).Dot(normal), t.C.Minus(p0).Dot(normal) };
            var pts = new List<Vector>(2);
            for(int i = 0; i < 3; i++) {
                int j = (i + 1) % 3;
                if((s[i] > 0) != (s[j] > 0)) {
                    double k = s[i] / (s[i] - s[j]);
                    pts.Add(t[i].Plus(t[j].Minus(t[i]).ScaledBy(k)));
                }
            }
            if(pts.Count == 2) {
                Point2d a = f.Project(pts[0]), b = f.Project(pts[1]);
                if(a.DistanceTo(b) > size * 1e-9) segs.Add((a, b));
            }
        }
        return JoinLoops(segs, size * 1e-6);
    }

    /// <summary>Join segments end to end into closed loops (open ones are kept as they are).</summary>
    public static List<List<Point2d>> JoinLoops(List<(Point2d A, Point2d B)> segs, double q)
    {
        var ends = new Dictionary<(long, long), List<int>>();
        (long, long) Key(Point2d p) => ((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q));
        for(int i = 0; i < segs.Count; i++) {
            foreach(var k in new[] { Key(segs[i].A), Key(segs[i].B) }) {
                if(!ends.TryGetValue(k, out var l)) ends[k] = l = new List<int>(2);
                l.Add(i);
            }
        }
        var used = new bool[segs.Count];
        var loops = new List<List<Point2d>>();
        for(int s = 0; s < segs.Count; s++) {
            if(used[s]) continue;
            used[s] = true;
            var loop = new List<Point2d> { segs[s].A, segs[s].B };
            Point2d tip = segs[s].B;
            while(true) {
                int next = -1;
                foreach(int o in ends[Key(tip)]) if(!used[o]) { next = o; break; }
                if(next < 0) break;
                used[next] = true;
                tip = Key(segs[next].A) == Key(tip) ? segs[next].B : segs[next].A;
                if(Key(tip) == Key(loop[0])) break;
                loop.Add(tip);
            }
            if(loop.Count >= 3) loops.Add(loop);
        }
        return loops;
    }

    /// <summary>Whether the point is inside the loops (even-odd).</summary>
    public static bool Inside(IReadOnlyList<IReadOnlyList<Point2d>> loops, Point2d p)
    {
        bool inside = false;
        foreach(var l in loops) {
            for(int i = 0, j = l.Count - 1; i < l.Count; j = i++) {
                Point2d a = l[i], b = l[j];
                if((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
        }
        return inside;
    }
}
