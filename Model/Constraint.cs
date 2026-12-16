using SolveSpace.Geometry;
using SolveSpace.Sketch.Solver;

namespace SolveSpaceCad.Model;

/// <summary>A constraint (ConstraintBase in src/sketch.h). The equations are in <see cref="ConstraintEq"/>.</summary>
public sealed class Constraint
{
    public uint H;
    public ConstraintType Type;
    public uint Group;
    public uint Workplane;
    public double ValA;
    public uint ValP;
    public uint PtA, PtB;
    public uint EntityA, EntityB, EntityC, EntityD;
    public bool Other, Other2;
    public bool Reference;
    public string Comment = "";
    public string Expression = "";
    public double ExprScale;
    public Vector DispOffset;
    public uint DispStyle;
    public int Tag;

    public Constraint Clone() => (Constraint)MemberwiseClone();

    public bool HasExpression => !string.IsNullOrEmpty(Expression);

    public bool HasLabel => Type is ConstraintType.PtLineDistance or ConstraintType.PtPlaneDistance
        or ConstraintType.PtFaceDistance or ConstraintType.PtPtDistance or ConstraintType.ProjPtDistance
        or ConstraintType.Diameter or ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio
        or ConstraintType.ArcLineLenRatio or ConstraintType.LengthDifference or ConstraintType.ArcArcDifference
        or ConstraintType.ArcLineDifference or ConstraintType.Angle or ConstraintType.Comment
        or ConstraintType.Relation;

    public bool IsProjectible => Type is ConstraintType.PointsCoincident or ConstraintType.PtPtDistance
        or ConstraintType.PtLineDistance or ConstraintType.PtOnLine or ConstraintType.EqualLengthLines
        or ConstraintType.EqLenPtLineD or ConstraintType.EqPtLnDistances or ConstraintType.EqualAngle
        or ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio or ConstraintType.ArcLineLenRatio
        or ConstraintType.LengthDifference or ConstraintType.ArcArcDifference or ConstraintType.ArcLineDifference
        or ConstraintType.Symmetric or ConstraintType.SymmetricHoriz or ConstraintType.SymmetricVert
        or ConstraintType.SymmetricLine or ConstraintType.AtMidpoint or ConstraintType.Horizontal
        or ConstraintType.Vertical or ConstraintType.Angle or ConstraintType.Parallel
        or ConstraintType.Perpendicular or ConstraintType.WhereDragged or ConstraintType.Comment
        or ConstraintType.Relation;

    /// <summary>Constraint::Generate: the extra parameters that some constraints need.</summary>
    public void Generate(Sketch sk)
    {
        switch(Type) {
            case ConstraintType.Parallel:
            case ConstraintType.CubicLineTangent:
                if(Workplane != H_.FreeIn3d) break;
                goto case ConstraintType.PtOnLine;
            case ConstraintType.SameOrientation:
            case ConstraintType.PtOnLine:
                ValP = H_.ConstraintParam(H, 0);
                sk.AddParam(ValP, 0);
                break;
        }
    }

