using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Sketch.Solver;

namespace SolveSpaceCad.Model;

/// <summary>
/// An entity of the sketch: a port of EntityBase/Entity (src/entity.cpp, src/drawentity.cpp).
/// Its geometry is computed with the SolveSpace.Net types (Vector, Quaternion, Expr, ExprVector,
/// SBezier); the parameters it refers to are the solver's <see cref="Param"/> objects.
/// </summary>
public sealed class Entity
{
    public const int MaxPoints = 12;

    public uint H;
    public EntityType Type;
    public Sketch Sk;
    public uint Group;
    public uint Workplane;
    public readonly uint[] Point = new uint[MaxPoints];
    public int ExtraPoints;
    public uint Normal;
    public uint Distance;
    public readonly uint[] Param = new uint[8];

    public Vector NumPoint;
    public Quaternion NumNormal;
    public double NumDistance;

    public string Str = "";
    public string Font = "";
    public string File = "";
    public double AspectRatio;
    public int TimesApplied;

    public bool ForceHidden;
    public Vector ActPoint;
    public Quaternion ActNormal;
    public double ActDistance;
    public bool ActVisible;
    public uint Style;
    public bool Construction;
    public int Tag;

    SBezierList _beziers;
    SEdgeList _edges;
    double _edgesChordTol;

    public Entity Clone()
    {
        var e = (Entity)MemberwiseClone();
        Array.Copy(Point, e.Point, MaxPoints);
        Array.Copy(Param, e.Param, 8);
        e._beziers = null; e._edges = null;
        return e;
    }

    public void ClearCache() { _beziers = null; _edges = null; }

    Entity E(uint h) => Sk.GetEntity(h);
    double PV(int i) => Sk.GetParam(Param[i]).Value;
    Expr PE(int i) => Expr.From(Sk.GetParam(Param[i]));
    ExprVector PEV(int a, int b, int c) => new(PE(a), PE(b), PE(c));
    Vector PVec(int a, int b, int c) => new(PV(a), PV(b), PV(c));

    // ---- classification --------------------------------------------------------------
    public bool IsPoint => Type is EntityType.PointIn3d or EntityType.PointIn2d or EntityType.PointNCopy
        or EntityType.PointNTrans or EntityType.PointNRotTrans or EntityType.PointNRotAa
        or EntityType.PointNRotAxisTrans;

    public bool IsNormal => Type is EntityType.NormalIn3d or EntityType.NormalIn2d or EntityType.NormalNCopy
        or EntityType.NormalNRot or EntityType.NormalNRotAa;

    public bool IsFace => Type is EntityType.FaceNormalPt or EntityType.FaceXprod or EntityType.FaceNRotTrans
        or EntityType.FaceNTrans or EntityType.FaceNRotAa or EntityType.FaceRotNormalPt
        or EntityType.FaceNRotAxisTrans;

    public bool IsDistance => Type is EntityType.Distance or EntityType.DistanceNCopy;
    public bool IsWorkplane => Type == EntityType.Workplane;
    public bool IsCircle => Type is EntityType.Circle or EntityType.ArcOfCircle;
    public bool HasEndpoints => Type is EntityType.LineSegment or EntityType.Cubic or EntityType.ArcOfCircle;

    public bool HasVector => Type is EntityType.LineSegment or EntityType.NormalIn3d or EntityType.NormalIn2d
        or EntityType.NormalNCopy or EntityType.NormalNRot or EntityType.NormalNRotAa;

    public bool IsStylable => !IsPoint && !IsWorkplane && !IsNormal;

    public Entity NormalEntity => E(Normal);

    // ---- vectors ----------------------------------------------------------------------
    public ExprVector VectorGetExprsInWorkplane(uint wrkpl)
    {
        if(IsFace) return FaceGetNormalExprs();
        switch(Type) {
            case EntityType.LineSegment:
                return E(Point[0]).PointGetExprsInWorkplane(wrkpl).Minus(E(Point[1]).PointGetExprsInWorkplane(wrkpl));
            default: {
                ExprVector ev = NormalExprsN();
                if(wrkpl == H_.FreeIn3d) return ev;
                Entity w = E(wrkpl);
                ExprVector wu = w.NormalEntity.NormalExprsU();
                ExprVector wv = w.NormalEntity.NormalExprsV();
                return new ExprVector(ev.Dot(wu), ev.Dot(wv), Expr.From(0.0));
            }
        }
    }

    public ExprVector VectorGetExprs() => VectorGetExprsInWorkplane(H_.FreeIn3d);

    public Vector VectorGetNum()
    {
        if(IsFace) return FaceGetNormalNum();
        if(Type == EntityType.LineSegment) return E(Point[0]).PointGetNum().Minus(E(Point[1]).PointGetNum());
        return NormalN();
    }

