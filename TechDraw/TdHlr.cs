using SolveSpace.Geometry;

namespace SolveSpaceCad.TechDraw;

/// <summary>A triangle of the solid: its corners, the surface normals there (zero when unknown,
/// as for STL meshes) and the face it belongs to (0 when unknown).</summary>
public readonly record struct TdTri(Vector A, Vector B, Vector C, Vector NA, Vector NB, Vector NC, uint Face)
{
    public Vector Normal => B.Minus(A).Cross(C.Minus(A)).WithMagnitude(1);
    public Vector this[int i] => i == 0 ? A : i == 1 ? B : C;
    public Vector VN(int i)
    {
        Vector n = i == 0 ? NA : i == 1 ? NB : NC;
        return n.MagSquared() > 1e-20 ? n.WithMagnitude(1) : Vector.Zero;
    }
}

/// <summary>The axes of a view: right and up on the paper, and toward the viewer.</summary>
public readonly record struct TdFrame(Vector R, Vector U, Vector D)
{
    public Point2d Project(Vector p) => new(p.Dot(R), p.Dot(U));
    public double Depth(Vector p) => p.Dot(D);

    /// <summary>A frame looking along -<paramref name="toViewer"/>, with <paramref name="up"/> as
    /// close to up on the paper as it can be.</summary>
    public static TdFrame From(Vector toViewer, Vector up)
    {
        Vector d = toViewer.WithMagnitude(1);
        Vector u = up.Minus(d.ScaledBy(up.Dot(d)));
        if(u.Magnitude() < 1e-9) u = (Math.Abs(d.Z) < 0.9 ? Vector.UnitZ : Vector.UnitY).Minus(d.ScaledBy(d.Z));
        u = u.WithMagnitude(1);
        return new TdFrame(u.Cross(d), u, d);
    }
}

/// <summary>A drawn edge of a view: a polyline in view coordinates (model millimeters on the
/// view's plane), with the 3d points it came from. Circles and arcs are recognized, for radius
/// and diameter dimensions and for true circles in DXF.</summary>
public sealed class TdEdge
{
    public TdLine Kind;
    public List<Point2d> P = new();
    public List<Vector> P3 = new();
    public bool Closed;
    public bool IsCircle;           // a circle or an arc
    public Point2d Center;
    public double Radius;
    public Vector Center3;

    public bool IsStraight => P.Count == 2;
}

/// <summary>
/// Hidden line removal on a triangle mesh (what OCC's HLRBRep does for FreeCAD's TechDraw):
/// the edges where the surface has a crease, the smooth edges between faces, and the outline
/// (silhouette) for this direction, each split where it goes behind the solid.
/// </summary>
public static class TdHlr
{
    public sealed class Options
    {
        public bool Hidden = false, Smooth = false;
        /// <summary>A crease sharper than this (degrees) is an edge, where faces are not known.</summary>
        public double CreaseDeg = 30;
        /// <summary>Something else that hides points (the section's cut face).</summary>
        public Func<Vector, bool> Occluder;
        /// <summary>Edges not to draw (those made by cutting the mesh).</summary>
        public Func<Vector, Vector, bool> Skip;
    }

