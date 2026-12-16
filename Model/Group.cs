using SolveSpace.Geometry;
using SolveSpace.Shells;
using SolveSpace.Sketch;
using SolveSpace.Sketch.Solver;
using SolveSpace.Surfaces;

namespace SolveSpaceCad.Model;

/// <summary>A group: a port of Group (src/group.cpp, src/groupmesh.cpp). Its solid is an SShell.</summary>
public sealed class Group
{
    public const int RemapLast = 1000, RemapTop = 1001, RemapBottom = 1002, RemapPtToLine = 1003,
        RemapLineToFace = 1004, RemapLatheStart = 1006, RemapLatheEnd = 1007, RemapPtToArc = 1008,
        RemapPtToNormal = 1009, RemapLatheArcCenter = 1010;

    enum CopyAs { Numeric, NTrans, NRotAa, NRotTrans, NRotAxisTrans }

    public uint H;
    public GroupType Type;
    public int Order;
    public uint OpA, OpB;
    public bool Visible = true;
    public bool Suppress;
    public bool RelaxConstraints;
    public bool AllowRedundant;
    public bool SuppressDofCalculation;
    public bool AllDimsReference;
    public double Scale = 1;
    public uint ActiveWorkplane;
    public double ValA, ValB, ValC;
    public RgbaColor Color = RgbaColor.From(100, 100, 100);
    public GroupSubtype Subtype;
    public bool SkipFirst;
    public Quaternion PredefQ = new(1, 0, 0, 0);
    public uint PredefOrigin, PredefEntityB, PredefEntityC;
    public bool PredefSwapUV, PredefNegateU, PredefNegateV;
    public CombineAs MeshCombine;
    public bool ForceToMesh;
    public string Name = "";
    public string ImpFile = "", ImpFileRel = "";
    public int Tag;

    /// <summary>The remap table, (input entity, copy number) → index; saved in the file.</summary>
    public Dictionary<(uint input, int copy), uint> Remap = new();

    // ---- regenerated state (not saved) -------------------------------------------------
    public Dictionary<string, uint> ParamNames = new();
    public Dictionary<string, uint> InheritedParamNames = new();
    public bool Clean;
    public bool DofCheckOk;
    public SolveStatus SolvedHow = SolveStatus.Okay;
    public int SolvedDof;
    public List<uint> SolvedRemove = new();

    public SBezierLoopSetSet BezierLoops = new();
    public SBezierLoopSet BezierOpens = new();
    public SPolygon PolyLoops = new();
    public Vector PolyNormal;
    public PolyError PolyErrorHow;
    public SEdge PolyErrorNotClosedAt;
    public Vector PolyErrorPointAt;
    public bool BooleanFailed;

    public SShell ThisShell = new();
    public SShell RunningShell = new();
    public SMesh ThisMesh = new();
    public SMesh RunningMesh = new();
    public SMesh DisplayMesh;
    public SEdgeList DisplayEdges;

    public Group CloneData()
    {
        var g = (Group)MemberwiseClone();
        g.Remap = new Dictionary<(uint, int), uint>(Remap);
        g.ParamNames = new(); g.InheritedParamNames = new(); g.SolvedRemove = new();
        g.BezierLoops = new(); g.BezierOpens = new(); g.PolyLoops = new();
        g.ThisShell = new(); g.RunningShell = new(); g.ThisMesh = new(); g.RunningMesh = new();
        g.DisplayMesh = null; g.DisplayEdges = null;
        g.Clean = false;
        return g;
    }

    public string DescriptionString() =>
        string.IsNullOrEmpty(Name) ? $"g{H:x3}-{I18n.T("(unnamed)")}" : $"g{H:x3}-{Name}";

    public bool IsSolvedOkay => SolvedHow == SolveStatus.Okay || (AllowRedundant && SolvedHow == SolveStatus.RedundantOkay);

    /// <summary>A group linked to an STL file: its triangles, placed by the group's transform.</summary>
    public bool IsLinkedMesh => Type == GroupType.Linked && LinkedMeshes.IsMeshFile(ImpFile);

    public bool IsMeshGroup => Type is GroupType.Extrude or GroupType.Lathe or GroupType.Revolve
        or GroupType.Helix or GroupType.Rotate or GroupType.Translate;

    public uint Entity(int i) => H_.GroupEntity(H, i);
    public uint Param(int i) => H_.GroupParam(H, i);

    public uint RemapEntity(uint input, int copyNumber)
    {
        if(!Remap.TryGetValue((input, copyNumber), out uint v)) {
            v = (uint)Remap.Count + 1;
            Remap[(input, copyNumber)] = v;
        }
        return Entity((int)v);
    }

