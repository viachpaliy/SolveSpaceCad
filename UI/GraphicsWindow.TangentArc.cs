using SolveSpace.Geometry;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>
/// Sketch → Tangent Arc at Point (GraphicsWindow::MakeTangentArc of src/modify.cpp): rounds the
/// corner where two line segments or arcs of the active group and workplane meet with an arc
/// tangent to both. With <see cref="SS.TangentArcModify"/> the two curves are trimmed back to the
/// arc and keep their constraints; otherwise they become construction geometry and new, trimmed
/// copies are drawn.
/// </summary>
public sealed partial class GraphicsWindow
{
    /// <summary>A line segment or an arc, as a curve from the corner (t = 0) to its far end (t = 1).</summary>
    sealed class ParametricCurve
    {
        public bool IsLine;
        public Vector P0, P1;                 // line
        public Vector U, V;                   // arc: the plane
        public double R, Theta0, Theta1, DTheta;

        public static ParametricCurve From(Entity e, bool reverse)
        {
            var pc = new ParametricCurve();
            if(e.Type == EntityType.LineSegment) {
                pc.IsLine = true;
                pc.P0 = e.EndpointStart();
                pc.P1 = e.EndpointFinish();
                if(reverse) (pc.P0, pc.P1) = (pc.P1, pc.P0);
            } else {
                pc.P0 = e.Sk.GetEntity(e.Point[0]).PointGetNum();
                Vector pe = e.Sk.GetEntity(e.Point[1]).PointGetNum();
                pc.R = pe.Minus(pc.P0).Magnitude();
                e.ArcGetAngles(out pc.Theta0, out pc.Theta1, out pc.DTheta);
                if(reverse) {
                    (pc.Theta0, pc.Theta1) = (pc.Theta1, pc.Theta0);
                    pc.DTheta = -pc.DTheta;
                }
                Quaternion q = e.NormalEntity.NormalGetNum();
                pc.U = q.RotationU();
                pc.V = q.RotationV();
            }
            return pc;
        }

        /// <summary>How much of the curve the automatic radius may cut away.</summary>
        public double LengthForAuto() => IsLine ? P1.Minus(P0).Magnitude() / 3 : Math.Abs(DTheta) * R / 20;

        public Vector PointAt(double t)
        {
            if(IsLine) return P0.Plus(P1.Minus(P0).ScaledBy(t));
            double th = Theta0 + DTheta * t;
            return P0.Plus(U.ScaledBy(R * Math.Cos(th))).Plus(V.ScaledBy(R * Math.Sin(th)));
        }

        public Vector TangentAt(double t)
        {
            if(IsLine) return P1.Minus(P0);
            double th = Theta0 + DTheta * t;
            return U.ScaledBy(-R * Math.Sin(th)).Plus(V.ScaledBy(R * Math.Cos(th))).ScaledBy(DTheta);
        }
    }

