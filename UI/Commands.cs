namespace SolveSpaceCad.UI;

/// <summary>The commands of the main menu and the toolbar (Command in src/ui.h).</summary>
public enum Command
{
    None = 0,
    // File
    New, Open, OpenRecent, Save, SaveAs, ExportImage, ExportView, ExportSection, ExportWireframe,
    ExportMesh, ExportSurfaces, Import, Exit,
    // View
    ZoomIn, ZoomOut, ZoomToFit, ShowGrid, DimSolidModel, PerspectiveProj, ExplodeSketch, OntoWorkplane,
    NearestOrtho, NearestIso, CenterView, ShowToolbar, ShowTextWnd, DockTextWnd, UnitsInches, UnitsFeetInches,
    UnitsMm, UnitsMeters, FullScreen,
    // Edit
    Undo, Redo, Cut, Copy, Paste, PasteTransform, Delete, SelectChain, SelectAll, SnapToGrid, Rotate90,
    UnselectAll, RegenAll, EditLineStyles, ViewProjection, Configuration,
    // Request
    SelWorkplane, FreeIn3d, DatumPoint, Workplane, LineSegment, ConstrSegment, Circle, Arc, Rectangle,
    Cubic, TtfText, Image, Construction, SplitCurves, TangentArc,
    // Group
    Group3d, GroupWrkpl, GroupExtrude, GroupHelix, GroupLathe, GroupRevolve, GroupRot, GroupTrans,
    GroupLink, GroupRecent,
    // Constrain
    DistanceDia, RefDistance, Angle, RefAngle, OtherAngle, Reference, Equal, Ratio, Difference,
    OnEntity, Symmetric, AtMidpoint, Horizontal, Vertical, Parallel, Perpendicular, OrientedSame,
    WhereDragged, Comment, Relation,
    // Analyze
    Volume, Area, Perimeter, Interference, NakedEdges, CenterOfMass, ShowDof, TracePt, StopTracing, StepDim,
    // CAM
    CamFaceMill, CamPocket, CamAdaptive, CamContour, CamDrill, CamEngrave, CamVCarve, CamDropCutter,
    CamWaterline, CamShowToolpath, CamClearToolpath, CamExportGCode,
    // Image Relief
    ReliefCreate, ReliefGCode,
    // Macros
    MacroEditor, MacroRunFile, MacroList, MacroFolder,
    // TechDraw
    TechDrawWindow, TechDrawNewPage, TechDrawView, TechDrawProjGroup, TechDrawExport,
    // Help
    Locale, Website, GitHub, About,
}

public enum MenuKind { None, Check, Radio }