    // ---- Group::Generate -----------------------------------------------------------------
    public void Generate(Sketch sk)
    {
        Vector gn = sk.ViewRight.Cross(sk.ViewUp).WithMagnitude(200 / sk.ViewScale);
        Vector gp = sk.ViewRight.Plus(sk.ViewUp).WithMagnitude(200 / sk.ViewScale);
        Vector gc = sk.ViewOffset.ScaledBy(-1);

        switch(Type) {
            case GroupType.Drawing3d:
                return;

            case GroupType.DrawingWorkplane: {
                Quaternion q;
                if(Subtype == GroupSubtype.WorkplaneByLineSegments) {
                    Vector u = sk.GetEntity(PredefEntityB).VectorGetNum();
                    Vector v = sk.GetEntity(PredefEntityC).VectorGetNum();
                    u = u.WithMagnitude(1);
                    Vector n = u.Cross(v);
                    v = n.Cross(u).WithMagnitude(1);
                    if(PredefSwapUV) (u, v) = (v, u);
                    if(PredefNegateU) u = u.ScaledBy(-1);
                    if(PredefNegateV) v = v.ScaledBy(-1);
                    q = Quaternion.From(u, v);
                } else if(Subtype == GroupSubtype.WorkplaneByPointNormal) {
                    q = sk.GetEntity(PredefEntityB).NormalGetNum();
                } else {
                    q = PredefQ;
                }
                var normal = new Entity { Sk = sk, Type = EntityType.NormalNCopy, NumNormal = q,
                    Group = H, H = Entity(1) };
                normal.Point[0] = Entity(2);
                sk.AddEntity(normal);
                var point = new Entity { Sk = sk, Type = EntityType.PointNCopy,
                    NumPoint = sk.GetEntity(PredefOrigin).PointGetNum(), Construction = true,
                    Group = H, H = Entity(2) };
                sk.AddEntity(point);
                var wp = new Entity { Sk = sk, Type = EntityType.Workplane, Normal = normal.H, Group = H, H = Entity(0) };
                wp.Point[0] = point.H;
                sk.AddEntity(wp);
                return;
            }

            case GroupType.Extrude: {
                sk.AddParam(Param(0), gn.X); sk.AddParam(Param(1), gn.Y); sk.AddParam(Param(2), gn.Z);
                int ai, af;
                if(Subtype is GroupSubtype.OneSided or GroupSubtype.OneSkewed) { ai = 0; af = 2; }
                else { ai = -1; af = 1; }
                uint pt = 0;
                foreach(Entity e in sk.EntitiesOfGroupSorted(OpA)) {
                    if(e.IsPoint) pt = e.H;
                    e.CalculateNumerical(false);
                    CopyEntity(sk, e, ai, RemapBottom, Param(0), Param(1), Param(2), 0, 0, 0, 0, 0, CopyAs.NTrans);
                    CopyEntity(sk, e, af, RemapTop, Param(0), Param(1), Param(2), 0, 0, 0, 0, 0, CopyAs.NTrans);
                    MakeExtrusionLines(sk, e.H);
                }
                MakeExtrusionTopBottomFaces(sk, pt);
                return;
            }

            case GroupType.Lathe: {
                Vector axisPos = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axisDir = sk.GetEntity(PredefEntityB).VectorGetNum();
                foreach(Entity e in sk.EntitiesOfGroupSorted(OpA)) {
                    e.CalculateNumerical(false);
                    CopyEntity(sk, e, 0, RemapLatheStart, 0, 0, 0, 0, 0, 0, 0, 0, CopyAs.Numeric);
                    if(e.IsPoint) {
                        CopyEntity(sk, e, 0, RemapLatheArcCenter, 0, 0, 0, 0, 0, 0, 0, 0, CopyAs.Numeric);
                        MakeLatheCircles(sk, e.H, axisPos, axisDir);
                    }
                    MakeLatheSurfacesSelectable(sk, e.H, axisDir);
                }
                return;
            }

            case GroupType.Revolve: {
                Vector axisPos = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axisDir = sk.GetEntity(PredefEntityB).VectorGetNum();
                sk.AddParam(Param(0), axisPos.X); sk.AddParam(Param(1), axisPos.Y); sk.AddParam(Param(2), axisPos.Z);
                sk.AddParam(Param(3), 30 * Math.PI / 180);
                sk.AddParam(Param(4), axisDir.X); sk.AddParam(Param(5), axisDir.Y); sk.AddParam(Param(6), axisDir.Z);
                uint pt = 0;
                int ai = 0, af = 2;
                if(Subtype == GroupSubtype.TwoSided) { ai = -1; af = 1; }
                foreach(Entity e in sk.EntitiesOfGroupSorted(OpA)) {
                    if(e.IsPoint) pt = e.H;
                    e.CalculateNumerical(false);
                    CopyEntity(sk, e, ai, RemapLatheStart, Param(0), Param(1), Param(2), Param(3), Param(4), Param(5), Param(6), 0, CopyAs.NRotAa);
                    CopyEntity(sk, e, af, RemapLatheEnd, Param(0), Param(1), Param(2), Param(3), Param(4), Param(5), Param(6), 0, CopyAs.NRotAa);
                    MakeLatheSurfacesSelectable(sk, e.H, axisDir);
                }
                MakeRevolveEndFaces(sk, pt, ai, af);
                return;
            }

            case GroupType.Helix: {
                Vector axisPos = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axisDir = sk.GetEntity(PredefEntityB).VectorGetNum();
                sk.AddParam(Param(0), axisPos.X); sk.AddParam(Param(1), axisPos.Y); sk.AddParam(Param(2), axisPos.Z);
                sk.AddParam(Param(3), 30 * Math.PI / 180);
                sk.AddParam(Param(4), axisDir.X); sk.AddParam(Param(5), axisDir.Y); sk.AddParam(Param(6), axisDir.Z);
                sk.AddParam(Param(7), 20);
                uint pt = 0;
                int ai = 0, af = 2;
                if(Subtype != GroupSubtype.OneSided) { ai = -1; af = 1; }
                var src = sk.EntitiesOfGroupSorted(OpA);
                if(PredefOrigin != 0 && sk.GetEntityOrNull(PredefOrigin) is Entity po && po.Group != OpA)
                    src = src.Append(po).OrderBy(x => x.H).ToList();
                foreach(Entity e in src) {
                    if(e.IsPoint) pt = e.H;
                    e.CalculateNumerical(false);
                    CopyEntity(sk, e, ai, RemapLatheStart, Param(0), Param(1), Param(2), Param(3), Param(4), Param(5), Param(6), Param(7), CopyAs.NRotAxisTrans);
                    CopyEntity(sk, e, af, RemapLatheEnd, Param(0), Param(1), Param(2), Param(3), Param(4), Param(5), Param(6), Param(7), CopyAs.NRotAxisTrans);
                    if(e.IsPoint) {
                        Vector check = e.PointGetNum().Minus(axisPos).Cross(axisDir);
                        if(check.Dot(check) < Eps.Length) {
                            var en = new Entity { Sk = sk, Group = H, Construction = e.Construction, Style = e.Style,
                                H = RemapEntity(e.H, RemapPtToLine), Type = EntityType.LineSegment };
                            en.Point[0] = RemapEntity(e.H, RemapLatheStart);
                            en.Point[1] = RemapEntity(e.H, RemapLatheEnd);
                            sk.AddEntity(en);
                        }
                    }
                }
                MakeRevolveEndFaces(sk, pt, ai, af);
                return;
            }

            case GroupType.Translate: {
                Group srcg = sk.GetGroup(OpA);
                MeshCombine = srcg.MeshCombine;
                sk.AddParam(Param(0), gp.X); sk.AddParam(Param(1), gp.Y); sk.AddParam(Param(2), gp.Z);
                int n = (int)ValA, a0 = 0;
                if(Subtype == GroupSubtype.OneSided && SkipFirst) { a0++; n++; }
                var src = sk.EntitiesOfGroupSorted(OpA);
                for(int a = a0; a < n; a++) {
                    foreach(Entity e in src) {
                        e.CalculateNumerical(false);
                        CopyEntity(sk, e, a * 2 - (Subtype == GroupSubtype.OneSided ? 0 : n - 1),
                            a == n - 1 ? RemapLast : a, Param(0), Param(1), Param(2), 0, 0, 0, 0, 0, CopyAs.NTrans);
                    }
                }
                return;
            }

            case GroupType.Rotate: {
                Group srcg = sk.GetGroup(OpA);
                MeshCombine = srcg.MeshCombine;
                sk.AddParam(Param(0), gc.X); sk.AddParam(Param(1), gc.Y); sk.AddParam(Param(2), gc.Z);
                sk.AddParam(Param(3), 30 * Math.PI / 180);
                sk.AddParam(Param(4), gn.X); sk.AddParam(Param(5), gn.Y); sk.AddParam(Param(6), gn.Z);
                int n = (int)ValA, a0 = 0;
                if(Subtype == GroupSubtype.OneSided && SkipFirst) { a0++; n++; }
                var src = sk.EntitiesOfGroupSorted(OpA);
                for(int a = a0; a < n; a++) {
                    foreach(Entity e in src) {
                        e.CalculateNumerical(false);
                        CopyEntity(sk, e, a * 2 - (Subtype == GroupSubtype.OneSided ? 0 : n - 1),
                            a == n - 1 ? RemapLast : a, Param(0), Param(1), Param(2), Param(3), Param(4), Param(5), Param(6), 0, CopyAs.NRotAa);
                    }
                }
                return;
            }

            case GroupType.Linked:
                // Linked sketches are kept in the file but not loaded; their transform is kept.
                sk.AddParam(Param(0), gp.X); sk.AddParam(Param(1), gp.Y); sk.AddParam(Param(2), gp.Z);
                sk.AddParam(Param(3), 1); sk.AddParam(Param(4), 0); sk.AddParam(Param(5), 0); sk.AddParam(Param(6), 0);
                return;
        }
    }

