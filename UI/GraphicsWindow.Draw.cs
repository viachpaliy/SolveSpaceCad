using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

// The drawing of the sketch: GraphicsWindow::Draw (src/draw.cpp) and Entity::Draw (src/drawentity.cpp).
// The solid model itself is drawn by the 3d viewport; this draws the lines over it.
public sealed partial class GraphicsWindow
{
    RgbaColor StyleColor(uint hs) => SK.GetStyle(hs).Color;

    Stroke StyleStroke(uint hs) => Stroke.From(SK, hs, Cam.Scale);

    public void Draw(Canvas canvas)
    {
        canvas.Camera = Cam;
        if(ShowSnapGrid) DrawSnapGrid(canvas);

        // The active group: the edges and outlines of its solid.
        Group ag = SK.GetGroupOrNull(SK.ActiveGroup);
        if(ag != null) DrawGroupEdges(ag, canvas);

        // The filled contours of the visible sketches.
        foreach(Group g in SK.GroupsInOrder) {
            if(!g.IsVisible(SK)) continue;
            DrawFilledPaths(g, canvas);
        }

        foreach(Entity e in SK.Entities) {
            switch(DrawOccludedAs) {
                case DrawOccludedAs.Visible: DrawEntity(e, DrawAs.Overlay, canvas); break;
                default: DrawEntity(e, DrawAs.Default, canvas); break;
            }
        }

        if(SK.CheckClosedContour && ag != null) DrawPolyError(ag, canvas);

        foreach(Constraint c in SK.Constraints) DrawConstraint(c, DrawAs.Default, canvas, out _, null);

        if(Pending.Operation == PendingOp.DraggingNewLinePoint && Pending.HasSuggestion) {
            var c = new Constraint {
                Group = SK.ActiveGroup, Workplane = ActiveWorkplane(), Type = Pending.Suggestion,
                EntityA = H_.RequestEntity(Pending.Request, 0),
            };
            if(SK.EntityExists(c.EntityA)) DrawConstraint(c, DrawAs.Default, canvas, out _, null);
        }

        // What's hovered, then what's selected, highlighted.
        DrawSelection(Hover, true, canvas);
        foreach(Selection s in SelectionList) DrawSelection(s, false, canvas);

        DrawToolpath(canvas);

        if(ExtraLineDraw) {
            Stroke st = StyleStroke(Style.Datum);
            st.Width = 1; st.Front = true;
            canvas.DrawLine(ExtraLineA, ExtraLineB, st);
        }
    }

    /// <summary>The toolpath from the CAM menu: cutting moves in cyan, rapid moves in dashed red.</summary>
    void DrawToolpath(Canvas canvas)
    {
        SolveSpaceCad.Cam.CamResult r = SolveSpaceCad.Cam.CamJob.Current;
        if(r == null || !SolveSpaceCad.Cam.CamJob.ShowToolpath || canvas is not RenderCanvas) return;
        var cut = new Stroke { Color = RgbaColor.From(0, 200, 255), Width = 1, ZIndex = 5, Front = true };
        var rapid = new Stroke {
            Color = RgbaColor.From(255, 80, 80), Width = 1, ZIndex = 5, Front = true,
            Stipple = StipplePattern.ShortDash, StippleScale = 4,
        };
        foreach(SolveSpaceCad.Cam.ToolpathSegment s in r.Segments) canvas.DrawLine(s.A, s.B, s.Rapid ? rapid : cut);
    }

    void DrawSelection(Selection s, bool isHovered, Canvas canvas)
    {
        if(s.IsEmpty) return;
        DrawAs how = isHovered ? DrawAs.Hovered : DrawAs.Selected;
        if(s.Entity != 0) {
            Entity e = SK.GetEntityOrNull(s.Entity);
            if(e == null) return;
            if(e.IsFace) return;      // faces are highlighted in the mesh
            DrawEntity(e, how, canvas);
        }
        if(s.Constraint != 0) {
            Constraint c = SK.GetConstraintOrNull(s.Constraint);
            if(c != null) DrawConstraint(c, how, canvas, out _, null);
        }
    }