    public void MakeTangentArc()
    {
        if(!LockedInWorkplane()) {
            SS.Error(T("Must be sketching in workplane to create tangent arc."));
            return;
        }
        GroupSelection();
        Vector pshared = E(Gs.Point[0]).PointGetNum();
        ClearSelection();

        // The two requests of this group and workplane, not construction, with an end at the point.
        var found = new List<(Request R, Entity E, bool AtFinish)>();
        foreach(Request r in SK.Requests) {
            if(r.Group != SK.ActiveGroup || r.Workplane != ActiveWorkplane() || r.Construction) continue;
            if(r.Type is not (RequestType.LineSegment or RequestType.ArcOfCircle)) continue;
            Entity e = SK.GetEntityOrNull(H_.RequestEntity(r.H, 0));
            if(e == null) continue;
            Vector ps = e.EndpointStart(), pf = e.EndpointFinish();
            if(ps.Equals(pshared) || pf.Equals(pshared)) found.Add((r, e, pf.Equals(pshared)));
        }
        if(found.Count != 2) {
            SS.Error(T("To create a tangent arc, select a point where two non-construction lines or circles " +
                       "in this group and workplane join."));
            return;
        }

        Vector wn = E(ActiveWorkplane()).NormalEntity.NormalN();
        var pc = new[] { ParametricCurve.From(found[0].E, found[0].AtFinish), ParametricCurve.From(found[1].E, found[1].AtFinish) };

        // Newton iterations for the arc, and where it meets the two curves (t back along each
        // from the corner). The radius is ramped up over most of the iterations, which helps
        // convergence, then held for a few more to polish.
        const int iters = 1000;
        double[] t = { 0, 0 }, tp = { 0, 0 };
        Vector pinter = Vector.Zero;
        double radius = 0, vv = 0;
        for(int i = 0; i < iters + 20; i++) {
            Vector p0 = pc[0].PointAt(t[0]), p1 = pc[1].PointAt(t[1]);
            Vector t0 = pc[0].TangentAt(t[0]), t1 = pc[1].TangentAt(t[1]);
            pinter = Vector.AtIntersectionOfLines(p0, p0.Plus(t0), p1, p1.Plus(t1));

            // The sign of vv: whether the shorter way round is clockwise or anti-clockwise.
            vv = t1.Dot(wn.Cross(t0).WithMagnitude(1));
            double dot = t0.WithMagnitude(1).Dot(t1.WithMagnitude(1));
            double theta = Math.Acos(Math.Clamp(dot, -1, 1));

            if(SS.TangentArcManual) {
                radius = SS.TangentArcRadius;
            } else {
                radius = 200 / Cam.Scale;
                radius = Math.Min(radius, pc[0].LengthForAuto() * Math.Tan(theta / 2));
                radius = Math.Min(radius, pc[1].LengthForAuto() * Math.Tan(theta / 2));
            }
            if(i < iters) radius *= 0.1 + 0.9 * i / iters;

            // From the intersection of the tangents to the ends of the arc, along each tangent.
            double el = radius / Math.Tan(theta / 2);
            Vector pa0 = pinter.Plus(t0.WithMagnitude(el)), pa1 = pinter.Plus(t1.WithMagnitude(el));
            tp[0] = t[0];
            tp[1] = t[1];
            t[0] += pa0.Minus(p0).DivProjected(t0);
            t[1] += pa1.Minus(p1).DivProjected(t1);
        }
        if(t[0] < 0.01 || t[0] > 0.99 || t[1] < 0.01 || t[1] > 0.99 ||
           Math.Abs(t[0] - tp[0]) > 1e-3 || Math.Abs(t[1] - tp[1]) > 1e-3 || double.IsNaN(t[0]) || double.IsNaN(t[1])) {
            SS.Error(T("Couldn't round this corner. Try a smaller radius, or try creating the desired geometry " +
                       "by hand with tangency constraints."));
            return;
        }

        // The center of the arc, and which of its ends meets which curve.
        Vector center = pc[0].PointAt(t[0]), v0inter = pinter.Minus(center);
        int a, b;
        if(vv < 0) {
            a = 1; b = 2;
            center = center.Minus(v0inter.Cross(wn).WithMagnitude(radius));
        } else {
            a = 2; b = 1;
            center = center.Plus(v0inter.Cross(wn).WithMagnitude(radius));
        }

        SS.UndoRemember();
        bool modify = SS.TangentArcModify;
        var oldRequests = new HashSet<uint> { found[0].R.H, found[1].R.H };

        uint harc = AddRequest(RequestType.ArcOfCircle, false);
        Entity earc = E(H_.RequestEntity(harc, 0));
        E(earc.Point[0]).PointForceTo(center);
        E(earc.Point[a]).PointForceTo(pc[0].PointAt(t[0]));
        E(earc.Point[b]).PointForceTo(pc[1].PointAt(t[1]));

        // The trimmed curves, and what each old point and entity becomes.
        var remap = new Dictionary<uint, uint>();
        for(int i = 0; i < 2; i++)
            TrimmedCopy(pc[i], t[i], found[i].E, found[i].AtFinish, earc.H, arcFinish: (i == 0 ? b : a) == 1,
                        modify, oldRequests, remap);

        if(modify) {
            // The trimmed curves take over the constraints of the old ones, except those at the
            // corner, which is gone, and those the trimming changes (lengths, for example).
            var oldPoints = new HashSet<uint>(found.SelectMany(f => new[] { f.E.Point[0], f.E.Point[1], f.E.Point[2] }));
            foreach(Constraint c in SK.Constraints.ToList()) {
                if(!References(c, oldPoints, oldRequests)) continue;
                if(!Remap(c, remap)) SK.Constraints.Remove(c);
            }
            SK.Requests.RemoveAll(r => oldRequests.Contains(r.H));
        } else {
            foreach(var f in found) f.R.Construction = true;
        }

        foreach(Group g in SK.Groups) g.Clean = false;
        SK.MarkGroupDirty(SK.ActiveGroup);
        SS.GenerateAll(Sketch.Gen.All);
        SS.ScheduleShowTW();
        Invalidate();
    }