    public string DescriptionString()
    {
        string s = Type switch {
            ConstraintType.PointsCoincident => "pts-coincident",
            ConstraintType.PtPtDistance => "pt-pt-distance",
            ConstraintType.PtLineDistance => "pt-line-distance",
            ConstraintType.PtPlaneDistance => "pt-plane-distance",
            ConstraintType.PtFaceDistance => "pt-face-distance",
            ConstraintType.ProjPtDistance => "proj-pt-pt-distance",
            ConstraintType.PtInPlane => "pt-in-plane",
            ConstraintType.PtOnLine => "pt-on-line",
            ConstraintType.PtOnFace => "pt-on-face",
            ConstraintType.EqualLengthLines => "eq-length",
            ConstraintType.EqLenPtLineD => "eq-length-and-pt-ln-dist",
            ConstraintType.EqPtLnDistances => "eq-pt-line-distances",
            ConstraintType.LengthRatio => "length-ratio",
            ConstraintType.ArcArcLenRatio => "arc-arc-length-ratio",
            ConstraintType.ArcLineLenRatio => "arc-line-length-ratio",
            ConstraintType.LengthDifference => "length-difference",
            ConstraintType.ArcArcDifference => "arc-arc-len-difference",
            ConstraintType.ArcLineDifference => "arc-line-len-difference",
            ConstraintType.Symmetric => "symmetric",
            ConstraintType.SymmetricHoriz => "symmetric-h",
            ConstraintType.SymmetricVert => "symmetric-v",
            ConstraintType.SymmetricLine => "symmetric-line",
            ConstraintType.AtMidpoint => "at-midpoint",
            ConstraintType.Horizontal => "horizontal",
            ConstraintType.Vertical => "vertical",
            ConstraintType.Diameter => "diameter",
            ConstraintType.PtOnCircle => "pt-on-circle",
            ConstraintType.SameOrientation => "same-orientation",
            ConstraintType.Angle => "angle",
            ConstraintType.Parallel => "parallel",
            ConstraintType.ArcLineTangent => "arc-line-tangent",
            ConstraintType.CubicLineTangent => "cubic-line-tangent",
            ConstraintType.CurveCurveTangent => "curve-curve-tangent",
            ConstraintType.CircleLineTangent => "circle-line-tangent",
            ConstraintType.Perpendicular => "perpendicular",
            ConstraintType.EqualRadius => "eq-radius",
            ConstraintType.EqualAngle => "eq-angle",
            ConstraintType.EqualLineArcLen => "eq-line-len-arc-len",
            ConstraintType.WhereDragged => "lock-where-dragged",
            ConstraintType.Comment => "comment",
            ConstraintType.Relation => "relation",
            _ => "???",
        };
        return $"c{H:x3}-{s}";
    }
}

/// <summary>The equations of the constraints (src/constrainteq.cpp), written with the package's Expr.</summary>
public static class ConstraintEq
{
    static Expr C(double v) => Expr.From(v);

    public static ExprVector VectorsParallel3d(Sketch sk, ExprVector a, ExprVector b, uint p) =>
        a.Minus(b.ScaledBy(Expr.From(sk.GetParam(p))));

    public static Expr PointLineDistance(Sketch sk, uint wrkpl, uint hpt, uint hln)
    {
        Entity ln = sk.GetEntity(hln);
        Entity a = sk.GetEntity(ln.Point[0]);
        Entity b = sk.GetEntity(ln.Point[1]);
        Entity p = sk.GetEntity(hpt);
        if(wrkpl == H_.FreeIn3d) {
            ExprVector ep = p.PointGetExprs();
            ExprVector ea = a.PointGetExprs();
            ExprVector eb = b.PointGetExprs();
            ExprVector eab = ea.Minus(eb);
            Expr m = eab.Magnitude();
            return eab.Cross(ea.Minus(ep)).Magnitude().Div(m);
        } else {
            a.PointGetExprsInWorkplane(wrkpl, out Expr ua, out Expr va);
            b.PointGetExprsInWorkplane(wrkpl, out Expr ub, out Expr vb);
            Expr du = ua.Minus(ub), dv = va.Minus(vb);
            p.PointGetExprsInWorkplane(wrkpl, out Expr u, out Expr v);
            Expr m = du.Square().Plus(dv.Square()).Sqrt();
            Expr proj = dv.Times(ua.Minus(u)).Minus(du.Times(va.Minus(v)));
            return proj.Div(m);
        }
    }

    public static Expr PointPlaneDistance(Sketch sk, ExprVector p, uint hpl)
    {
        sk.GetEntity(hpl).WorkplaneGetPlaneExprs(out ExprVector n, out Expr d);
        return p.Dot(n).Minus(d);
    }

    public static Expr Distance(Sketch sk, uint wrkpl, uint hpa, uint hpb)
    {
        Entity pa = sk.GetEntity(hpa), pb = sk.GetEntity(hpb);
        if(wrkpl == H_.FreeIn3d) return pa.PointGetExprs().Minus(pb.PointGetExprs()).Magnitude();
        pa.PointGetExprsInWorkplane(wrkpl, out Expr au, out Expr av);
        pb.PointGetExprsInWorkplane(wrkpl, out Expr bu, out Expr bv);
        Expr du = au.Minus(bu), dv = av.Minus(bv);
        return du.Square().Plus(dv.Square()).Sqrt();
    }

