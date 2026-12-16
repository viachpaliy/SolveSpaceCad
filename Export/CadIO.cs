using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.Formats.Pdf;
using ACadSharp.Formats.Svg;
using ACadSharp.IO;
using CSMath;
using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;
using SolveSpaceCad.UI;
using AcColor = ACadSharp.Color;
using AcEntity = ACadSharp.Entities.Entity;
using AcPoint = ACadSharp.Entities.Point;
using Entity = SolveSpaceCad.Model.Entity;

namespace SolveSpaceCad.Export;

/// <summary>
/// Exchange with other CAD programs through ACadSharp: export of the 2d view, the 3d wireframe and
/// the triangle mesh, and import of DXF and DWG drawings as sketch entities.
/// </summary>
public static class CadIO
{
    static Sketch SK => SS.SK;

    // ---- export ----------------------------------------------------------------------------
    /// <summary>A plane to project onto: the 2d view, or (for a wireframe) none.</summary>
    sealed class Projection
    {
        public Vector U = Vector.UnitX, V = Vector.UnitY, N = Vector.UnitZ;
        public bool Flat;
        public XYZ Map(Vector p) => Flat ? new XYZ(p.Dot(U), p.Dot(V), 0) : new XYZ(p.X, p.Y, p.Z);
        public Vector MapV(Vector p) => Flat ? new Vector(p.Dot(U), p.Dot(V), 0) : p;
    }

    static AcColor ColorOf(RgbaColor c)
    {
        // Black and white stay "by layer" so that the drawing reads on any background.
        if((c.Red > 240 && c.Green > 240 && c.Blue > 240) || (c.Red < 15 && c.Green < 15 && c.Blue < 15)) return AcColor.ByLayer;
        return new AcColor(c.Red, c.Green, c.Blue);
    }

    static bool ExportableEntity(Entity e)
    {
        if(e.IsPoint || e.IsNormal || e.IsWorkplane || e.IsFace || e.IsDistance) return false;
        if(e.Construction) return false;
        if(!SS.GW.EntityIsVisible(e)) return false;
        Group g = SK.GetGroupOrNull(e.Group);
        if(g == null || g.H == H_.ReferencesGroup) return false;
        uint hs = e.Style != 0 ? e.Style : Style.ActiveGrp;
        Style st = SK.GetStyle(hs);
        if(!st.Exportable) return false;
        return true;
    }

    /// <summary>The entities as ACadSharp entities, projected onto the plane when it's flat.</summary>
    static CadDocument BuildDocument(Projection pr, bool withSolidEdges)
    {
        var doc = new CadDocument();
        double tol = Math.Max(Tolerances.ChordTolMm, 1e-3);
        foreach(Entity e in SK.Entities) {
            if(!ExportableEntity(e)) continue;
            uint hs = e.Style != 0 ? e.Style : Style.ActiveGrp;
            AcColor col = ColorOf(SK.GetStyle(hs).Color);
            foreach(AcEntity ae in ToCad(e, pr, tol)) {
                ae.Color = col;
                doc.Entities.Add(ae);
            }
        }
        if(withSolidEdges) {
            Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
            if(ag != null) {
                try { ag.GenerateDisplayItems(SK); } catch(Exception) { }
                if(ag.DisplayEdges != null && SS.GW.ShowEdges) {
                    AcColor col = ColorOf(SK.GetStyle(Style.SolidEdge).Color);
                    foreach(SEdge se in ag.DisplayEdges.L) {
                        doc.Entities.Add(new Line(pr.Map(se.A), pr.Map(se.B)) { Color = col });
                    }
                }
            }
        }
        return doc;
    }

