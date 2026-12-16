using SolveSpace.Geometry;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

// The mouse, as src/mouse.cpp handles it. Coordinates are pixels from the center of the view, y up.
public sealed partial class GraphicsWindow
{
    Point2d _currentMouse;
    public Point2d CurrentMousePosition => _currentMouse;
    public Vector OrigMarqueePoint => _origMarqueePoint;
    public Point2d OrigMouse => _origMouse;

    void UpdateDraggedNum(ref Vector pos, double mx, double my)
    {
        pos = pos.Plus(Cam.ProjRight.ScaledBy((mx - _origMouse.X) / Cam.Scale));
        pos = pos.Plus(Cam.ProjUp.ScaledBy((my - _origMouse.Y) / Cam.Scale));
    }

    void UpdateDraggedPoint(uint hp, double mx, double my)
    {
        Entity p = E(hp);
        Vector pos = p.PointGetNum();
        UpdateDraggedNum(ref pos, mx, my);
        p.PointForceTo(pos);
        SS.ScheduleShowTW();
    }

    void AddPointToDraggedList(uint hp)
    {
        Entity p = E(hp);
        foreach(uint hee in Pending.Points) {
            if(hee == hp) return;
            Entity pe = E(hee);
            if(pe.Type == p.Type && pe.Type != EntityType.PointIn2d && pe.Type != EntityType.PointIn3d &&
               pe.Group == p.Group) return;
        }
        Pending.Points.Add(hp);
    }

    void StartDraggingByEntity(uint he)
    {
        Entity e = E(he);
        if(e.IsPoint) {
            AddPointToDraggedList(e.H);
        } else if(e.Type is EntityType.LineSegment or EntityType.ArcOfCircle or EntityType.Cubic
                  or EntityType.CubicPeriodic or EntityType.Circle or EntityType.TtfText or EntityType.Image) {
            Request.GetEntityInfo(e.Type, e.ExtraPoints, out int pts, out _, out _);
            for(int i = 0; i < pts; i++) AddPointToDraggedList(e.Point[i]);
        } else if(e.Type is EntityType.FaceNormalPt or EntityType.FaceNTrans or EntityType.FaceNRotTrans) {
            Entity pt = SK.GetEntityOrNull(e.Point[0]);
            if(pt != null && CanBeDragged(pt)) AddPointToDraggedList(e.Point[0]);
        }
    }

    void StartDraggingBySelection()
    {
        foreach(Selection s in SelectionList) if(s.Entity != 0) StartDraggingByEntity(s.Entity);
        if(Hover.Entity != 0) {
            uint de = ChooseFromHover(true).Entity;
            if(de != 0) StartDraggingByEntity(de);
        }
    }