    public static List<TdEdge> Run(IReadOnlyList<TdTri> tris, TdFrame f, Options opt)
    {
        var edges = new List<TdEdge>();
        if(tris.Count == 0) return edges;

        // Bounding size, for the tolerances.
        Vector min = new(double.MaxValue, double.MaxValue, double.MaxValue), max = min.ScaledBy(-1);
        foreach(TdTri t in tris) for(int i = 0; i < 3; i++) { Vector p = t[i]; min = new Vector(Math.Min(min.X, p.X), Math.Min(min.Y, p.Y), Math.Min(min.Z, p.Z)); max = new Vector(Math.Max(max.X, p.X), Math.Max(max.Y, p.Y), Math.Max(max.Z, p.Z)); }
        double size = Math.Max(max.Minus(min).Magnitude(), 1e-6);

        // ---- the edges of the mesh, with the triangles on each side ----
        double q = size * 1e-7;
        var vid = new Dictionary<(long, long, long), int>();
        int Vid(Vector p)
        {
            var k = ((long)Math.Round(p.X / q), (long)Math.Round(p.Y / q), (long)Math.Round(p.Z / q));
            if(!vid.TryGetValue(k, out int id)) { id = vid.Count; vid[k] = id; }
            return id;
        }
        var edgeTris = new Dictionary<(int, int), List<(int Tri, int I, int J)>>();
        var triVid = new int[tris.Count * 3];
        for(int t = 0; t < tris.Count; t++) {
            for(int i = 0; i < 3; i++) triVid[t * 3 + i] = Vid(tris[t][i]);
            for(int i = 0; i < 3; i++) {
                int a = triVid[t * 3 + i], b = triVid[t * 3 + (i + 1) % 3];
                if(a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                if(!edgeTris.TryGetValue(key, out var l)) edgeTris[key] = l = new List<(int, int, int)>(2);
                l.Add((t, i, (i + 1) % 3));
            }
        }

        // ---- which of them are drawn ----
        var feature = new List<(Vector A, Vector B, TdLine Kind)>();
        double creaseCos = Math.Cos(opt.CreaseDeg * Math.PI / 180), smoothCos = Math.Cos(3 * Math.PI / 180);
        foreach(var (key, l) in edgeTris) {
            var (t0, i0, j0) = l[0];
            Vector a = tris[t0][i0], b = tris[t0][j0];
            if(opt.Skip != null && opt.Skip(a, b)) continue;
            if(l.Count != 2) {
                feature.Add((a, b, TdLine.Visible));
                continue;
            }
            var (t1, i1, j1) = l[1];
            TdTri ta = tris[t0], tb = tris[t1];
            Vector na = ta.Normal, nb = tb.Normal;
            if(double.IsNaN(na.X) || double.IsNaN(nb.X)) continue;
            double sa = na.Dot(f.D), sb = nb.Dot(f.D);
            bool silhouette = (sa > 1e-9 && sb < -1e-9) || (sa < -1e-9 && sb > 1e-9);

            bool sameFace = ta.Face != 0 && ta.Face == tb.Face;
            bool crease = false, smooth = false;
            if(!sameFace) {
                // The surface normals at both ends of the edge, from each side: where they agree,
                // the faces meet smoothly (a tangent edge); where they don't, it's a crease.
                int ka = triVid[t0 * 3 + i0];
                int ia = ka == triVid[t1 * 3 + i1] ? i1 : j1, ib = ia == i1 ? j1 : i1;
                Vector a0 = ta.VN(i0), a1 = ta.VN(j0), b0 = tb.VN(ia), b1 = tb.VN(ib);
                if(a0.MagSquared() > 0 && a1.MagSquared() > 0 && b0.MagSquared() > 0 && b1.MagSquared() > 0) {
                    bool agree = a0.Dot(b0) > smoothCos && a1.Dot(b1) > smoothCos;
                    crease = !agree;
                    smooth = agree;
                } else if(ta.Face != 0 && tb.Face != 0) {
                    crease = na.Dot(nb) < smoothCos;
                    smooth = !crease;
                } else {
                    crease = na.Dot(nb) < creaseCos;
                }
            }
            if(crease) feature.Add((a, b, TdLine.Visible));
            else if(silhouette) feature.Add((a, b, TdLine.Visible));
            else if(smooth && opt.Smooth) feature.Add((a, b, TdLine.Smooth));
        }

        // ---- visibility ----
        var vis = new Visibility(tris, f, size, opt.Occluder);
        double viewSize = Math.Max(vis.Width, vis.Height);
        double step = Math.Max(viewSize / 300, 1e-9);
        var segs = new List<(Vector A, Vector B, TdLine Kind)>();
        foreach(var (a, b, kind) in feature) {
            Point2d pa = f.Project(a), pb = f.Project(b);
            double len = pa.DistanceTo(pb);
            if(len < 1e-12) continue;   // seen end-on
            int n = Math.Max(1, (int)Math.Ceiling(len / step));
            Vector At(double t) => a.Plus(b.Minus(a).ScaledBy(t));
            bool prev = vis.Visible(At(0));
            double runStart = 0, t0 = 0;
            for(int i = 1; i <= n; i++) {
                double t1 = (double)i / n;
                bool cur = vis.Visible(At(t1));
                if(cur != prev) {
                    // Where it changes, to a fraction of a step.
                    double lo = t0, hi = t1;
                    for(int k = 0; k < 12; k++) {
                        double mid = (lo + hi) / 2;
                        if(vis.Visible(At(mid)) == prev) lo = mid; else hi = mid;
                    }
                    double tc = (lo + hi) / 2;
                    Emit(runStart, tc, prev);
                    runStart = tc;
                    prev = cur;
                }
                t0 = t1;
            }
            Emit(runStart, 1, prev);

            void Emit(double s, double e, bool visible)
            {
                if(e - s < 1e-9) return;
                if(visible) segs.Add((At(s), At(e), kind));
                else if(opt.Hidden && kind != TdLine.Smooth) segs.Add((At(s), At(e), TdLine.Hidden));
            }
        }

        foreach(TdEdge e in Chain(segs, f, size)) {
            Simplify(e, size * 1e-7);
            DetectCircle(e, size, f);
            edges.Add(e);
        }
        return edges;
    }

    // ---- depth test ----------------------------------------------------------------------------------
    /// <summary>The triangles projected onto the view and bucketed in a grid, to tell whether
    /// something is in front of a point.</summary>
    sealed class Visibility
    {
        readonly double[] _u, _v, _d;    // per triangle corner
        readonly double[] _inv;          // 1 / twice the projected area
        readonly List<int>[] _cells;
        readonly int _nx, _ny;
        readonly double _x0, _y0, _cw, _ch, _eps;
        readonly TdFrame _f;
        readonly Func<Vector, bool> _occluder;
        public readonly double Width, Height;

        public Visibility(IReadOnlyList<TdTri> tris, TdFrame f, double size, Func<Vector, bool> occluder)
        {
            _f = f;
            _occluder = occluder;
            _eps = size * 2e-6;
            int n = tris.Count;
            _u = new double[n * 3]; _v = new double[n * 3]; _d = new double[n * 3]; _inv = new double[n];
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for(int t = 0; t < n; t++) {
                for(int i = 0; i < 3; i++) {
                    Vector p = tris[t][i];
                    _u[t * 3 + i] = p.Dot(f.R); _v[t * 3 + i] = p.Dot(f.U); _d[t * 3 + i] = p.Dot(f.D);
                    x0 = Math.Min(x0, _u[t * 3 + i]); x1 = Math.Max(x1, _u[t * 3 + i]);
                    y0 = Math.Min(y0, _v[t * 3 + i]); y1 = Math.Max(y1, _v[t * 3 + i]);
                }
                double area2 = (_u[t * 3 + 1] - _u[t * 3]) * (_v[t * 3 + 2] - _v[t * 3]) - (_u[t * 3 + 2] - _u[t * 3]) * (_v[t * 3 + 1] - _v[t * 3]);
                _inv[t] = Math.Abs(area2) < size * size * 1e-14 ? 0 : 1 / area2;
            }
            Width = x1 - x0; Height = y1 - y0;
            int cells = (int)Math.Clamp(Math.Sqrt(n) * 1.5, 1, 400);
            _nx = Math.Max(1, (int)(cells * Math.Sqrt(Math.Max(Width, 1e-9) / Math.Max(Height, 1e-9))));
            _ny = Math.Max(1, (int)(cells * cells / (double)_nx));
            _nx = Math.Min(_nx, 600); _ny = Math.Min(_ny, 600);
            _x0 = x0; _y0 = y0;
            _cw = Math.Max(Width, 1e-9) / _nx; _ch = Math.Max(Height, 1e-9) / _ny;
            _cells = new List<int>[_nx * _ny];
            for(int t = 0; t < n; t++) {
                if(_inv[t] == 0) continue;
                double tx0 = Math.Min(_u[t * 3], Math.Min(_u[t * 3 + 1], _u[t * 3 + 2])), tx1 = Math.Max(_u[t * 3], Math.Max(_u[t * 3 + 1], _u[t * 3 + 2]));
                double ty0 = Math.Min(_v[t * 3], Math.Min(_v[t * 3 + 1], _v[t * 3 + 2])), ty1 = Math.Max(_v[t * 3], Math.Max(_v[t * 3 + 1], _v[t * 3 + 2]));
                int cx0 = CellX(tx0), cx1 = CellX(tx1), cy0 = CellY(ty0), cy1 = CellY(ty1);
                for(int cy = cy0; cy <= cy1; cy++)
                    for(int cx = cx0; cx <= cx1; cx++)
                        (_cells[cy * _nx + cx] ??= new List<int>()).Add(t);
            }
        }

        int CellX(double u) => Math.Clamp((int)((u - _x0) / _cw), 0, _nx - 1);
        int CellY(double v) => Math.Clamp((int)((v - _y0) / _ch), 0, _ny - 1);

        public bool Visible(Vector p)
        {
            if(_occluder != null && _occluder(p)) return false;
            double u = p.Dot(_f.R), v = p.Dot(_f.U), d = p.Dot(_f.D);
            List<int> l = _cells[CellY(v) * _nx + CellX(u)];
            if(l == null) return true;
            foreach(int t in l) {
                int k = t * 3;
                double ax = _u[k], ay = _v[k];
                double l1 = ((_u[k + 1] - ax) * (v - ay) - (_v[k + 1] - ay) * (u - ax)) * _inv[t];
                double l2 = ((u - ax) * (_v[k + 2] - ay) - (v - ay) * (_u[k + 2] - ax)) * _inv[t];
                // l2: weight of corner 1, l1: weight of corner 2.
                if(l1 < -1e-9 || l2 < -1e-9 || l1 + l2 > 1 + 1e-9) continue;
                double dt = _d[k] + (_d[k + 1] - _d[k]) * l2 + (_d[k + 2] - _d[k]) * l1;
                if(dt > d + _eps) return false;
            }
            return true;
        }
    }

    // ---- chains -------------------------------------------------------------------------------------
    /// <summary>Join the segments of each kind into polylines, end to end.</summary>
    static IEnumerable<TdEdge> Chain(List<(Vector A, Vector B, TdLine Kind)> segs, TdFrame f, double size)
    {
        double q = size * 1e-6;
        foreach(var group in segs.GroupBy(s => s.Kind)) {
            var list = group.ToList();
            var ends = new Dictionary<(long, long), List<int>>();
            (long, long) Key(Vector p) { Point2d u = f.Project(p); return ((long)Math.Round(u.X / q), (long)Math.Round(u.Y / q)); }
            for(int i = 0; i < list.Count; i++) {
                foreach(var k in new[] { Key(list[i].A), Key(list[i].B) }) {
                    if(!ends.TryGetValue(k, out var l)) ends[k] = l = new List<int>(2);
                    l.Add(i);
                }
            }
            var used = new bool[list.Count];
            int Next((long, long) at, int except)
            {
                var l = ends[at];
                if(l.Count != 2) return -1;   // a branch or an end: the chain stops
                int o = l[0] == except ? l[1] : l[0];
                return used[o] ? -1 : o;
            }
            IEnumerable<int> Starts() => Enumerable.Range(0, list.Count).OrderBy(i => ends[Key(list[i].A)].Count == 2 && ends[Key(list[i].B)].Count == 2 ? 1 : 0);
            foreach(int s in Starts()) {
                if(used[s]) continue;
                used[s] = true;
                var pts = new LinkedList<Vector>(new[] { list[s].A, list[s].B });
                // Forward from B, then backward from A.
                for(int dir = 0; dir < 2; dir++) {
                    int cur = s;
                    Vector tip = dir == 0 ? list[s].B : list[s].A;
                    while(true) {
                        int n = Next(Key(tip), cur);
                        if(n < 0) break;
                        used[n] = true;
                        Vector other = Key(list[n].A) == Key(tip) ? list[n].B : list[n].A;
                        if(dir == 0) pts.AddLast(other); else pts.AddFirst(other);
                        tip = other;
                        cur = n;
                    }
                }
                var e = new TdEdge { Kind = group.Key, P3 = pts.ToList() };
                if(e.P3.Count > 2 && Key(e.P3[0]) == Key(e.P3[^1])) { e.Closed = true; e.P3.RemoveAt(e.P3.Count - 1); }
                e.P = e.P3.Select(f.Project).ToList();
                yield return e;
            }
        }
    }

    /// <summary>Drop the points that lie on the straight line through their neighbors.</summary>
    static void Simplify(TdEdge e, double tol)
    {
        if(e.P.Count < 3) return;
        var p = new List<Point2d> { e.P[0] };
        var p3 = new List<Vector> { e.P3[0] };
        for(int i = 1; i < e.P.Count - 1; i++) {
            Point2d a = p[^1], b = e.P[i], c = e.P[i + 1];
            Point2d d = c.Minus(a);
            double m = d.Magnitude();
            bool collinear = m > 1e-15 && Math.Abs(d.X * (b.Y - a.Y) - d.Y * (b.X - a.X)) / m < tol
                && b.Minus(a).Dot(d) > 0 && c.Minus(b).Dot(d) > 0;
            if(collinear) continue;
            p.Add(b); p3.Add(e.P3[i]);
        }
        p.Add(e.P[^1]); p3.Add(e.P3[^1]);
        e.P = p; e.P3 = p3;
    }

    /// <summary>A chain whose points all lie on one circle is a circle (closed) or an arc.</summary>
    static void DetectCircle(TdEdge e, double size, TdFrame f)
    {
        int n = e.P.Count;
        if(n < 6) return;
        Point2d a = e.P[0], b = e.P[n / 3], c = e.P[2 * n / 3];
        if(!Circumcircle(a, b, c, out Point2d ctr, out double r)) return;
        if(r > size * 10 || r < size * 1e-6) return;
        double tol = Math.Max(r * 2e-3, size * 1e-6);
        foreach(Point2d p in e.P) if(Math.Abs(p.DistanceTo(ctr) - r) > tol) return;
        // The points must go round one way.
        double turn = 0;
        for(int i = 0; i + 1 < n + (e.Closed ? 1 : 0); i++) {
            Point2d u = e.P[i].Minus(ctr), v = e.P[(i + 1) % n].Minus(ctr);
            turn += Math.Atan2(u.X * v.Y - u.Y * v.X, u.Dot(v));
        }
        double expected = 0;
        for(int i = 0; i + 1 < n + (e.Closed ? 1 : 0); i++) expected += Math.Abs(Math.Atan2(
            e.P[i].Minus(ctr).X * e.P[(i + 1) % n].Minus(ctr).Y - e.P[i].Minus(ctr).Y * e.P[(i + 1) % n].Minus(ctr).X,
            e.P[i].Minus(ctr).Dot(e.P[(i + 1) % n].Minus(ctr))));
        if(Math.Abs(Math.Abs(turn) - expected) > 1e-6) return;
        e.IsCircle = true;
        e.Center = ctr;
        e.Radius = r;
        // The center in 3d: the 2d center, at the mean depth of the points (the circle's plane
        // faces the viewer when it shows as a circle).
        double depth = 0;
        foreach(Vector p in e.P3) depth += f.Depth(p);
        depth /= e.P3.Count;
        Vector c3 = f.R.ScaledBy(ctr.X).Plus(f.U.ScaledBy(ctr.Y)).Plus(f.D.ScaledBy(depth));
        e.Center3 = c3;
    }

    public static bool Circumcircle(Point2d a, Point2d b, Point2d c, out Point2d center, out double r)
    {
        double d = 2 * (a.X * (b.Y - c.Y) + b.X * (c.Y - a.Y) + c.X * (a.Y - b.Y));
        center = default;
        r = 0;
        if(Math.Abs(d) < 1e-14) return false;
        double a2 = a.MagSquared(), b2 = b.MagSquared(), c2 = c.MagSquared();
        center = new Point2d((a2 * (b.Y - c.Y) + b2 * (c.Y - a.Y) + c2 * (a.Y - b.Y)) / d,
                             (a2 * (c.X - b.X) + b2 * (a.X - c.X) + c2 * (b.X - a.X)) / d);
        r = center.DistanceTo(a);
        return true;
    }
}