    public void GenerateEquations(Sketch sk, List<Equation> l)
    {
        Expr EP(int i) => Expr.From(sk.GetParam(Param(i)));
        if(Type == GroupType.Linked) {
            var q = new ExprQuaternion(EP(3), EP(4), EP(5), EP(6));
            l.Add(new Equation(q.Magnitude().Minus(Expr.From(1)), this));
        } else if(Type is GroupType.Rotate or GroupType.Revolve or GroupType.Helix) {
            ExprVector orig = sk.GetEntity(PredefOrigin).PointGetExprs();
            l.Add(new Equation(orig.X.Minus(EP(0)), this));
            l.Add(new Equation(orig.Y.Minus(EP(1)), this));
            l.Add(new Equation(orig.Z.Minus(EP(2)), this));
            Vector axis = sk.GetEntity(PredefEntityB).VectorGetNum().WithMagnitude(1);
            l.Add(new Equation(Expr.From(axis.X).Minus(EP(4)), this));
            l.Add(new Equation(Expr.From(axis.Y).Minus(EP(5)), this));
            l.Add(new Equation(Expr.From(axis.Z).Minus(EP(6)), this));
            if(Type == GroupType.Helix && ValB != 0.0)
                l.Add(new Equation(EP(7).Times(Expr.From(Math.PI)).Minus(EP(3).Times(Expr.From(ValB))), this));
        } else if(Type == GroupType.Extrude && Subtype != GroupSubtype.OneSkewed && Subtype != GroupSubtype.TwoSkewed) {
            if(PredefEntityB != H_.FreeIn3d) {
                Entity w = sk.GetEntity(PredefEntityB);
                ExprVector u = w.NormalEntity.NormalExprsU(), v = w.NormalEntity.NormalExprsV();
                var extruden = new ExprVector(EP(0), EP(1), EP(2));
                l.Add(new Equation(u.Dot(extruden), this));
                l.Add(new Equation(v.Dot(extruden), this));
            }
        } else if(Type == GroupType.Translate) {
            if(PredefEntityB != H_.FreeIn3d) {
                Entity w = sk.GetEntity(PredefEntityB);
                ExprVector n = w.NormalEntity.NormalExprsN();
                l.Add(new Equation(new ExprVector(EP(0), EP(1), EP(2)).Dot(n), this));
            }
        }
    }

