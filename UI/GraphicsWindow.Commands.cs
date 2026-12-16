using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>The menu commands of the graphics window that aren't constraints or groups
/// (GraphicsWindow::MenuRequest, MenuEdit and src/clipboard.cpp).</summary>
public sealed partial class GraphicsWindow
{
    /// <summary>Set by the view: show the editor at a point (center origin, y up) with this font
    /// height and minimum width, holding this text; the callback gets what was typed.</summary>
    public Action<Point2d, double, double, string, Action<string>> ShowEditorFn;
    public Action HideEditorFn;

    /// <summary>Start a drawing tool: the next click places it.</summary>
    public void StartCommand(Command id, string description)
    {
        if(Pending.Operation == PendingOp.Command && Pending.Command == id) {
            // A second click on the same tool cancels it, as the toolbar does.
            ClearPending();
            return;
        }
        ClearPending();
        Pending.Operation = PendingOp.Command;
        Pending.Command = id;
        Pending.Description = description;
        SS.ScheduleShowTW();
        Invalidate();
    }

    /// <summary>Sketch → In Workplane.</summary>
    public void MenuSelWorkplane()
    {
        Group g = SK.GetGroupOrNull(SK.ActiveGroup);
        if(g == null) return;
        GroupSelection();
        if(g.Type == GroupType.DrawingWorkplane) {
            // A group in a new workplane is locked into its own workplane.
            g.ActiveWorkplane = g.Entity(0);
        } else if(Gs.Workplanes == 1 && Gs.N == 1) {
            g.ActiveWorkplane = Gs.Entity[0];
            ClearSelection();
        } else {
            SS.Error(I18n.T("Select workplane to activate before sketching in it, or choose 'Anywhere In 3d'."));
            return;
        }
        if(!SK.EntityExists(g.ActiveWorkplane)) {
            g.ActiveWorkplane = H_.FreeIn3d;
            return;
        }
        // Align the view with the workplane, as the original does.
        AnimateOntoWorkplane();
    }

    /// <summary>Edit → Snap Selection to Grid.</summary>
    public void MenuSnapToGrid()
    {
        if(!LockedInWorkplane()) {
            SS.Error(I18n.T("No workplane is active, so the grid will not appear."));
            return;
        }
        GroupSelection();
        if(Gs.Points == 0 && Gs.Constraints == 0) {
            SS.Message(I18n.T("No points are selected. Select points before trying to snap them to the grid."));
            return;
        }
        SS.UndoRemember();
        Entity wrkpl = SK.GetEntity(ActiveWorkplane());
        Vector origin = wrkpl.WorkplaneGetOffset();
        Quaternion q = wrkpl.NormalEntity.NormalGetNum();
        Vector wu = q.RotationU(), wv = q.RotationV(), wn = q.RotationN();
        double g = SS.GridSpacing;
        foreach(uint hp in Gs.Point) {
            Entity ep = SK.GetEntityOrNull(hp);
            if(ep == null || ep.Group != SK.ActiveGroup) continue;
            Vector p = ep.PointGetNum().Minus(origin);
            double u = Math.Round(p.Dot(wu) / g) * g, v = Math.Round(p.Dot(wv) / g) * g, n = p.Dot(wn);
            ep.PointForceTo(origin.Plus(wu.ScaledBy(u)).Plus(wv.ScaledBy(v)).Plus(wn.ScaledBy(n)));
        }
        foreach(uint hc in Gs.Constraint) {
            Constraint c = SK.GetConstraintOrNull(hc);
            if(c == null) continue;
            Vector o = c.DispOffset;
            c.DispOffset = new Vector(Math.Round(o.X / g) * g, Math.Round(o.Y / g) * g, Math.Round(o.Z / g) * g);
        }
        SK.MarkGroupDirty(SK.ActiveGroup);
        SS.GenerateAll();
    }

    // ---- the clipboard ----------------------------------------------------------------------
    sealed class ClipboardRequest
    {
        public RequestType Type;
        public int ExtraPoints;
        public uint Style;
        public string Str, Font, File;
        public double AspectRatio;
        public bool Construction;
        public Vector[] Points;      // relative to the workplane's origin, in its (u, v, n)
        public double Distance;
        public Quaternion Normal;
        public bool HasDistance, HasNormal;
    }
    readonly List<ClipboardRequest> _clipboard = new();

    (Vector origin, Vector u, Vector v, Vector n) ClipboardFrame()
    {
        if(LockedInWorkplane()) {
            Entity wrkpl = SK.GetEntity(ActiveWorkplane());
            Quaternion q = wrkpl.NormalEntity.NormalGetNum();
            return (wrkpl.WorkplaneGetOffset(), q.RotationU(), q.RotationV(), q.RotationN());
        }
        return (Vector.Zero, Vector.UnitX, Vector.UnitY, Vector.UnitZ);
    }

