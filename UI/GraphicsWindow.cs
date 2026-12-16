using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

public readonly record struct Selection(uint Entity, uint Constraint, bool Emphasized = false)
{
    public bool IsEmpty => Entity == 0 && Constraint == 0;
    public bool SameAs(Selection o) => Entity == o.Entity && Constraint == o.Constraint;
}

/// <summary>GraphicsWindow::GroupSelection: the selection sorted by kind.</summary>
public sealed class GroupedSelection
{
    public readonly List<uint> Point = new(), Entity = new(), AnyNormal = new(), Vector = new(),
        Face = new(), Constraint = new();
    public int Points, Entities, Workplanes, Faces, LineSegments, CirclesOrArcs, Arcs, Cubics,
        PeriodicCubics, AnyNormals, Vectors, Constraints, Stylables, ConstraintLabels, WithEndpoints, N;
}

public enum PendingOp
{
    None, Command, DraggingPoints, DraggingNewPoint, DraggingNewLinePoint, DraggingNewCubicPoint,
    DraggingNewArcPoint, DraggingConstraint, DraggingRadius, DraggingNormal, DraggingNewRadius,
    DraggingMarquee,
}

public enum ShowConstraintMode { ShowAll, ShowDim, NoShow }
public enum DrawOccludedAs { Invisible, Stippled, Visible }
public enum DrawAs { Default, Overlay, Hidden, Hovered, Selected }
public enum Unit { Mm, Meters, Inches, FeetInches }

/// <summary>
/// The main graphics window of src/graphicswin.cpp, src/draw.cpp and src/mouse.cpp: the view,
/// what is shown, the selection, and the operation in progress. The Avalonia control that shows it
/// is <see cref="GraphicsView"/>.
/// </summary>
public sealed partial class GraphicsWindow
{
    static Sketch SK => SS.SK;

    public readonly Camera Cam = new();

    // What is shown (the toolbar of the text window).
    public bool ShowWorkplanes, ShowNormals = true, ShowPoints = true, ShowConstruction = true;
    public ShowConstraintMode ShowConstraints = ShowConstraintMode.ShowAll;
    public bool ShowShaded = true, ShowEdges = true, ShowOutlines, ShowMesh;
    /// <summary>Whether faces can be hovered and selected: kept apart for sketch groups (off by
    /// default, so the sketch is easy to pick) and for groups that make solids (on), as
    /// showFacesDrawing and showFacesNonDrawing of the original.</summary>
    public bool ShowFacesDrawing, ShowFacesNonDrawing = true;
    public bool ShowFaces
    {
        get => ActiveGroupIsDrawing ? ShowFacesDrawing : ShowFacesNonDrawing;
        set { if(ActiveGroupIsDrawing) ShowFacesDrawing = value; else ShowFacesNonDrawing = value; }
    }
    bool ActiveGroupIsDrawing => SK?.GetGroupOrNull(SK.ActiveGroup)?.Type is GroupType.DrawingWorkplane or GroupType.Drawing3d;
    public DrawOccludedAs DrawOccludedAs = DrawOccludedAs.Invisible;
    public bool ShowSnapGrid, DimSolidModel = true, ShowToolbar = true, ShowTextWindow = true;
    public bool ShowDof;

    public readonly List<Selection> SelectionList = new();
    public Selection Hover;
    readonly List<(Selection sel, double distance, int zIndex, double depth)> _hoverList = new();
    public GroupedSelection Gs = new();
    bool _hoverWasSelectedOnMousedown;

    public sealed class PendingState
    {
        public PendingOp Operation;
        public Command Command;
        public uint Point, Circle, Normal, Constraint, Request;
        public readonly List<uint> Points = new();
        public readonly List<uint> Requests = new();
        public string Description;
        public bool HasSuggestion;
        public ConstraintType Suggestion;
    }
    public PendingState Pending = new();

    // The state at the last mouse down, as orig in GraphicsWindow.
    Point2d _origMouse, _origMouseOnButtonDown;
    bool _origMouseDown, _origStartedMoving;
    Vector _origMarqueePoint;
    public Command ToolbarHovered;
    public bool ExtraLineDraw;
    public Vector ExtraLineA, ExtraLineB;
    public uint ConstraintBeingEdited;

    /// <summary>Set by the view: repaint, and rebuild the 3d scene when the model changed.</summary>
    public Action<bool> InvalidateFn;
    public void Invalidate(bool modelChanged = false) => InvalidateFn?.Invoke(modelChanged);