    void MakeExtrusionLines(Sketch sk, uint inH)
    {
        Entity ep = sk.GetEntity(inH);
        if(ep.IsPoint) {
            var en = new Entity { Sk = sk, Group = H, Construction = ep.Construction, Style = ep.Style,
                H = RemapEntity(ep.H, RemapPtToLine), Type = EntityType.LineSegment };
            en.Point[0] = RemapEntity(ep.H, RemapTop);
            en.Point[1] = RemapEntity(ep.H, RemapBottom);
            sk.AddEntity(en);
        } else if(ep.Type == EntityType.LineSegment) {
            Vector a = sk.GetEntity(ep.Point[0]).PointGetNum();
            Vector b = sk.GetEntity(ep.Point[1]).PointGetNum();
            Vector ab = b.Minus(a);
            var en = new Entity { Sk = sk, Group = H, Construction = ep.Construction, Style = ep.Style,
                H = RemapEntity(ep.H, RemapLineToFace), Type = EntityType.FaceXprod, NumPoint = a,
                NumNormal = new Quaternion(0, ab.X, ab.Y, ab.Z) };
            en.Param[0] = Param(0); en.Param[1] = Param(1); en.Param[2] = Param(2);
            en.Point[0] = RemapEntity(ep.Point[0], RemapTop);
            sk.AddEntity(en);
        }
    }

    void MakeLatheCircles(Sketch sk, uint inH, Vector pt, Vector axis)
    {
        Entity ep = sk.GetEntity(inH);
        if(!ep.IsPoint) return;
        var en = new Entity { Sk = sk };
        en.Point[0] = RemapEntity(ep.H, RemapLatheArcCenter);
        en.Point[1] = RemapEntity(ep.H, RemapLatheStart);
        en.Point[2] = en.Point[1];
        Entity pc = sk.GetEntity(en.Point[0]);
        Entity pp = sk.GetEntity(en.Point[1]);
        double k = pp.NumPoint.Minus(pt).Dot(axis) / axis.Dot(axis);
        pc.NumPoint = pt.Plus(axis.ScaledBy(k));
        en.Group = H; en.Construction = ep.Construction; en.Style = ep.Style;
        en.H = RemapEntity(ep.H, RemapPtToArc);
        en.Type = EntityType.ArcOfCircle;
        var n = new Entity { Sk = sk, Workplane = en.Workplane, H = RemapEntity(ep.H, RemapPtToNormal),
            Group = en.Group, Style = en.Style, Type = EntityType.NormalNCopy };
        Vector nu = pp.NumPoint.Minus(pc.NumPoint).WithMagnitude(1.0);
        Vector nv = nu.Cross(axis).WithMagnitude(1.0);
        n.NumNormal = Quaternion.From(nv, nu);
        n.Point[0] = en.Point[0];
        sk.AddEntity(n);
        en.Normal = n.H;
        sk.AddEntity(en);
    }

    void MakeLatheSurfacesSelectable(Sketch sk, uint inH, Vector axis)
    {
        Entity ep = sk.GetEntity(inH);
        if(ep.Type != EntityType.LineSegment) return;
        Vector a = sk.GetEntity(ep.Point[0]).PointGetNum();
        Vector b = sk.GetEntity(ep.Point[1]).PointGetNum();
        Vector u = b.Minus(a).WithMagnitude(1.0);
        if(Math.Abs(u.Dot(axis) / axis.Magnitude()) >= Eps.AngleCos) return;
        Vector v = axis.Cross(u).WithMagnitude(1.0);
        Vector n = u.Cross(v);
        var en = new Entity { Sk = sk, Group = H, Construction = ep.Construction, Style = ep.Style,
            H = RemapEntity(ep.H, RemapLineToFace), Type = EntityType.FaceNormalPt,
            NumNormal = new Quaternion(0, n.X, n.Y, n.Z) };
        en.Param[0] = Param(0); en.Param[1] = Param(1); en.Param[2] = Param(2);
        en.Point[0] = RemapEntity(ep.Point[0], RemapLatheStart);
        sk.AddEntity(en);
    }