    /// <summary>CreateRequestTrimmedTo: a copy of the curve from t to its far end, joined and
    /// tangent to the arc. Records in <paramref name="remap"/> what the old far end (and an arc's
    /// center and the curve itself) become.</summary>
    void TrimmedCopy(ParametricCurve pc, double t, Entity orig, bool reversed, uint arc, bool arcFinish,
                     bool modify, HashSet<uint> oldRequests, Dictionary<uint, uint> remap)
    {
        if(pc.IsLine) {
            uint hr = AddRequest(RequestType.LineSegment, false);
            Entity e = E(H_.RequestEntity(hr, 0));
            // Keep the direction of the old line, so that angles and the like still hold.
            int near = reversed ? 1 : 0, far = reversed ? 0 : 1;
            E(e.Point[near]).PointForceTo(pc.PointAt(t));
            E(e.Point[far]).PointForceTo(pc.PointAt(1));
            ConstrainIfCoincident(e.Point[near], oldRequests, allowOld: false);
            if(modify) {
                remap[orig.Point[far]] = e.Point[far];
                remap[orig.H] = e.H;
            } else {
                ConstrainIfCoincident(e.Point[far], oldRequests, allowOld: true);
                Constrain(ConstraintType.PtOnLine, e.Point[near], 0, orig.H);
            }
            Constrain(ConstraintType.ArcLineTangent, 0, 0, arc, e.H, other: arcFinish);
        } else {
            uint hr = AddRequest(RequestType.ArcOfCircle, false);
            Entity e = E(H_.RequestEntity(hr, 0));
            E(e.Point[0]).PointForceTo(pc.P0);
            // An arc runs anti-clockwise from point 1 to point 2: the near end is the start when
            // the curve from the corner runs anti-clockwise.
            int near = pc.DTheta > 0 ? 1 : 2, far = pc.DTheta > 0 ? 2 : 1;
            E(e.Point[near]).PointForceTo(pc.PointAt(t));
            E(e.Point[far]).PointForceTo(pc.PointAt(1));
            ConstrainIfCoincident(e.Point[near], oldRequests, allowOld: false);
            if(modify) {
                remap[orig.Point[0]] = e.Point[0];
                remap[orig.Point[far]] = e.Point[far];
                remap[orig.H] = e.H;
            } else {
                ConstrainIfCoincident(e.Point[0], oldRequests, allowOld: true);
                ConstrainIfCoincident(e.Point[far], oldRequests, allowOld: true);
                Constrain(ConstraintType.PtOnCircle, e.Point[near], 0, orig.H);
            }
            Constrain(ConstraintType.CurveCurveTangent, 0, 0, arc, e.H, other: arcFinish, other2: pc.DTheta < 0);
        }
    }

    /// <summary>ConstrainPointIfCoincident: join the point to another point of the group and
    /// workplane at the same place, preferring points not of the curves being replaced.</summary>
    void ConstrainIfCoincident(uint hpt, HashSet<uint> oldRequests, bool allowOld)
    {
        Entity pt = E(hpt);
        Vector p = pt.PointGetNum();
        Entity match = null;
        foreach(Entity e in SK.Entities) {
            if(e.H == hpt || !e.IsPoint || e.Group != pt.Group || e.Workplane != pt.Workplane) continue;
            if(H_.IsFromRequest(e.H) && H_.EntityRequest(e.H) == H_.EntityRequest(hpt)) continue;
            if(!e.PointGetNum().Equals(p)) continue;
            bool old = H_.IsFromRequest(e.H) && oldRequests.Contains(H_.EntityRequest(e.H));
            if(!old) { match = e; break; }
            if(allowOld) match ??= e;
        }
        if(match != null) ConstrainCoincident(hpt, match.H);
    }

    static bool References(Constraint c, HashSet<uint> oldPoints, HashSet<uint> oldRequests)
    {
        foreach(uint h in new[] { c.PtA, c.PtB, c.EntityA, c.EntityB, c.EntityC, c.EntityD })
            if(h != 0 && (oldPoints.Contains(h) || (H_.IsFromRequest(h) && oldRequests.Contains(H_.EntityRequest(h)))))
                return true;
        return false;
    }

    /// <summary>Point a constraint of the old curves at the trimmed ones; false when it can't be
    /// kept: it is at the removed corner, or it is about the length of the old curve.</summary>
    static bool Remap(Constraint c, Dictionary<uint, uint> remap)
    {
        // About the whole curve: true of the trimmed one too.
        bool keepsCurve = c.Type is ConstraintType.Horizontal or ConstraintType.Vertical or ConstraintType.Parallel
            or ConstraintType.Perpendicular or ConstraintType.Angle or ConstraintType.PtOnLine or ConstraintType.PtOnCircle
            or ConstraintType.Diameter or ConstraintType.EqualRadius or ConstraintType.PtLineDistance
            or ConstraintType.CircleLineTangent;
        uint Map(uint h, bool isCurve, out bool ok)
        {
            ok = true;
            if(h == 0) return 0;
            if(remap.TryGetValue(h, out uint n)) {
                if(isCurve && !keepsCurve) ok = false;
                return n;
            }
            // A handle of an old curve that has no counterpart: the corner point.
            ok = !(H_.IsFromRequest(h) && remap.Keys.Any(k => H_.IsFromRequest(k) && H_.EntityRequest(k) == H_.EntityRequest(h)));
            return h;
        }
        uint pa = Map(c.PtA, false, out bool okA), pb = Map(c.PtB, false, out bool okB);
        uint ea = Map(c.EntityA, true, out bool ok1), eb = Map(c.EntityB, true, out bool ok2);
        uint ec = Map(c.EntityC, true, out bool ok3), ed = Map(c.EntityD, true, out bool ok4);
        if(!(okA && okB && ok1 && ok2 && ok3 && ok4)) return false;
        c.PtA = pa; c.PtB = pb; c.EntityA = ea; c.EntityB = eb; c.EntityC = ec; c.EntityD = ed;
        return true;
    }
}