    public static Expr DirectionCosine(Sketch sk, uint wrkpl, ExprVector ae, ExprVector be)
    {
        if(wrkpl == H_.FreeIn3d) {
            Expr mags = ae.Magnitude().Times(be.Magnitude());
            return ae.Dot(be).Div(mags);
        }
        Entity w = sk.GetEntity(wrkpl);
        ExprVector u = w.NormalEntity.NormalExprsU(), v = w.NormalEntity.NormalExprsV();
        Expr ua = u.Dot(ae), va = v.Dot(ae), ub = u.Dot(be), vb = v.Dot(be);
        Expr maga = ua.Square().Plus(va.Square()).Sqrt();
        Expr magb = ub.Square().Plus(vb.Square()).Sqrt();
        Expr dot = ua.Times(ub).Plus(va.Times(vb));
        return dot.Div(maga.Times(magb));
    }

    public static ExprVector PointInThreeSpace(Sketch sk, uint workplane, Expr u, Expr v)
    {
        Entity w = sk.GetEntity(workplane);
        ExprVector ub = w.NormalEntity.NormalExprsU(), vb = w.NormalEntity.NormalExprsV();
        ExprVector ob = w.WorkplaneGetOffsetExprs();
        return ub.ScaledBy(u).Plus(vb.ScaledBy(v)).Plus(ob);
    }

    public static Vector ProjectVectorInto(Sketch sk, Vector a, uint wrkpl)
    {
        Entity w = sk.GetEntity(wrkpl);
        Vector u = w.NormalEntity.NormalU(), v = w.NormalEntity.NormalV();
        return u.ScaledBy(a.Dot(u)).Plus(v.ScaledBy(a.Dot(v)));
    }

    public static void ModifyToSatisfy(Sketch sk, Constraint c)
    {
        if(c.Type == ConstraintType.Angle) {
            Vector a = sk.GetEntity(c.EntityA).VectorGetNum();
            Vector b = sk.GetEntity(c.EntityB).VectorGetNum();
            if(c.Other) a = a.ScaledBy(-1);
            if(c.Workplane != H_.FreeIn3d) {
                a = ProjectVectorInto(sk, a, c.Workplane);
                b = ProjectVectorInto(sk, b, c.Workplane);
            }
            double cs = a.Dot(b) / (a.Magnitude() * b.Magnitude());
            c.ValA = Math.Acos(Math.Clamp(cs, -1, 1)) * 180 / Math.PI;
        } else if(c.Type == ConstraintType.PtOnLine) {
            Entity eln = sk.GetEntity(c.EntityA);
            ExprVector exp = sk.GetEntity(c.PtA).PointGetExprsInWorkplane(c.Workplane);
            ExprVector exa = sk.GetEntity(eln.Point[0]).PointGetExprsInWorkplane(c.Workplane);
            ExprVector exb = sk.GetEntity(eln.Point[1]).PointGetExprsInWorkplane(c.Workplane);
            ExprVector exba = exb.Minus(exa);
            sk.GetParam(c.ValP).Value = exba.Dot(exp.Minus(exa)).Eval() / exba.Dot(exba).Eval();
        } else {
            var l = new List<Equation>();
            GenerateEquations(sk, c, l, forReference: true);
            if(l.Count == 1) {
                double v = l[0].E.Eval();
                if(!double.IsNaN(v)) c.ValA += v;
            }
        }
    }

    static void AddEq(List<Equation> l, Constraint c, Expr e) => l.Add(new Equation(e, c));

    static void AddEq(List<Equation> l, Constraint c, ExprVector v)
    {
        AddEq(l, c, v.X);
        AddEq(l, c, v.Y);
        if(c.Workplane == H_.FreeIn3d) AddEq(l, c, v.Z);
    }

    /// <summary>The angle of an arc, as an expression (shared by the arc length constraints).</summary>
    static void ArcLengthExprs(Sketch sk, Entity arc, out Expr r, out Expr theta)
    {
        Entity ao = sk.GetEntity(arc.Point[0]), as_ = sk.GetEntity(arc.Point[1]), af = sk.GetEntity(arc.Point[2]);
        ExprVector aos = as_.PointGetExprs().Minus(ao.PointGetExprs());
        ExprVector aof = af.PointGetExprs().Minus(ao.PointGetExprs());
        r = aof.Magnitude();
        ExprVector n = arc.NormalEntity.NormalExprsN();
        ExprVector u = aos.WithMagnitude(C(1.0));
        ExprVector v = n.Cross(u);
        Expr costheta = aof.Dot(u).Div(r);
        Expr sintheta = aof.Dot(v).Div(r);
        arc.ArcGetAngles(out _, out _, out double dtheta);
        if(dtheta < 3 * Math.PI / 4) theta = costheta.ACos();
        else if(dtheta < 5 * Math.PI / 4) theta = C(Math.PI).Minus(sintheta.ASin());
        else theta = C(2 * Math.PI).Minus(costheta.ACos());
    }