    Vector SourceLoopNormal(Sketch sk)
    {
        Group src = sk.GetGroup(OpA);
        Vector n = src.PolyNormal;
        if(n.Equals(Vector.Zero) && src.Type == GroupType.DrawingWorkplane)
            n = sk.GetEntity(src.Entity(0)).NormalEntity.NormalN();
        return n;
    }

    void MakeRevolveEndFaces(Sketch sk, uint pt, int ai, int af)
    {
        if(pt == 0) return;
        Vector n = SourceLoopNormal(sk);
        for(int k = 0; k < 2; k++) {
            int remap = k == 0 ? RemapLatheStart : RemapLatheEnd;
            var en = new Entity { Sk = sk, Type = EntityType.FaceRotNormalPt, Group = H,
                NumNormal = new Quaternion(0, n.X, n.Y, n.Z), TimesApplied = k == 0 ? ai : af };
            for(int i = 0; i < 7; i++) en.Param[i] = Param(i);
            en.Point[0] = RemapEntity(pt, remap);
            en.H = RemapEntity(H_.NoEntity, remap);
            sk.AddEntity(en);
        }
    }

    void MakeExtrusionTopBottomFaces(Sketch sk, uint pt)
    {
        if(pt == 0) return;
        Vector n = SourceLoopNormal(sk);
        for(int k = 0; k < 2; k++) {
            int remap = k == 0 ? RemapTop : RemapBottom;
            var en = new Entity { Sk = sk, Type = EntityType.FaceNormalPt, Group = H,
                NumNormal = new Quaternion(0, n.X, n.Y, n.Z) };
            en.Point[0] = RemapEntity(pt, remap);
            en.H = RemapEntity(H_.NoEntity, remap);
            sk.AddEntity(en);
        }
    }

    void CopyEntity(Sketch sk, Entity ep, int timesApplied, int remap, uint dx, uint dy, uint dz,
                    uint qw, uint qvx, uint qvy, uint qvz, uint dist, CopyAs asType)
    {
        var en = new Entity {
            Sk = sk, Type = ep.Type, ExtraPoints = ep.ExtraPoints, H = RemapEntity(ep.H, remap),
            TimesApplied = timesApplied, Group = H, Construction = ep.Construction, Style = ep.Style,
            Str = ep.Str, Font = ep.Font, File = ep.File, AspectRatio = ep.AspectRatio,
        };
        void SetRot() {
            en.Param[0] = dx; en.Param[1] = dy; en.Param[2] = dz;
            en.Param[3] = qw; en.Param[4] = qvx; en.Param[5] = qvy; en.Param[6] = qvz;
        }
        if(ep.Type == EntityType.Workplane) return;
        if(ep.IsPoint) {
            if(asType == CopyAs.NTrans) {
                en.Type = EntityType.PointNTrans;
                en.Param[0] = dx; en.Param[1] = dy; en.Param[2] = dz;
            } else if(asType == CopyAs.Numeric) {
                en.Type = EntityType.PointNCopy;
            } else {
                en.Type = asType == CopyAs.NRotAa ? EntityType.PointNRotAa
                        : asType == CopyAs.NRotAxisTrans ? EntityType.PointNRotAxisTrans : EntityType.PointNRotTrans;
                SetRot();
                if(asType == CopyAs.NRotAxisTrans) en.Param[7] = dist;
            }
            en.NumPoint = ep.ActPoint.ScaledBy(Scale);
        } else if(ep.IsNormal) {
            if(asType is CopyAs.NTrans or CopyAs.Numeric) {
                en.Type = EntityType.NormalNCopy;
            } else {
                en.Type = asType is CopyAs.NRotAa or CopyAs.NRotAxisTrans ? EntityType.NormalNRotAa : EntityType.NormalNRot;
                en.Param[0] = qw; en.Param[1] = qvx; en.Param[2] = qvy; en.Param[3] = qvz;
            }
            en.NumNormal = ep.ActNormal;
            if(Scale < 0) en.NumNormal = en.NumNormal.Mirror();
            en.Point[0] = RemapEntity(ep.Point[0], remap);
        } else if(ep.IsDistance) {
            en.Type = EntityType.DistanceNCopy;
            en.NumDistance = ep.ActDistance * Math.Abs(Scale);
        } else if(ep.IsFace) {
            if(asType == CopyAs.NTrans) {
                en.Type = EntityType.FaceNTrans;
                en.Param[0] = dx; en.Param[1] = dy; en.Param[2] = dz;
            } else if(asType == CopyAs.Numeric) {
                en.Type = EntityType.FaceNormalPt;
            } else if(asType == CopyAs.NRotAxisTrans) {
                en.Type = EntityType.FaceNRotAxisTrans;
                SetRot();
                en.Param[7] = dist;
            } else {
                en.Type = asType == CopyAs.NRotAa ? EntityType.FaceNRotAa : EntityType.FaceNRotTrans;
                SetRot();
            }
            en.NumPoint = ep.ActPoint.ScaledBy(Scale);
            en.NumNormal = ep.ActNormal.ScaledBy(Scale);
            if(ep.Point[0] != 0) en.Point[0] = RemapEntity(ep.Point[0], remap);
        } else {
            if(ep.Type == EntityType.Image && ep.Construction) return;
            if(!Request.GetEntityInfo(ep.Type, ep.ExtraPoints, out int points, out bool hasNormal, out bool hasDistance))
                return;
            for(int i = 0; i < points; i++) en.Point[i] = RemapEntity(ep.Point[i], remap);
            if(hasNormal) en.Normal = RemapEntity(ep.Normal, remap);
            if(hasDistance) en.Distance = RemapEntity(ep.Distance, remap);
        }
        en.ForceHidden = !ep.ActVisible || ep.ForceHidden;
        sk.AddEntity(en);
    }