/// <summary>A key accelerator, as the Menu[] table of src/graphicswin.cpp encodes it.</summary>
public readonly record struct Accel(char Chr, int Fn, bool Shift, bool Ctrl)
{
    public bool IsEmpty => Chr == 0 && Fn == 0;

    public string Description()
    {
        if(IsEmpty) return "";
        string key;
        if(Fn != 0) key = "F" + Fn;
        else key = Chr switch {
            '\t' => "Tab", ' ' => "Space", '\x1b' => "Esc", '\x7f' => "Del", _ => char.ToUpperInvariant(Chr).ToString(),
        };
        return (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + key;
    }
}

public sealed record MenuEntry(int Level, string Label, Command Cmd, Accel Accel, MenuKind Kind);

public static class Menus
{
    const int S = 0x100, C = 0x200, F = 0x400;

    static MenuEntry E(int lv, string label, Command cmd, int accel = 0, MenuKind kind = MenuKind.None)
    {
        Accel a = default;
        if(accel != 0) {
            bool shift = (accel & S) != 0, ctrl = (accel & C) != 0;
            if((accel & F) != 0) a = new Accel('\0', accel & 0xff, shift, ctrl);
            else a = new Accel((char)(accel & 0xff), 0, shift, ctrl);
        }
        return new MenuEntry(lv, label, cmd, a, kind);
    }
    static MenuEntry Sep() => new(1, null, Command.None, default, MenuKind.None);

    const MenuKind KC = MenuKind.Check, KR = MenuKind.Radio;

    /// <summary>The main menu, the same entries and accelerators as Menu[] in src/graphicswin.cpp.</summary>
    public static readonly MenuEntry[] Main =
    {
        E(0, "&File", Command.None),
        E(1, "&New", Command.New, C | 'n'),
        E(1, "&Open...", Command.Open, C | 'o'),
        E(1, "Open &Recent", Command.OpenRecent),
        E(1, "&Save", Command.Save, C | 's'),
        E(1, "Save &As...", Command.SaveAs, C | S | 's'),
        Sep(),
        E(1, "Export &Image...", Command.ExportImage),
        E(1, "Export 2d &View...", Command.ExportView),
        E(1, "Export 2d &Section...", Command.ExportSection),
        E(1, "Export 3d &Wireframe...", Command.ExportWireframe),
        E(1, "Export Triangle &Mesh...", Command.ExportMesh),
        E(1, "Export &Surfaces...", Command.ExportSurfaces),
        E(1, "Im&port...", Command.Import),
        Sep(),
        E(1, "E&xit", Command.Exit, C | 'q'),

        E(0, "&Edit", Command.None),
        E(1, "&Undo", Command.Undo, C | 'z'),
        E(1, "&Redo", Command.Redo, C | 'y'),
        E(1, "Re&generate All", Command.RegenAll, ' '),
        Sep(),
        E(1, "Snap Selection to &Grid", Command.SnapToGrid, '.'),
        E(1, "Rotate Imported &90°", Command.Rotate90, '9'),
        Sep(),
        E(1, "Cu&t", Command.Cut, C | 'x'),
        E(1, "&Copy", Command.Copy, C | 'c'),
        E(1, "&Paste", Command.Paste, C | 'v'),
        E(1, "Paste &Transformed...", Command.PasteTransform, C | 't'),
        E(1, "&Delete", Command.Delete, '\x7f'),
        Sep(),
        E(1, "Select &Edge Chain", Command.SelectChain, C | 'e'),
        E(1, "Select &All", Command.SelectAll, C | 'a'),
        E(1, "&Unselect All", Command.UnselectAll, '\x1b'),
        Sep(),
        E(1, "&Line Styles...", Command.EditLineStyles),
        E(1, "&View Projection...", Command.ViewProjection),
        E(1, "Con&figuration...", Command.Configuration),

        E(0, "&View", Command.None),
        E(1, "Zoom &In", Command.ZoomIn, '+'),
        E(1, "Zoom &Out", Command.ZoomOut, '-'),
        E(1, "Zoom To &Fit", Command.ZoomToFit, 'f'),
        Sep(),
        E(1, "Align View to &Workplane", Command.OntoWorkplane, 'w'),
        E(1, "Nearest &Ortho View", Command.NearestOrtho, F | 2),
        E(1, "Nearest &Isometric View", Command.NearestIso, F | 3),
        E(1, "&Center View At Point", Command.CenterView, F | 4),
        Sep(),
        E(1, "Show Snap &Grid", Command.ShowGrid, '>', KC),
        E(1, "Darken Inactive Solids", Command.DimSolidModel, 0, KC),
        E(1, "Use &Perspective Projection", Command.PerspectiveProj, '`', KC),
        E(1, "Show E&xploded View", Command.ExplodeSketch, '\\', KC),
        E(1, "Dimension &Units", Command.None),
        E(2, "Dimensions in &Millimeters", Command.UnitsMm, 0, KR),
        E(2, "Dimensions in M&eters", Command.UnitsMeters, 0, KR),
        E(2, "Dimensions in &Inches", Command.UnitsInches, 0, KR),
        E(2, "Dimensions in &Feet and Inches", Command.UnitsFeetInches, 0, KR),
        Sep(),
        E(1, "Show &Toolbar", Command.ShowToolbar, C | '\t', KC),
        E(1, "Show Property Bro&wser", Command.ShowTextWnd, '\t', KC),
        Sep(),
        E(1, "&Full Screen", Command.FullScreen, C | F | 11, KC),

        E(0, "&New Group", Command.None),
        E(1, "Sketch In &3d", Command.Group3d, S | '3'),
        E(1, "Sketch In New &Workplane", Command.GroupWrkpl, S | 'w'),
        Sep(),
        E(1, "Step &Translating", Command.GroupTrans, S | 't'),
        E(1, "Step &Rotating", Command.GroupRot, S | 'r'),
        Sep(),
        E(1, "E&xtrude", Command.GroupExtrude, S | 'x'),
        E(1, "&Helix", Command.GroupHelix, S | 'h'),
        E(1, "&Lathe", Command.GroupLathe, S | 'l'),
        E(1, "Re&volve", Command.GroupRevolve, S | 'v'),
        Sep(),
        E(1, "Link / Assemble...", Command.GroupLink, S | 'i'),
        E(1, "Link Recent", Command.GroupRecent),

        E(0, "&Sketch", Command.None),
        E(1, "In &Workplane", Command.SelWorkplane, '2', KR),
        E(1, "Anywhere In &3d", Command.FreeIn3d, '3', KR),
        Sep(),
        E(1, "Datum &Point", Command.DatumPoint, 'p'),
        E(1, "Wor&kplane", Command.Workplane),
        Sep(),
        E(1, "Line &Segment", Command.LineSegment, 's'),
        E(1, "C&onstruction Line Segment", Command.ConstrSegment, S | 's'),
        E(1, "&Rectangle", Command.Rectangle, 'r'),
        E(1, "&Circle", Command.Circle, 'c'),
        E(1, "&Arc of a Circle", Command.Arc, 'a'),
        E(1, "&Bezier Cubic Spline", Command.Cubic, 'b'),
        Sep(),
        E(1, "&Text in TrueType Font", Command.TtfText, 't'),
        E(1, "I&mage", Command.Image),
        Sep(),
        E(1, "To&ggle Construction", Command.Construction, 'g'),
        E(1, "Ta&ngent Arc at Point", Command.TangentArc, S | 'a'),
        E(1, "Split Curves at &Intersection", Command.SplitCurves, 'i'),

        E(0, "&Constrain", Command.None),
        E(1, "&Distance / Diameter", Command.DistanceDia, 'd'),
        E(1, "Re&ference Dimension", Command.RefDistance, S | 'd'),
        E(1, "A&ngle / Equal Angle", Command.Angle, 'n'),
        E(1, "Reference An&gle", Command.RefAngle, S | 'n'),
        E(1, "Other S&upplementary Angle", Command.OtherAngle, 'u'),
        E(1, "Toggle R&eference Dim", Command.Reference, 'e'),
        Sep(),
        E(1, "&Horizontal", Command.Horizontal, 'h'),
        E(1, "&Vertical", Command.Vertical, 'v'),
        Sep(),
        E(1, "&On Point / Curve / Plane", Command.OnEntity, 'o'),
        E(1, "E&qual Length / Radius", Command.Equal, 'q'),
        E(1, "Length / Arc Ra&tio", Command.Ratio, 'z'),
        E(1, "Length / Arc Diff&erence", Command.Difference, 'j'),
        E(1, "At &Midpoint", Command.AtMidpoint, 'm'),
        E(1, "S&ymmetric", Command.Symmetric, 'y'),
        E(1, "Para&llel / Tangent", Command.Parallel, 'l'),
        E(1, "&Perpendicular", Command.Perpendicular, '['),
        E(1, "Same Orient&ation", Command.OrientedSame, 'x'),
        E(1, "Lock Point Where &Dragged", Command.WhereDragged, ']'),
        Sep(),
        E(1, "Comment", Command.Comment, ';'),
        E(1, "Relation", Command.Relation, '/'),

        E(0, "&Analyze", Command.None),
        E(1, "Measure &Volume", Command.Volume, C | S | 'v'),
        E(1, "Measure A&rea", Command.Area, C | S | 'a'),
        E(1, "Measure &Perimeter", Command.Perimeter, C | S | 'p'),
        E(1, "Show &Interfering Parts", Command.Interference, C | S | 'i'),
        E(1, "Show &Naked Edges", Command.NakedEdges, C | S | 'n'),
        E(1, "Show &Center of Mass", Command.CenterOfMass, C | S | 'c'),
        Sep(),
        E(1, "Show &Underconstrained Points", Command.ShowDof, C | S | 'f'),
        Sep(),
        E(1, "&Trace Point", Command.TracePt, C | S | 't'),
        E(1, "&Stop Tracing...", Command.StopTracing, C | S | 's'),
        E(1, "Step &Dimension...", Command.StepDim, C | S | 'd'),

        E(0, "CA&M", Command.None),
        E(1, "&Face Milling...", Command.CamFaceMill),
        E(1, "&Pocket...", Command.CamPocket),
        E(1, "&Adaptive Clearing...", Command.CamAdaptive),
        E(1, "&Contour (Profile)...", Command.CamContour),
        E(1, "&Drilling...", Command.CamDrill),
        E(1, "&Engraving...", Command.CamEngrave),
        E(1, "&V-Carving...", Command.CamVCarve),
        Sep(),
        E(1, "3d &Finishing (Drop Cutter)...", Command.CamDropCutter),
        E(1, "3d &Waterline...", Command.CamWaterline),
        Sep(),
        E(1, "&Show Toolpath", Command.CamShowToolpath, 0, KC),
        E(1, "C&lear Toolpath", Command.CamClearToolpath),
        E(1, "E&xport G-code...", Command.CamExportGCode),

        E(0, "&Image Relief", Command.None),
        E(1, "&Relief from Image...", Command.ReliefCreate),
        E(1, "&G-code for Relief...", Command.ReliefGCode),

        E(0, "&TechDraw", Command.None),
        E(1, "TechDraw &Window", Command.TechDrawWindow),
        E(1, "&New Drawing Page", Command.TechDrawNewPage),
        Sep(),
        E(1, "Insert &View of the Model", Command.TechDrawView),
        E(1, "Insert &Projection Group", Command.TechDrawProjGroup),
        Sep(),
        E(1, "&Export Page...", Command.TechDrawExport),

        E(0, "Macr&o", Command.None),
        E(1, "&Macro Editor...", Command.MacroEditor),
        E(1, "&Run Macro File...", Command.MacroRunFile),
        E(1, "Run Macro from &Library", Command.MacroList),
        Sep(),
        E(1, "Open Macros &Folder", Command.MacroFolder),

        E(0, "&Help", Command.None),
        E(1, "&Language", Command.Locale),
        E(1, "&Website / Manual", Command.Website),
        E(1, "&Go to GitHub commit", Command.GitHub),
        E(1, "&About", Command.About),
    };

    public static Accel AcceleratorFor(Command cmd)
    {
        foreach(var m in Main) if(m.Cmd == cmd) return m.Accel;
        return default;
    }

    public static MenuEntry Find(Command cmd)
    {
        foreach(var m in Main) if(m.Cmd == cmd) return m;
        return null;
    }
}