    public void MouseMoved(double x, double y, bool leftDown, bool middleDown, bool rightDown, bool shiftDown, bool ctrlDown)
    {
        ExtraLineDraw = false;
        if(!_origMouseDown) leftDown = false;

        if(rightDown) { middleDown = true; shiftDown = !shiftDown; }

        if(ShowToolbar && !middleDown) {
            if(ToolbarMouseMoved(x, y)) { if(!Hover.IsEmpty) { Hover = default; Invalidate(); } return; }
        }

        if(!leftDown && Pending.Operation is PendingOp.DraggingPoints or PendingOp.DraggingMarquee) {
            ClearPending();
            Invalidate();
        }

        var mp = new Point2d(x, y);
        _currentMouse = mp;

        if(rightDown && _origMouse.DistanceTo(mp) < 5 && !_origStartedMoving) return;
        _origStartedMoving = true;

        if(middleDown) {
            Hover = default;
            double dx = (x - _origMouse.X) / Cam.Scale, dy = (y - _origMouse.Y) / Cam.Scale;
            if(!(shiftDown || ctrlDown)) {
                double s = 0.3 * (Math.PI / 180) * Cam.Scale;
                Vector r0 = Cam.ProjRight, u0 = Cam.ProjUp;
                Cam.ProjRight = r0.RotatedAbout(u0, -s * dx);
                Cam.ProjUp = u0.RotatedAbout(r0, s * dy);
                NormalizeProjectionVectors();
            } else if(ctrlDown) {
                double theta = Math.Atan2(_origMouse.Y, _origMouse.X) - Math.Atan2(y, x);
                ExtraLineDraw = true;
                ExtraLineA = Cam.UnProjectPoint(new Point2d(0, 0));
                ExtraLineB = Cam.UnProjectPoint(mp);
                Vector normal = Cam.Normal;
                Cam.ProjRight = Cam.ProjRight.RotatedAbout(normal, theta);
                Cam.ProjUp = Cam.ProjUp.RotatedAbout(normal, theta);
                NormalizeProjectionVectors();
            } else {
                Cam.Offset = Cam.Offset.Plus(Cam.ProjRight.ScaledBy(dx)).Plus(Cam.ProjUp.ScaledBy(dy));
            }
            _origMouse = mp;
            Invalidate();
            return;
        }

        if(Pending.Operation == PendingOp.None) {
            double dm = _origMouse.DistanceTo(mp);
            if(leftDown && dm > 3) {
                Entity e = null;
                uint dragEntity = ChooseFromHover(true).Entity;
                if(dragEntity != 0) e = SK.GetEntityOrNull(dragEntity);
                if(e != null && e.Type != EntityType.Workplane) {
                    if(!_hoverWasSelectedOnMousedown) {
                        SelectionList.Clear();
                        MakeSelected(dragEntity);
                    }
                    if(e.Type == EntityType.Circle && SelectionList.Count <= 1) {
                        Pending.Circle = dragEntity;
                        Pending.Operation = PendingOp.DraggingRadius;
                    } else if(e.IsNormal) {
                        Pending.Normal = dragEntity;
                        Pending.Operation = PendingOp.DraggingNormal;
                    } else {
                        StartDraggingBySelection();
                        Hover = default;
                        Pending.Operation = PendingOp.DraggingPoints;
                    }
                } else if(Hover.Constraint != 0 && SK.GetConstraintOrNull(Hover.Constraint)?.HasLabel == true) {
                    SelectionList.Clear();
                    Pending.Constraint = Hover.Constraint;
                    Pending.Operation = PendingOp.DraggingConstraint;
                }
                if(Pending.Operation != PendingOp.None) {
                    SS.UndoRemember();
                } else if(Hover.Constraint == 0 && dm > 10) {
                    if(Hover.Entity != 0) { MakeUnselected(Hover, false); Hover = default; }
                    Pending.Operation = PendingOp.DraggingMarquee;
                    _origMarqueePoint = Cam.UnProjectPoint(_origMouseOnButtonDown);
                }
            } else if(!leftDown) {
                HitTestMakeSelection(mp);
            }
            return;
        }

        if(Pending.Operation == PendingOp.Command) {
            HitTestMakeSelection(mp);
            return;
        }

        if(Pending.Operation == PendingOp.DraggingPoints && ctrlDown) {
            ExtraLineA = Cam.UnProjectPoint(_origMouseOnButtonDown);
            ExtraLineB = Cam.UnProjectPoint(mp);
            ExtraLineDraw = true;
        }

        switch(Pending.Operation) {
            case PendingOp.DraggingConstraint: {
                Constraint c = SK.GetConstraintOrNull(Pending.Constraint);
                if(c != null) { Vector o = c.DispOffset; UpdateDraggedNum(ref o, x, y); c.DispOffset = o; }
                _origMouse = mp;
                Invalidate();
                return;
            }
            case PendingOp.DraggingNewLinePoint:
                Pending.HasSuggestion = !ctrlDown && SuggestLineConstraint(Pending.Request, out Pending.Suggestion);
                goto case PendingOp.DraggingNewPoint;
            case PendingOp.DraggingNewPoint:
                UpdateDraggedPoint(Pending.Point, x, y);
                HitTestMakeSelection(mp);
                MarkGroupDirtyByEntity(Pending.Point);
                _origMouse = mp;
                break;

            case PendingOp.DraggingPoints:
                if(shiftDown || ctrlDown) {
                    Quaternion qt;
                    if(ctrlDown) {
                        double d = mp.DistanceTo(_origMouseOnButtonDown);
                        if(d < 25) qt = Quaternion.Identity;
                        else {
                            double theta = Math.Atan2(_origMouse.Y - _origMouseOnButtonDown.Y, _origMouse.X - _origMouseOnButtonDown.X)
                                         - Math.Atan2(y - _origMouseOnButtonDown.Y, x - _origMouseOnButtonDown.X);
                            qt = Quaternion.From(Cam.Normal, -theta);
                        }
                    } else {
                        double dx = -(x - _origMouse.X), dy = -(y - _origMouse.Y), s = 0.3 * (Math.PI / 180);
                        qt = Quaternion.From(Cam.ProjUp, -s * dx).Times(Quaternion.From(Cam.ProjRight, s * dy));
                    }
                    foreach(uint he in Pending.Points) {
                        Entity e = E(he);
                        if(e.Type != EntityType.PointNRotTrans) {
                            if(ctrlDown) {
                                Vector p = e.PointGetNum().Minus(ExtraLineA);
                                e.PointForceTo(qt.Rotate(p).Plus(ExtraLineA));
                            } else UpdateDraggedPoint(he, x, y);
                        } else {
                            Quaternion q = e.PointGetQuaternion();
                            Vector p = e.PointGetNum();
                            e.PointForceQuaternionTo(qt.Times(q));
                            e.PointForceTo(p);
                        }
                        MarkGroupDirtyByEntity(he);
                    }
                } else {
                    foreach(uint he in Pending.Points) {
                        UpdateDraggedPoint(he, x, y);
                        MarkGroupDirtyByEntity(he);
                    }
                }
                _origMouse = mp;
                break;

            case PendingOp.DraggingNewCubicPoint: {
                UpdateDraggedPoint(Pending.Point, x, y);
                HitTestMakeSelection(mp);
                uint hr = H_.EntityRequest(Pending.Point);
                if(Pending.Point == H_.RequestEntity(hr, 4)) {
                    Vector p0 = E(H_.RequestEntity(hr, 1)).PointGetNum(), p3 = E(H_.RequestEntity(hr, 4)).PointGetNum();
                    E(H_.RequestEntity(hr, 2)).PointForceTo(p0.ScaledBy(2.0 / 3).Plus(p3.ScaledBy(1.0 / 3)));
                    E(H_.RequestEntity(hr, 3)).PointForceTo(p0.ScaledBy(1.0 / 3).Plus(p3.ScaledBy(2.0 / 3)));
                } else {
                    int i = E(H_.RequestEntity(hr, 0)).ExtraPoints;
                    Vector pn = E(H_.RequestEntity(hr, 4 + i)).PointGetNum(), pnm2 = E(H_.RequestEntity(hr, 2 + i)).PointGetNum();
                    E(H_.RequestEntity(hr, 3 + i)).PointForceTo(pn.Plus(pnm2).ScaledBy(0.5));
                }
                _origMouse = mp;
                MarkGroupDirtyByEntity(Pending.Point);
                break;
            }
            case PendingOp.DraggingNewArcPoint: {
                UpdateDraggedPoint(Pending.Point, x, y);
                HitTestMakeSelection(mp);
                uint hr = H_.EntityRequest(Pending.Point);
                Vector ona = E(H_.RequestEntity(hr, 2)).PointGetNum(), onb = E(H_.RequestEntity(hr, 3)).PointGetNum();
                E(H_.RequestEntity(hr, 1)).PointForceTo(ona.Plus(onb).ScaledBy(0.5));
                _origMouse = mp;
                MarkGroupDirtyByEntity(Pending.Point);
                break;
            }
            case PendingOp.DraggingNewRadius:
            case PendingOp.DraggingRadius: {
                Entity circle = E(Pending.Circle);
                Vector center = E(circle.Point[0]).PointGetNum();
                double r = Cam.ProjectPoint(center).DistanceTo(mp) / Cam.Scale;
                E(circle.Distance).DistanceForceTo(r);
                MarkGroupDirtyByEntity(Pending.Circle);
                SS.ScheduleShowTW();
                break;
            }
            case PendingOp.DraggingNormal: {
                Entity normal = E(Pending.Normal);
                Vector p = E(normal.Point[0]).PointGetNum();
                Point2d p2 = Cam.ProjectPoint(p);
                Quaternion q = normal.NormalGetNum();
                Vector u = q.RotationU(), v = q.RotationV();
                if(ctrlDown) {
                    double theta = Math.Atan2(_origMouse.Y - p2.Y, _origMouse.X - p2.X) - Math.Atan2(y - p2.Y, x - p2.X);
                    Vector n = Cam.Normal;
                    u = u.RotatedAbout(n, -theta);
                    v = v.RotatedAbout(n, -theta);
                } else {
                    double dx = -(x - _origMouse.X), dy = -(y - _origMouse.Y), s = 0.3 * (Math.PI / 180);
                    u = u.RotatedAbout(Cam.ProjUp, -s * dx).RotatedAbout(Cam.ProjRight, s * dy);
                    v = v.RotatedAbout(Cam.ProjUp, -s * dx).RotatedAbout(Cam.ProjRight, s * dy);
                }
                _origMouse = mp;
                normal.NormalForceTo(Quaternion.From(u, v));
                MarkGroupDirtyByEntity(Pending.Normal);
                break;
            }
            case PendingOp.DraggingMarquee:
                _origMouse = mp;
                Invalidate();
                return;
        }
        SS.GenerateAll();
    }