    public Vector VectorGetRefPoint()
    {
        if(IsFace) return FaceGetPointNum();
        if(Type == EntityType.LineSegment)
            return E(Point[0]).PointGetNum().Plus(E(Point[1]).PointGetNum()).ScaledBy(0.5);
        return E(Point[0]).PointGetNum();
    }

    public Vector VectorGetStartPoint() =>
        Type == EntityType.LineSegment ? E(Point[1]).PointGetNum() : E(Point[0]).PointGetNum();

    // ---- circles ----------------------------------------------------------------------
    public Expr CircleGetRadiusExpr()
    {
        if(Type == EntityType.Circle) return E(Distance).DistanceGetExpr();
        return ConstraintEq.Distance(Sk, Workplane, Point[0], Point[1]);
    }

    public double CircleGetRadiusNum()
    {
        if(Type == EntityType.Circle) return E(Distance).DistanceGetNum();
        Vector c = E(Point[0]).PointGetNum();
        Vector pa = E(Point[1]).PointGetNum();
        return pa.Minus(c).Magnitude();
    }

    public void ArcGetAngles(out double thetaa, out double thetab, out double dtheta)
    {
        Quaternion q = NormalEntity.NormalGetNum();
        Vector u = q.RotationU(), v = q.RotationV();
        Vector c = E(Point[0]).PointGetNum();
        Vector pa = E(Point[1]).PointGetNum();
        Vector pb = E(Point[2]).PointGetNum();
        Point2d c2 = c.Project2d(u, v);
        Point2d pa2 = pa.Project2d(u, v).Minus(c2);
        Point2d pb2 = pb.Project2d(u, v).Minus(c2);
        thetaa = Math.Atan2(pa2.Y, pa2.X);
        thetab = Math.Atan2(pb2.Y, pb2.X);
        dtheta = thetab - thetaa;
        while(dtheta < 1e-6) dtheta += 2 * Math.PI;
        while(dtheta > 2 * Math.PI) dtheta -= 2 * Math.PI;
    }

    // ---- cubics -----------------------------------------------------------------------
    public Vector CubicGetStartNum() => E(Point[0]).PointGetNum();
    public Vector CubicGetFinishNum() => E(Point[3 + ExtraPoints]).PointGetNum();
    public ExprVector CubicGetStartTangentExprs() => E(Point[0]).PointGetExprs().Minus(E(Point[1]).PointGetExprs());
    public ExprVector CubicGetFinishTangentExprs() =>
        E(Point[3 + ExtraPoints]).PointGetExprs().Minus(E(Point[2 + ExtraPoints]).PointGetExprs());
    public Vector CubicGetStartTangentNum() => E(Point[0]).PointGetNum().Minus(E(Point[1]).PointGetNum());
    public Vector CubicGetFinishTangentNum() =>
        E(Point[3 + ExtraPoints]).PointGetNum().Minus(E(Point[2 + ExtraPoints]).PointGetNum());

    // ---- workplanes ------------------------------------------------------------------
    public ExprVector WorkplaneGetOffsetExprs() => E(Point[0]).PointGetExprs();
    public Vector WorkplaneGetOffset() => E(Point[0]).PointGetNum();

    public void WorkplaneGetPlaneExprs(out ExprVector n, out Expr dn)
    {
        n = NormalEntity.NormalExprsN();
        ExprVector p0 = E(Point[0]).PointGetExprs();
        dn = p0.Dot(n);
    }

    // ---- distances -------------------------------------------------------------------
    public double DistanceGetNum() => Type == EntityType.Distance ? PV(0) : NumDistance;
    public Expr DistanceGetExpr() => Type == EntityType.Distance ? PE(0) : Expr.From(NumDistance);
    public void DistanceForceTo(double v) { if(Type == EntityType.Distance) Sk.GetParam(Param[0]).Value = v; }