    /// <summary>Edit → Copy: the requests of the selected entities, in the active workplane's coordinates.</summary>
    public void CopySelection()
    {
        GroupSelection();
        var (o, u, v, n) = ClipboardFrame();
        _clipboard.Clear();
        var seen = new HashSet<uint>();
        foreach(Selection s in SelectionList) {
            if(s.Entity == 0 || !H_.IsFromRequest(s.Entity)) continue;
            uint hr = H_.EntityRequest(s.Entity);
            if(!seen.Add(hr)) continue;
            Request r = SK.GetRequestOrNull(hr);
            Entity e = SK.GetEntityOrNull(H_.RequestEntity(hr, 0));
            if(r == null || e == null || r.Type == RequestType.Workplane || r.IsNamedParam || r.IsLinkParam) continue;
            if(!Request.GetEntityInfo(e.Type, e.ExtraPoints, out int pts, out bool hasNormal, out bool hasDistance)) continue;
            var cr = new ClipboardRequest {
                Type = r.Type, ExtraPoints = r.ExtraPoints, Style = r.Style, Str = r.Str, Font = r.Font, File = r.File,
                AspectRatio = r.AspectRatio, Construction = r.Construction, Points = new Vector[pts],
                HasDistance = hasDistance, HasNormal = hasNormal,
            };
            if(e.IsPoint) {
                cr.Points = new[] { ToFrame(e.PointGetNum()) };
            } else {
                for(int i = 0; i < pts; i++) cr.Points[i] = ToFrame(SK.GetEntity(e.Point[i]).PointGetNum());
            }
            if(hasDistance && e.Distance != 0) cr.Distance = SK.GetEntity(e.Distance).DistanceGetNum();
            if(hasNormal && e.Normal != 0) cr.Normal = SK.GetEntity(e.Normal).NormalGetNum();
            _clipboard.Add(cr);
        }
        if(_clipboard.Count == 0)
            SS.Message(I18n.T("No entities are selected. Select entities before trying to copy them."));

        Vector ToFrame(Vector p)
        {
            Vector d = p.Minus(o);
            return new Vector(d.Dot(u), d.Dot(v), d.Dot(n));
        }
    }

    /// <summary>Edit → Paste: the copied requests into the active group and workplane.</summary>
    public void PasteClipboard(Vector trans, double theta, double scale, bool mirror)
    {
        if(_clipboard.Count == 0) {
            SS.Error(I18n.T("Clipboard is empty; nothing to paste."));
            return;
        }
        SS.UndoRemember();
        var (o, u, v, n) = ClipboardFrame();
        ClearSelection();
        // Offset the copy a little, so that it's visible over the original.
        double off = 10 / Cam.Scale;
        Vector shift = trans.Equals(Vector.Zero) ? new Vector(off, -off, 0) : trans;
        foreach(ClipboardRequest cr in _clipboard) {
            uint hr = AddRequest(cr.Type, false);
            Request r = SK.GetRequestOrNull(hr);
            r.ExtraPoints = cr.ExtraPoints;
            r.Style = cr.Style;
            r.Str = cr.Str; r.Font = cr.Font; r.File = cr.File;
            r.AspectRatio = cr.AspectRatio;
            r.Construction = cr.Construction;
            if(cr.ExtraPoints != 0) {
                // Generate again, with the extra points.
                SK.MarkGroupDirty(r.Group);
                SS.GenerateAll(Sketch.Gen.Regen);
            }
            Entity e = SK.GetEntityOrNull(H_.RequestEntity(hr, 0));
            if(e == null) continue;
            if(e.IsPoint) {
                e.PointForceTo(FromFrame(cr.Points[0]));
            } else {
                for(int i = 0; i < cr.Points.Length; i++) {
                    if(e.Point[i] == 0) continue;
                    SK.GetEntity(e.Point[i]).PointForceTo(FromFrame(cr.Points[i]));
                }
            }
            if(cr.HasDistance && e.Distance != 0) SK.GetEntity(e.Distance).DistanceForceTo(cr.Distance * scale);
            if(cr.HasNormal && e.Normal != 0 && !LockedInWorkplane()) SK.GetEntity(e.Normal).NormalForceTo(cr.Normal);
            MakeSelected(e.H);
        }
        SK.MarkGroupDirty(SK.ActiveGroup);
        SS.GenerateAll();

        Vector FromFrame(Vector p)
        {
            double x = p.X * scale, y = p.Y * scale;
            if(mirror) x = -x;
            double c = Math.Cos(theta), s = Math.Sin(theta);
            double rx = x * c - y * s, ry = x * s + y * c;
            Vector q = new Vector(rx, ry, LockedInWorkplane() ? 0 : p.Z * scale).Plus(shift);
            return o.Plus(u.ScaledBy(q.X)).Plus(v.ScaledBy(q.Y)).Plus(n.ScaledBy(q.Z));
        }
    }
}