    void DrawSnapGrid(Canvas canvas)
    {
        if(!LockedInWorkplane()) return;
        Entity wrkpl = SK.GetEntity(ActiveWorkplane());
        Vector n = Cam.Normal;
        Vector wu = wrkpl.NormalEntity.NormalU(), wv = wrkpl.NormalEntity.NormalV(), wn = wrkpl.NormalEntity.NormalN();
        Vector wp = wrkpl.WorkplaneGetOffset();
        if(Math.Abs(n.Dot(wn)) < 1e-3) return;
        double g = SS.GridSpacing;
        double umin = double.MaxValue, umax = double.MinValue, vmin = double.MaxValue, vmax = double.MinValue;
        Point2d[] corners = { new(-Cam.Width / 2, -Cam.Height / 2), new(Cam.Width / 2, -Cam.Height / 2),
                              new(Cam.Width / 2, Cam.Height / 2), new(-Cam.Width / 2, Cam.Height / 2) };
        foreach(Point2d c in corners) {
            Vector p = Cam.UnProjectPoint(c);
            // Project along the view direction onto the workplane.
            double t = wp.Minus(p).Dot(wn) / n.Dot(wn);
            p = p.Plus(n.ScaledBy(t)).Minus(wp);
            umin = Math.Min(umin, p.Dot(wu)); umax = Math.Max(umax, p.Dot(wu));
            vmin = Math.Min(vmin, p.Dot(wv)); vmax = Math.Max(vmax, p.Dot(wv));
        }
        int i0 = (int)Math.Floor(umin / g), i1 = (int)Math.Ceiling(umax / g);
        int j0 = (int)Math.Floor(vmin / g), j1 = (int)Math.Ceiling(vmax / g);
        if(i1 - i0 > 300 || j1 - j0 > 300) return;
        var st = new Stroke { Color = RgbaColor.FromFloat(0.15f, 0.15f, 0.15f), Width = 1, ZIndex = -1 };
        for(int i = i0; i <= i1; i++)
            canvas.DrawLine(wp.Plus(wu.ScaledBy(i * g)).Plus(wv.ScaledBy(j0 * g)), wp.Plus(wu.ScaledBy(i * g)).Plus(wv.ScaledBy(j1 * g)), st);
        for(int j = j0; j <= j1; j++)
            canvas.DrawLine(wp.Plus(wv.ScaledBy(j * g)).Plus(wu.ScaledBy(i0 * g)), wp.Plus(wv.ScaledBy(j * g)).Plus(wu.ScaledBy(i1 * g)), st);
    }

    void DrawGroupEdges(Group g, Canvas canvas)
    {
        g.GenerateDisplayItems(SK);
        if(ShowEdges && g.DisplayEdges != null) {
            Stroke st = StyleStroke(Style.SolidEdge);
            st.ZIndex = 1;
            canvas.DrawEdges(g.DisplayEdges, st);
        }
        if(ShowMesh && g.DisplayMesh != null) {
            var st = new Stroke { Color = RgbaColor.From(0, 255, 0), Width = 1, ZIndex = 1 };
            foreach(var t in g.DisplayMesh.L) {
                canvas.DrawLine(t.A, t.B, st); canvas.DrawLine(t.B, t.C, st); canvas.DrawLine(t.C, t.A, st);
            }
        }
    }

    void DrawFilledPaths(Group g, Canvas canvas)
    {
        // Group::DrawFilledPaths: a closed contour is filled dimly only in the active group, and only
        // while the contours are checked.
        if(g.H != SK.ActiveGroup || !SK.CheckClosedContour) return;
        if(g.Type != GroupType.DrawingWorkplane && g.Type != GroupType.Drawing3d) return;
        if(g.PolyLoops == null || g.PolyLoops.L.Count == 0) return;
        if(g.PolyErrorHow != PolyError.Good) return;
        Style s = SK.GetStyle(Style.ContourFill);
        canvas.DrawPolygon(g.PolyLoops, s.Color.WithAlpha(127));
    }

    void DrawPolyError(Group g, Canvas canvas)
    {
        double textHeight = SK.GetStyle(Style.Constraint).TextHeightPx(Cam.Scale) / Cam.Scale;
        Stroke unclosed = StyleStroke(Style.DrawError);
        unclosed.Color = unclosed.Color.WithAlpha(50);
        Stroke err = StyleStroke(Style.DrawError);
        err.Width = 1; err.Front = true;
        if(g.Type != GroupType.DrawingWorkplane) return;
        if(g.PolyErrorHow == PolyError.NotClosed && g.PolyErrorNotClosedAt != null) {
            canvas.DrawVectorText(I18n.T("not closed contour, or not all same style!"), textHeight,
                g.PolyErrorNotClosedAt.B, Cam.ProjRight, Cam.ProjUp, err);
            canvas.DrawLine(g.PolyErrorNotClosedAt.A, g.PolyErrorNotClosedAt.B, unclosed);
        } else if(g.PolyErrorHow is PolyError.NotCoplanar or PolyError.SelfIntersecting or PolyError.ZeroLenEdge) {
            string msg = g.PolyErrorHow switch {
                PolyError.NotCoplanar => I18n.T("points not all coplanar!"),
                PolyError.SelfIntersecting => I18n.T("contour is self-intersecting!"),
                _ => I18n.T("zero-length edge!"),
            };
            canvas.DrawVectorText(msg, textHeight, g.PolyErrorPointAt, Cam.ProjRight, Cam.ProjUp, err);
        }
    }

