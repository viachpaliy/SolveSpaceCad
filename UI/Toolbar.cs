namespace SolveSpaceCad.UI;

/// <summary>The toolbar at the top left of the graphics window (src/toolbar.cpp).</summary>
public static class Toolbar
{
    public sealed record Icon(string Name, Command Command, string Tooltip);

    public static readonly Icon[] Icons =
    {
        new("line", Command.LineSegment, "Sketch line segment"),
        new("rectangle", Command.Rectangle, "Sketch rectangle"),
        new("circle", Command.Circle, "Sketch circle"),
        new("arc", Command.Arc, "Sketch arc of a circle"),
        new("text", Command.TtfText, "Sketch curves from text in a TrueType font"),
        new("image", Command.Image, "Sketch image from a file"),
        new("tangent-arc", Command.TangentArc, "Create tangent arc at selected point"),
        new("bezier", Command.Cubic, "Sketch cubic Bezier spline"),
        new("point", Command.DatumPoint, "Sketch datum point"),
        new("construction", Command.Construction, "Toggle construction"),
        new("trim", Command.SplitCurves, "Split lines / curves where they intersect"),
        new("", Command.None, ""),

        new("length", Command.DistanceDia, "Constrain distance / diameter / length"),
        new("angle", Command.Angle, "Constrain angle"),
        new("horiz", Command.Horizontal, "Constrain to be horizontal"),
        new("vert", Command.Vertical, "Constrain to be vertical"),
        new("parallel", Command.Parallel, "Constrain to be parallel or tangent"),
        new("perpendicular", Command.Perpendicular, "Constrain to be perpendicular"),
        new("pointonx", Command.OnEntity, "Constrain point on line / curve / plane / point"),
        new("symmetric", Command.Symmetric, "Constrain symmetric"),
        new("equal", Command.Equal, "Constrain equal length / radius / angle"),
        new("same-orientation", Command.OrientedSame, "Constrain normals in same orientation"),
        new("other-supp", Command.OtherAngle, "Other supplementary angle"),
        new("ref", Command.Reference, "Toggle reference dimension"),
        new("relation", Command.Relation, "Constrain variables with equation"),
        new("", Command.None, ""),

        new("extrude", Command.GroupExtrude, "New group extruding active sketch"),
        new("lathe", Command.GroupLathe, "New group rotating active sketch"),
        new("helix", Command.GroupHelix, "New group helix from active sketch"),
        new("revolve", Command.GroupRevolve, "New group revolve active sketch"),
        new("step-rotate", Command.GroupRot, "New group step and repeat rotating"),
        new("step-translate", Command.GroupTrans, "New group step and repeat translating"),
        new("sketch-in-plane", Command.GroupWrkpl, "New group in new workplane (thru given entities)"),
        new("sketch-in-3d", Command.Group3d, "New group in 3d"),
        new("assemble", Command.GroupLink, "New group linking / assembling file"),
        new("", Command.None, ""),

        new("in3d", Command.NearestIso, "Nearest isometric view"),
        new("ontoworkplane", Command.OntoWorkplane, "Align view to active workplane"),
    };

    public struct Item
    {
        public Icon Icon;
        public bool Separator;
        public int X, Y;    // center, from the bottom left of the window, y up
    }

    public struct Layout
    {
        public int Left, Right, Top, Bottom;
        public List<Item> Items;
    }

    /// <summary>ToolbarDrawOrHitTest, the positions of the icons for a window of this height.</summary>
    public static Layout Compute(double height)
    {
        int x = 17, y = (int)(height - 21);
        const int fudge = 8;
        int h = 32 * 19 + 3 * 16 + fudge;
        if(h < y) y -= (y - h) < 32 ? y - h : 32;

        var lay = new Layout { Left = 0, Right = 66, Top = y + 16 + fudge / 2, Bottom = y + 16 - h, Items = new() };
        bool leftpos = true;
        foreach(Icon icon in Icons) {
            if(icon.Name.Length == 0) {
                if(!leftpos) { leftpos = true; y -= 32; x -= 32; }
                y -= 16;
                lay.Items.Add(new Item { Separator = true, X = x + 16, Y = y + 24 });
                continue;
            }
            lay.Items.Add(new Item { Icon = icon, X = x, Y = y });
            if(leftpos) { x += 32; leftpos = false; }
            else { x -= 32; y -= 32; leftpos = true; }
        }
        return lay;
    }

    /// <summary>The command under (mx, my), from the bottom left, y up; and whether that's in the toolbar.</summary>
    public static bool HitTest(double height, double mx, double my, out Command hit, out Item hitItem)
    {
        hit = Command.None;
        hitItem = default;
        Layout lay = Compute(height);
        bool within = mx >= lay.Left && mx <= lay.Right && my <= lay.Top && my >= lay.Bottom;
        if(!within) return false;
        const int boxhw = 16;
        foreach(Item it in lay.Items) {
            if(it.Separator) continue;
            if(mx < it.X + boxhw && mx > it.X - boxhw && my < it.Y + boxhw && my > it.Y - boxhw) {
                hit = it.Icon.Command;
                hitItem = it;
            }
        }
        return true;
    }
}

public sealed partial class GraphicsWindow
{
    public string ToolbarTooltip;
    public Toolbar.Item ToolbarTooltipItem;

    bool ToolbarMouseMoved(double x, double y)
    {
        double bx = x + (int)(Cam.Width / 2), by = y + (int)(Cam.Height / 2);
        bool within = Toolbar.HitTest(Cam.Height, bx, by, out Command hit, out Toolbar.Item item);
        if(hit != ToolbarHovered) {
            ToolbarHovered = hit;
            if(hit != Command.None) {
                string tip = I18n.T(item.Icon.Tooltip);
                string accel = Menus.AcceleratorFor(hit).Description();
                if(accel.Length > 0) tip += " (" + accel + ")";
                ToolbarTooltip = tip;
                ToolbarTooltipItem = item;
            } else {
                ToolbarTooltip = null;
            }
            Invalidate();
        }
        return within;
    }

    bool ToolbarMouseDown(double x, double y)
    {
        double bx = x + (int)(Cam.Width / 2), by = y + (int)(Cam.Height / 2);
        bool within = Toolbar.HitTest(Cam.Height, bx, by, out Command hit, out _);
        if(hit != Command.None) SS.ActivateCommand(hit);
        return within;
    }
}