    public static void GenerateEquations(Sketch sk, Constraint c, List<Equation> l, bool forReference = false)
    {
        if(c.Reference && !forReference) return;

        if(c.Type == ConstraintType.Relation) {
            if(!c.HasExpression) return;
            Expr re = ExpressionParser.ParseRelation(sk, c.Group, c.Expression, out _);
            if(re != null) AddEq(l, c, re);
            return;
        }

        Expr exA;
        if(c.HasExpression && !forReference) {
            Expr e = ExpressionParser.Parse(sk, c.Group, c.Expression, out _);
            if(e == null) return;
            exA = e.Times(C(c.ExprScale));
        } else {
            exA = C(c.ValA);
        }

        uint wp = c.Workplane;
        switch(c.Type) {
            case ConstraintType.PtPtDistance:
                AddEq(l, c, Distance(sk, wp, c.PtA, c.PtB).Minus(exA));
                return;

            case ConstraintType.ProjPtDistance: {
                ExprVector pA = sk.GetEntity(c.PtA).PointGetExprs(), pB = sk.GetEntity(c.PtB).PointGetExprs();
                ExprVector dp = pB.Minus(pA);
                ExprVector pp = sk.GetEntity(c.EntityA).VectorGetExprs().WithMagnitude(C(1.0));
                AddEq(l, c, dp.Dot(pp).Minus(exA));
                return;
            }

            case ConstraintType.PtLineDistance:
                AddEq(l, c, PointLineDistance(sk, wp, c.PtA, c.EntityA).Minus(exA));
                return;

            case ConstraintType.PtPlaneDistance:
                AddEq(l, c, PointPlaneDistance(sk, sk.GetEntity(c.PtA).PointGetExprs(), c.EntityA).Minus(exA));
                return;

            case ConstraintType.PtFaceDistance: {
                ExprVector pt = sk.GetEntity(c.PtA).PointGetExprs();
                Entity f = sk.GetEntity(c.EntityA);
                AddEq(l, c, pt.Minus(f.FaceGetPointExprs()).Dot(f.FaceGetNormalExprs()).Minus(exA));
                return;
            }

            case ConstraintType.EqualLengthLines: {
                Entity a = sk.GetEntity(c.EntityA), b = sk.GetEntity(c.EntityB);
                AddEq(l, c, Distance(sk, wp, a.Point[0], a.Point[1]).Minus(Distance(sk, wp, b.Point[0], b.Point[1])));
                return;
            }

            case ConstraintType.EqLenPtLineD: {
                Entity forLen = sk.GetEntity(c.EntityA);
                Expr d1 = Distance(sk, wp, forLen.Point[0], forLen.Point[1]);
                Expr d2 = PointLineDistance(sk, wp, c.PtA, c.EntityB);
                AddEq(l, c, d1.Square().Minus(d2.Square()));
                return;
            }

            case ConstraintType.EqPtLnDistances: {
                Expr d1 = PointLineDistance(sk, wp, c.PtA, c.EntityA);
                Expr d2 = PointLineDistance(sk, wp, c.PtB, c.EntityB);
                AddEq(l, c, d1.Square().Minus(d2.Square()));
                return;
            }

            case ConstraintType.LengthRatio: {
                Entity a = sk.GetEntity(c.EntityA), b = sk.GetEntity(c.EntityB);
                Expr la = Distance(sk, wp, a.Point[0], a.Point[1]);
                Expr lb = Distance(sk, wp, b.Point[0], b.Point[1]);
                AddEq(l, c, la.Div(lb).Minus(exA));
                return;
            }

            case ConstraintType.ArcArcLenRatio: {
                ArcLengthExprs(sk, sk.GetEntity(c.EntityA), out Expr r1, out Expr t1);
                ArcLengthExprs(sk, sk.GetEntity(c.EntityB), out Expr r2, out Expr t2);
                AddEq(l, c, r1.Times(t1).Div(r2.Times(t2)).Minus(exA));
                return;
            }

            case ConstraintType.ArcLineLenRatio: {
                Entity line = sk.GetEntity(c.EntityA);
                Expr ll = Distance(sk, wp, line.Point[0], line.Point[1]);
                ArcLengthExprs(sk, sk.GetEntity(c.EntityB), out Expr r1, out Expr t1);
                AddEq(l, c, r1.Times(t1).Div(ll).Minus(exA));
                return;
            }

            case ConstraintType.LengthDifference: {
                Entity a = sk.GetEntity(c.EntityA), b = sk.GetEntity(c.EntityB);
                Expr la = Distance(sk, wp, a.Point[0], a.Point[1]);
                Expr lb = Distance(sk, wp, b.Point[0], b.Point[1]);
                AddEq(l, c, la.Minus(lb).Minus(exA));
                return;
            }

            case ConstraintType.ArcArcDifference: {
                ArcLengthExprs(sk, sk.GetEntity(c.EntityA), out Expr r1, out Expr t1);
                ArcLengthExprs(sk, sk.GetEntity(c.EntityB), out Expr r2, out Expr t2);
                AddEq(l, c, r1.Times(t1).Minus(r2.Times(t2)).Minus(exA));
                return;
            }

            case ConstraintType.ArcLineDifference: {
                Entity line = sk.GetEntity(c.EntityA);
                Expr ll = Distance(sk, wp, line.Point[0], line.Point[1]);
                ArcLengthExprs(sk, sk.GetEntity(c.EntityB), out Expr r1, out Expr t1);
                AddEq(l, c, r1.Times(t1).Minus(ll).Minus(exA));
                return;
            }

            case ConstraintType.Diameter:
                AddEq(l, c, sk.GetEntity(c.EntityA).CircleGetRadiusExpr().Times(C(2)).Minus(exA));
                return;

            case ConstraintType.EqualRadius:
                AddEq(l, c, sk.GetEntity(c.EntityA).CircleGetRadiusExpr()
                    .Minus(sk.GetEntity(c.EntityB).CircleGetRadiusExpr()));
                return;

            case ConstraintType.EqualLineArcLen: {
                Entity line = sk.GetEntity(c.EntityA);
                ExprVector l0 = sk.GetEntity(line.Point[0]).PointGetExprs();
                ExprVector l1 = sk.GetEntity(line.Point[1]).PointGetExprs();
                Expr ll = l1.Minus(l0).Magnitude();
                ArcLengthExprs(sk, sk.GetEntity(c.EntityB), out Expr r, out Expr theta);
                AddEq(l, c, r.Times(theta).Minus(ll));
                return;
            }

            case ConstraintType.PointsCoincident: {
                Entity a = sk.GetEntity(c.PtA), b = sk.GetEntity(c.PtB);
                if(wp == H_.FreeIn3d) {
                    ExprVector pa = a.PointGetExprs(), pb = b.PointGetExprs();
                    AddEq(l, c, pa.X.Minus(pb.X));
                    AddEq(l, c, pa.Y.Minus(pb.Y));
                    AddEq(l, c, pa.Z.Minus(pb.Z));
                } else {
                    a.PointGetExprsInWorkplane(wp, out Expr au, out Expr av);
                    b.PointGetExprsInWorkplane(wp, out Expr bu, out Expr bv);
                    AddEq(l, c, au.Minus(bu));
                    AddEq(l, c, av.Minus(bv));
                }
                return;
            }

            case ConstraintType.PtInPlane:
                AddEq(l, c, PointPlaneDistance(sk, sk.GetEntity(c.PtA).PointGetExprs(), c.EntityA));
                return;

            case ConstraintType.PtOnFace: {
                ExprVector p = sk.GetEntity(c.PtA).PointGetExprs();
                Entity f = sk.GetEntity(c.EntityA);
                AddEq(l, c, p.Minus(f.FaceGetPointExprs()).Dot(f.FaceGetNormalExprs()));
                return;
            }

            case ConstraintType.PtOnLine: {
                Entity ln = sk.GetEntity(c.EntityA);
                ExprVector ep = sk.GetEntity(c.PtA).PointGetExprsInWorkplane(wp);
                ExprVector ea = sk.GetEntity(ln.Point[0]).PointGetExprsInWorkplane(wp);
                ExprVector eb = sk.GetEntity(ln.Point[1]).PointGetExprsInWorkplane(wp);
                ExprVector ptOnLine = ea.Plus(eb.Minus(ea).ScaledBy(Expr.From(sk.GetParam(c.ValP))));
                AddEq(l, c, ptOnLine.Minus(ep));
                return;
            }

            case ConstraintType.PtOnCircle: {
                Entity circle = sk.GetEntity(c.EntityA);
                ExprVector center = sk.GetEntity(circle.Point[0]).PointGetExprs();
                ExprVector pt = sk.GetEntity(c.PtA).PointGetExprs();
                Entity normal = sk.GetEntity(circle.Normal);
                ExprVector u = normal.NormalExprsU(), v = normal.NormalExprsV();
                Expr du = center.Minus(pt).Dot(u), dv = center.Minus(pt).Dot(v);
                Expr r = circle.CircleGetRadiusExpr();
                AddEq(l, c, du.Square().Plus(dv.Square()).Sqrt().Minus(r));
                return;
            }

            case ConstraintType.AtMidpoint:
                if(wp == H_.FreeIn3d) {
                    Entity ln = sk.GetEntity(c.EntityA);
                    ExprVector a = sk.GetEntity(ln.Point[0]).PointGetExprs();
                    ExprVector b = sk.GetEntity(ln.Point[1]).PointGetExprs();
                    ExprVector m = a.Plus(b).ScaledBy(C(0.5));
                    if(c.PtA != 0) {
                        ExprVector p = sk.GetEntity(c.PtA).PointGetExprs();
                        AddEq(l, c, m.X.Minus(p.X));
                        AddEq(l, c, m.Y.Minus(p.Y));
                        AddEq(l, c, m.Z.Minus(p.Z));
                    } else {
                        AddEq(l, c, PointPlaneDistance(sk, m, c.EntityB));
                    }
                } else {
                    Entity ln = sk.GetEntity(c.EntityA);
                    sk.GetEntity(ln.Point[0]).PointGetExprsInWorkplane(wp, out Expr au, out Expr av);
                    sk.GetEntity(ln.Point[1]).PointGetExprsInWorkplane(wp, out Expr bu, out Expr bv);
                    Expr mu = C(0.5).Times(au.Plus(bu)), mv = C(0.5).Times(av.Plus(bv));
                    if(c.PtA != 0) {
                        sk.GetEntity(c.PtA).PointGetExprsInWorkplane(wp, out Expr pu, out Expr pv);
                        AddEq(l, c, pu.Minus(mu));
                        AddEq(l, c, pv.Minus(mv));
                    } else {
                        ExprVector m = PointInThreeSpace(sk, wp, mu, mv);
                        AddEq(l, c, PointPlaneDistance(sk, m, c.EntityB));
                    }
                }
                return;

            case ConstraintType.Symmetric:
                if(wp == H_.FreeIn3d) {
                    Entity plane = sk.GetEntity(c.EntityA);
                    Entity ea = sk.GetEntity(c.PtA), eb = sk.GetEntity(c.PtB);
                    ExprVector a = ea.PointGetExprs(), b = eb.PointGetExprs();
                    ExprVector m = a.Plus(b).ScaledBy(C(0.5));
                    AddEq(l, c, PointPlaneDistance(sk, m, plane.H));
                    ea.PointGetExprsInWorkplane(plane.H, out Expr au, out Expr av);
                    eb.PointGetExprsInWorkplane(plane.H, out Expr bu, out Expr bv);
                    AddEq(l, c, au.Minus(bu));
                    AddEq(l, c, av.Minus(bv));
                } else {
                    Entity plane = sk.GetEntity(c.EntityA);
                    Entity a = sk.GetEntity(c.PtA), b = sk.GetEntity(c.PtB);
                    a.PointGetExprsInWorkplane(wp, out Expr au, out Expr av);
                    b.PointGetExprsInWorkplane(wp, out Expr bu, out Expr bv);
                    Expr mu = C(0.5).Times(au.Plus(bu)), mv = C(0.5).Times(av.Plus(bv));
                    ExprVector m = PointInThreeSpace(sk, wp, mu, mv);
                    AddEq(l, c, PointPlaneDistance(sk, m, plane.H));
                    Entity w = sk.GetEntity(wp);
                    ExprVector u = w.NormalEntity.NormalExprsU(), v = w.NormalEntity.NormalExprsV();
                    ExprVector pa = a.PointGetExprs(), pb = b.PointGetExprs();
                    plane.WorkplaneGetPlaneExprs(out ExprVector n, out _);
                    AddEq(l, c, n.Cross(u.Cross(v)).Dot(pa.Minus(pb)));
                }
                return;

            case ConstraintType.SymmetricHoriz:
            case ConstraintType.SymmetricVert: {
                sk.GetEntity(c.PtA).PointGetExprsInWorkplane(wp, out Expr au, out Expr av);
                sk.GetEntity(c.PtB).PointGetExprsInWorkplane(wp, out Expr bu, out Expr bv);
                if(c.Type == ConstraintType.SymmetricHoriz) {
                    AddEq(l, c, av.Minus(bv));
                    AddEq(l, c, au.Plus(bu));
                } else {
                    AddEq(l, c, au.Minus(bu));
                    AddEq(l, c, av.Plus(bv));
                }
                return;
            }

            case ConstraintType.SymmetricLine: {
                sk.GetEntity(c.PtA).PointGetExprsInWorkplane(wp, out Expr pau, out Expr pav);
                sk.GetEntity(c.PtB).PointGetExprsInWorkplane(wp, out Expr pbu, out Expr pbv);
                Entity ln = sk.GetEntity(c.EntityA);
                sk.GetEntity(ln.Point[0]).PointGetExprsInWorkplane(wp, out Expr lau, out Expr lav);
                sk.GetEntity(ln.Point[1]).PointGetExprsInWorkplane(wp, out Expr lbu, out Expr lbv);
                Expr dpu = pbu.Minus(pau), dpv = pbv.Minus(pav);
                Expr dlu = lbu.Minus(lau), dlv = lbv.Minus(lav);
                AddEq(l, c, dlu.Times(dpu).Plus(dlv.Times(dpv)));
                Expr dista = dlv.Times(lau.Minus(pau)).Minus(dlu.Times(lav.Minus(pav)));
                Expr distb = dlv.Times(lau.Minus(pbu)).Minus(dlu.Times(lav.Minus(pbv)));
                AddEq(l, c, dista.Plus(distb));
                return;
            }

            case ConstraintType.Horizontal:
            case ConstraintType.Vertical: {
                uint ha, hb;
                if(c.EntityA != 0) {
                    Entity e = sk.GetEntity(c.EntityA);
                    ha = e.Point[0]; hb = e.Point[1];
                } else { ha = c.PtA; hb = c.PtB; }
                sk.GetEntity(ha).PointGetExprsInWorkplane(wp, out Expr au, out Expr av);
                sk.GetEntity(hb).PointGetExprsInWorkplane(wp, out Expr bu, out Expr bv);
                AddEq(l, c, c.Type == ConstraintType.Horizontal ? av.Minus(bv) : au.Minus(bu));
                return;
            }

            case ConstraintType.SameOrientation: {
                Entity a = sk.GetEntity(c.EntityA), b = sk.GetEntity(c.EntityB);
                ExprVector au = a.NormalExprsU(), an = a.NormalExprsN();
                ExprVector bu = b.NormalExprsU(), bv = b.NormalExprsV(), bn = b.NormalExprsN();
                ExprVector eq = VectorsParallel3d(sk, an, bn, c.ValP);
                AddEq(l, c, eq.X); AddEq(l, c, eq.Y); AddEq(l, c, eq.Z);
                Expr d1 = au.Dot(bv), d2 = au.Dot(bu);
                AddEq(l, c, Math.Abs(d1.Eval()) < Math.Abs(d2.Eval()) ? d1 : d2);
                return;
            }

            case ConstraintType.Perpendicular:
            case ConstraintType.Angle: {
                Entity a = sk.GetEntity(c.EntityA), b = sk.GetEntity(c.EntityB);
                ExprVector ae = a.VectorGetExprs(), be = b.VectorGetExprs();
                if(c.Other) ae = ae.ScaledBy(C(-1));
                Expr cs = DirectionCosine(sk, wp, ae, be);
                if(c.Type == ConstraintType.Angle) {
                    Expr rads = exA.Times(C(Math.PI / 180)), rc = rads.Cos();
                    double arc = Math.Abs(rc.Eval());
                    Expr mult = C(arc > 0.99 ? 0.01 / (1.00001 - arc) : 1);
                    AddEq(l, c, cs.Minus(rc).Times(mult));
                } else {
                    AddEq(l, c, cs);
                }
                return;
            }

            case ConstraintType.EqualAngle: {
                ExprVector ae = sk.GetEntity(c.EntityA).VectorGetExprs();
                ExprVector be = sk.GetEntity(c.EntityB).VectorGetExprs();
                ExprVector ce = sk.GetEntity(c.EntityC).VectorGetExprs();
                ExprVector de = sk.GetEntity(c.EntityD).VectorGetExprs();
                if(c.Other) ae = ae.ScaledBy(C(-1));
                AddEq(l, c, DirectionCosine(sk, wp, ae, be).Minus(DirectionCosine(sk, wp, ce, de)));
                return;
            }

            case ConstraintType.ArcLineTangent: {
                Entity arc = sk.GetEntity(c.EntityA), line = sk.GetEntity(c.EntityB);
                ExprVector ac = sk.GetEntity(arc.Point[0]).PointGetExprs();
                ExprVector ap = sk.GetEntity(arc.Point[c.Other ? 2 : 1]).PointGetExprs();
                AddEq(l, c, line.VectorGetExprs().Dot(ac.Minus(ap)));
                return;
            }

            case ConstraintType.CircleLineTangent: {
                Entity circle = sk.GetEntity(c.EntityA);
                Expr d = PointLineDistance(sk, wp, circle.Point[0], c.EntityB);
                Expr r = circle.CircleGetRadiusExpr();
                double side = d.Eval() < 0.0 ? -1.0 : 1.0;
                AddEq(l, c, d.Times(C(side)).Minus(r));
                return;
            }

            case ConstraintType.CubicLineTangent: {
                Entity cubic = sk.GetEntity(c.EntityA), line = sk.GetEntity(c.EntityB);
                ExprVector a = c.Other ? cubic.CubicGetFinishTangentExprs() : cubic.CubicGetStartTangentExprs();
                ExprVector b = line.VectorGetExprs();
                if(wp == H_.FreeIn3d) {
                    AddEq(l, c, VectorsParallel3d(sk, a, b, c.ValP));
                } else {
                    ExprVector wn = sk.GetEntity(wp).NormalEntity.NormalExprsN();
                    AddEq(l, c, a.Cross(b).Dot(wn));
                }
                return;
            }

            case ConstraintType.CurveCurveTangent: {
                bool parallel = true;
                var dir = new ExprVector[2];
                for(int i = 0; i < 2; i++) {
                    Entity e = sk.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    bool oth = i == 0 ? c.Other : c.Other2;
                    if(e.Type == EntityType.ArcOfCircle) {
                        ExprVector center = sk.GetEntity(e.Point[0]).PointGetExprs();
                        ExprVector endpoint = sk.GetEntity(e.Point[oth ? 2 : 1]).PointGetExprs();
                        dir[i] = endpoint.Minus(center);
                        parallel = !parallel;
                    } else {
                        dir[i] = oth ? e.CubicGetFinishTangentExprs() : e.CubicGetStartTangentExprs();
                    }
                }
                if(parallel) {
                    ExprVector wn = sk.GetEntity(wp).NormalEntity.NormalExprsN();
                    AddEq(l, c, dir[0].Cross(dir[1]).Dot(wn));
                } else {
                    AddEq(l, c, dir[0].Dot(dir[1]));
                }
                return;
            }

            case ConstraintType.Parallel: {
                ExprVector a = sk.GetEntity(c.EntityA).VectorGetExprsInWorkplane(wp);
                ExprVector b = sk.GetEntity(c.EntityB).VectorGetExprsInWorkplane(wp);
                if(wp == H_.FreeIn3d) AddEq(l, c, VectorsParallel3d(sk, a, b, c.ValP));
                else AddEq(l, c, a.X.Times(b.Y).Minus(a.Y.Times(b.X)));
                return;
            }

            case ConstraintType.WhereDragged: {
                Entity ep = sk.GetEntity(c.PtA);
                if(wp == H_.FreeIn3d) {
                    ExprVector ev = ep.PointGetExprs();
                    Vector v = ep.PointGetNum();
                    AddEq(l, c, ev.X.Minus(C(v.X)));
                    AddEq(l, c, ev.Y.Minus(C(v.Y)));
                    AddEq(l, c, ev.Z.Minus(C(v.Z)));
                } else {
                    ep.PointGetExprsInWorkplane(wp, out Expr u, out Expr v);
                    AddEq(l, c, u.Minus(C(u.Eval())));
                    AddEq(l, c, v.Minus(C(v.Eval())));
                }
                return;
            }
        }
    }
}