    // ---- workplanes ------------------------------------------------------------------------------
    public uint ActiveWorkplane()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        return g?.ActiveWorkplane ?? H_.FreeIn3d;
    }
    public bool LockedInWorkplane() => ActiveWorkplane() != H_.FreeIn3d && SK.EntityExists(ActiveWorkplane());

    public void SetWorkplaneFreeIn3d()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g != null) g.ActiveWorkplane = H_.FreeIn3d;
    }

    /// <summary>EnsureValidActives: an active group that exists, and a workplane that exists.</summary>
    public void EnsureValidActives()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g == null || g.H == H_.ReferencesGroup) {
            SK.RegenerateGroupOrder();
            Group pick = null;
            foreach(Group gi in SK.GroupsInOrder) if(gi.H != H_.ReferencesGroup) { pick = gi; break; }
            if(pick == null) {
                // A file with only the references: add a sketch, as a new file has.
                pick = new Group {
                    H = SK.NextHandle(SK.Groups, x => x.H), Type = GroupType.Drawing3d, Order = 1,
                    Name = I18n.C("group-name", "sketch-in-3d"),
                };
                SK.Groups.Add(pick);
            }
            SK.ActiveGroup = pick.H;
            SS.GenerateAll(Sketch.Gen.All);
            g = pick;
        }
        if(!SK.EntityExists(g.ActiveWorkplane)) g.ActiveWorkplane = H_.FreeIn3d;
    }

    // ---- entity and constraint visibility -----------------------------------------------------
    public bool EntityIsVisible(Entity e)
    {
        Group g = SK.GetGroupOrNull(e.Group);
        if(g == null) return false;
        if(g.H == H_.ReferencesGroup && e.IsNormal) return true;
        if(!g.IsVisible(SK)) return false;
        if(e.IsPoint && !ShowPoints) return false;
        if(e.IsNormal && !ShowNormals) return false;
        if(e.Construction && !ShowConstruction) return false;
        if(!ShowWorkplanes && e.IsWorkplane && !H_.IsFromRequest(e.H) && g.H != SK.ActiveGroup) return false;
        if(e.Style != 0 && !SK.GetStyle(e.Style).Visible) return false;
        if(e.ForceHidden) return false;
        return true;
    }

    public bool ConstraintIsVisible(Constraint c)
    {
        if(ShowConstraints == ShowConstraintMode.NoShow) return false;
        bool isDim = c.Type is ConstraintType.Angle or ConstraintType.Diameter or ConstraintType.PtPtDistance
            or ConstraintType.PtFaceDistance or ConstraintType.PtLineDistance or ConstraintType.PtPlaneDistance;
        if(ShowConstraints == ShowConstraintMode.ShowAll || isDim) {
            Group g = SK.GetGroupOrNull(c.Group);
            if(g == null || !g.Visible) return false;
            bool stylable = c.Type is ConstraintType.Comment or ConstraintType.Relation;
            if(g.H != SK.ActiveGroup && !(stylable && c.DispStyle != 0)) return false;
            if(c.DispStyle != 0 && !SK.GetStyle(c.DispStyle).Visible) return false;
            return true;
        }
        return false;
    }

    // ---- view ------------------------------------------------------------------------------------
    public void NormalizeProjectionVectors()
    {
        if(Cam.ProjRight.Magnitude() < Eps.Length) Cam.ProjRight = Vector.UnitX;
        Vector norm = Cam.ProjRight.Cross(Cam.ProjUp);
        if(norm.Magnitude() < Eps.Length) norm = Cam.ProjRight.Normal(0);
        Cam.ProjUp = norm.Cross(Cam.ProjRight).WithMagnitude(1);
        Cam.ProjRight = Cam.ProjRight.WithMagnitude(1);
    }

    public void ZoomToMouse(double zoomMultiplier, Point2d mouse)
    {
        double offsetRight = Cam.Offset.Dot(Cam.ProjRight), offsetUp = Cam.Offset.Dot(Cam.ProjUp);
        double rightf = mouse.X / Cam.Scale - offsetRight, upf = mouse.Y / Cam.Scale - offsetUp;
        Cam.Scale *= Math.Exp(0.1823216 * zoomMultiplier);
        double rightl = mouse.X / Cam.Scale - offsetRight, upl = mouse.Y / Cam.Scale - offsetUp;
        Cam.Offset = Cam.Offset.Plus(Cam.ProjRight.ScaledBy(rightl - rightf)).Plus(Cam.ProjUp.ScaledBy(upl - upf));
        Invalidate();
    }

    /// <summary>ZoomToFit: everything (or the selection) inside the window.</summary>
    public void ZoomToFit(bool includingInvisibles = false, bool useSelection = false)
    {
        var pts = new List<Vector>();
        foreach(Entity e in SK.Entities) {
            if(!includingInvisibles && !EntityIsVisible(e)) continue;
            if(useSelection && !SelectionList.Any(s => s.Entity == e.H)) continue;
            if(e.IsPoint) {
                try { pts.Add(e.PointGetNum()); } catch { }
            } else if(e.Type is EntityType.LineSegment or EntityType.Circle or EntityType.ArcOfCircle
                      or EntityType.Cubic or EntityType.CubicPeriodic or EntityType.TtfText) {
                try { foreach(SEdge ed in e.GetOrGenerateEdges().L) { pts.Add(ed.A); pts.Add(ed.B); } } catch { }
            }
        }
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g?.DisplayMesh != null) foreach(var t in g.DisplayMesh.L) { pts.Add(t.A); pts.Add(t.B); pts.Add(t.C); }
        if(pts.Count == 0) { if(!useSelection) { Cam.Offset = Vector.Zero; Cam.Scale = 5; } Invalidate(); return; }

        double xmin = double.MaxValue, xmax = double.MinValue, ymin = double.MaxValue, ymax = double.MinValue;
        Vector c = Vector.Zero;
        foreach(Vector p in pts) {
            double x = p.Dot(Cam.ProjRight), y = p.Dot(Cam.ProjUp);
            xmin = Math.Min(xmin, x); xmax = Math.Max(xmax, x);
            ymin = Math.Min(ymin, y); ymax = Math.Max(ymax, y);
        }
        // Center the bounding box, keeping the component along the normal.
        Vector n = Cam.Normal;
        double nOff = Cam.Offset.Dot(n);
        Cam.Offset = Cam.ProjRight.ScaledBy(-(xmin + xmax) / 2).Plus(Cam.ProjUp.ScaledBy(-(ymin + ymax) / 2))
            .Plus(n.ScaledBy(nOff));
        double dx = xmax - xmin, dy = ymax - ymin;
        double sx = dx > Eps.Length ? Cam.Width / dx : 1e6, sy = dy > Eps.Length ? Cam.Height / dy : 1e6;
        double scale = Math.Min(sx, sy) * 0.9;
        if(scale > 1e5) scale = 5;
        Cam.Scale = Math.Min(Math.Max(scale, 0.001), 1000);
        Invalidate();
    }

    /// <summary>AnimateOntoWorkplane: look straight at the active workplane.</summary>
    public void AnimateOntoWorkplane()
    {
        if(!LockedInWorkplane()) return;
        Entity w = SK.GetEntity(ActiveWorkplane());
        Quaternion q = w.NormalEntity.NormalGetNum();
        Cam.ProjRight = q.RotationU();
        Cam.ProjUp = q.RotationV();
        Cam.Offset = w.WorkplaneGetOffset().ScaledBy(-1);
        NormalizeProjectionVectors();
        Invalidate();
    }

    public void NearestOrtho()
    {
        Vector ou = Cam.ProjRight.ClosestOrtho();
        Vector ov = Cam.ProjUp.Minus(ou.ScaledBy(Cam.ProjUp.Dot(ou))).ClosestOrtho();
        Cam.ProjRight = ou; Cam.ProjUp = ov;
        NormalizeProjectionVectors();
        Invalidate();
    }

    public void NearestIso()
    {
        // The isometric view nearest to the current one, as MenuView NEAREST_ISO.
        Vector n = Cam.Normal;
        Vector best = default; double bestDot = double.MinValue;
        for(int i = 0; i < 8; i++) {
            var d = new Vector((i & 1) != 0 ? 1 : -1, (i & 2) != 0 ? 1 : -1, (i & 4) != 0 ? 1 : -1).WithMagnitude(1);
            if(d.Dot(n) > bestDot) { bestDot = d.Dot(n); best = d; }
        }
        // The up axis is the coordinate axis that is most up now.
        Vector[] axes = { Vector.UnitX, Vector.UnitY, Vector.UnitZ };
        Vector up = axes[0]; double bu = double.MinValue;
        foreach(Vector a in axes) foreach(int sg in new[] { 1, -1 }) {
            Vector aa = a.ScaledBy(sg);
            if(aa.Dot(Cam.ProjUp) > bu) { bu = aa.Dot(Cam.ProjUp); up = aa; }
        }
        Vector u = up.Minus(best.ScaledBy(up.Dot(best))).WithMagnitude(1);
        Cam.ProjUp = u;
        Cam.ProjRight = u.Cross(best).WithMagnitude(1);
        NormalizeProjectionVectors();
        Invalidate();
    }

    // ---- selection -------------------------------------------------------------------------------
    public bool IsSelected(Selection s) => SelectionList.Any(x => x.SameAs(s));
    public bool IsSelectedEntity(uint he) => SelectionList.Any(x => x.Entity == he);

    public void MakeSelected(Selection s)
    {
        if(s.IsEmpty || IsSelected(s)) return;
        SelectionList.Add(s with { Emphasized = false });
    }
    public void MakeSelected(uint he) => MakeSelected(new Selection(he, 0));
    public void MakeSelectedConstraint(uint hc) => MakeSelected(new Selection(0, hc));

    public void MakeUnselected(Selection s, bool coincidentPointTrick)
    {
        if(s.IsEmpty) return;
        // If two points are coincident, the user may want the other one, which is under it.
        if(coincidentPointTrick && s.Entity != 0 && SK.GetEntityOrNull(s.Entity) is Entity e && e.IsPoint) {
            Vector ep = e.PointGetNum();
            SelectionList.RemoveAll(x => x.Entity != 0 && SK.GetEntityOrNull(x.Entity) is Entity se && se.IsPoint &&
                                         ep.Equals(se.PointGetNum()));
        }
        SelectionList.RemoveAll(x => x.SameAs(s));
    }

    public void ClearSelection()
    {
        SelectionList.Clear();
        SS.ScheduleShowTW();
        Invalidate();
    }

    public void ClearNonexistentSelectionItems()
    {
        SelectionList.RemoveAll(s => (s.Entity != 0 && !SK.EntityExists(s.Entity)) ||
                                     (s.Constraint != 0 && SK.GetConstraintOrNull(s.Constraint) == null));
        if(Hover.Entity != 0 && !SK.EntityExists(Hover.Entity)) Hover = default;
        if(Hover.Constraint != 0 && SK.GetConstraintOrNull(Hover.Constraint) == null) Hover = default;
    }

    public void GroupSelection()
    {
        var gs = new GroupedSelection();
        foreach(Selection s in SelectionList) {
            if(s.Entity != 0) {
                Entity e = SK.GetEntityOrNull(s.Entity);
                if(e == null) continue;
                gs.N++;
                if(e.IsStylable) gs.Stylables++;
                if(e.IsPoint) { gs.Points++; gs.Point.Add(s.Entity); }
                else { gs.Entities++; gs.Entity.Add(s.Entity); }
                if(e.IsNormal) { gs.AnyNormals++; gs.AnyNormal.Add(s.Entity); }
                else if(e.IsWorkplane) { gs.AnyNormals++; gs.AnyNormal.Add(e.Normal); }
                if(e.HasVector) { gs.Vectors++; gs.Vector.Add(s.Entity); }
                if(e.IsFace) { gs.Faces++; gs.Face.Add(s.Entity); }
                if(e.HasEndpoints) gs.WithEndpoints++;
                switch(e.Type) {
                    case EntityType.Workplane: gs.Workplanes++; break;
                    case EntityType.LineSegment: gs.LineSegments++; break;
                    case EntityType.Cubic: gs.Cubics++; break;
                    case EntityType.CubicPeriodic: gs.PeriodicCubics++; break;
                    case EntityType.ArcOfCircle: gs.CirclesOrArcs++; gs.Arcs++; break;
                    case EntityType.Circle: gs.CirclesOrArcs++; break;
                }
            }
            if(s.Constraint != 0) {
                Constraint c = SK.GetConstraintOrNull(s.Constraint);
                if(c == null) continue;
                gs.Constraints++;
                gs.Constraint.Add(s.Constraint);
                if(c.Type is ConstraintType.Comment or ConstraintType.Relation) gs.Stylables++;
                if(c.HasLabel) gs.ConstraintLabels++;
            }
        }
        Gs = gs;
    }

    Selection ChooseFromHover(bool toDrag)
    {
        Selection sel = default;
        if(_hoverList.Count == 0) return sel;
        Group active = SK.GetGroupOrNull(SK.ActiveGroup);
        int bestOrder = -1, bestZ = 0;
        double bestDepth = double.MaxValue;
        foreach(var hov in _hoverList) {
            uint hg = 0;
            if(hov.sel.Entity != 0) {
                Entity e = SK.GetEntityOrNull(hov.sel.Entity);
                if(e == null) continue;
                if(toDrag && !CanBeDragged(e)) continue;
                hg = e.Group;
            } else if(hov.sel.Constraint != 0) {
                hg = SK.GetConstraintOrNull(hov.sel.Constraint)?.Group ?? 0;
            }
            Group g = SK.GetGroupOrNull(hg);
            if(g == null || active == null) continue;
            if(g.Order > active.Order) continue;
            if(bestOrder != -1 && (bestOrder > g.Order || bestZ > hov.zIndex)) continue;
            if(hov.depth > bestDepth && bestOrder == g.Order && bestZ == hov.zIndex) continue;
            bestOrder = g.Order; bestZ = hov.zIndex; bestDepth = hov.depth;
            sel = hov.sel;
        }
        return sel;
    }

    /// <summary>Entity::CanBeDragged: points whose parameters are all from this group, and not references.</summary>
    public static bool CanBeDragged(Entity e)
    {
        if(e.IsPoint) {
            if(e.Type is EntityType.PointNTrans or EntityType.PointNRotTrans or EntityType.PointNRotAa
                or EntityType.PointNRotAxisTrans) return true;
            if(e.Type == EntityType.PointNCopy) return false;
            if(H_.IsFromRequest(e.H) && H_.IsFromReferences(H_.EntityRequest(e.H))) return false;
            return true;
        }
        return true;
    }

    public void HitTestMakeSelection(Point2d mp)
    {
        _hoverList.Clear();
        var canvas = new PickCanvas { Camera = Cam, Point = mp, SelRadius = 10 };
        SMesh occluder = OccludingMesh();

        foreach(Entity e in SK.Entities) {
            if(!EntityIsVisible(e)) continue;
            if(H_.IsFromRequest(e.H) && Pending.Requests.Contains(H_.EntityRequest(e.H))) {
                // The one exception: the first point of a cubic being drawn, to close it.
                if(!e.IsPoint) continue;
                Request r = SK.GetRequestOrNull(H_.EntityRequest(e.H));
                if(r == null || r.Type != RequestType.Cubic || r.ExtraPoints < 2) continue;
                if(e.H != H_.RequestEntity(r.H, 1)) continue;
            }
            Entity ee = e;
            if(!canvas.Pick(() => DrawEntity(ee, DrawAs.Default, canvas))) continue;
            // What the solid hides where it was hit is not drawn, so it can't be picked either.
            if(occluder != null && IsOccluded(occluder, canvas.MinAt, canvas.MinAtDepth)) continue;
            _hoverList.Add((new Selection(e.H, 0), canvas.MinDistance, canvas.MaxZIndex, canvas.MinDepth));
        }
        if(Pending.Operation == PendingOp.None) {
            foreach(Constraint c in SK.Constraints) {
                Constraint cc = c;
                if(canvas.Pick(() => DrawConstraint(cc, DrawAs.Default, canvas, out _, null)))
                    _hoverList.Add((new Selection(0, c.H), canvas.MinDistance, canvas.MaxZIndex, canvas.MinDepth));
            }
        }
        _hoverList.Sort((a, b) => a.zIndex == b.zIndex ? a.distance.CompareTo(b.distance) : b.zIndex.CompareTo(a.zIndex));
        Selection sel = ChooseFromHover(false);

        if(Pending.Operation == PendingOp.None && sel.IsEmpty && ShowShaded && ShowFaces) {
            Group g = SK.GetGroupOrNull(SK.ActiveGroup);
            if(g?.DisplayMesh != null && !g.DisplayMesh.IsEmpty) {
                try {
                    uint v = g.DisplayMesh.FirstIntersectionWith(Cam.UnProjectPoint(mp), Cam.Normal);
                    if(v != 0 && SK.EntityExists(v)) sel = new Selection(v, 0);
                } catch { }
            }
        }

        if(!sel.SameAs(Hover)) {
            Hover = sel;
            Invalidate(faceHighlightChanged(sel));
        }
    }

    /// <summary>The solid that hides what is behind it: the shaded mesh of the active group,
    /// unless occluded lines are drawn.</summary>
    SMesh OccludingMesh()
    {
        if(!ShowShaded || DrawOccludedAs == DrawOccludedAs.Visible) return null;
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g == null) return null;
        try { g.GenerateDisplayItems(SK); } catch(Exception) { return null; }
        return g.DisplayMesh is { IsEmpty: false } m ? m : null;
    }

    /// <summary>Whether the surface of the mesh is in front of the point at <paramref name="at"/>
    /// (on the screen) and <paramref name="depth"/> (toward the viewer, in pixels). Points on the
    /// surface itself, such as the edges of a face, are not hidden: the tolerance allows for the
    /// chord tolerance of curved surfaces.</summary>
    bool IsOccluded(SMesh mesh, Point2d at, double depth)
    {
        Vector o = Cam.UnProjectPoint(at), n = Cam.Normal;
        double tol = Math.Max(2, 2 * Tolerances.ChordTolMm * Cam.Scale);
        foreach(STriangle t in mesh.L) {
            // Where the ray through the point along the view direction meets the triangle.
            Vector e1 = t.B.Minus(t.A), e2 = t.C.Minus(t.A), pv = n.Cross(e2);
            double det = e1.Dot(pv);
            if(Math.Abs(det) < 1e-12) continue;
            Vector tv = o.Minus(t.A);
            double u = tv.Dot(pv) / det;
            if(u < -1e-9 || u > 1 + 1e-9) continue;
            Vector qv = tv.Cross(e1);
            double v = n.Dot(qv) / det;
            if(v < -1e-9 || u + v > 1 + 1e-9) continue;
            double s = e2.Dot(qv) / det;
            if(Cam.Depth(o.Plus(n.ScaledBy(s))) > depth + tol) return true;
        }
        return false;
    }

    bool _lastHoverWasFace;
    bool faceHighlightChanged(Selection sel)
    {
        bool isFace = sel.Entity != 0 && SK.GetEntityOrNull(sel.Entity)?.IsFace == true;
        bool changed = isFace || _lastHoverWasFace;
        _lastHoverWasFace = isFace;
        return changed;
    }

    public void SelectByMarquee()
    {
        Point2d a = Cam.ProjectPoint(_origMarqueePoint), b = _origMouse;
        double xmin = Math.Min(a.X, b.X), xmax = Math.Max(a.X, b.X), ymin = Math.Min(a.Y, b.Y), ymax = Math.Max(a.Y, b.Y);
        bool In(Point2d p) => p.X >= xmin && p.X <= xmax && p.Y >= ymin && p.Y <= ymax;
        foreach(Entity e in SK.Entities) {
            if(e.Group != SK.ActiveGroup) continue;
            if(e.IsFace || e.IsDistance) continue;
            if(!EntityIsVisible(e)) continue;
            var pts = new List<Point2d>();
            if(e.IsPoint) pts.Add(Cam.ProjectPoint(e.PointGetNum()));
            else if(e.IsNormal || e.IsWorkplane) continue;
            else {
                try { foreach(SEdge ed in e.GetOrGenerateEdges().L) { pts.Add(Cam.ProjectPoint(ed.A)); pts.Add(Cam.ProjectPoint(ed.B)); } }
                catch { continue; }
            }
            if(pts.Count == 0) continue;
            bool hit = pts.Any(In);
            if(!hit && pts.Count >= 2) {
                // A segment that crosses the box.
                for(int i = 0; i + 1 < pts.Count && !hit; i += 2) hit = SegmentCrossesBox(pts[i], pts[i + 1], xmin, xmax, ymin, ymax);
            }
            if(hit) MakeSelected(e.H);
        }
    }

    static bool SegmentCrossesBox(Point2d p0, Point2d p1, double xmin, double xmax, double ymin, double ymax)
    {
        double t0 = 0, t1 = 1, dx = p1.X - p0.X, dy = p1.Y - p0.Y;
        bool Clip(double p, double q)
        {
            if(Math.Abs(p) < 1e-12) return q >= 0;
            double r = q / p;
            if(p < 0) { if(r > t1) return false; if(r > t0) t0 = r; }
            else { if(r < t0) return false; if(r < t1) t1 = r; }
            return true;
        }
        return Clip(-dx, p0.X - xmin) && Clip(dx, xmax - p0.X) && Clip(-dy, p0.Y - ymin) && Clip(dy, ymax - p0.Y);
    }

    public void SelectAll()
    {
        ClearSelection();
        foreach(Entity e in SK.Entities) {
            if(e.Group != SK.ActiveGroup) continue;
            if(e.IsFace || e.IsDistance) continue;
            if(!EntityIsVisible(e)) continue;
            MakeSelected(e.H);
        }
    }

    /// <summary>MenuEdit SELECT_CHAIN: the edges connected end to end with the selected ones.</summary>
    public void SelectChain()
    {
        var candidates = SK.Entities.Where(e => e.Group == SK.ActiveGroup && e.HasEndpoints && EntityIsVisible(e)).ToList();
        int newlySelected;
        do {
            newlySelected = 0;
            foreach(Entity e in candidates) {
                if(IsSelectedEntity(e.H)) continue;
                Vector st = e.EndpointStart(), fi = e.EndpointFinish();
                foreach(Selection s in SelectionList.ToList()) {
                    Entity se = SK.GetEntityOrNull(s.Entity);
                    if(se == null || !se.HasEndpoints) continue;
                    Vector sst = se.EndpointStart(), sfi = se.EndpointFinish();
                    if(st.Equals(sst) || st.Equals(sfi) || fi.Equals(sst) || fi.Equals(sfi)) {
                        MakeSelected(e.H); newlySelected++; break;
                    }
                }
            }
        } while(newlySelected > 0);
    }

    // ---- operations ------------------------------------------------------------------------------
    public void ClearPending()
    {
        Pending = new PendingState();
        SS.ScheduleShowTW();
    }

    /// <summary>ClearSuper: stop what's in progress, and clear the selection.</summary>
    public void ClearSuper()
    {
        ClearPending();
        ClearSelection();
        Hover = default;
        EnsureValidActives();
    }

    /// <summary>The parameters being dragged, so the solver moves them as little as possible.</summary>
    public Sketch.Dragged DraggedNow()
    {
        var d = new Sketch.Dragged();
        d.Points.AddRange(Pending.Points);
        if(Pending.Point != 0) d.Points.Add(Pending.Point);
        d.Circle = Pending.Circle;
        d.Normal = Pending.Normal;
        return d;
    }

    public void DeleteSelection()
    {
        GroupSelection();
        if(SelectionList.Count == 0) return;
        SS.UndoRemember();
        int deleted = 0;
        foreach(Selection s in SelectionList.ToList()) {
            if(s.Constraint != 0) {
                deleted += SK.Constraints.RemoveAll(c => c.H == s.Constraint);
            } else if(s.Entity != 0 && H_.IsFromRequest(s.Entity)) {
                uint hr = H_.EntityRequest(s.Entity);
                if(H_.IsFromReferences(hr)) continue;
                Request r = SK.GetRequestOrNull(hr);
                if(r == null) continue;
                // Deleting the point of a request deletes the whole request, as in the original.
                SK.Requests.Remove(r);
                SK.Constraints.RemoveAll(c => c.Type == ConstraintType.WhereDragged && H_.EntityRequest(c.PtA) == hr);
                deleted++;
            }
        }
        ClearSelection();
        Hover = default;
        if(deleted == 0) { SS.Message(I18n.T("Nothing to delete.")); return; }
        // Everything that depended on what was deleted is pruned when regenerating.
        SK.MarkGroupDirty(SK.ActiveGroup);
        foreach(Group g in SK.Groups) g.Clean = false;
        SS.GenerateAll(Sketch.Gen.All);
    }

    public void ToggleConstruction()
    {
        GroupSelection();
        bool any = false;
        foreach(uint he in Gs.Entity.Concat(Gs.Point)) {
            if(!H_.IsFromRequest(he)) continue;
            Request r = SK.GetRequestOrNull(H_.EntityRequest(he));
            if(r == null || H_.IsFromReferences(r.H)) continue;
            if(r.Group != SK.ActiveGroup) continue;
            if(!any) SS.UndoRemember();
            any = true;
            r.Construction = !r.Construction;
            SK.MarkGroupDirty(r.Group);
        }
        if(!any) SS.Message(I18n.T("No entities are selected. Select entities before trying to toggle their construction state."));
        ClearSelection();
        SS.GenerateAll();
    }

    /// <summary>AddRequest: a new request in the active group, its entities generated right away.</summary>
    public uint AddRequest(RequestType type, bool rememberForUndo = true)
    {
        if(rememberForUndo) SS.UndoRemember();
        Group g = SK.GetGroup(SK.ActiveGroup);
        var r = new Request {
            H = Math.Max(SK.NextHandle(SK.Requests, x => x.H), 4), Group = g.H, Type = type,
            Workplane = ActiveWorkplane(),
            Construction = !(g.Type is GroupType.Drawing3d or GroupType.DrawingWorkplane || type == RequestType.DatumPoint),
        };
        SK.Requests.Add(r);
        r.Generate(SK);
        SK.MarkGroupDirty(r.Group);
        return r.H;
    }

    Entity E(uint h) => SK.GetEntity(h);

    public uint AddConstraint(Constraint c, bool rememberForUndo = true)
    {
        if(rememberForUndo) SS.UndoRemember();
        c.H = SK.NextHandle(SK.Constraints, x => x.H);
        SK.Constraints.Add(c);
        c.Generate(SK);
        SK.MarkGroupDirty(c.Group);
        SK.GetGroupOrNull(c.Group)!.DofCheckOk = false;
        return c.H;
    }

    public uint Constrain(ConstraintType type, uint ptA, uint ptB, uint entityA, uint entityB = 0,
                          bool other = false, bool other2 = false) =>
        AddConstraint(new Constraint {
            Group = SK.ActiveGroup, Workplane = ActiveWorkplane(), Type = type, PtA = ptA, PtB = ptB,
            EntityA = entityA, EntityB = entityB, Other = other, Other2 = other2,
        }, false);

    public uint ConstrainCoincident(uint ptA, uint ptB) => Constrain(ConstraintType.PointsCoincident, ptA, ptB, 0);

    /// <summary>SuggestLineConstraint: horizontal or vertical, when a line being drawn is nearly so.</summary>
    bool SuggestLineConstraint(uint hr, out ConstraintType type)
    {
        type = ConstraintType.Horizontal;
        if(!LockedInWorkplane()) return false;
        Entity a = SK.GetEntityOrNull(H_.RequestEntity(hr, 1)), b = SK.GetEntityOrNull(H_.RequestEntity(hr, 2));
        if(a == null || b == null) return false;
        a.PointGetExprsInWorkplane(ActiveWorkplane(), out var au, out var av);
        b.PointGetExprsInWorkplane(ActiveWorkplane(), out var bu, out var bv);
        double du = au.Minus(bu).Eval(), dv = av.Minus(bv).Eval();
        const double tol = 0.02;
        if(Math.Abs(dv) > Eps.Length && Math.Abs(du / dv) < tol) type = ConstraintType.Vertical;
        else if(Math.Abs(du) > Eps.Length && Math.Abs(dv / du) < tol) type = ConstraintType.Horizontal;
        else return false;
        return true;
    }

    Vector SnapToEntityByScreenPoint(Point2d pp, uint he)
    {
        Entity e = E(he);
        if(e.IsPoint) return e.PointGetNum();
        double minD = -1, k = 0;
        SEdge edge = null;
        foreach(SEdge ed in e.GetOrGenerateEdges().L) {
            Point2d p0 = Cam.ProjectPoint(ed.A), p1 = Cam.ProjectPoint(ed.B);
            Point2d dir = p1.Minus(p0);
            double d = pp.DistanceToLine(p0, dir, true);
            if(minD > 0 && d > minD) continue;
            minD = d;
            k = pp.Minus(p0).Dot(dir) / dir.Dot(dir);
            edge = ed;
        }
        if(edge == null) return Cam.UnProjectPoint(pp);
        return edge.A.Plus(edge.B.Minus(edge.A).ScaledBy(k));
    }

    bool ConstrainPointByHovered(uint pt, Point2d? projected)
    {
        if(Hover.Entity == 0) return false;
        Entity point = E(pt);
        Entity e = SK.GetEntityOrNull(Hover.Entity);
        if(e == null) return false;
        if(e.IsPoint) {
            point.PointForceTo(e.PointGetNum());
            ConstrainCoincident(e.H, pt);
            return true;
        }
        if(e.IsCircle) {
            if(projected != null) point.PointForceTo(SnapToEntityByScreenPoint(projected.Value, e.H));
            Constrain(ConstraintType.PtOnCircle, pt, 0, e.H);
            return true;
        }
        if(e.Type == EntityType.LineSegment) {
            if(projected != null) point.PointForceTo(SnapToEntityByScreenPoint(projected.Value, e.H));
            Constrain(ConstraintType.PtOnLine, pt, 0, e.H);
            return true;
        }
        return false;
    }
}