    // ---- loops and the solid model (groupmesh.cpp) ------------------------------------------
    public void GenerateLoops(Sketch sk)
    {
        PolyLoops = new SPolygon();
        BezierLoops = new SBezierLoopSetSet();
        BezierOpens = new SBezierLoopSet();
        PolyNormal = Vector.Zero;
        if(Type is not (GroupType.Drawing3d or GroupType.DrawingWorkplane or GroupType.Rotate
            or GroupType.Translate or GroupType.Linked)) return;

        var sbl = new SBezierList();
        foreach(Entity e in sk.Entities) {
            if(e.Group != H || e.Construction || e.ForceHidden) continue;
            e.GenerateBezierCurves(sbl);
        }
        foreach(SBezier sb in sbl.L) {
            int i;
            for(i = 1; i <= sb.Deg; i++) if(!sb.Ctrl[i].Equals(sb.Ctrl[0])) break;
            if(i > sb.Deg) {
                PolyErrorHow = PolyError.ZeroLenEdge;
                PolyErrorPointAt = sb.Ctrl[0];
                return;
            }
        }
        bool allClosed = false, allCoplanar = false;
        SEdge notClosedAt = new SEdge();
        Vector notCoplanarAt = Vector.Zero;
        try {
            BezierLoops.FindOuterFacesFrom(sbl, Tolerances.ChordTolMm, out allClosed, out notClosedAt,
                out allCoplanar, out notCoplanarAt, BezierOpens);
        } catch(Exception) {
            allClosed = false; allCoplanar = true;
        }
        PolyErrorNotClosedAt = notClosedAt;
        PolyErrorPointAt = notCoplanarAt;
        foreach(SBezierLoopSet sbls in BezierLoops.L) {
            SPolygon sp = sbls.MakePwl(Tolerances.ChordTolMm);
            foreach(SContour sc in sp.L) PolyLoops.L.Add(sc);
            if(PolyNormal.Equals(Vector.Zero)) PolyNormal = sbls.Normal;
        }
        PolyLoops.Normal = PolyNormal;
        if(!allCoplanar) PolyErrorHow = PolyError.NotCoplanar;
        else if(!allClosed) PolyErrorHow = PolyError.NotClosed;
        else PolyErrorHow = PolyError.Good;
        if(PolyErrorHow == PolyError.Good && sk.CheckClosedContour && PolyLoops.SelfIntersecting(out Vector at)) {
            PolyErrorHow = PolyError.SelfIntersecting;
            PolyErrorPointAt = at;
        }
    }

    public Group PreviousGroup(Sketch sk)
    {
        Group prev = null;
        foreach(Group g in sk.GroupsInOrder) {
            if(g.H == H) return prev;
            prev = g;
        }
        return null;
    }

    public Group RunningMeshGroup(Sketch sk) =>
        Type is GroupType.Translate or GroupType.Rotate ? sk.GetGroup(OpA).RunningMeshGroup(sk) : PreviousGroup(sk);

    static void RemapFaces(SShell s, Group g, int remap)
    {
        foreach(ShellSurface ss in s.Surfaces) {
            if(ss.Face == 0) continue;
            ss.Face = g.RemapEntity(ss.Face, remap);
            ss.S.Face = ss.Face;
        }
    }

    SShell GenerateForStepAndRepeat(Sketch sk, SShell steps, CombineAs forWhat)
    {
        int n = (int)ValA, a0 = 0;
        if(Subtype == GroupSubtype.OneSided && SkipFirst) { a0++; n++; }
        if(n <= 0) return new SShell();
        var transd = new SShell[n];
        for(int a = 0; a < n; a++) transd[a] = new SShell();
        for(int a = a0; a < n; a++) {
            int ap = a * 2 - (Subtype == GroupSubtype.OneSided ? 0 : n - 1);
            Vector trans = sk.VectorFrom(Param(0), Param(1), Param(2));
            if(Type == GroupType.Translate) {
                transd[a].MakeFromTransformationOf(steps, trans.ScaledBy(ap), Quaternion.Identity, 1.0);
            } else {
                double theta = ap * sk.GetParam(Param(3)).Value;
                double c = Math.Cos(theta), s = Math.Sin(theta);
                Vector axis = sk.VectorFrom(Param(4), Param(5), Param(6));
                var q = new Quaternion(c, s * axis.X, s * axis.Y, s * axis.Z);
                transd[a].MakeFromTransformationOf(steps, trans.Minus(q.Rotate(trans)), q, 1.0);
            }
            RemapFaces(transd[a], this, a == n - 1 ? RemapLast : a);
        }
        var soFar = transd.ToList();
        while(soFar.Count > 1) {
            var next = new List<SShell>();
            for(int a = 0; a < soFar.Count; a += 2) {
                if(a == 0 && a0 == 1) { next.Add(soFar[a + 1]); a0 = 0; }
                else if(a == soFar.Count - 1) next.Add(soFar[a]);
                else if(forWhat == CombineAs.Assemble) {
                    var o = new SShell(); o.MakeFromAssemblyOf(soFar[a], soFar[a + 1]); next.Add(o);
                } else {
                    var o = new SShell(); o.MakeFromUnionOf(soFar[a], soFar[a + 1]); next.Add(o);
                }
            }
            soFar = next;
        }
        return soFar[0];
    }