    void MarkGroupDirtyByEntity(uint he)
    {
        Entity e = SK.GetEntityOrNull(he);
        if(e != null) SK.MarkGroupDirty(e.Group);
    }

    public void MouseMiddleOrRightDown(double x, double y)
    {
        _origMouse = new Point2d(x, y);
        _origStartedMoving = false;
        _origMouseDown = true;
    }

    public void MouseLeftDown(double mx, double my, bool shiftDown, bool ctrlDown)
    {
        _origMouseDown = true;
        SS.HideEditors();

        if(ShowToolbar && ToolbarMouseDown(mx, my)) return;

        bool hasSuggestion = Pending.HasSuggestion;
        ConstraintType suggestion = Pending.Suggestion;

        MouseMoved(mx, my, false, false, false, false, false);
        _origMouse = new Point2d(mx, my);
        _origMouseOnButtonDown = _origMouse;
        var mouse = new Point2d(mx, my);

        Vector v = Cam.Offset.ScaledBy(-1).Plus(Cam.ProjRight.ScaledBy(mx / Cam.Scale)).Plus(Cam.ProjUp.ScaledBy(my / Cam.Scale));

        uint hr = 0, hc = 0;
        switch(Pending.Operation) {
            case PendingOp.Command:
                switch(Pending.Command) {
                    case Command.DatumPoint:
                        hr = AddRequest(RequestType.DatumPoint);
                        E(H_.RequestEntity(hr, 0)).PointForceTo(v);
                        ConstrainPointByHovered(H_.RequestEntity(hr, 0), mouse);
                        ClearSuper();
                        break;

                    case Command.LineSegment:
                    case Command.ConstrSegment: {
                        bool constr = Pending.Command == Command.ConstrSegment;
                        hr = AddRequest(RequestType.LineSegment);
                        SK.GetRequestOrNull(hr).Construction = constr;
                        E(H_.RequestEntity(hr, 1)).PointForceTo(v);
                        ConstrainPointByHovered(H_.RequestEntity(hr, 1), mouse);
                        ClearSuper();
                        Pending.Requests.Add(hr);
                        Pending.Operation = PendingOp.DraggingNewLinePoint;
                        Pending.Request = hr;
                        Pending.Point = H_.RequestEntity(hr, 2);
                        Pending.Description = I18n.T("click next point of line, or press Esc");
                        E(Pending.Point).PointForceTo(v);
                        break;
                    }
                    case Command.Rectangle: {
                        if(!LockedInWorkplane()) {
                            SS.Error(I18n.T("Can't draw rectangle in 3d; first, activate a workplane with Sketch -> In Workplane."));
                            ClearSuper();
                            break;
                        }
                        SS.UndoRemember();
                        var lns = new uint[4];
                        for(int i = 0; i < 4; i++) { lns[i] = AddRequest(RequestType.LineSegment, false); }
                        for(int i = 0; i < 4; i++) {
                            ConstrainCoincident(H_.RequestEntity(lns[i], 1), H_.RequestEntity(lns[(i + 1) % 4], 2));
                            E(H_.RequestEntity(lns[i], 1)).PointForceTo(v);
                            E(H_.RequestEntity(lns[i], 2)).PointForceTo(v);
                        }
                        for(int i = 0; i < 4; i++)
                            Constrain(i % 2 != 0 ? ConstraintType.Horizontal : ConstraintType.Vertical, 0, 0, H_.RequestEntity(lns[i], 0));
                        if(ConstrainPointByHovered(H_.RequestEntity(lns[2], 1), mouse)) {
                            Vector pos = E(H_.RequestEntity(lns[2], 1)).PointGetNum();
                            for(int i = 0; i < 4; i++) {
                                E(H_.RequestEntity(lns[i], 1)).PointForceTo(pos);
                                E(H_.RequestEntity(lns[i], 2)).PointForceTo(pos);
                            }
                        }
                        ClearPending();
                        foreach(uint l in lns) Pending.Requests.Add(l);
                        Pending.Operation = PendingOp.DraggingNewPoint;
                        Pending.Point = H_.RequestEntity(lns[1], 2);
                        Pending.Description = I18n.T("click to place other corner of rectangle");
                        hr = lns[0];
                        break;
                    }
                    case Command.Circle:
                        hr = AddRequest(RequestType.Circle);
                        E(H_.RequestEntity(hr, 1)).PointForceTo(v);
                        E(H_.RequestEntity(hr, 32)).NormalForceTo(Quaternion.From(Cam.ProjRight, Cam.ProjUp));
                        E(H_.RequestEntity(hr, 64)).DistanceForceTo(0);
                        ConstrainPointByHovered(H_.RequestEntity(hr, 1), mouse);
                        ClearSuper();
                        Pending.Requests.Add(hr);
                        Pending.Operation = PendingOp.DraggingNewRadius;
                        Pending.Circle = H_.RequestEntity(hr, 0);
                        Pending.Description = I18n.T("click to set radius");
                        break;

                    case Command.Arc: {
                        if(!LockedInWorkplane()) {
                            SS.Error(I18n.T("Can't draw arc in 3d; first, activate a workplane with Sketch -> In Workplane."));
                            ClearPending();
                            break;
                        }
                        hr = AddRequest(RequestType.ArcOfCircle);
                        Vector adj = Cam.ProjRight.WithMagnitude(2 / Cam.Scale);
                        E(H_.RequestEntity(hr, 1)).PointForceTo(v.Minus(adj));
                        E(H_.RequestEntity(hr, 2)).PointForceTo(v);
                        E(H_.RequestEntity(hr, 3)).PointForceTo(v);
                        ConstrainPointByHovered(H_.RequestEntity(hr, 2), mouse);
                        ClearSuper();
                        Pending.Requests.Add(hr);
                        Pending.Operation = PendingOp.DraggingNewArcPoint;
                        Pending.Point = H_.RequestEntity(hr, 3);
                        Pending.Description = I18n.T("click to place point");
                        break;
                    }
                    case Command.Cubic:
                        hr = AddRequest(RequestType.Cubic);
                        for(int i = 1; i <= 4; i++) E(H_.RequestEntity(hr, i)).PointForceTo(v);
                        ConstrainPointByHovered(H_.RequestEntity(hr, 1), mouse);
                        ClearSuper();
                        Pending.Requests.Add(hr);
                        Pending.Operation = PendingOp.DraggingNewCubicPoint;
                        Pending.Point = H_.RequestEntity(hr, 4);
                        Pending.Description = I18n.T("click next point of cubic, or press Esc");
                        break;

                    case Command.Workplane:
                        if(LockedInWorkplane()) {
                            SS.Error(I18n.T("Sketching in a workplane already; sketch in 3d before creating new workplane."));
                            ClearSuper();
                            break;
                        }
                        hr = AddRequest(RequestType.Workplane);
                        E(H_.RequestEntity(hr, 1)).PointForceTo(v);
                        E(H_.RequestEntity(hr, 32)).NormalForceTo(Quaternion.From(Cam.ProjRight, Cam.ProjUp));
                        ConstrainPointByHovered(H_.RequestEntity(hr, 1), mouse);
                        ClearSuper();
                        break;

                    case Command.TtfText: {
                        if(!LockedInWorkplane()) {
                            SS.Error(I18n.T("Can't draw text in 3d; first, activate a workplane with Sketch -> In Workplane."));
                            ClearSuper();
                            break;
                        }
                        hr = AddRequest(RequestType.TtfText);
                        Request r = SK.GetRequestOrNull(hr);
                        r.Str = "Abc";
                        r.Font = "BitstreamVeraSans-Roman-builtin.ttf";
                        SS.GenerateAll(Model.Sketch.Gen.Regen);
                        for(int i = 1; i <= 4; i++) E(H_.RequestEntity(hr, i)).PointForceTo(v);
                        ClearPending();
                        Pending.Requests.Add(hr);
                        Pending.Operation = PendingOp.DraggingNewPoint;
                        Pending.Point = H_.RequestEntity(hr, 3);
                        Pending.Description = I18n.T("click to place bottom right of text");
                        break;
                    }
                    case Command.Comment: {
                        ClearSuper();
                        hc = AddConstraint(new Constraint {
                            Group = SK.ActiveGroup, Workplane = ActiveWorkplane(), Type = ConstraintType.Comment,
                            DispOffset = v, Comment = I18n.T("NEW COMMENT -- DOUBLE-CLICK TO EDIT"),
                        });
                        break;
                    }
                    case Command.Relation: {
                        ClearSuper();
                        hc = AddConstraint(new Constraint {
                            Group = SK.ActiveGroup, Workplane = ActiveWorkplane(), Type = ConstraintType.Relation, DispOffset = v,
                        });
                        break;
                    }
                    default:
                        ClearPending();
                        break;
                }
                break;

            case PendingOp.DraggingRadius:
                ClearPending();
                break;

            case PendingOp.DraggingNewPoint:
            case PendingOp.DraggingNewArcPoint:
            case PendingOp.DraggingNewRadius:
                if(Pending.Point != 0) ConstrainPointByHovered(Pending.Point, mouse);
                ClearPending();
                break;

            case PendingOp.DraggingNewCubicPoint: {
                uint hrc = H_.EntityRequest(Pending.Point);
                Request r = SK.GetRequestOrNull(hrc);
                if(Hover.Entity == H_.RequestEntity(hrc, 1) && r.ExtraPoints >= 2) {
                    // The endpoints coincident: a periodic spline.
                    r.Type = RequestType.CubicPeriodic;
                    for(int i = 2; i <= r.ExtraPoints + 1; i++)
                        E(H_.RequestEntity(hrc, i)).PointForceTo(E(H_.RequestEntity(hrc, i + 1)).PointGetNum());
                    E(H_.RequestEntity(hrc, r.ExtraPoints + 2)).PointForceTo(E(H_.RequestEntity(hrc, r.ExtraPoints + 4)).PointGetNum());
                    r.ExtraPoints -= 2;
                    SK.MarkGroupDirty(r.Group);
                    ClearPending();
                    break;
                }
                if(ConstrainPointByHovered(Pending.Point, mouse)) { ClearPending(); break; }
                if(r.ExtraPoints >= Entity.MaxPoints - 4) { ClearPending(); break; }
                r.ExtraPoints++;
                SS.GenerateAll(Model.Sketch.Gen.Regen);
                int ep = r.ExtraPoints;
                Vector last = E(H_.RequestEntity(hrc, 3 + ep)).PointGetNum();
                E(H_.RequestEntity(hrc, 2 + ep)).PointForceTo(last);
                E(H_.RequestEntity(hrc, 3 + ep)).PointForceTo(v);
                E(H_.RequestEntity(hrc, 4 + ep)).PointForceTo(v);
                Pending.Point = H_.RequestEntity(hrc, 4 + ep);
                break;
            }

            case PendingOp.DraggingNewLinePoint: {
                if(Hover.Entity != 0) {
                    Entity e = SK.GetEntityOrNull(Hover.Entity);
                    if(e != null && e.IsPoint) {
                        Entity sp = E(H_.RequestEntity(H_.EntityRequest(Pending.Point), 1));
                        if(e.PointGetNum().Equals(sp.PointGetNum())) { ClearPending(); break; }
                    }
                }
                bool doneDragging = ConstrainPointByHovered(Pending.Point, mouse);
                if(hasSuggestion) Constrain(suggestion, 0, 0, H_.RequestEntity(Pending.Request, 0));
                if(doneDragging) { ClearPending(); break; }

                uint nhr = AddRequest(RequestType.LineSegment);
                int idx = Pending.Requests.IndexOf(Pending.Request);
                if(idx >= 0) Pending.Requests[idx] = nhr; else Pending.Requests.Add(nhr);
                SK.GetRequestOrNull(nhr).Construction = SK.GetRequestOrNull(Pending.Request)?.Construction ?? false;
                E(H_.RequestEntity(nhr, 2)).PointForceTo(v.Plus(Cam.ProjRight.ScaledBy(0.5 / Cam.Scale)));
                ConstrainCoincident(Pending.Point, H_.RequestEntity(nhr, 1));
                Vector pendingPos = E(Pending.Point).PointGetNum();
                E(H_.RequestEntity(nhr, 1)).PointForceTo(pendingPos);
                Pending.Operation = PendingOp.DraggingNewLinePoint;
                Pending.Request = nhr;
                Pending.Point = H_.RequestEntity(nhr, 2);
                Pending.Description = I18n.T("click next point of line, or press Esc");
                break;
            }

            default:
                ClearPending();
                if(!Hover.IsEmpty) {
                    if(!ctrlDown) {
                        _hoverWasSelectedOnMousedown = IsSelected(Hover);
                        MakeSelected(Hover);
                    } else {
                        MakeUnselected(Hover, true);
                    }
                }
                break;
        }

        Group g = null;
        if(hr != 0 && SK.GetRequestOrNull(hr) is Request rq) g = SK.GetGroupOrNull(rq.Group);
        if(hc != 0 && SK.GetConstraintOrNull(hc) is Constraint cq) g = SK.GetGroupOrNull(cq.Group);
        if(g != null) g.Visible = true;

        if(hr != 0 || hc != 0) SS.GenerateAll();
        SS.ScheduleShowTW();
        Invalidate();
    }