    // ---- normals ----------------------------------------------------------------------
    public Quaternion NormalGetNum()
    {
        switch(Type) {
            case EntityType.NormalIn3d: return new Quaternion(PV(0), PV(1), PV(2), PV(3));
            case EntityType.NormalIn2d: return E(E(Workplane).Normal).NormalGetNum();
            case EntityType.NormalNCopy: return NumNormal;
            case EntityType.NormalNRot: return new Quaternion(PV(0), PV(1), PV(2), PV(3)).Times(NumNormal);
            case EntityType.NormalNRotAa: return GetAxisAngleQuaternion(0).Times(NumNormal);
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    public void NormalForceTo(Quaternion q)
    {
        switch(Type) {
            case EntityType.NormalIn3d:
                Sk.GetParam(Param[0]).Value = q.W; Sk.GetParam(Param[1]).Value = q.Vx;
                Sk.GetParam(Param[2]).Value = q.Vy; Sk.GetParam(Param[3]).Value = q.Vz;
                break;
            case EntityType.NormalNRot: {
                Quaternion qp = q.Times(NumNormal.Inverse());
                Sk.GetParam(Param[0]).Value = qp.W; Sk.GetParam(Param[1]).Value = qp.Vx;
                Sk.GetParam(Param[2]).Value = qp.Vy; Sk.GetParam(Param[3]).Value = qp.Vz;
                break;
            }
        }
    }

    public Vector NormalU() => NormalGetNum().RotationU();
    public Vector NormalV() => NormalGetNum().RotationV();
    public Vector NormalN() => NormalGetNum().RotationN();
    public ExprVector NormalExprsU() => NormalGetExprs().RotationU();
    public ExprVector NormalExprsV() => NormalGetExprs().RotationV();
    public ExprVector NormalExprsN() => NormalGetExprs().RotationN();

    public ExprQuaternion NormalGetExprs()
    {
        switch(Type) {
            case EntityType.NormalIn3d: return new ExprQuaternion(PE(0), PE(1), PE(2), PE(3));
            case EntityType.NormalIn2d: return E(E(Workplane).Normal).NormalGetExprs();
            case EntityType.NormalNCopy: return ExprQuaternion.From(NumNormal);
            case EntityType.NormalNRot:
                return new ExprQuaternion(PE(0), PE(1), PE(2), PE(3)).Times(ExprQuaternion.From(NumNormal));
            case EntityType.NormalNRotAa:
                return GetAxisAngleQuaternionExprs(0).Times(ExprQuaternion.From(NumNormal));
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    // ---- points -----------------------------------------------------------------------
    public void PointForceParamTo(Vector p)
    {
        Sk.GetParam(Param[0]).Value = p.X;
        Sk.GetParam(Param[1]).Value = p.Y;
        if(Type == EntityType.PointIn3d) Sk.GetParam(Param[2]).Value = p.Z;
    }

    public void PointForceTo(Vector p)
    {
        switch(Type) {
            case EntityType.PointIn3d:
                Sk.GetParam(Param[0]).Value = p.X; Sk.GetParam(Param[1]).Value = p.Y;
                Sk.GetParam(Param[2]).Value = p.Z;
                break;
            case EntityType.PointIn2d: {
                Entity c = E(Workplane);
                p = p.Minus(c.WorkplaneGetOffset());
                Sk.GetParam(Param[0]).Value = p.Dot(c.NormalEntity.NormalU());
                Sk.GetParam(Param[1]).Value = p.Dot(c.NormalEntity.NormalV());
                break;
            }
            case EntityType.PointNTrans: {
                if(TimesApplied == 0) break;
                Vector trans = p.Minus(NumPoint).ScaledBy(1.0 / TimesApplied);
                Sk.GetParam(Param[0]).Value = trans.X; Sk.GetParam(Param[1]).Value = trans.Y;
                Sk.GetParam(Param[2]).Value = trans.Z;
                break;
            }
            case EntityType.PointNRotTrans: {
                Vector trans = p.Minus(PointGetQuaternion().Rotate(NumPoint));
                Sk.GetParam(Param[0]).Value = trans.X; Sk.GetParam(Param[1]).Value = trans.Y;
                Sk.GetParam(Param[2]).Value = trans.Z;
                break;
            }
            case EntityType.PointNRotAa: {
                Vector offset = PVec(0, 1, 2);
                Vector normal = PVec(4, 5, 6);
                Vector u = normal.Normal(0), v = normal.Normal(1);
                Vector po = p.Minus(offset), numo = NumPoint.Minus(offset);
                double thetap = Math.Atan2(v.Dot(po), u.Dot(po));
                double thetan = Math.Atan2(v.Dot(numo), u.Dot(numo));
                double thetaf = thetap - thetan;
                double thetai = PV(3) * TimesApplied * 2;
                double dtheta = thetaf - thetai;
                while(dtheta < -Math.PI) dtheta += 2 * Math.PI;
                while(dtheta > Math.PI) dtheta -= 2 * Math.PI;
                Sk.GetParam(Param[3]).Value = (thetai + dtheta) / (TimesApplied * 2);
                break;
            }
            case EntityType.PointNRotAxisTrans: {
                if(TimesApplied == 0) break;
                Vector offset = PVec(0, 1, 2);
                Vector normal = PVec(4, 5, 6).WithMagnitude(1.0);
                Vector check = NumPoint.Minus(offset).Cross(normal);
                if(check.Dot(check) < Eps.Length) {
                    Vector trans = p.Minus(NumPoint);
                    Sk.GetParam(Param[7]).Value = trans.Dot(normal) / TimesApplied;
                } else {
                    Vector u = normal.Normal(0), v = normal.Normal(1);
                    Vector po = p.Minus(offset), numo = NumPoint.Minus(offset);
                    double thetap = Math.Atan2(v.Dot(po), u.Dot(po));
                    double thetan = Math.Atan2(v.Dot(numo), u.Dot(numo));
                    double thetaf = thetap - thetan;
                    double thetai = PV(3) * TimesApplied * 2;
                    double dtheta = thetaf - thetai;
                    while(dtheta < -Math.PI) dtheta += 2 * Math.PI;
                    while(dtheta > Math.PI) dtheta -= 2 * Math.PI;
                    Sk.GetParam(Param[3]).Value = (thetai + dtheta) / (TimesApplied * 2);
                }
                break;
            }
        }
    }

    public Vector PointGetNum()
    {
        switch(Type) {
            case EntityType.PointIn3d: return PVec(0, 1, 2);
            case EntityType.PointIn2d: {
                Entity c = E(Workplane);
                Vector u = c.NormalEntity.NormalU();
                Vector v = c.NormalEntity.NormalV();
                return u.ScaledBy(PV(0)).Plus(v.ScaledBy(PV(1))).Plus(c.WorkplaneGetOffset());
            }
            case EntityType.PointNTrans:
                return NumPoint.Plus(PVec(0, 1, 2).ScaledBy(TimesApplied));
            case EntityType.PointNRotTrans:
                return PointGetQuaternion().Rotate(NumPoint).Plus(PVec(0, 1, 2));
            case EntityType.PointNRotAa: {
                Vector offset = PVec(0, 1, 2);
                return PointGetQuaternion().Rotate(NumPoint.Minus(offset)).Plus(offset);
            }
            case EntityType.PointNRotAxisTrans: {
                Vector offset = PVec(0, 1, 2);
                Vector displace = PVec(4, 5, 6).WithMagnitude(PV(7)).ScaledBy(TimesApplied);
                return PointGetQuaternion().Rotate(NumPoint.Minus(offset)).Plus(offset).Plus(displace);
            }
            case EntityType.PointNCopy: return NumPoint;
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    public ExprVector PointGetExprs()
    {
        switch(Type) {
            case EntityType.PointIn3d: return PEV(0, 1, 2);
            case EntityType.PointIn2d: {
                Entity c = E(Workplane);
                ExprVector u = c.NormalEntity.NormalExprsU();
                ExprVector v = c.NormalEntity.NormalExprsV();
                return c.WorkplaneGetOffsetExprs().Plus(u.ScaledBy(PE(0))).Plus(v.ScaledBy(PE(1)));
            }
            case EntityType.PointNTrans:
                return ExprVector.From(NumPoint).Plus(PEV(0, 1, 2).ScaledBy(Expr.From(TimesApplied)));
            case EntityType.PointNRotTrans: {
                var q = new ExprQuaternion(PE(3), PE(4), PE(5), PE(6));
                return q.Rotate(ExprVector.From(NumPoint)).Plus(PEV(0, 1, 2));
            }
            case EntityType.PointNRotAa: {
                ExprVector trans = PEV(0, 1, 2);
                ExprQuaternion q = GetAxisAngleQuaternionExprs(3);
                return q.Rotate(ExprVector.From(NumPoint).Minus(trans)).Plus(trans);
            }
            case EntityType.PointNRotAxisTrans: {
                ExprVector trans = PEV(0, 1, 2);
                ExprVector displace = PEV(4, 5, 6).WithMagnitude(Expr.From(1.0))
                    .ScaledBy(Expr.From(TimesApplied)).ScaledBy(PE(7));
                ExprQuaternion q = GetAxisAngleQuaternionExprs(3);
                return q.Rotate(ExprVector.From(NumPoint).Minus(trans)).Plus(trans).Plus(displace);
            }
            case EntityType.PointNCopy: return ExprVector.From(NumPoint);
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    public void PointGetExprsInWorkplane(uint wrkpl, out Expr u, out Expr v)
    {
        if(Type == EntityType.PointIn2d && Workplane == wrkpl) {
            u = PE(0); v = PE(1);
            return;
        }
        Entity w = E(wrkpl);
        ExprVector wp = w.WorkplaneGetOffsetExprs();
        ExprVector wu = w.NormalEntity.NormalExprsU();
        ExprVector wv = w.NormalEntity.NormalExprsV();
        ExprVector ev = PointGetExprs().Minus(wp);
        u = ev.Dot(wu);
        v = ev.Dot(wv);
    }

    public ExprVector PointGetExprsInWorkplane(uint wrkpl)
    {
        if(wrkpl == H_.FreeIn3d) return PointGetExprs();
        PointGetExprsInWorkplane(wrkpl, out Expr u, out Expr v);
        return new ExprVector(u, v, Expr.From(0.0));
    }

    public void PointForceQuaternionTo(Quaternion q)
    {
        Sk.GetParam(Param[3]).Value = q.W; Sk.GetParam(Param[4]).Value = q.Vx;
        Sk.GetParam(Param[5]).Value = q.Vy; Sk.GetParam(Param[6]).Value = q.Vz;
    }

    public Quaternion GetAxisAngleQuaternion(int param0)
    {
        double theta = TimesApplied * PV(param0);
        double s = Math.Sin(theta), c = Math.Cos(theta);
        return new Quaternion(c, s * PV(param0 + 1), s * PV(param0 + 2), s * PV(param0 + 3));
    }

    public ExprQuaternion GetAxisAngleQuaternionExprs(int param0)
    {
        Expr theta = Expr.From(TimesApplied).Times(PE(param0));
        Expr c = theta.Cos(), s = theta.Sin();
        return new ExprQuaternion(c, s.Times(PE(param0 + 1)), s.Times(PE(param0 + 2)), s.Times(PE(param0 + 3)));
    }

    public Quaternion PointGetQuaternion()
    {
        if(Type is EntityType.PointNRotAa or EntityType.PointNRotAxisTrans) return GetAxisAngleQuaternion(3);
        return new Quaternion(PV(3), PV(4), PV(5), PV(6));
    }

    // ---- faces ------------------------------------------------------------------------
    Vector NumNormalVec => new(NumNormal.Vx, NumNormal.Vy, NumNormal.Vz);

    public ExprVector FaceGetNormalExprs()
    {
        switch(Type) {
            case EntityType.FaceNormalPt: return ExprVector.From(NumNormalVec.WithMagnitude(1));
            case EntityType.FaceXprod:
                return PEV(0, 1, 2).Cross(ExprVector.From(NumNormalVec)).WithMagnitude(Expr.From(1.0));
            case EntityType.FaceNRotTrans:
                return new ExprQuaternion(PE(3), PE(4), PE(5), PE(6)).Rotate(ExprVector.From(NumNormalVec));
            case EntityType.FaceNTrans: return ExprVector.From(NumNormalVec);
            case EntityType.FaceNRotAa:
            case EntityType.FaceRotNormalPt:
                return GetAxisAngleQuaternionExprs(3).Rotate(ExprVector.From(NumNormalVec));
            default: // FACE_N_ROT_AXIS_TRANS is not handled by the original either
                return ExprVector.From(NumNormalVec);
        }
    }

    public Vector FaceGetNormalNum()
    {
        Vector r = NumNormalVec;
        switch(Type) {
            case EntityType.FaceXprod: r = PVec(0, 1, 2).Cross(NumNormalVec); break;
            case EntityType.FaceNRotTrans: r = new Quaternion(PV(3), PV(4), PV(5), PV(6)).Rotate(r); break;
            case EntityType.FaceNRotAa:
            case EntityType.FaceRotNormalPt: r = GetAxisAngleQuaternion(3).Rotate(r); break;
        }
        return r.WithMagnitude(1);
    }

    public ExprVector FaceGetPointExprs()
    {
        switch(Type) {
            case EntityType.FaceNormalPt:
            case EntityType.FaceRotNormalPt: return E(Point[0]).PointGetExprs();
            case EntityType.FaceXprod: return ExprVector.From(NumPoint);
            case EntityType.FaceNRotTrans:
                return new ExprQuaternion(PE(3), PE(4), PE(5), PE(6)).Rotate(ExprVector.From(NumPoint)).Plus(PEV(0, 1, 2));
            case EntityType.FaceNRotAxisTrans: {
                ExprVector trans = PEV(0, 1, 2);
                ExprVector displace = PEV(4, 5, 6).WithMagnitude(PE(7)).ScaledBy(Expr.From(TimesApplied));
                return GetAxisAngleQuaternionExprs(3).Rotate(ExprVector.From(NumPoint).Minus(trans)).Plus(trans).Plus(displace);
            }
            case EntityType.FaceNTrans:
                return ExprVector.From(NumPoint).Plus(PEV(0, 1, 2).ScaledBy(Expr.From(TimesApplied)));
            case EntityType.FaceNRotAa: {
                ExprVector trans = PEV(0, 1, 2);
                return GetAxisAngleQuaternionExprs(3).Rotate(ExprVector.From(NumPoint).Minus(trans)).Plus(trans);
            }
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    public Vector FaceGetPointNum()
    {
        switch(Type) {
            case EntityType.FaceNormalPt:
            case EntityType.FaceRotNormalPt: return E(Point[0]).PointGetNum();
            case EntityType.FaceXprod: return NumPoint;
            case EntityType.FaceNRotTrans:
                return new Quaternion(PV(3), PV(4), PV(5), PV(6)).Rotate(NumPoint).Plus(PVec(0, 1, 2));
            case EntityType.FaceNRotAxisTrans: {
                Vector offset = PVec(0, 1, 2);
                Vector displace = PVec(4, 5, 6).WithMagnitude(PV(7)).ScaledBy(TimesApplied);
                return PointGetQuaternion().Rotate(NumPoint.Minus(offset)).Plus(offset).Plus(displace);
            }
            case EntityType.FaceNTrans: return NumPoint.Plus(PVec(0, 1, 2).ScaledBy(TimesApplied));
            case EntityType.FaceNRotAa: {
                Vector trans = PVec(0, 1, 2);
                return GetAxisAngleQuaternion(3).Rotate(NumPoint.Minus(trans)).Plus(trans);
            }
            default: throw new InvalidOperationException("Unexpected entity type " + Type);
        }
    }

    // ---- endpoints ---------------------------------------------------------------------
    public Vector EndpointStart() => Type switch {
        EntityType.LineSegment => E(Point[0]).PointGetNum(),
        EntityType.Cubic => CubicGetStartNum(),
        _ => E(Point[1]).PointGetNum(),
    };

    public Vector EndpointFinish() => Type switch {
        EntityType.LineSegment => E(Point[1]).PointGetNum(),
        EntityType.Cubic => CubicGetFinishNum(),
        _ => E(Point[2]).PointGetNum(),
    };

    bool PointInPlane(uint h, Vector norm, double distance) =>
        Math.Abs(norm.Dot(E(h).PointGetNum()) - distance) < Eps.Length;

    public bool IsInPlane(Vector norm, double distance)
    {
        switch(Type) {
            case EntityType.LineSegment:
                return PointInPlane(Point[0], norm, distance) && PointInPlane(Point[1], norm, distance);
            case EntityType.Cubic:
            case EntityType.CubicPeriodic: {
                int n = Type == EntityType.CubicPeriodic ? 3 + ExtraPoints : ExtraPoints;
                for(int i = 0; i < n; i++) if(!PointInPlane(Point[i], norm, distance)) return false;
                return true;
            }
            case EntityType.Circle:
            case EntityType.ArcOfCircle: {
                Vector n = NormalEntity.NormalN();
                if(!norm.Equals(n) && !norm.Equals(n.Negated())) return false;
                return PointInPlane(Point[0], norm, distance);
            }
            case EntityType.TtfText: {
                Vector n = NormalEntity.NormalN();
                if(!norm.Equals(n) && !norm.Equals(n.Negated())) return false;
                return PointInPlane(Point[0], norm, distance) && PointInPlane(Point[1], norm, distance);
            }
            default: return false;
        }
    }

    public void RectGetPointsExprs(out ExprVector eb, out ExprVector ec)
    {
        ExprVector ea = E(Point[0]).PointGetExprsInWorkplane(Workplane);
        ExprVector eo = E(Point[1]).PointGetExprsInWorkplane(Workplane);
        ExprVector eu = ea.Minus(eo);
        ExprVector ev = new ExprVector(eu.Y, eu.X.Negate(), eu.Z).ScaledBy(Expr.From(AspectRatio));
        eb = eo.Plus(ev);
        ec = eo.Plus(eu).Plus(ev);
    }

    public void GenerateEquations(List<Equation> l)
    {
        switch(Type) {
            case EntityType.NormalIn3d: {
                ExprQuaternion q = NormalGetExprs();
                l.Add(new Equation(q.Magnitude().Minus(Expr.From(1)), this));
                break;
            }
            case EntityType.ArcOfCircle: {
                if(E(Point[0]).Type != EntityType.PointIn2d) break;
                bool closed = Sk.Constraints.Any(con => con.Group == Group &&
                    con.Type == ConstraintType.PointsCoincident &&
                    ((con.PtA == Point[1] && con.PtB == Point[2]) || (con.PtA == Point[2] && con.PtB == Point[1])));
                if(closed) break;
                Expr ra = ConstraintEq.Distance(Sk, Workplane, Point[0], Point[1]);
                Expr rb = ConstraintEq.Distance(Sk, Workplane, Point[0], Point[2]);
                l.Add(new Equation(ra.Minus(rb), this));
                break;
            }
            case EntityType.Image:
            case EntityType.TtfText: {
                if(E(Point[0]).Type != EntityType.PointIn2d) break;
                ExprVector eb = E(Point[2]).PointGetExprsInWorkplane(Workplane);
                ExprVector ec = E(Point[3]).PointGetExprsInWorkplane(Workplane);
                RectGetPointsExprs(out ExprVector ebp, out ExprVector ecp);
                ExprVector beq = eb.Minus(ebp), ceq = ec.Minus(ecp);
                l.Add(new Equation(beq.X, this)); l.Add(new Equation(beq.Y, this));
                l.Add(new Equation(ceq.X, this)); l.Add(new Equation(ceq.Y, this));
                break;
            }
        }
    }

    // ---- display/visibility --------------------------------------------------------------
    public string DescriptionString()
    {
        if(H_.IsFromRequest(H)) {
            Request r = Sk.GetRequestOrNull(H_.EntityRequest(H));
            return r?.DescriptionString() ?? $"e{H:x8}";
        }
        Group g = Sk.GetGroupOrNull(H_.EntityGroup(H));
        return g?.DescriptionString() ?? $"e{H:x8}";
    }

    public void CalculateNumerical(bool forExport)
    {
        if(IsPoint) ActPoint = PointGetNum();
        if(IsNormal) ActNormal = NormalGetNum();
        if(IsDistance) ActDistance = DistanceGetNum();
        if(IsFace) {
            ActPoint = FaceGetPointNum();
            Vector n = FaceGetNormalNum();
            ActNormal = new Quaternion(0, n.X, n.Y, n.Z);
        }
        ActVisible = true;
    }

    // ---- curves -------------------------------------------------------------------------
    public SBezierList GetOrGenerateBezierCurves()
    {
        if(_beziers == null) {
            _beziers = new SBezierList();
            GenerateBezierCurves(_beziers);
        }
        return _beziers;
    }

    public SEdgeList GetOrGenerateEdges() => GetOrGenerateEdges(Tolerances.ChordTolMm);

    /// <summary>The curves as line segments, within this chord tolerance (finer on screen than for the solid).</summary>
    public SEdgeList GetOrGenerateEdges(double tol)
    {
        if(_edges != null && _edgesChordTol == tol) return _edges;
        _edges = new SEdgeList();
        SBezierList sbl = GetOrGenerateBezierCurves();
        for(int i = 0; i < sbl.L.Count; i++) {
            List<Vector> lv = sbl.L[i].MakePwl(tol);
            for(int j = 1; j < lv.Count; j++) _edges.AddEdge(lv[j - 1], lv[j], (int)Model.Style.ForEntity(this), i);
        }
        _edgesChordTol = tol;
        return _edges;
    }

    public void GenerateBezierCurves(SBezierList sbl)
    {
        int first = sbl.L.Count;
        switch(Type) {
            case EntityType.LineSegment: {
                SBezier sb = SBezier.From(E(Point[0]).PointGetNum(), E(Point[1]).PointGetNum());
                sb.Entity = H;
                sbl.L.Add(sb);
                break;
            }
            case EntityType.Cubic: ComputeInterpolatingSpline(sbl, false); break;
            case EntityType.CubicPeriodic: ComputeInterpolatingSpline(sbl, true); break;
            case EntityType.Circle:
            case EntityType.ArcOfCircle: {
                Vector center = E(Point[0]).PointGetNum();
                Quaternion q = E(Normal).NormalGetNum();
                Vector u = q.RotationU(), v = q.RotationV();
                double r = CircleGetRadiusNum();
                if(r < Eps.Length) break;
                double thetaa, dtheta;
                if(Type == EntityType.Circle) { thetaa = 0; dtheta = 2 * Math.PI; }
                else ArcGetAngles(out thetaa, out _, out dtheta);
                int n = dtheta > 3 * Math.PI / 2 + 0.01 ? 4 : dtheta > Math.PI + 0.01 ? 3 : dtheta > Math.PI / 2 + 0.01 ? 2 : 1;
                dtheta /= n;
                for(int i = 0; i < n; i++) {
                    double c = Math.Cos(thetaa), s = Math.Sin(thetaa);
                    Vector p0 = center.Plus(u.ScaledBy(r * c)).Plus(v.ScaledBy(r * s));
                    Vector t0 = u.ScaledBy(-r * s).Plus(v.ScaledBy(r * c));
                    thetaa += dtheta;
                    c = Math.Cos(thetaa); s = Math.Sin(thetaa);
                    Vector p2 = center.Plus(u.ScaledBy(r * c)).Plus(v.ScaledBy(r * s));
                    Vector t2 = u.ScaledBy(-r * s).Plus(v.ScaledBy(r * c));
                    Vector p1 = Vector.AtIntersectionOfLines(p0, p0.Plus(t0), p2, p2.Plus(t2));
                    SBezier sb = SBezier.From(p0, p1, p2);
                    sb.Weight[1] = Math.Cos(dtheta / 2);
                    sbl.L.Add(sb);
                }
                break;
            }
            case EntityType.TtfText: {
                Vector topLeft = E(Point[0]).PointGetNum();
                Vector botLeft = E(Point[1]).PointGetNum();
                Vector n = NormalEntity.NormalN();
                Vector v = topLeft.Minus(botLeft);
                Vector u = v.Cross(n).WithMagnitude(v.Magnitude());
                UI.VectorFont.Instance.PlotString(Str, sbl, botLeft, u, v);
                break;
            }
        }
        uint style = Model.Style.ForEntity(this);
        for(int i = first; i < sbl.L.Count; i++) {
            sbl.L[i].AuxA = (int)style;
            if(sbl.L[i].Entity == 0) sbl.L[i].Entity = H;
        }
    }

    void ComputeInterpolatingSpline(SBezierList sbl, bool periodic)
    {
        int ep = ExtraPoints;
        int n = periodic ? 3 + ep : ep;
        int pts = periodic ? 4 + ep : 2 + ep;
        var pt = new Vector[n + 4];
        Vector ctrlS = Vector.Zero, ctrlF = Vector.Zero;
        int i, j;
        if(periodic) {
            for(i = 0; i < ep + 3; i++) pt[i] = E(Point[i]).PointGetNum();
            pt[i] = E(Point[0]).PointGetNum();
        } else {
            ctrlS = E(Point[1]).PointGetNum();
            ctrlF = E(Point[ep + 2]).PointGetNum();
            j = 0;
            pt[j++] = E(Point[0]).PointGetNum();
            for(i = 2; i <= ep + 1; i++) pt[j++] = E(Point[i]).PointGetNum();
            pt[j] = E(Point[ep + 3]).PointGetNum();
        }

        var X = new double[3][];
        for(int a = 0; a < 3; a++) {
            var A = new double[n, n];
            var B = new double[n];
            for(i = 0; i < n; i++) {
                int im, it, ip;
                if(periodic) { im = MathUtil.Wrap(i - 1, n); it = i; ip = MathUtil.Wrap(i + 1, n); }
                else { im = i; it = i + 1; ip = i + 2; }
                Vector4 C = Vector4.From(pt[it].Element(a), 0, 0, 0);
                Vector4 Bv = C.Plus(Vector4.From(0, 0, -1, 0));
                Vector4 D = C.Plus(Vector4.From(0, 0, 1, 0));
                Vector4 Av = (i == 0 && !periodic) ? Vector4.From(ctrlS.Element(a), 0, 0, 0)
                                                    : Vector4.From(pt[im].Element(a), 1, 0, 0);
                Vector4 Ev = (i == n - 1 && !periodic) ? Vector4.From(ctrlF.Element(a), 0, 0, 0)
                                                        : Vector4.From(pt[ip].Element(a), 0, 0, -1);
                Vector4 fprev = C.Minus(Bv.ScaledBy(2)).Plus(Av);
                Vector4 fnext = C.Minus(D.ScaledBy(2)).Plus(Ev);
                Vector4 eq = fprev.Minus(fnext);
                B[i] = -eq.W;
                if(periodic) {
                    A[i, MathUtil.Wrap(i - 2, n)] += eq.X;
                    A[i, MathUtil.Wrap(i - 1, n)] += eq.Y;
                    A[i, i] += eq.Z;
                } else {
                    if(i > 0) A[i, i - 1] = eq.X;
                    A[i, i] = eq.Y;
                    if(i < n - 1) A[i, i + 1] = eq.Z;
                }
            }
            X[a] = SolveDense(A, B, n);
        }

        for(i = 0; i < pts - 1; i++) {
            Vector p0, p1, p2, p3;
            if(periodic) {
                p0 = pt[i];
                int iw = MathUtil.Wrap(i - 1, n);
                p1 = p0.Plus(new Vector(X[0][iw], X[1][iw], X[2][iw]));
            } else if(i == 0) { p0 = pt[0]; p1 = ctrlS; }
            else { p0 = pt[i]; p1 = p0.Plus(new Vector(X[0][i - 1], X[1][i - 1], X[2][i - 1])); }
            if(periodic) {
                p3 = pt[i + 1];
                int iw = MathUtil.Wrap(i, n);
                p2 = p3.Minus(new Vector(X[0][iw], X[1][iw], X[2][iw]));
            } else if(i == pts - 2) { p3 = pt[pts - 1]; p2 = ctrlF; }
            else { p3 = pt[i + 1]; p2 = p3.Minus(new Vector(X[0][i], X[1][i], X[2][i])); }
            sbl.L.Add(SBezier.From(p0, p1, p2, p3));
        }
    }

    static double[] SolveDense(double[,] A, double[] B, int n)
    {
        var x = new double[n];
        if(n == 0) return x;
        var M = (double[,])A.Clone();
        var b = (double[])B.Clone();
        for(int c = 0; c < n; c++) {
            int piv = c;
            for(int r = c + 1; r < n; r++) if(Math.Abs(M[r, c]) > Math.Abs(M[piv, c])) piv = r;
            if(piv != c) {
                for(int k = 0; k < n; k++) (M[c, k], M[piv, k]) = (M[piv, k], M[c, k]);
                (b[c], b[piv]) = (b[piv], b[c]);
            }
            if(Math.Abs(M[c, c]) < 1e-20) continue;
            for(int r = c + 1; r < n; r++) {
                double f = M[r, c] / M[c, c];
                if(f == 0) continue;
                for(int k = c; k < n; k++) M[r, k] -= f * M[c, k];
                b[r] -= f * b[c];
            }
        }
        for(int r = n - 1; r >= 0; r--) {
            double s = b[r];
            for(int k = r + 1; k < n; k++) s -= M[r, k] * x[k];
            x[r] = Math.Abs(M[r, r]) < 1e-20 ? 0 : s / M[r, r];
        }
        return x;
    }
}