    SShell GenerateForBoolean(SShell prevs, SShell thiss, CombineAs how)
    {
        var o = new SShell();
        if(thiss.IsEmpty || Suppress) { o.MakeFromCopyOf(prevs); return o; }
        switch(how) {
            case CombineAs.Union: o.MakeFromUnionOf(prevs, thiss); break;
            case CombineAs.Difference: o.MakeFromDifferenceOf(prevs, thiss); break;
            case CombineAs.Intersection: o.MakeFromIntersectionOf(prevs, thiss); break;
            case CombineAs.Assemble: o.MakeFromAssemblyOf(prevs, thiss); break;
        }
        return o;
    }

    public bool GenerateShellAndMesh(Sketch sk)
    {
        bool prevBooleanFailed = BooleanFailed;
        BooleanFailed = false;
        Group srcg = this;
        ThisShell = new SShell();
        ThisMesh = new SMesh();
        RunningShell = new SShell();
        RunningMesh = new SMesh();
        DisplayMesh = null; DisplayEdges = null;

        bool haveSrc = true;
        if(Type is GroupType.Extrude or GroupType.Lathe or GroupType.Revolve) {
            if(sk.GetGroup(OpA).PolyErrorHow != PolyError.Good) haveSrc = false;
        }

        try {
            if(Type is GroupType.Translate or GroupType.Rotate) {
                srcg = sk.GetGroup(OpA);
                if(!srcg.Suppress) ThisShell = GenerateForStepAndRepeat(sk, srcg.ThisShell, srcg.MeshCombine);
            } else if(Type == GroupType.Extrude && haveSrc) {
                Group src = sk.GetGroup(OpA);
                Vector translate = sk.VectorFrom(Param(0), Param(1), Param(2));
                Vector tbot, ttop;
                if(Subtype is GroupSubtype.OneSided or GroupSubtype.OneSkewed) { tbot = Vector.Zero; ttop = translate.ScaledBy(2); }
                else { tbot = translate.ScaledBy(-1); ttop = translate; }
                var lines = sk.Entities.Where(e => e.Group == OpA && e.Type == EntityType.LineSegment).ToList();
                foreach(SBezierLoopSet sbls in src.BezierLoops.L) {
                    int isIdx = ThisShell.Surfaces.Count;
                    ThisShell.MakeFromExtrusionOf(sbls, tbot, ttop, Color);
                    Vector onOrig = sbls.Point;
                    var surfaces = ThisShell.Surfaces.ToList();
                    for(int i = isIdx; i < surfaces.Count; i++) {
                        ShellSurface shs = surfaces[i];
                        SSurface ss = shs.S;
                        Vector p = ss.PointAt(0, 0), n = ss.NormalAt(0, 0).WithMagnitude(1);
                        double d = n.Dot(p);
                        if(i == isIdx || i == isIdx + 1) {
                            if(Math.Abs(onOrig.Plus(ttop).Dot(n) - d) < Eps.Length) SetFace(shs, RemapEntity(H_.NoEntity, RemapTop));
                            if(Math.Abs(onOrig.Plus(tbot).Dot(n) - d) < Eps.Length) SetFace(shs, RemapEntity(H_.NoEntity, RemapBottom));
                            continue;
                        }
                        if(ss.DegM != 1 || ss.DegN != 1) continue;
                        foreach(Entity e in lines) {
                            Vector a = sk.GetEntity(e.Point[0]).PointGetNum().Plus(ttop);
                            Vector b = sk.GetEntity(e.Point[1]).PointGetNum().Plus(ttop);
                            if((a.Equals(ss.Ctrl[0, 0]) && b.Equals(ss.Ctrl[1, 0])) ||
                               (b.Equals(ss.Ctrl[0, 0]) && a.Equals(ss.Ctrl[1, 0])) ||
                               (a.Equals(ss.Ctrl[0, 1]) && b.Equals(ss.Ctrl[1, 1])) ||
                               (b.Equals(ss.Ctrl[0, 1]) && a.Equals(ss.Ctrl[1, 1]))) {
                                SetFace(shs, RemapEntity(e.H, RemapLineToFace));
                                break;
                            }
                        }
                    }
                }
            } else if(IsLinkedMesh) {
                ThisMesh = LinkedMesh(sk);
            } else if(Type == GroupType.Lathe && haveSrc) {
                Group src = sk.GetGroup(OpA);
                Vector pt = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axis = sk.GetEntity(PredefEntityB).VectorGetNum().WithMagnitude(1);
                foreach(SBezierLoopSet sbls in src.BezierLoops.L) ThisShell.MakeFromRevolutionOf(sbls, pt, axis, Color);
            } else if(Type == GroupType.Revolve && haveSrc) {
                Group src = sk.GetGroup(OpA);
                double anglef = sk.GetParam(Param(3)).Value * 4, angles = 0;
                if(Subtype != GroupSubtype.OneSided) { anglef *= 0.5; angles = -anglef; }
                Vector pt = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axis = sk.GetEntity(PredefEntityB).VectorGetNum().WithMagnitude(1);
                foreach(SBezierLoopSet sbls in src.BezierLoops.L) {
                    if(Math.Abs(anglef - angles) < 2 * Math.PI)
                        ThisShell.MakeFromHelicalRevolutionOf(sbls, pt, axis, Color, angles, anglef, 0, 0,
                            RemapEntity(H_.NoEntity, RemapLatheStart), RemapEntity(H_.NoEntity, RemapLatheEnd));
                    else ThisShell.MakeFromRevolutionOf(sbls, pt, axis, Color);
                }
            } else if(Type == GroupType.Helix && sk.GetGroup(OpA).PolyErrorHow == PolyError.Good) {
                Group src = sk.GetGroup(OpA);
                double anglef = sk.GetParam(Param(3)).Value * 4, angles = 0;
                double distf = sk.GetParam(Param(7)).Value * 2, dists = 0;
                if(Subtype != GroupSubtype.OneSided) { anglef *= 0.5; angles = -anglef; distf *= 0.5; dists = -distf; }
                Vector pt = sk.GetEntity(PredefOrigin).PointGetNum();
                Vector axis = sk.GetEntity(PredefEntityB).VectorGetNum().WithMagnitude(1);
                foreach(SBezierLoopSet sbls in src.BezierLoops.L)
                    ThisShell.MakeFromHelicalRevolutionOf(sbls, pt, axis, Color, angles, anglef, dists, distf,
                        RemapEntity(H_.NoEntity, RemapLatheStart), RemapEntity(H_.NoEntity, RemapLatheEnd));
            }

            if(srcg.MeshCombine != CombineAs.Assemble) ThisShell.MergeCoincidentSurfaces();

            Group prevg = srcg.RunningMeshGroup(sk);
            SShell prevs = prevg?.RunningShell ?? new SShell();
            RunningShell = GenerateForBoolean(prevs, ThisShell, srcg.MeshCombine);
            if(srcg.MeshCombine != CombineAs.Assemble) RunningShell.MergeCoincidentSurfaces();
            BooleanFailed = RunningShell.BooleanFailed;
            // Triangle meshes (linked STL files) are assembled with the meshes before them.
            RunningMesh.MakeFromAssemblyOf(prevg?.RunningMesh ?? new SMesh(), ThisMesh);
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("shell generation failed: " + ex);
            BooleanFailed = true;
            Group prevg = srcg.RunningMeshGroup(sk);
            RunningShell = new SShell();
            if(prevg != null) RunningShell.MakeFromCopyOf(prevg.RunningShell);
            RunningMesh = new SMesh();
            RunningMesh.MakeFromAssemblyOf(prevg?.RunningMesh ?? new SMesh(), ThisMesh);
        }
        return BooleanFailed != prevBooleanFailed;
    }