    static IEnumerable<AcEntity> ToCad(Entity e, Projection pr, double tol)
    {
        switch(e.Type) {
            case EntityType.LineSegment: {
                Vector a = SK.GetEntity(e.Point[0]).PointGetNum(), b = SK.GetEntity(e.Point[1]).PointGetNum();
                yield return new Line(pr.Map(a), pr.Map(b));
                yield break;
            }
            case EntityType.Circle:
            case EntityType.ArcOfCircle: {
                Vector n = e.NormalEntity.NormalN();
                Vector c = SK.GetEntity(e.Point[0]).PointGetNum();
                // A true circle or arc only when it lies in the drawing's plane (no object coordinate systems).
                bool inPlane = Math.Abs(Math.Abs(pr.Flat ? n.Dot(pr.N) : n.Z) - 1) < 1e-6;
                if(inPlane) {
                    double r = e.CircleGetRadiusNum();
                    Vector cc = pr.MapV(c);
                    if(e.Type == EntityType.Circle) {
                        var ci = new Circle(new XYZ(cc.X, cc.Y, cc.Z), r);
                        yield return ci;
                    } else {
                        Vector s = pr.MapV(SK.GetEntity(e.Point[1]).PointGetNum()), f = pr.MapV(SK.GetEntity(e.Point[2]).PointGetNum());
                        // The arc runs anti-clockwise around its normal, from start to finish.
                        double nz = pr.Flat ? n.Dot(pr.N) : n.Z;
                        if(nz < 0) (s, f) = (f, s);
                        double a0 = Math.Atan2(s.Y - cc.Y, s.X - cc.X), a1 = Math.Atan2(f.Y - cc.Y, f.X - cc.X);
                        if(a0 < 0) a0 += 2 * Math.PI;
                        if(a1 < 0) a1 += 2 * Math.PI;
                        yield return new Arc(new XYZ(cc.X, cc.Y, cc.Z), r, a0, a1);
                    }
                    yield break;
                }
                goto default;
            }
            case EntityType.Cubic:
            case EntityType.CubicPeriodic: {
                SBezierList sbl = e.GetOrGenerateBezierCurves();
                foreach(SBezier sb in sbl.L) {
                    var sp = new Spline { Degree = sb.Deg };
                    for(int i = 0; i <= sb.Deg; i++) {
                        sp.ControlPoints.Add(pr.Map(sb.Ctrl[i]));
                        sp.Weights.Add(sb.Weight[i]);
                    }
                    for(int i = 0; i <= sb.Deg; i++) sp.Knots.Add(0);
                    for(int i = 0; i <= sb.Deg; i++) sp.Knots.Add(1);
                    yield return sp;
                }
                yield break;
            }
            default: {
                SEdgeList el = e.GetOrGenerateEdges();
                if(el == null) yield break;
                foreach(SEdge se in el.L) yield return new Line(pr.Map(se.A), pr.Map(se.B));
                yield break;
            }
        }
    }

    static void WriteDocument(CadDocument doc, string file)
    {
        string ext = Path.GetExtension(file).ToLowerInvariant();
        switch(ext) {
            case ".dwg":
                DwgWriter.Write(file, doc);
                break;
            case ".svg": {
                using var exp = new SvgExporter(file);
                exp.Export(doc);
                break;
            }
            case ".pdf": {
                using var exp = new PdfExporter(file);
                exp.AddModelSpace(doc);
                exp.Close();
                break;
            }
            default:
                DxfWriter.Write(file, doc, false);
                break;
        }
    }

    /// <summary>File → Export 2d View: the sketch as it's seen, flattened onto the screen.</summary>
    public static void ExportView(string file)
    {
        Camera cam = SS.GW.Cam;
        var pr = new Projection { U = cam.ProjRight, V = cam.ProjUp, N = cam.Normal, Flat = true };
        if(SS.GW.LockedInWorkplane()) {
            // Aligned with the workplane, the drawing is in the workplane's coordinates.
            Entity w = SK.GetEntity(SS.GW.ActiveWorkplane());
            Vector wn = w.NormalEntity.NormalN();
            if(Math.Abs(wn.Dot(cam.Normal)) > 0.999999) {
                pr.U = w.NormalEntity.NormalU(); pr.V = w.NormalEntity.NormalV(); pr.N = wn;
            }
        }
        WriteDocument(BuildDocument(pr, true), file);
    }

    /// <summary>File → Export 3d Wireframe: the entities in 3d.</summary>
    public static void ExportWireframe(string file)
    {
        WriteDocument(BuildDocument(new Projection { Flat = false }, true), file);
    }

    /// <summary>File → Export Triangle Mesh: STL, or Wavefront OBJ.</summary>
    public static void ExportMesh(string file)
    {
        Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
        if(ag == null) return;
        ag.GenerateDisplayItems(SK);
        SMesh m = ag.DisplayMesh;
        if(m == null || m.IsEmpty) throw new InvalidOperationException(I18n.T("Active group mesh is empty; nothing to export."));
        if(Path.GetExtension(file).Equals(".obj", StringComparison.OrdinalIgnoreCase)) {
            using var w = new StreamWriter(file);
            w.WriteLine("# Created by SolveSpace (C#)");
            int n = 1;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach(STriangle t in m.L) {
                foreach(Vector p in new[] { t.A, t.B, t.C })
                    w.WriteLine(string.Format(inv, "v {0:R} {1:R} {2:R}", p.X, p.Y, p.Z));
                w.WriteLine($"f {n} {n + 1} {n + 2}");
                n += 3;
            }
            return;
        }
        using(var w = new StreamWriter(file)) m.WriteStl(w);
    }

