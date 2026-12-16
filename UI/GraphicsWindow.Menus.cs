using SolveSpace.Geometry;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

// Constraint::MenuConstrain (src/constraint.cpp) and Group::MenuGroup (src/group.cpp).
public sealed partial class GraphicsWindow
{
    static string T(string s) => I18n.T(s);

    bool ConstraintEquals(Constraint a, Constraint b) =>
        a.Type == b.Type && a.Group == b.Group && a.Workplane == b.Workplane && a.PtA == b.PtA && a.PtB == b.PtB &&
        a.EntityA == b.EntityA && a.EntityB == b.EntityB && a.EntityC == b.EntityC && a.EntityD == b.EntityD &&
        a.Other == b.Other && a.Other2 == b.Other2 && a.ValA == b.ValA;

    void DeleteAllConstraintsFor(ConstraintType type, uint entityA, uint ptA) =>
        SK.Constraints.RemoveAll(c => c.Type == type && c.EntityA == entityA && c.PtA == ptA);

    public void MenuConstrain(Command id)
    {
        var newcons = new List<Constraint>();
        Constraint NewC() => new() { Group = SK.ActiveGroup, Workplane = ActiveWorkplane() };
        Constraint c = NewC();
        GroupSelection();
        GroupedSelection gs = Gs;

        void Bad(string msg) => SS.Error(msg);

        switch(id) {
            case Command.DistanceDia:
            case Command.RefDistance: {
                if(gs.Points == 2 && gs.N == 2) {
                    c.Type = ConstraintType.PtPtDistance; c.PtA = gs.Point[0]; c.PtB = gs.Point[1];
                } else if(gs.LineSegments == 1 && gs.N == 1) {
                    c.Type = ConstraintType.PtPtDistance;
                    Entity e = E(gs.Entity[0]);
                    c.PtA = e.Point[0]; c.PtB = e.Point[1];
                } else if(gs.Vectors == 1 && gs.Points == 2 && gs.N == 3) {
                    c.Type = ConstraintType.ProjPtDistance; c.PtA = gs.Point[0]; c.PtB = gs.Point[1]; c.EntityA = gs.Vector[0];
                } else if(gs.Workplanes == 1 && gs.Points == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtPlaneDistance; c.PtA = gs.Point[0]; c.EntityA = gs.Entity[0];
                } else if(gs.LineSegments == 1 && gs.Points == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtLineDistance; c.PtA = gs.Point[0]; c.EntityA = gs.Entity[0];
                } else if(gs.Faces == 1 && gs.Points == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtFaceDistance; c.PtA = gs.Point[0]; c.EntityA = gs.Face[0];
                } else if(gs.CirclesOrArcs == 1 && gs.N == 1) {
                    c.Type = ConstraintType.Diameter; c.EntityA = gs.Entity[0];
                    if(E(gs.Entity[0]).Type == EntityType.ArcOfCircle) c.Other = true;
                } else {
                    Bad(T("Bad selection for distance / diameter constraint. This constraint can apply to:\n\n" +
                          "    * two points (distance between points)\n" +
                          "    * a line segment (length)\n" +
                          "    * two points and a line segment or normal (projected distance)\n" +
                          "    * a workplane and a point (minimum distance)\n" +
                          "    * a line segment and a point (minimum distance)\n" +
                          "    * a plane face and a point (minimum distance)\n" +
                          "    * a circle or an arc (diameter)\n"));
                    return;
                }
                if(c.Type is ConstraintType.PtPtDistance or ConstraintType.ProjPtDistance) {
                    Vector n = Cam.Normal;
                    Vector a = E(c.PtA).PointGetNum(), b = E(c.PtB).PointGetNum();
                    c.DispOffset = n.Cross(a.Minus(b)).WithMagnitude(50 / Cam.Scale);
                } else c.DispOffset = Vector.Zero;
                if(id == Command.RefDistance) c.Reference = true;
                c.ValA = 0;
                ConstraintEq.ModifyToSatisfy(SK, c);
                AddConstraint(c);
                newcons.Add(c);
                break;
            }

            case Command.OnEntity:
                if(gs.Points >= 2 && gs.Points == gs.N) {
                    for(int k = 1; k < gs.Points; k++) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.PointsCoincident; nc.PtA = gs.Point[0]; nc.PtB = gs.Point[k];
                        newcons.Add(nc);
                    }
                } else if(gs.CirclesOrArcs >= 2 && gs.CirclesOrArcs == gs.N) {
                    for(int k = 1; k < gs.CirclesOrArcs; k++) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.PointsCoincident;
                        nc.PtA = E(gs.Entity[0]).Point[0]; nc.PtB = E(gs.Entity[k]).Point[0];
                        newcons.Add(nc);
                    }
                } else if(gs.Points == 1 && gs.Workplanes == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtInPlane; c.PtA = gs.Point[0]; c.EntityA = gs.Entity[0]; newcons.Add(c);
                } else if(gs.Points == 1 && gs.LineSegments == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtOnLine; c.PtA = gs.Point[0]; c.EntityA = gs.Entity[0]; newcons.Add(c);
                } else if(gs.Points == 1 && gs.CirclesOrArcs == 1 && gs.N == 2) {
                    c.Type = ConstraintType.PtOnCircle; c.PtA = gs.Point[0]; c.EntityA = gs.Entity[0]; newcons.Add(c);
                } else if(gs.Points == 1 && gs.Faces >= 1 && gs.N == gs.Points + gs.Faces) {
                    foreach(uint f in gs.Face) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.PtOnFace; nc.PtA = gs.Point[0]; nc.EntityA = f;
                        newcons.Add(nc);
                    }
                } else {
                    Bad(T("Bad selection for on point / curve / plane constraint. This constraint can apply to:\n\n" +
                          "    * two or more points (points coincident)\n" +
                          "    * a point and a workplane (point in plane)\n" +
                          "    * a point and a line segment (point on line)\n" +
                          "    * a point and a circle or arc (point on curve)\n" +
                          "    * a point and one to three plane faces (point on face(s))\n"));
                    return;
                }
                SS.UndoRemember();
                foreach(var nc in newcons) AddConstraint(nc, false);
                break;

            case Command.Equal:
                if(gs.LineSegments >= 2 && gs.LineSegments == gs.N) {
                    for(int k = 1; k < gs.Entity.Count; k++) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.EqualLengthLines; nc.EntityA = gs.Entity[0]; nc.EntityB = gs.Entity[k];
                        newcons.Add(nc);
                    }
                } else if(gs.LineSegments == 2 && gs.Points == 2 && gs.N == 4) {
                    c.Type = ConstraintType.EqPtLnDistances; c.EntityA = gs.Entity[0]; c.PtA = gs.Point[0];
                    c.EntityB = gs.Entity[1]; c.PtB = gs.Point[1]; newcons.Add(c);
                } else if(gs.LineSegments == 1 && gs.Points == 2 && gs.N == 3) {
                    c.Type = ConstraintType.EqPtLnDistances; c.EntityA = gs.Entity[0]; c.PtA = gs.Point[0];
                    c.EntityB = gs.Entity[0]; c.PtB = gs.Point[1]; newcons.Add(c);
                } else if(gs.LineSegments == 2 && gs.Points == 1 && gs.N == 3) {
                    c.Type = ConstraintType.EqLenPtLineD; c.EntityA = gs.Entity[0]; c.EntityB = gs.Entity[1]; c.PtA = gs.Point[0];
                    newcons.Add(c);
                } else if(gs.Vectors == 4 && gs.N == 4) {
                    c.Type = ConstraintType.EqualAngle; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1];
                    c.EntityC = gs.Vector[2]; c.EntityD = gs.Vector[3]; newcons.Add(c);
                } else if(gs.Vectors == 3 && gs.N == 3) {
                    c.Type = ConstraintType.EqualAngle; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1];
                    c.EntityC = gs.Vector[1]; c.EntityD = gs.Vector[2]; newcons.Add(c);
                } else if(gs.CirclesOrArcs >= 2 && gs.CirclesOrArcs == gs.N) {
                    for(int k = 1; k < gs.Entity.Count; k++) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.EqualRadius; nc.EntityA = gs.Entity[0]; nc.EntityB = gs.Entity[k];
                        newcons.Add(nc);
                    }
                } else if(gs.Arcs == 1 && gs.LineSegments == 1 && gs.N == 2) {
                    c.Type = ConstraintType.EqualLineArcLen;
                    if(E(gs.Entity[0]).Type == EntityType.ArcOfCircle) { c.EntityA = gs.Entity[1]; c.EntityB = gs.Entity[0]; }
                    else { c.EntityA = gs.Entity[0]; c.EntityB = gs.Entity[1]; }
                    newcons.Add(c);
                } else {
                    Bad(T("Bad selection for equal length / radius constraint. This constraint can apply to:\n\n" +
                          "    * two or more line segments (equal length)\n" +
                          "    * two line segments and two points (equal point-line distances)\n" +
                          "    * a line segment and two points (equal point-line distances)\n" +
                          "    * a line segment, and a point and line segment (point-line distance equals length)\n" +
                          "    * four line segments or normals (equal angle between A,B and C,D)\n" +
                          "    * three line segments or normals (equal angle between A,B and B,C)\n" +
                          "    * two or more circles or arcs (equal radius)\n" +
                          "    * a line segment and an arc (line segment length equals arc length)\n"));
                    return;
                }
                SS.UndoRemember();
                foreach(var nc in newcons) {
                    if(nc.Type == ConstraintType.EqualAngle) {
                        Vector a1 = E(nc.EntityA).VectorGetNum(), b1 = E(nc.EntityB).VectorGetNum(),
                               a2 = E(nc.EntityC).VectorGetNum(), b2 = E(nc.EntityD).VectorGetNum();
                        if(a1.Dot(b1) * a2.Dot(b2) < 0) nc.Other = true;
                    }
                    AddConstraint(nc, false);
                }
                break;

            case Command.Ratio:
            case Command.Difference: {
                bool ratio = id == Command.Ratio;
                if(gs.LineSegments == 2 && gs.N == 2) {
                    c.Type = ratio ? ConstraintType.LengthRatio : ConstraintType.LengthDifference;
                    c.EntityA = gs.Entity[0]; c.EntityB = gs.Entity[1];
                } else if(gs.Arcs == 2 && gs.N == 2) {
                    c.Type = ratio ? ConstraintType.ArcArcLenRatio : ConstraintType.ArcArcDifference;
                    c.EntityA = gs.Entity[0]; c.EntityB = gs.Entity[1];
                } else if(gs.LineSegments == 1 && gs.Arcs == 1 && gs.N == 2) {
                    c.Type = ratio ? ConstraintType.ArcLineLenRatio : ConstraintType.ArcLineDifference;
                    if(E(gs.Entity[0]).Type == EntityType.ArcOfCircle) { c.EntityA = gs.Entity[1]; c.EntityB = gs.Entity[0]; }
                    else { c.EntityA = gs.Entity[0]; c.EntityB = gs.Entity[1]; }
                } else {
                    Bad(ratio
                        ? T("Bad selection for length ratio constraint. This constraint can apply to:\n\n    * two line segments\n    * two arcs\n    * one arc and one line segment\n")
                        : T("Bad selection for length difference constraint. This constraint can apply to:\n\n    * two line segments\n    * two arcs\n    * one arc and one line segment\n"));
                    return;
                }
                c.ValA = 0;
                ConstraintEq.ModifyToSatisfy(SK, c);
                AddConstraint(c);
                newcons.Add(c);
                break;
            }

            case Command.AtMidpoint:
                if(gs.LineSegments == 1 && gs.Points == 1 && gs.N == 2) {
                    c.Type = ConstraintType.AtMidpoint; c.EntityA = gs.Entity[0]; c.PtA = gs.Point[0];
                    SS.UndoRemember();
                    DeleteAllConstraintsFor(ConstraintType.PtOnLine, c.EntityA, c.PtA);
                    AddConstraint(c, false);
                    newcons.Add(c);
                } else if(gs.LineSegments == 1 && gs.Workplanes == 1 && gs.N == 2) {
                    c.Type = ConstraintType.AtMidpoint;
                    int i = E(gs.Entity[0]).IsWorkplane ? 1 : 0;
                    c.EntityA = gs.Entity[i]; c.EntityB = gs.Entity[1 - i];
                    AddConstraint(c);
                    newcons.Add(c);
                } else {
                    Bad(T("Bad selection for at midpoint constraint. This constraint can apply to:\n\n" +
                          "    * a line segment and a point (point at midpoint)\n" +
                          "    * a line segment and a workplane (line's midpoint on plane)\n"));
                    return;
                }
                break;

            case Command.Symmetric: {
                if(gs.Points == 2 && ((gs.Workplanes == 1 && gs.N == 3) || gs.N == 2)) {
                    if(gs.Entities > 0) c.EntityA = gs.Entity[0];
                    c.PtA = gs.Point[0]; c.PtB = gs.Point[1]; c.Type = ConstraintType.Symmetric;
                } else if(gs.LineSegments == 1 && ((gs.Workplanes == 1 && gs.N == 2) || gs.N == 1)) {
                    Entity line;
                    if(E(gs.Entity[0]).IsWorkplane) { line = E(gs.Entity[1]); c.EntityA = gs.Entity[0]; }
                    else line = E(gs.Entity[0]);
                    c.PtA = line.Point[0]; c.PtB = line.Point[1]; c.Type = ConstraintType.Symmetric;
                } else if(LockedInWorkplane() && gs.LineSegments == 2 && gs.N == 2) {
                    Entity l0 = E(gs.Entity[0]), l1 = E(gs.Entity[1]);
                    if(l1.Group != SK.ActiveGroup || (l1.Construction && !l0.Construction)) (l0, l1) = (l1, l0);
                    c.PtA = l1.Point[0]; c.PtB = l1.Point[1]; c.EntityA = l0.H; c.Type = ConstraintType.SymmetricLine;
                } else if(LockedInWorkplane() && gs.LineSegments == 1 && gs.Points == 2 && gs.N == 3) {
                    c.PtA = gs.Point[0]; c.PtB = gs.Point[1]; c.EntityA = gs.Entity[0]; c.Type = ConstraintType.SymmetricLine;
                } else {
                    Bad(T("Bad selection for symmetric constraint. This constraint can apply to:\n\n" +
                          "    * two points or a line segment (symmetric about workplane's coordinate axis)\n" +
                          "    * line segment, and two points or a line segment (symmetric about line segment)\n" +
                          "    * workplane, and two points or a line segment (symmetric about workplane)\n"));
                    return;
                }
                if(c.EntityA == 0) {
                    if(c.Workplane == H_.FreeIn3d) {
                        Bad(T("A workplane must be active when constraining symmetric without an explicit symmetry plane."));
                        return;
                    }
                    Vector pa = E(c.PtA).PointGetNum(), pb = E(c.PtB).PointGetNum(), dp = pa.Minus(pb);
                    Entity norm = SK.GetEntity(c.Workplane).NormalEntity;
                    Vector u = norm.NormalU(), v = norm.NormalV();
                    c.Type = Math.Abs(dp.Dot(u)) > Math.Abs(dp.Dot(v)) ? ConstraintType.SymmetricHoriz : ConstraintType.SymmetricVert;
                    if(gs.LineSegments == 1) {
                        SS.UndoRemember();
                        DeleteAllConstraintsFor(ConstraintType.Horizontal, gs.Entity[0], 0);
                        DeleteAllConstraintsFor(ConstraintType.Vertical, gs.Entity[0], 0);
                        AddConstraint(c, false);
                        newcons.Add(c);
                        break;
                    }
                }
                AddConstraint(c);
                newcons.Add(c);
                break;
            }

            case Command.Vertical:
            case Command.Horizontal: {
                ConstraintType t = id == Command.Horizontal ? ConstraintType.Horizontal : ConstraintType.Vertical;
                if(c.Workplane == H_.FreeIn3d) {
                    Bad(T("Activate a workplane (with Sketch -> In Workplane) before applying a horizontal or vertical constraint."));
                    return;
                }
                if(gs.LineSegments > 0 && gs.LineSegments == gs.N) {
                    foreach(uint ent in gs.Entity) { Constraint nc = NewC(); nc.Type = t; nc.EntityA = ent; newcons.Add(nc); }
                } else if(gs.Points >= 2 && gs.N == gs.Points) {
                    for(int k = 1; k < gs.Points; k++) {
                        Constraint nc = NewC(); nc.Type = t; nc.PtA = gs.Point[0]; nc.PtB = gs.Point[k]; newcons.Add(nc);
                    }
                } else {
                    Bad(T("Bad selection for horizontal / vertical constraint. This constraint can apply to:\n\n" +
                          "    * two or more points\n    * one or more line segments\n"));
                    return;
                }
                SS.UndoRemember();
                foreach(var nc in newcons) AddConstraint(nc, false);
                break;
            }

            case Command.OrientedSame: {
                if(gs.AnyNormals == 2 && gs.N == 2) {
                    c.Type = ConstraintType.SameOrientation; c.EntityA = gs.AnyNormal[0]; c.EntityB = gs.AnyNormal[1];
                } else {
                    Bad(T("Bad selection for same orientation constraint. This constraint can apply to:\n\n    * two normals\n"));
                    return;
                }
                SS.UndoRemember();
                Entity nfree = E(c.EntityA), nref = E(c.EntityB);
                if(nref.Group == SK.ActiveGroup) (nref, nfree) = (nfree, nref);
                if(nfree.Group == SK.ActiveGroup && nref.Group != SK.ActiveGroup) {
                    Vector ru = nref.NormalU(), rv = nref.NormalV(), fu = nfree.NormalU(), fv = nfree.NormalV();
                    if(Math.Abs(fu.Dot(ru)) < Math.Abs(fu.Dot(rv))) (ru, rv) = (rv, ru);
                    fu = fu.Dot(ru) > 0 ? ru : ru.ScaledBy(-1);
                    fv = fv.Dot(rv) > 0 ? rv : rv.ScaledBy(-1);
                    nfree.NormalForceTo(Quaternion.From(fu, fv));
                }
                AddConstraint(c, false);
                newcons.Add(c);
                break;
            }

            case Command.OtherAngle:
                if(gs.Constraints == 1 && gs.N == 0) {
                    Constraint cc = SK.GetConstraintOrNull(gs.Constraint[0]);
                    if(cc.Type == ConstraintType.Angle) {
                        SS.UndoRemember();
                        cc.Other = !cc.Other;
                        ConstraintEq.ModifyToSatisfy(SK, cc);
                        SK.MarkGroupDirty(cc.Group);
                        break;
                    }
                    if(cc.Type == ConstraintType.EqualAngle) {
                        SS.UndoRemember();
                        cc.Other = !cc.Other;
                        SK.MarkGroupDirty(cc.Group);
                        break;
                    }
                }
                Bad(T("Must select an angle constraint."));
                return;

            case Command.Reference:
                if(gs.Constraints == 1 && gs.N == 0) {
                    Constraint cc = SK.GetConstraintOrNull(gs.Constraint[0]);
                    if(cc.HasLabel && cc.Type != ConstraintType.Comment && cc.Type != ConstraintType.Relation) {
                        SS.UndoRemember();
                        cc.Reference = !cc.Reference;
                        SK.MarkGroupDirty(cc.Group, true);
                        break;
                    }
                }
                Bad(T("Must select a constraint with associated label."));
                return;

            case Command.Angle:
            case Command.RefAngle: {
                if(gs.Vectors == 3 && gs.N == 3) {
                    c.Type = ConstraintType.EqualAngle; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1];
                    c.EntityC = gs.Vector[1]; c.EntityD = gs.Vector[2];
                } else if(gs.Vectors == 4 && gs.N == 4) {
                    c.Type = ConstraintType.EqualAngle; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1];
                    c.EntityC = gs.Vector[2]; c.EntityD = gs.Vector[3];
                } else if(gs.Vectors == 2 && gs.N == 2) {
                    c.Type = ConstraintType.Angle; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1]; c.ValA = 0;
                } else {
                    Bad(T("Bad selection for angle constraint. This constraint can apply to:\n\n" +
                          "Angle between:\n    * two line segments\n    * a line segment and a normal\n    * two normals\n\n" +
                          "Equal angles:\n    * four line segments or normals (equal angle between A,B and C,D)\n" +
                          "    * three line segments or normals (equal angle between A,B and B,C)\n"));
                    return;
                }
                Entity ea = E(c.EntityA), eb = E(c.EntityB);
                if(ea.Type == EntityType.LineSegment && eb.Type == EntityType.LineSegment) {
                    Vector a0 = E(ea.Point[0]).PointGetNum(), a1 = E(ea.Point[1]).PointGetNum(),
                           b0 = E(eb.Point[0]).PointGetNum(), b1 = E(eb.Point[1]).PointGetNum();
                    if(a0.Equals(b0) || a1.Equals(b1)) { }
                    else if(a0.Equals(b1) || a1.Equals(b0)) c.Other = true;
                }
                if(id == Command.RefAngle) c.Reference = true;
                ConstraintEq.ModifyToSatisfy(SK, c);
                AddConstraint(c);
                newcons.Add(c);
                break;
            }

            case Command.Parallel:
                if(gs.Faces == 2 && gs.N == 2) {
                    c.Type = ConstraintType.Parallel; c.EntityA = gs.Face[0]; c.EntityB = gs.Face[1]; newcons.Add(c);
                } else if(gs.Vectors > 1 && gs.Vectors == gs.N) {
                    for(int k = 1; k < gs.Vector.Count; k++) {
                        Constraint nc = NewC(); nc.Type = ConstraintType.Parallel; nc.EntityA = gs.Vector[0]; nc.EntityB = gs.Vector[k];
                        newcons.Add(nc);
                    }
                } else if(gs.LineSegments == 1 && gs.Arcs == 1 && (gs.N == 2 || (gs.Points == 1 && gs.N == 3))) {
                    Entity line = E(gs.Entity[0]), arc = E(gs.Entity[1]);
                    if(line.Type == EntityType.ArcOfCircle) (line, arc) = (arc, line);
                    Vector l0 = E(line.Point[0]).PointGetNum(), l1 = E(line.Point[1]).PointGetNum();
                    Vector a1 = E(arc.Point[1]).PointGetNum(), a2 = E(arc.Point[2]).PointGetNum();
                    if(l0.Equals(a1) || l1.Equals(a1)) c.Other = false;
                    else if(l0.Equals(a2) || l1.Equals(a2)) c.Other = true;
                    else if(gs.Points == 1) {
                        Vector p = E(gs.Point[0]).PointGetNum();
                        if(a1.Equals(p)) c.Other = false;
                        else if(a2.Equals(p)) c.Other = true;
                        else { Bad(T("The point you selected does not belong to the arc. The arc and line segment do not share an end point.")); return; }
                    } else {
                        Bad(T("The tangent arc and line segment must share an endpoint. Constrain them with Constrain -> On Point before constraining tangent."));
                        return;
                    }
                    c.Type = ConstraintType.ArcLineTangent; c.EntityA = arc.H; c.EntityB = line.H;
                    newcons.Add(c);
                } else if(gs.LineSegments == 1 && gs.CirclesOrArcs == 1 && gs.Arcs == 0 && gs.N == 2) {
                    Entity line = E(gs.Entity[0]), circle = E(gs.Entity[1]);
                    if(line.Type == EntityType.Circle) (line, circle) = (circle, line);
                    c.Type = ConstraintType.CircleLineTangent; c.EntityA = circle.H; c.EntityB = line.H;
                    newcons.Add(c);
                } else if(gs.LineSegments == 1 && gs.Cubics == 1 && (gs.N == 2 || (gs.Points == 1 && gs.N == 3))) {
                    Entity line = E(gs.Entity[0]), cubic = E(gs.Entity[1]);
                    if(line.Type == EntityType.Cubic) (line, cubic) = (cubic, line);
                    Vector l0 = E(line.Point[0]).PointGetNum(), l1 = E(line.Point[1]).PointGetNum();
                    Vector as_ = cubic.CubicGetStartNum(), af = cubic.CubicGetFinishNum();
                    if(l0.Equals(as_) || l1.Equals(as_)) c.Other = false;
                    else if(l0.Equals(af) || l1.Equals(af)) c.Other = true;
                    else { Bad(T("The tangent cubic and line segment must share an endpoint. Constrain them with Constrain -> On Point before constraining tangent.")); return; }
                    c.Type = ConstraintType.CubicLineTangent; c.EntityA = cubic.H; c.EntityB = line.H;
                    newcons.Add(c);
                } else if(gs.Cubics + gs.Arcs == 2 && gs.N == 2) {
                    if(!LockedInWorkplane()) { Bad(T("Curve-curve tangency must apply in workplane.")); return; }
                    Entity eA = E(gs.Entity[0]), eB = E(gs.Entity[1]);
                    Vector as_ = eA.EndpointStart(), af = eA.EndpointFinish(), bs = eB.EndpointStart(), bf = eB.EndpointFinish();
                    if(as_.Equals(bs)) { c.Other = false; c.Other2 = false; }
                    else if(as_.Equals(bf)) { c.Other = false; c.Other2 = true; }
                    else if(af.Equals(bs)) { c.Other = true; c.Other2 = false; }
                    else if(af.Equals(bf)) { c.Other = true; c.Other2 = true; }
                    else { Bad(T("The curves must share an endpoint. Constrain them with Constrain -> On Point before constraining tangent.")); return; }
                    c.Type = ConstraintType.CurveCurveTangent; c.EntityA = eA.H; c.EntityB = eB.H;
                    newcons.Add(c);
                } else {
                    Bad(T("Bad selection for parallel / tangent constraint. This constraint can apply to:\n\n" +
                          "    * two faces\n    * two or more line segments (parallel)\n" +
                          "    * one or more line segments and one or more normals (parallel)\n" +
                          "    * two or more normals (parallel)\n" +
                          "    * two line segments, arcs, or beziers, that share an endpoint (tangent)\n" +
                          "    * a line segment and a circle (tangent)\n"));
                    return;
                }
                SS.UndoRemember();
                foreach(var nc in newcons) AddConstraint(nc, false);
                break;

            case Command.Perpendicular:
                if(gs.Faces == 2 && gs.N == 2) {
                    c.Type = ConstraintType.Perpendicular; c.EntityA = gs.Face[0]; c.EntityB = gs.Face[1];
                } else if(gs.Vectors == 2 && gs.N == 2) {
                    c.Type = ConstraintType.Perpendicular; c.EntityA = gs.Vector[0]; c.EntityB = gs.Vector[1];
                } else {
                    Bad(T("Bad selection for perpendicular constraint. This constraint can apply to:\n\n" +
                          "    * two faces\n    * two line segments\n    * a line segment and a normal\n    * two normals\n"));
                    return;
                }
                AddConstraint(c);
                newcons.Add(c);
                break;

            case Command.WhereDragged:
                if(gs.Points == 1 && gs.N == 1) {
                    c.Type = ConstraintType.WhereDragged; c.PtA = gs.Point[0];
                } else {
                    Bad(T("Bad selection for lock point where dragged constraint. This constraint can apply to:\n\n    * a point\n"));
                    return;
                }
                AddConstraint(c);
                newcons.Add(c);
                break;

            case Command.Comment:
            case Command.Relation:
                if(gs.Points == 1 && gs.N == 1) {
                    c.Type = id == Command.Comment ? ConstraintType.Comment : ConstraintType.Relation;
                    c.PtA = gs.Point[0];
                    if(id == Command.Comment) c.Comment = T("NEW COMMENT -- DOUBLE-CLICK TO EDIT");
                    AddConstraint(c);
                    newcons.Add(c);
                } else {
                    ClearSuper();
                    Pending.Operation = PendingOp.Command;
                    Pending.Command = id;
                    Pending.Description = id == Command.Comment ? T("click center of comment text") : T("click center of relation text");
                    SS.ScheduleShowTW();
                    return;
                }
                break;
        }

        foreach(var nc in newcons) {
            Constraint dup = SK.Constraints.FirstOrDefault(cc => cc.H != nc.H && ConstraintEquals(nc, cc));
            if(dup != null) {
                SK.Constraints.RemoveAll(x => x.H == nc.H);
                ClearSelection();
                MakeSelectedConstraint(dup.H);
                SS.GenerateAll();
                return;
            }
        }
        ClearSelection();
        SS.GenerateAll();
        // A redundant dimension is made a reference dimension, as in the original.
        Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
        if(ag != null && !ag.AllowRedundant && ag.SolvedHow is SolveStatus.RedundantOkay or SolveStatus.RedundantDidntConverge) {
            bool changed = false;
            foreach(var nc in newcons) {
                if(nc.HasLabel && nc.Type is not (ConstraintType.Comment or ConstraintType.Relation) && ag.SolvedRemove.Contains(nc.H)) {
                    nc.Reference = true;
                    changed = true;
                }
            }
            if(changed) { SK.MarkGroupDirty(ag.H); SS.GenerateAll(); }
        }
        if(id is Command.DistanceDia or Command.Angle or Command.Ratio or Command.Difference && newcons.Count == 1 && !newcons[0].Reference)
            SS.EditConstraint(newcons[0].H);
    }

    public void MenuGroup(Command id, string linkFile = null)
    {
        var g = new Group { Visible = true, Color = RgbaColor.From(100, 100, 100), Scale = 1 };
        GroupSelection();
        GroupedSelection gs = Gs;

        string BadRevolve(string what) => T($"Bad selection for new {what} group. This group can be created with:\n\n" +
            "    * a point and a line segment or normal (revolved about an axis parallel to line / normal, through point)\n" +
            "    * a line segment (revolved about line segment)\n");

        switch(id) {
            case Command.Group3d:
                g.Type = GroupType.Drawing3d;
                g.Name = I18n.C("group-name", "sketch-in-3d");
                break;

            case Command.GroupWrkpl:
                g.Type = GroupType.DrawingWorkplane;
                g.Name = I18n.C("group-name", "sketch-in-plane");
                if(gs.Points == 1 && gs.N == 1) {
                    g.Subtype = GroupSubtype.WorkplaneByPointOrtho;
                    Vector u = Cam.ProjRight.ClosestOrtho();
                    Vector v = Cam.ProjUp.Minus(u.ScaledBy(Cam.ProjUp.Dot(u))).ClosestOrtho();
                    g.PredefQ = Quaternion.From(u, v);
                    g.PredefOrigin = gs.Point[0];
                } else if(gs.Points == 1 && gs.LineSegments == 2 && gs.N == 3) {
                    g.Subtype = GroupSubtype.WorkplaneByLineSegments;
                    g.PredefOrigin = gs.Point[0];
                    g.PredefEntityB = gs.Entity[0];
                    g.PredefEntityC = gs.Entity[1];
                    Vector ut = E(g.PredefEntityB).VectorGetNum().WithMagnitude(1);
                    Vector vt = E(g.PredefEntityC).VectorGetNum().WithMagnitude(1);
                    if(Math.Abs(Cam.ProjUp.Dot(vt)) < Math.Abs(Cam.ProjUp.Dot(ut))) { (ut, vt) = (vt, ut); g.PredefSwapUV = true; }
                    if(Cam.ProjRight.Dot(ut) < 0) g.PredefNegateU = true;
                    if(Cam.ProjUp.Dot(vt) < 0) g.PredefNegateV = true;
                } else if(gs.Workplanes == 1 && gs.N == 1) {
                    if(H_.IsFromRequest(gs.Entity[0])) {
                        Entity wrkpl = E(gs.Entity[0]);
                        g.Subtype = GroupSubtype.WorkplaneByPointOrtho;
                        g.PredefOrigin = wrkpl.Point[0];
                        g.PredefQ = wrkpl.NormalEntity.NormalGetNum();
                    } else {
                        Group wg = SK.GetGroup(H_.EntityGroup(gs.Entity[0]));
                        g.Subtype = wg.Subtype;
                        g.PredefOrigin = wg.PredefOrigin;
                        g.PredefQ = wg.PredefQ;
                        g.PredefEntityB = wg.PredefEntityB;
                        g.PredefEntityC = wg.PredefEntityC;
                        g.PredefSwapUV = wg.PredefSwapUV;
                        g.PredefNegateU = wg.PredefNegateU;
                        g.PredefNegateV = wg.PredefNegateV;
                    }
                } else if(gs.AnyNormals == 1 && gs.Points == 1 && gs.N == 2) {
                    g.Subtype = GroupSubtype.WorkplaneByPointNormal;
                    g.PredefEntityB = gs.AnyNormal[0];
                    g.PredefQ = E(gs.AnyNormal[0]).NormalGetNum();
                    g.PredefOrigin = gs.Point[0];
                } else {
                    SS.Error(T("Bad selection for new sketch in workplane. This group can be created with:\n\n" +
                               "    * a point (through the point, orthogonal to coordinate axes)\n" +
                               "    * a point and two line segments (through the point, parallel to the lines)\n" +
                               "    * a point and a normal (through the point, orthogonal to the normal)\n" +
                               "    * a workplane (copy of the workplane)\n"));
                    return;
                }
                break;

            case Command.GroupExtrude:
                if(!LockedInWorkplane()) {
                    SS.Error(T("Activate a workplane (Sketch -> In Workplane) before extruding. The sketch will be extruded normal to the workplane."));
                    return;
                }
                g.Type = GroupType.Extrude;
                g.OpA = SK.ActiveGroup;
                g.PredefEntityB = ActiveWorkplane();
                g.Subtype = GroupSubtype.OneSided;
                g.Name = I18n.C("group-name", "extrude");
                break;

            case Command.GroupLathe:
            case Command.GroupRevolve:
            case Command.GroupHelix: {
                string what = id == Command.GroupLathe ? "lathe" : id == Command.GroupRevolve ? "revolve" : "helix";
                if(!LockedInWorkplane()) {
                    SS.Error(id == Command.GroupLathe ? T("Lathe operation can only be applied to planar sketches.")
                           : id == Command.GroupRevolve ? T("Revolve operation can only be applied to planar sketches.")
                           : T("Helix operation can only be applied to planar sketches."));
                    return;
                }
                if(gs.Points == 1 && gs.Vectors == 1 && gs.N == 2) {
                    g.PredefOrigin = gs.Point[0];
                    g.PredefEntityB = gs.Vector[0];
                } else if(gs.LineSegments == 1 && gs.N == 1) {
                    g.PredefOrigin = E(gs.Entity[0]).Point[0];
                    g.PredefEntityB = gs.Entity[0];
                } else {
                    SS.Error(BadRevolve(what));
                    return;
                }
                g.OpA = SK.ActiveGroup;
                if(id == Command.GroupLathe) {
                    g.Type = GroupType.Lathe;
                } else {
                    g.Type = id == Command.GroupRevolve ? GroupType.Revolve : GroupType.Helix;
                    g.ValA = 2;
                    g.Subtype = GroupSubtype.OneSided;
                }
                g.Name = I18n.C("group-name", what);
                break;
            }

            case Command.GroupRot:
                if(gs.Points == 1 && gs.N == 1 && LockedInWorkplane()) {
                    g.PredefOrigin = gs.Point[0];
                    Entity w = SK.GetEntity(ActiveWorkplane());
                    g.PredefEntityB = w.Normal;
                    g.ActiveWorkplane = w.H;
                } else if(gs.Points == 1 && gs.Vectors == 1 && gs.N == 2) {
                    g.PredefOrigin = gs.Point[0];
                    g.PredefEntityB = gs.Vector[0];
                } else {
                    SS.Error(T("Bad selection for new rotation. This group can be created with:\n\n" +
                               "    * a point, while locked in workplane (rotate in plane, about that point)\n" +
                               "    * a point and a line or a normal (rotate about an axis through the point, and parallel to line / normal)\n"));
                    return;
                }
                g.Type = GroupType.Rotate;
                g.OpA = SK.ActiveGroup;
                g.ValA = 3;
                g.Subtype = GroupSubtype.OneSided;
                g.Name = I18n.C("group-name", "rotate");
                break;

            case Command.GroupTrans:
                g.Type = GroupType.Translate;
                g.OpA = SK.ActiveGroup;
                g.ValA = 3;
                g.Subtype = GroupSubtype.OneSided;
                g.PredefEntityB = ActiveWorkplane();
                g.ActiveWorkplane = ActiveWorkplane();
                g.Name = I18n.C("group-name", "translate");
                break;

            case Command.GroupLink:
                if(string.IsNullOrEmpty(linkFile)) return;
                g.Type = GroupType.Linked;
                g.MeshCombine = CombineAs.Assemble;
                g.ImpFile = linkFile;
                g.Name = new string(Path.GetFileNameWithoutExtension(linkFile).Select(ch => char.IsLetterOrDigit(ch) || ch >= 0x80 ? ch : '-').ToArray());
                break;

            default:
                return;
        }

        if(g.IsMeshGroup || g.Type == GroupType.Linked) {
            Group running = SK.RunningMeshGroupFor(SK.ActiveGroup);
            if(running != null) g.Color = running.Color;
        }

        ClearSelection();
        SS.UndoRemember();

        SK.RegenerateGroupOrder();
        bool afterActive = false;
        foreach(Group gi in SK.GroupsInOrder) {
            if(afterActive) gi.Order += 1;
            if(gi.H == SK.ActiveGroup) { g.Order = gi.Order + 1; afterActive = true; }
        }
        g.H = SK.NextHandle(SK.Groups, x => x.H);
        SK.Groups.Add(g);
        g.Clean = false;
        SK.ActiveGroup = g.H;
        SS.GenerateAll(Model.Sketch.Gen.UntilActive);
        if(g.Type == GroupType.DrawingWorkplane) g.ActiveWorkplane = g.Entity(0);
        SS.GenerateAll();
        SS.TW.ScreenSelectGroup(g.H);
        AnimateOntoWorkplane();
        Invalidate(true);
    }
}