    /// <summary>Entity::Draw.</summary>
    public void DrawEntity(Entity e, DrawAs how, Canvas canvas)
    {
        if(!(how is DrawAs.Hovered or DrawAs.Selected) && !EntityIsVisible(e)) return;

        int zIndex;
        if(e.IsPoint) zIndex = 6;
        else if(how == DrawAs.Hidden) zIndex = 2;
        else if(e.Group != SK.ActiveGroup) zIndex = 3;
        else zIndex = 5;

        uint hs;
        if(e.IsPoint) hs = Style.Datum;
        else if(e.IsNormal || e.Type == EntityType.Workplane) hs = Style.Normals;
        else {
            hs = Style.ForEntity(e);
            if(hs == Style.Construction) zIndex = 4;
        }

        Stroke stroke = StyleStroke(hs);
        switch(how) {
            case DrawAs.Overlay: stroke.Front = true; break;
            case DrawAs.Hidden: stroke.Stipple = StipplePattern.Dash; break;
            case DrawAs.Hovered: stroke.Front = true; stroke.Color = StyleColor(Style.Hovered); break;
            case DrawAs.Selected: stroke.Front = true; stroke.Color = StyleColor(Style.Selected); break;
        }
        stroke.ZIndex = zIndex;

        switch(e.Type) {
            case EntityType.PointNCopy:
            case EntityType.PointNTrans:
            case EntityType.PointNRotTrans:
            case EntityType.PointNRotAa:
            case EntityType.PointNRotAxisTrans:
            case EntityType.PointIn3d:
            case EntityType.PointIn2d: {
                if(how == DrawAs.Hidden) return;
                bool free = false;
                if(e.Type == EntityType.PointIn3d)
                    free = SK.FreeParams.Contains(e.Param[0]) || SK.FreeParams.Contains(e.Param[1]) || SK.FreeParams.Contains(e.Param[2]);
                else if(e.Type == EntityType.PointIn2d)
                    free = SK.FreeParams.Contains(e.Param[0]) || SK.FreeParams.Contains(e.Param[1]);
                Stroke ps = stroke;
                ps.Front = free || stroke.Front;
                ps.Width = 7;
                Vector p = e.PointGetNum();
                if(free) {
                    Stroke an = StyleStroke(Style.Analyze);
                    an.Width = 14; an.Front = true; an.ZIndex = zIndex;
                    canvas.DrawPoint(p, an);
                }
                canvas.DrawPoint(p, ps);
                return;
            }

            case EntityType.NormalNCopy:
            case EntityType.NormalNRot:
            case EntityType.NormalNRotAa:
            case EntityType.NormalIn3d:
            case EntityType.NormalIn2d: {
                if(how == DrawAs.Hidden) return;
                for(int i = 0; i < 2; i++) {
                    bool asReference = i == 1;
                    if(asReference) {
                        if(!H_.IsFromRequest(e.H) || !H_.IsFromReferences(H_.EntityRequest(e.H))) continue;
                    } else {
                        Group eg = SK.GetGroupOrNull(e.Group);
                        if(eg == null || !eg.IsVisible(SK) || !ShowNormals) continue;
                    }
                    Stroke ns = stroke;
                    ns.Front = asReference || stroke.Front;
                    if(how != DrawAs.Hovered && how != DrawAs.Selected) {
                        byte luma = (byte)(asReference ? 255 : 100);
                        uint hr = H_.EntityRequest(e.H);
                        if(H_.IsFromRequest(e.H)) {
                            if(hr == H_.ReferenceXY) ns.Color = RgbaColor.From(0, 0, luma);
                            else if(hr == H_.ReferenceYZ) ns.Color = RgbaColor.From(luma, 0, 0);
                            else if(hr == H_.ReferenceZX) ns.Color = RgbaColor.From(0, luma, 0);
                        }
                    }
                    Quaternion q = e.NormalGetNum();
                    Vector tail;
                    if(asReference) {
                        ns.Width = 2;
                        double s = Cam.Scale;
                        double h = 60 - Cam.Height / 2.0, w = 60 - Cam.Width / 2.0;
                        if(ShowToolbar && h + 30 > -(32 * 19 + 3 * 16 + 8) / 2.0) w += 60;
                        tail = Cam.ProjRight.ScaledBy(w / s).Plus(Cam.ProjUp.ScaledBy(h / s)).Minus(Cam.Offset);
                    } else {
                        Entity pt = SK.GetEntityOrNull(e.Point[0]);
                        if(pt == null) continue;
                        tail = pt.PointGetNum();
                    }
                    Vector v = q.RotationN().WithMagnitude(50.0 / Cam.Scale);
                    Vector tip = tail.Plus(v);
                    canvas.DrawLine(tail, tip, ns);
                    v = v.WithMagnitude(12.0 / Cam.Scale);
                    Vector axis = q.RotationV();
                    canvas.DrawLine(tip, tip.Minus(v.RotatedAbout(axis, 0.6)), ns);
                    canvas.DrawLine(tip, tip.Minus(v.RotatedAbout(axis, -0.6)), ns);

                    if(e.Type == EntityType.NormalIn3d &&
                       (SK.FreeParams.Contains(e.Param[0]) || SK.FreeParams.Contains(e.Param[1]) ||
                        SK.FreeParams.Contains(e.Param[2]) || SK.FreeParams.Contains(e.Param[3]))) {
                        Stroke an = StyleStroke(Style.Analyze);
                        an.Front = true;
                        canvas.DrawLine(tail, tip, an);
                    }
                }
                return;
            }

            case EntityType.Distance:
            case EntityType.DistanceNCopy:
                return;

            case EntityType.Workplane: {
                Vector p = SK.GetEntity(e.Point[0]).PointGetNum();
                Vector u = e.NormalEntity.NormalU(), v = e.NormalEntity.NormalV();
                double s = Math.Min(Cam.Width, Cam.Height) * 0.45 / Cam.Scale;
                Vector us = u.ScaledBy(s), vs = v.ScaledBy(s);
                Vector pp = p.Plus(us).Plus(vs), pm = p.Plus(us).Minus(vs);
                Vector mm = p.Minus(us).Minus(vs), mm2 = mm, mp = p.Minus(us).Plus(vs);

                Stroke border = stroke;
                border.ZIndex -= 3;
                border.Stipple = StipplePattern.ShortDash;
                border.StippleScale = 8.0;

                double textHeight = SK.GetStyle(hs).TextHeightPx(Cam.Scale) / Cam.Scale;
                if(!H_.IsFromRequest(e.H)) {
                    mm = mm.Plus(v.ScaledBy(textHeight * 4.7));
                    mm2 = mm2.Plus(u.ScaledBy(textHeight * 4.7));
                    canvas.DrawLine(mm2, mm, border);
                }
                canvas.DrawLine(pp, pm, border);
                canvas.DrawLine(mm2, pm, border);
                canvas.DrawLine(mm, mp, border);
                canvas.DrawLine(pp, mp, border);

                Vector o = mm2.Plus(u.ScaledBy(3.0 / Cam.Scale)).Plus(v.ScaledBy(3.0 / Cam.Scale));
                string desc = e.DescriptionString();
                string shortDesc = desc.Length > 5 ? desc[5..] : desc;
                canvas.DrawVectorText(shortDesc, textHeight, o, u, v, stroke);
                return;
            }

            case EntityType.LineSegment:
            case EntityType.Circle:
            case EntityType.ArcOfCircle:
            case EntityType.Cubic:
            case EntityType.CubicPeriodic:
            case EntityType.TtfText: {
                SEdgeList edges;
                // Smooth on screen: half a pixel, at most the model's chord tolerance.
                try { edges = e.GetOrGenerateEdges(Math.Min(Tolerances.ChordTolMm, 0.5 / Cam.Scale)); } catch { return; }
                canvas.DrawEdges(edges, stroke);
                if(e.Type == EntityType.Circle) {
                    Entity dist = SK.GetEntityOrNull(e.Distance);
                    if(dist != null && dist.Type == EntityType.Distance && SK.FreeParams.Contains(dist.Param[0])) {
                        Stroke an = StyleStroke(Style.Analyze);
                        an.Front = true;
                        canvas.DrawEdges(edges, an);
                    }
                }
                return;
            }

            case EntityType.Image: {
                // The image itself is not shown; its outline is.
                Vector[] v = new Vector[4];
                for(int i = 0; i < 4; i++) v[i] = SK.GetEntity(e.Point[i]).PointGetNum();
                Stroke st = stroke; st.Stipple = StipplePattern.Dash;
                for(int i = 0; i < 4; i++) canvas.DrawLine(v[i], v[(i + 1) % 4], st);
                return;
            }

            case EntityType.FaceNormalPt:
            case EntityType.FaceXprod:
            case EntityType.FaceNRotTrans:
            case EntityType.FaceNTrans:
            case EntityType.FaceNRotAa:
            case EntityType.FaceRotNormalPt:
            case EntityType.FaceNRotAxisTrans:
                // Drawn as part of the mesh.
                return;
        }
    }
}