    // ---- import ----------------------------------------------------------------------------
    /// <summary>File → Import: the lines, arcs, circles, polylines and splines of a DXF or DWG file,
    /// as requests in the active workplane, with the points that touch made coincident.</summary>
    public static int Import(string file)
    {
        CadDocument doc = Path.GetExtension(file).Equals(".dwg", StringComparison.OrdinalIgnoreCase)
            ? DwgReader.Read(file) : DxfReader.Read(file);

        GraphicsWindow gw = SS.GW;
        SS.UndoRemember();
        var imp = new Importer(gw);
        foreach(AcEntity ae in doc.Entities) imp.Add(ae, 0);
        SK.MarkGroupDirty(SK.ActiveGroup);
        SS.GenerateAll(Sketch.Gen.All);
        gw.ZoomToFit(false);
        return imp.Count;
    }

    sealed class Importer
    {
        readonly GraphicsWindow _gw;
        readonly Vector _o, _u, _v;
        readonly Dictionary<(long, long), uint> _points = new();
        double _merge = 1e-6;
        public int Count;

        public Importer(GraphicsWindow gw)
        {
            _gw = gw;
            if(gw.LockedInWorkplane()) {
                Entity w = SK.GetEntity(gw.ActiveWorkplane());
                _o = w.WorkplaneGetOffset();
                _u = w.NormalEntity.NormalU();
                _v = w.NormalEntity.NormalV();
            } else {
                _o = Vector.Zero; _u = Vector.UnitX; _v = Vector.UnitY;
            }
        }

        Vector P(XYZ p) => _o.Plus(_u.ScaledBy(p.X)).Plus(_v.ScaledBy(p.Y));
        Vector P(double x, double y) => _o.Plus(_u.ScaledBy(x)).Plus(_v.ScaledBy(y));

        /// <summary>Make this new point coincident with one already imported at the same place.</summary>
        void Join(uint hp, Vector at)
        {
            var key = ((long)Math.Round(at.X / 1e-4), (long)Math.Round(at.Y / 1e-4) * 31 + (long)Math.Round(at.Z / 1e-4));
            if(_points.TryGetValue(key, out uint other)) {
                Entity eo = SK.GetEntityOrNull(other);
                if(eo != null && eo.PointGetNum().Minus(at).Magnitude() < 1e-3 + _merge)
                    _gw.ConstrainCoincident(hp, other);
            } else {
                _points[key] = hp;
            }
        }

        Entity NewRequest(RequestType t, int extraPoints = 0)
        {
            uint hr = _gw.AddRequest(t, false);
            if(extraPoints != 0) {
                Request r = SK.GetRequestOrNull(hr);
                r.ExtraPoints = extraPoints;
                SK.MarkGroupDirty(r.Group);
                SS.GenerateAll(Sketch.Gen.Regen);
            }
            Count++;
            return SK.GetEntity(H_.RequestEntity(hr, 0));
        }

        void AddLine(Vector a, Vector b)
        {
            if(a.Minus(b).Magnitude() < 1e-9) return;
            Entity e = NewRequest(RequestType.LineSegment);
            SK.GetEntity(e.Point[0]).PointForceTo(a);
            SK.GetEntity(e.Point[1]).PointForceTo(b);
            Join(e.Point[0], a);
            Join(e.Point[1], b);
        }

        void AddCircle(Vector c, double r)
        {
            Entity e = NewRequest(RequestType.Circle);
            SK.GetEntity(e.Point[0]).PointForceTo(c);
            SK.GetEntity(e.Distance).DistanceForceTo(r);
        }

        /// <summary>An arc anti-clockwise from start to finish, in the workplane.</summary>
        void AddArc(Vector c, Vector s, Vector f)
        {
            Entity e = NewRequest(RequestType.ArcOfCircle);
            SK.GetEntity(e.Point[0]).PointForceTo(c);
            SK.GetEntity(e.Point[1]).PointForceTo(s);
            SK.GetEntity(e.Point[2]).PointForceTo(f);
            Join(e.Point[1], s);
            Join(e.Point[2], f);
        }

        void AddCubic(Vector p0, Vector p1, Vector p2, Vector p3)
        {
            Entity e = NewRequest(RequestType.Cubic);
            SK.GetEntity(e.Point[0]).PointForceTo(p0);
            SK.GetEntity(e.Point[1]).PointForceTo(p1);
            SK.GetEntity(e.Point[2]).PointForceTo(p2);
            SK.GetEntity(e.Point[3]).PointForceTo(p3);
            Join(e.Point[0], p0);
            Join(e.Point[3], p3);
        }