    public void MouseLeftUp(double mx, double my, bool shiftDown, bool ctrlDown)
    {
        _origMouseDown = false;
        switch(Pending.Operation) {
            case PendingOp.DraggingPoints:
            case PendingOp.DraggingConstraint:
            case PendingOp.DraggingNormal:
            case PendingOp.DraggingRadius:
                if(!_hoverWasSelectedOnMousedown) SelectionList.Clear();
                _hoverWasSelectedOnMousedown = false;
                ExtraLineDraw = false;
                ClearPending();
                SS.GenerateAll();
                Invalidate();
                break;
            case PendingOp.DraggingMarquee:
                SelectByMarquee();
                ClearPending();
                Invalidate();
                break;
            case PendingOp.None:
                if(Hover.IsEmpty && !ctrlDown) ClearSelection();
                break;
        }
    }

    public void MouseRightUp(double x, double y, Action<double, double> showContextMenu)
    {
        _origMouseDown = false;
        if(_origStartedMoving) return;
        if(Pending.Operation is PendingOp.DraggingNewLinePoint or PendingOp.DraggingNewCubicPoint) {
            // Special case: use a right click to stop drawing lines, since
            // a left click would draw another one.
            ClearPending();
            Invalidate();
            return;
        }
        showContextMenu?.Invoke(x, y);
    }