    /// <summary>The triangles of the linked STL file, scaled, rotated and moved by the group, in its color.</summary>
    SMesh LinkedMesh(Sketch sk)
    {
        var m = new SMesh();
        SMesh src = LinkedMeshes.Read(ImpFile);
        if(src == null) return m;
        Vector t = sk.VectorFrom(Param(0), Param(1), Param(2));
        var q = new Quaternion(sk.GetParam(Param(3)).Value, sk.GetParam(Param(4)).Value,
                               sk.GetParam(Param(5)).Value, sk.GetParam(Param(6)).Value);
        if(q.Magnitude() < 1e-9) q = Quaternion.Identity;
        q = q.WithMagnitude(1);
        double s = Scale == 0 ? 1 : Scale;
        Vector P(Vector p) => q.Rotate(p.ScaledBy(s)).Plus(t);
        var meta = new STriMeta(0, Color);
        foreach(STriangle tr in src.L) m.AddTriangle(meta, P(tr.A), P(tr.B), P(tr.C));
        return m;
    }

    static void SetFace(ShellSurface shs, uint face) { shs.Face = face; shs.S.Face = face; }

    /// <summary>GenerateDisplayItems: the triangle mesh and the edges of the running shell.</summary>
    public void GenerateDisplayItems(Sketch sk)
    {
        if(DisplayMesh != null) return;
        Group pg = RunningMeshGroup(sk);
        if(pg != null && ThisShell.IsEmpty && ThisMesh.IsEmpty) {
            pg.GenerateDisplayItems(sk);
            DisplayMesh = pg.DisplayMesh;
            DisplayEdges = pg.DisplayEdges;
            return;
        }
        var m = new SMesh();
        var edges = new SEdgeList();
        try {
            RunningShell.TriangulateInto(m);
            RunningShell.MakeEdgesInto(edges);
        } catch(Exception ex) {
            System.Diagnostics.Debug.WriteLine("triangulation failed: " + ex);
        }
        foreach(STriangle t in RunningMesh.L) m.AddTriangle(t);
        DisplayMesh = m;
        DisplayEdges = edges;
    }

    public bool IsVisible(Sketch sk)
    {
        if(!Visible) return false;
        Group active = sk.GetGroupOrNull(sk.ActiveGroup);
        if(active != null && Order > active.Order) return false;
        return true;
    }
}