        void AddBulge(XY a, XY b, double bulge, double elevation)
        {
            Vector pa = P(a.X, a.Y), pb = P(b.X, b.Y);
            if(Math.Abs(bulge) < 1e-9) { AddLine(pa, pb); return; }
            double theta = 4 * Math.Atan(bulge);
            double dx = b.X - a.X, dy = b.Y - a.Y, chord = Math.Sqrt(dx * dx + dy * dy);
            if(chord < 1e-12) return;
            double mx = (a.X + b.X) / 2, my = (a.Y + b.Y) / 2;
            double nx = -dy / chord, ny = dx / chord;
            double d = (chord / 2) / Math.Tan(theta / 2);
            Vector c = P(mx + nx * d, my + ny * d);
            if(bulge > 0) AddArc(c, pa, pb);
            else AddArc(c, pb, pa);
        }

        static bool NormalIsZ(XYZ n, out bool flipped)
        {
            flipped = n.Z < 0;
            return Math.Abs(n.X) < 1e-9 && Math.Abs(n.Y) < 1e-9;
        }

        /// <summary>A point in the object coordinate system with normal (0, 0, ±1).</summary>
        static XYZ Ocs(XYZ p, bool flipped) => flipped ? new XYZ(-p.X, p.Y, -p.Z) : p;

        public void Add(AcEntity ae, int depth)
        {
            switch(ae) {
                case Line l:
                    AddLine(P(l.StartPoint), P(l.EndPoint));
                    break;
                case Arc a: {
                    NormalIsZ(a.Normal, out bool fl);
                    XYZ c = a.Center;
                    double a0 = a.StartAngle, a1 = a.EndAngle, r = a.Radius;
                    XYZ s = new(c.X + r * Math.Cos(a0), c.Y + r * Math.Sin(a0), c.Z), f = new(c.X + r * Math.Cos(a1), c.Y + r * Math.Sin(a1), c.Z);
                    XYZ cw = Ocs(c, fl), sw = Ocs(s, fl), fw = Ocs(f, fl);
                    if(fl) AddArc(P(cw), P(fw), P(sw));
                    else AddArc(P(cw), P(sw), P(fw));
                    break;
                }
                case Circle ci: {
                    NormalIsZ(ci.Normal, out bool fl);
                    AddCircle(P(Ocs(ci.Center, fl)), ci.Radius);
                    break;
                }
                case LwPolyline pl: {
                    NormalIsZ(pl.Normal, out bool fl);
                    var vs = pl.Vertices;
                    int n = vs.Count;
                    if(n < 2) break;
                    int segs = pl.IsClosed ? n : n - 1;
                    for(int i = 0; i < segs; i++) {
                        var va = vs[i]; var vb = vs[(i + 1) % n];
                        XY pa = va.Location, pb = vb.Location;
                        double bulge = va.Bulge;
                        if(fl) { pa = new XY(-pa.X, pa.Y); pb = new XY(-pb.X, pb.Y); bulge = -bulge; }
                        AddBulge(pa, pb, bulge, pl.Elevation);
                    }
                    break;
                }
                case Polyline2D p2: {
                    var pts = p2.Vertices.Select(v => v.Location).ToList();
                    var bulges = p2.Vertices.Select(v => v.Bulge).ToList();
                    int n = pts.Count;
                    int segs = p2.IsClosed ? n : n - 1;
                    for(int i = 0; i < segs; i++) {
                        XYZ pa = pts[i], pb = pts[(i + 1) % n];
                        AddBulge(new XY(pa.X, pa.Y), new XY(pb.X, pb.Y), bulges[i], 0);
                    }
                    break;
                }
                case Polyline3D p3: {
                    var pts = p3.Vertices.Select(v => v.Location).ToList();
                    for(int i = 0; i + 1 < pts.Count; i++) AddLine(P(pts[i]), P(pts[i + 1]));
                    if(p3.IsClosed && pts.Count > 2) AddLine(P(pts[^1]), P(pts[0]));
                    break;
                }
                case Spline sp:
                    AddSpline(sp);
                    break;
                case Ellipse el: {
                    List<XYZ> pts = el.PolygonalVertexes(64);
                    for(int i = 0; i + 1 < pts.Count; i++) AddLine(P(pts[i]), P(pts[i + 1]));
                    break;
                }
                case AcPoint pt: {
                    Entity e = NewRequest(RequestType.DatumPoint);
                    e.PointForceTo(P(pt.Location));
                    break;
                }
                case Insert ins:
                    if(depth < 8) foreach(AcEntity x in ins.Explode()) Add(x, depth + 1);
                    break;
            }
        }