    public void MouseLeftDoubleClick(double mx, double my)
    {
        if(Hover.Constraint != 0) SS.EditConstraint(Hover.Constraint);
    }

    public void MouseScroll(double delta, Point2d mouse) => ZoomToMouse(delta, mouse);

    public void MouseLeave()
    {
        Hover = default;
        ToolbarHovered = Command.None;
        Invalidate();
    }

    /// <summary>EditControlDone for a dimension: the new value, a number or an expression.</summary>
    public void EditConstraintDone(uint hc, string s)
    {
        Constraint c = SK.GetConstraintOrNull(hc);
        if(c == null) return;
        if(c.Type == ConstraintType.Comment) {
            SS.UndoRemember();
            c.Comment = s;
            Invalidate();
            return;
        }
        if(c.Type == ConstraintType.Relation) {
            if(s.Trim().Length > 0 && ExpressionParser.ParseRelation(SK, c.Group, s, out string err) == null) {
                SS.Error(string.Format(I18n.T("Not a valid relation: '{0}'.\n{1}."), s, err));
                return;
            }
            SS.UndoRemember();
            c.Expression = s;
            SK.MarkGroupDirty(c.Group);
            SS.GenerateAll();
            return;
        }

        var ex = ExpressionParser.ParseConstant(s);
        if(ex == null) {
            // Named parameters can be used in the expression.
            var named = ExpressionParser.Parse(SK, c.Group, s, out string err2);
            if(named == null) {
                SS.Error(string.Format(I18n.T("Not a valid number or expression: '{0}'."), s) + "\n" + err2);
                return;
            }
            SS.UndoRemember();
            double scale = ExpressionScale(c);
            c.Expression = s;
            c.ExprScale = scale;
            c.ValA = named.Eval() * scale;
            SK.MarkGroupDirty(c.Group);
            SS.GenerateAll();
            return;
        }
        SS.UndoRemember();
        c.Expression = "";
        c.ExprScale = 0;
        double val = ex.Eval();
        switch(c.Type) {
            case ConstraintType.ProjPtDistance:
            case ConstraintType.PtLineDistance:
            case ConstraintType.PtFaceDistance:
            case ConstraintType.PtPlaneDistance:
            case ConstraintType.LengthDifference:
            case ConstraintType.ArcArcDifference:
            case ConstraintType.ArcLineDifference:
                c.ValA = c.ValA < 0 ? -val * SS.MmPerUnit : val * SS.MmPerUnit;
                break;
            case ConstraintType.Angle:
            case ConstraintType.LengthRatio:
            case ConstraintType.ArcArcLenRatio:
            case ConstraintType.ArcLineLenRatio:
                c.ValA = Math.Abs(val);
                break;
            case ConstraintType.Diameter:
                c.ValA = Math.Abs(val * SS.MmPerUnit);
                if(c.Other) c.ValA *= 2;
                break;
            default:
                c.ValA = Math.Abs(val * SS.MmPerUnit);
                break;
        }
        SK.MarkGroupDirty(c.Group);
        SS.GenerateAll();
    }

    static double ExpressionScale(Constraint c) => c.Type switch {
        ConstraintType.ProjPtDistance or ConstraintType.PtLineDistance or ConstraintType.PtFaceDistance
            or ConstraintType.PtPlaneDistance or ConstraintType.LengthDifference or ConstraintType.ArcArcDifference
            or ConstraintType.ArcLineDifference => c.ValA < 0 ? -SS.MmPerUnit : SS.MmPerUnit,
        ConstraintType.Angle or ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio or ConstraintType.ArcLineLenRatio => 1.0,
        ConstraintType.Diameter => c.Other ? 2 * SS.MmPerUnit : SS.MmPerUnit,
        _ => SS.MmPerUnit,
    };
}