        /// <summary>A B-spline as Bezier pieces (by knot insertion); cubics become cubic requests.</summary>
        void AddSpline(Spline sp)
        {
            int p = sp.Degree;
            var ctrl = sp.ControlPoints;
            if(ctrl.Count < 2 || p < 1) {
                var fit = sp.FitPoints;
                for(int i = 0; i + 1 < fit.Count; i++) AddLine(P(fit[i]), P(fit[i + 1]));
                return;
            }
            var knots = new List<double>(sp.Knots);
            int nc = ctrl.Count;
            if(knots.Count != nc + p + 1) {
                // Clamped and uniform, when the file has no usable knots.
                knots.Clear();
                for(int i = 0; i <= p; i++) knots.Add(0);
                for(int i = 1; i < nc - p; i++) knots.Add(i);
                for(int i = 0; i <= p; i++) knots.Add(nc - p);
            }
            bool rational = sp.Weights.Count == nc && sp.Weights.Any(w => Math.Abs(w - 1) > 1e-9);
            // Homogeneous control points.
            var hp = new List<double[]>();
            for(int i = 0; i < nc; i++) {
                double w = sp.Weights.Count == nc ? sp.Weights[i] : 1;
                hp.Add(new[] { ctrl[i].X * w, ctrl[i].Y * w, ctrl[i].Z * w, w });
            }
            // Insert every interior knot until it has multiplicity p.
            for(int idx = p + 1; idx < knots.Count - p - 1;) {
                double u = knots[idx];
                int mult = 0;
                while(idx + mult < knots.Count && Math.Abs(knots[idx + mult] - u) < 1e-12) mult++;
                for(int m = mult; m < p; m++) InsertKnot(knots, hp, p, u);
                idx += Math.Max(mult, p);
                while(idx < knots.Count && Math.Abs(knots[idx] - u) < 1e-12) idx++;
            }
            int pieces = (hp.Count - 1) / p;
            for(int k = 0; k < pieces; k++) {
                var seg = hp.Skip(k * p).Take(p + 1).ToList();
                if(seg.Count < p + 1) break;
                if(!rational && p <= 3) {
                    Vector[] pts = seg.Select(h => P(h[0] / h[3], h[1] / h[3])).ToArray();
                    if(p == 1) AddLine(pts[0], pts[1]);
                    else if(p == 2) AddCubic(pts[0], pts[0].Plus(pts[1].Minus(pts[0]).ScaledBy(2.0 / 3)),
                                             pts[2].Plus(pts[1].Minus(pts[2]).ScaledBy(2.0 / 3)), pts[2]);
                    else AddCubic(pts[0], pts[1], pts[2], pts[3]);
                } else {
                    // Sample it: rational and high-degree pieces become lines.
                    Vector prev = Eval(seg, 0);
                    const int n = 16;
                    for(int i = 1; i <= n; i++) {
                        Vector q = Eval(seg, (double)i / n);
                        AddLine(prev, q);
                        prev = q;
                    }
                }
            }
        }

        Vector Eval(List<double[]> seg, double t)
        {
            // de Casteljau on the homogeneous points.
            var pts = seg.Select(a => (double[])a.Clone()).ToList();
            for(int r = 1; r < pts.Count; r++)
                for(int i = 0; i < pts.Count - r; i++)
                    for(int j = 0; j < 4; j++) pts[i][j] = (1 - t) * pts[i][j] + t * pts[i + 1][j];
            double[] h = pts[0];
            return P(h[0] / h[3], h[1] / h[3]);
        }

        static void InsertKnot(List<double> knots, List<double[]> cp, int p, double u)
        {
            int k = knots.FindLastIndex(x => x <= u);
            if(k >= knots.Count - p - 1) k = knots.Count - p - 2;
            var q = new List<double[]>();
            for(int i = 0; i <= k - p; i++) q.Add(cp[i]);
            for(int i = k - p + 1; i <= k; i++) {
                double den = knots[i + p] - knots[i];
                double a = den == 0 ? 0 : (u - knots[i]) / den;
                var v = new double[4];
                for(int j = 0; j < 4; j++) v[j] = (1 - a) * cp[i - 1][j] + a * cp[i][j];
                q.Add(v);
            }
            for(int i = k; i < cp.Count; i++) q.Add(cp[i]);
            cp.Clear();
            cp.AddRange(q);
            knots.Insert(k + 1, u);
        }
    }
}
