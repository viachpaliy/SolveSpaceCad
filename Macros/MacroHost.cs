using SolveSpace.Geometry;
using SolveSpaceCad.Cam;
using SolveSpaceCad.Export;
using SolveSpaceCad.Model;
using SolveSpaceCad.Relief;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.Macros;

/// <summary>A point of the sketch, made by a macro: its request and its point entity.</summary>
public readonly record struct SketchPoint(uint Request, uint Entity)
{
    public Vector Position => SS.SK.GetEntity(Entity).PointGetNum();
    public static implicit operator uint(SketchPoint p) => p.Entity;
}

/// <summary>A line segment: the line entity and its two end points.</summary>
public readonly record struct SketchLine(uint Request, uint Entity, uint Start, uint End)
{
    public double Length => SS.SK.GetEntity(Start).PointGetNum().Minus(SS.SK.GetEntity(End).PointGetNum()).Magnitude();
    public static implicit operator uint(SketchLine l) => l.Entity;
}

/// <summary>A circle: the circle entity and its center point.</summary>
public readonly record struct SketchCircle(uint Request, uint Entity, uint Center)
{
    public double Radius => SS.SK.GetEntity(Entity).CircleGetRadiusNum();
    public static implicit operator uint(SketchCircle c) => c.Entity;
}

/// <summary>An arc of a circle: the arc entity, its center and its end points (counter-clockwise
/// from Start to End).</summary>
public readonly record struct SketchArc(uint Request, uint Entity, uint Center, uint Start, uint End)
{
    public static implicit operator uint(SketchArc a) => a.Entity;
}

/// <summary>A rectangle: four line segments, joined at the corners and kept horizontal and vertical.</summary>
public sealed record SketchRectangle(SketchLine Bottom, SketchLine Right, SketchLine Top, SketchLine Left)
{
    public SketchLine[] Sides => new[] { Bottom, Right, Top, Left };
}

/// <summary>
/// What a macro sees: every public member here can be used in a macro without a prefix
/// (<c>Line(0, 0, 10, 0)</c>, <c>Print(Sketch.Groups.Count)</c>). Sketch coordinates are in
/// millimeters; 2d coordinates are in the active workplane (or the XY plane when there is none).
/// The whole model is open too: <see cref="Sketch"/>, <see cref="GW"/>, <see cref="SS"/> and the
/// classes of the CAM and Image Relief modules.
/// </summary>
public class MacroHost
{
    readonly Action<string> _output;
    readonly CancellationToken _cancel;
    bool _sketchUnsaved;

    /// <param name="sketchUnsaved">Whether the sketch had unsaved changes when the macro started:
    /// then New and Open don't drop them unless asked to.</param>
    public MacroHost(Action<string> output, CancellationToken cancel, string macroFile = null, bool sketchUnsaved = false)
    {
        _output = output;
        _cancel = cancel;
        MacroFile = macroFile;
        _sketchUnsaved = sketchUnsaved;
    }

    void CheckDiscard(bool discardChanges)
    {
        if(_sketchUnsaved && !discardChanges)
            throw new InvalidOperationException("The sketch has unsaved changes. Save it first, or pass discardChanges: true.");
        _sketchUnsaved = false;
    }

    /// <summary>The file of the macro that is running, or null for an unsaved one.</summary>
    public string MacroFile { get; }
    /// <summary>The folder of the macro, or the macros folder for an unsaved one.</summary>
    public string MacroDir => MacroFile != null ? Path.GetDirectoryName(MacroFile) : MacroLibrary.Folder;

    // ---- the model ---------------------------------------------------------------------------
    /// <summary>The sketch: groups, requests, entities, constraints and parameters.</summary>
    public Sketch Sketch => SS.SK;
    /// <summary>The graphics window: selection, the active workplane, the view, menu commands.</summary>
    public GraphicsWindow GW => SS.GW;
    public Group ActiveGroup => SS.SK.GetGroup(SS.SK.ActiveGroup);
    public IReadOnlyList<Group> Groups { get { SS.SK.RegenerateGroupOrder(); return SS.SK.GroupsInOrder; } }
    public Group GroupNamed(string name) => SS.SK.Groups.FirstOrDefault(g => g.Name == name)
        ?? throw new ArgumentException($"There is no group named '{name}'.");

    /// <summary>Make <paramref name="g"/> the active group, as clicking its radio button does.</summary>
    public void Activate(Group g)
    {
        Check();
        SS.SK.ActiveGroup = g.H;
        SS.GW.ClearSelection();
        SS.GenerateAll(Sketch.Gen.All);
    }

    public bool InWorkplane => SS.GW.LockedInWorkplane();

    // ---- output -------------------------------------------------------------------------------
    /// <summary>Write a line to the macro output.</summary>
    public void Print(params object[] values) =>
        _output(string.Join(" ", values.Select(v => v switch {
            null => "null",
            double d => d.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture),
            Vector p => $"({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###})",
            _ => v.ToString(),
        })));

    /// <summary>Show a message box (in the program; printed when the macro runs from the command line).</summary>
    public void Message(string text)
    {
        if(SS.Main != null) SS.Message(text);
        else _output(text);
    }

    /// <summary>Throw if the user pressed Stop. The functions here check it themselves; call it
    /// in long loops of your own.</summary>
    public void Check() => _cancel.ThrowIfCancellationRequested();

    /// <summary>Let the window redraw and handle the Stop button: <c>await Yield();</c></summary>
    public async Task Yield()
    {
        Check();
        SS.GW.Invalidate(true);
        await Task.Delay(1, _cancel);
        Check();
    }

    // ---- files ------------------------------------------------------------------------------------
    /// <summary>The file of the sketch, or null while it is unsaved.</summary>
    public string FileName => SS.SaveFile;

    /// <summary>A new, empty sketch. If the sketch had unsaved changes before the macro started,
    /// this refuses unless <paramref name="discardChanges"/>.</summary>
    public void New(bool discardChanges = false) { Check(); CheckDiscard(discardChanges); SS.NewFile(); SS.UndoClear(); }

    /// <summary>Open a sketch, relative to the macro's folder; as <see cref="New"/> for unsaved changes.</summary>
    public void Open(string file, bool discardChanges = false)
    {
        Check();
        CheckDiscard(discardChanges);
        if(!SS.LoadFile(Resolve(file))) throw new IOException("Couldn't read " + file);
        SS.UndoClear();
    }

    /// <summary>Save the sketch, to <paramref name="file"/> or to its own file.</summary>
    public void Save(string file = null)
    {
        Check();
        file = file != null ? Resolve(file) : SS.SaveFile ?? throw new InvalidOperationException("The sketch has no file yet: give one.");
        if(!SS.SaveTo(file)) throw new IOException("Couldn't write " + file);
    }

    /// <summary>A path relative to the macro's folder made absolute.</summary>
    public string Resolve(string file) => Path.GetFullPath(Path.Combine(MacroDir, file));

    /// <summary>The solid of the active group as STL or Wavefront OBJ.</summary>
    public void ExportMesh(string file) { Check(); CadIO.ExportMesh(Resolve(file)); }
    /// <summary>The sketch as seen, as DXF, DWG, SVG or PDF.</summary>
    public void ExportView(string file) { Check(); CadIO.ExportView(Resolve(file)); }
    /// <summary>The entities in 3d, as DXF or DWG.</summary>
    public void ExportWireframe(string file) { Check(); CadIO.ExportWireframe(Resolve(file)); }
    /// <summary>Import the curves of a DXF or DWG file into the active group; the number of requests.</summary>
    public int Import(string file) { Check(); int n = CadIO.Import(Resolve(file)); SS.GenerateAll(); return n; }

    // ---- commands and selection ---------------------------------------------------------------
    /// <summary>Run a menu command, as clicking it does; with the selection made by <see cref="Select"/>.</summary>
    public void Run(Command cmd)
    {
        Check();
        // These open a dialog or need the window; a macro has functions of its own for them.
        if(SS.IsFileCommand(cmd))
            throw new NotSupportedException($"Run({cmd}) opens a dialog. Use New, Open, Save, ExportMesh, ExportView, " +
                                            "ExportWireframe, Import, Cam, ExportGCode, Relief or ReliefGCode instead.");
        SS.ActivateCommand(cmd);
    }

    /// <summary>Select these entities (points, lines, workplanes…), replacing the selection.</summary>
    public void Select(params uint[] entities)
    {
        Check();
        SS.GW.ClearSelection();
        foreach(uint e in entities) SS.GW.SelectionList.Add(new Selection(e, 0));
    }

    public void ClearSelection() => SS.GW.ClearSelection();

    /// <summary>Solve and regenerate the sketch and its solids.</summary>
    public void Regenerate() { Check(); SS.GenerateAll(Sketch.Gen.All); }

    // ---- sketching ----------------------------------------------------------------------------------
    /// <summary>A point of the active workplane at (x, y) in its coordinates, in 3d; or (x, y, 0)
    /// when no workplane is active.</summary>
    public Vector At(double x, double y)
    {
        if(!SS.GW.LockedInWorkplane()) return new Vector(x, y, 0);
        Entity w = SS.SK.GetEntity(SS.GW.ActiveWorkplane());
        return w.WorkplaneGetOffset().Plus(w.NormalEntity.NormalU().ScaledBy(x)).Plus(w.NormalEntity.NormalV().ScaledBy(y));
    }

    uint NewRequest(RequestType t, bool construction)
    {
        Check();
        uint hr = SS.GW.AddRequest(t, false);
        SS.SK.GetRequestOrNull(hr).Construction = construction;
        return hr;
    }

    static Entity E(uint h) => SS.SK.GetEntity(h);
    static uint RE(uint hr, int i) => H_.RequestEntity(hr, i);

    public SketchPoint Point(double x, double y) => Point(At(x, y));

    public SketchPoint Point(Vector p)
    {
        uint hr = NewRequest(RequestType.DatumPoint, false);
        E(RE(hr, 0)).PointForceTo(p);
        return new SketchPoint(hr, RE(hr, 0));
    }

    public SketchLine Line(double x1, double y1, double x2, double y2, bool construction = false) =>
        Line(At(x1, y1), At(x2, y2), construction);

    public SketchLine Line(Vector a, Vector b, bool construction = false)
    {
        uint hr = NewRequest(RequestType.LineSegment, construction);
        E(RE(hr, 1)).PointForceTo(a);
        E(RE(hr, 2)).PointForceTo(b);
        return new SketchLine(hr, RE(hr, 0), RE(hr, 1), RE(hr, 2));
    }

    /// <summary>Line segments through the points, joined end to end; closed back to the first point
    /// when <paramref name="closed"/>.</summary>
    public SketchLine[] Polyline(bool closed, params (double x, double y)[] points)
    {
        if(points.Length < 2) throw new ArgumentException("A polyline needs at least two points.");
        int n = closed ? points.Length : points.Length - 1;
        var lines = new SketchLine[n];
        for(int i = 0; i < n; i++) {
            var a = points[i]; var b = points[(i + 1) % points.Length];
            lines[i] = Line(a.x, a.y, b.x, b.y);
            if(i > 0) Coincident(lines[i - 1].End, lines[i].Start);
        }
        if(closed && n > 1) Coincident(lines[n - 1].End, lines[0].Start);
        return lines;
    }

    public SketchCircle Circle(double cx, double cy, double radius, bool construction = false)
    {
        uint hr = NewRequest(RequestType.Circle, construction);
        E(RE(hr, 1)).PointForceTo(At(cx, cy));
        Quaternion q = SS.GW.LockedInWorkplane() ? E(SS.GW.ActiveWorkplane()).NormalEntity.NormalGetNum() : Quaternion.Identity;
        E(RE(hr, 32)).NormalForceTo(q);
        E(RE(hr, 64)).DistanceForceTo(radius);
        return new SketchCircle(hr, RE(hr, 0), RE(hr, 1));
    }

    /// <summary>An arc round (cx, cy), counter-clockwise from (x1, y1) to (x2, y2); needs a workplane.
    /// The end is moved onto the circle through the start.</summary>
    public SketchArc Arc(double cx, double cy, double x1, double y1, double x2, double y2, bool construction = false)
    {
        if(!SS.GW.LockedInWorkplane()) throw new InvalidOperationException("Arcs are drawn in a workplane: activate one first.");
        uint hr = NewRequest(RequestType.ArcOfCircle, construction);
        E(RE(hr, 1)).PointForceTo(At(cx, cy));
        E(RE(hr, 2)).PointForceTo(At(x1, y1));
        double r = Math.Sqrt((x1 - cx) * (x1 - cx) + (y1 - cy) * (y1 - cy));
        double a2 = Math.Atan2(y2 - cy, x2 - cx);
        E(RE(hr, 3)).PointForceTo(At(cx + r * Math.Cos(a2), cy + r * Math.Sin(a2)));
        return new SketchArc(hr, RE(hr, 0), RE(hr, 1), RE(hr, 2), RE(hr, 3));
    }

    /// <summary>A rectangle from corner (x1, y1) to corner (x2, y2), with its sides joined and kept
    /// horizontal and vertical; needs a workplane.</summary>
    public SketchRectangle Rectangle(double x1, double y1, double x2, double y2, bool construction = false)
    {
        if(!SS.GW.LockedInWorkplane()) throw new InvalidOperationException("Rectangles are drawn in a workplane: activate one first.");
        double xa = Math.Min(x1, x2), xb = Math.Max(x1, x2), ya = Math.Min(y1, y2), yb = Math.Max(y1, y2);
        SketchLine bottom = Line(xa, ya, xb, ya, construction), right = Line(xb, ya, xb, yb, construction);
        SketchLine top = Line(xb, yb, xa, yb, construction), left = Line(xa, yb, xa, ya, construction);
        Coincident(bottom.End, right.Start); Coincident(right.End, top.Start);
        Coincident(top.End, left.Start); Coincident(left.End, bottom.Start);
        Horizontal(bottom); Horizontal(top); Vertical(left); Vertical(right);
        return new SketchRectangle(bottom, right, top, left);
    }

    /// <summary>Text in a TrueType font, from (x, y) at this height.</summary>
    public uint Text(string text, double x, double y, double height, string font = "BitstreamVeraSans-Roman-builtin.ttf")
    {
        uint hr = NewRequest(RequestType.TtfText, false);
        Request r = SS.SK.GetRequestOrNull(hr);
        r.Str = text;
        r.Font = font;
        r.Generate(SS.SK);
        E(RE(hr, 1)).PointForceTo(At(x, y));
        E(RE(hr, 2)).PointForceTo(At(x, y + height));
        return RE(hr, 0);
    }

    // ---- constraints -----------------------------------------------------------------------------------
    uint Con(ConstraintType t, uint ptA = 0, uint ptB = 0, uint entA = 0, uint entB = 0, double? val = null, bool other = false)
    {
        Check();
        uint hc = SS.GW.Constrain(t, ptA, ptB, entA, entB, other);
        if(val.HasValue) SS.SK.Constraints.First(c => c.H == hc).ValA = val.Value;
        return hc;
    }

    public uint Coincident(uint pointA, uint pointB) => Con(ConstraintType.PointsCoincident, pointA, pointB);
    public uint Horizontal(SketchLine l) => Con(ConstraintType.Horizontal, entA: l.Entity);
    public uint Vertical(SketchLine l) => Con(ConstraintType.Vertical, entA: l.Entity);
    /// <summary>The distance between two points.</summary>
    public uint Distance(uint pointA, uint pointB, double mm) => Con(ConstraintType.PtPtDistance, pointA, pointB, val: mm);
    public uint Length(SketchLine l, double mm) => Distance(l.Start, l.End, mm);
    public uint Diameter(uint circleOrArc, double mm) =>
        Con(ConstraintType.Diameter, entA: circleOrArc, val: mm, other: E(circleOrArc).Type == EntityType.ArcOfCircle);
    public uint Radius(uint circleOrArc, double mm) => Diameter(circleOrArc, 2 * mm);
    public uint Equal(SketchLine a, SketchLine b) => Con(ConstraintType.EqualLengthLines, entA: a.Entity, entB: b.Entity);
    public uint EqualRadius(uint a, uint b) => Con(ConstraintType.EqualRadius, entA: a, entB: b);
    public uint Parallel(SketchLine a, SketchLine b) => Con(ConstraintType.Parallel, entA: a.Entity, entB: b.Entity);
    public uint Perpendicular(SketchLine a, SketchLine b) => Con(ConstraintType.Perpendicular, entA: a.Entity, entB: b.Entity);
    /// <summary>The angle between two lines, in degrees.</summary>
    public uint Angle(SketchLine a, SketchLine b, double degrees) => Con(ConstraintType.Angle, entA: a.Entity, entB: b.Entity, val: degrees);
    public uint OnLine(uint point, SketchLine l) => Con(ConstraintType.PtOnLine, point, entA: l.Entity);
    public uint OnCircle(uint point, uint circleOrArc) => Con(ConstraintType.PtOnCircle, point, entA: circleOrArc);
    public uint Midpoint(uint point, SketchLine l) => Con(ConstraintType.AtMidpoint, point, entA: l.Entity);
    /// <summary>Lock a point where it is.</summary>
    public uint Fix(uint point) => Con(ConstraintType.WhereDragged, point);

    /// <summary>Change the value of a dimension (distance, diameter, angle).</summary>
    public void SetValue(uint constraint, double value)
    {
        Check();
        SS.SK.Constraints.First(c => c.H == constraint).ValA = value;
        SS.SK.MarkGroupDirty(SS.SK.Constraints.First(c => c.H == constraint).Group);
    }

    /// <summary>The origin point of the model.</summary>
    public uint Origin => H_.RequestEntity(H_.ReferenceXY, 1);
    /// <summary>The reference workplanes, for <see cref="NewSketch"/>.</summary>
    public uint XY => H_.RequestEntity(H_.ReferenceXY, 0);
    public uint YZ => H_.RequestEntity(H_.ReferenceYZ, 0);
    public uint ZX => H_.RequestEntity(H_.ReferenceZX, 0);

    // ---- groups -------------------------------------------------------------------------------------
    /// <summary>Extrude the active sketch along its workplane's normal; the new group, which becomes active.</summary>
    public Group Extrude(double depth, CombineAs combine = CombineAs.Union)
    {
        Check();
        if(!SS.GW.LockedInWorkplane()) throw new InvalidOperationException("Extrude a sketch in a workplane: activate one first.");
        Vector n = E(SS.GW.ActiveWorkplane()).NormalEntity.NormalN();
        uint before = SS.SK.ActiveGroup;
        SS.GW.ClearSelection();
        SS.GW.MenuGroup(Command.GroupExtrude);
        Group g = SS.SK.GetGroup(SS.SK.ActiveGroup);
        if(g.H == before) throw new InvalidOperationException("The sketch could not be extruded.");
        g.MeshCombine = combine;
        // One-sided: the far face is at twice the extrusion's parameter vector.
        Vector t = n.ScaledBy(depth / 2);
        SS.SK.GetParam(g.Param(0)).Value = t.X;
        SS.SK.GetParam(g.Param(1)).Value = t.Y;
        SS.SK.GetParam(g.Param(2)).Value = t.Z;
        foreach(Group gi in SS.SK.Groups) gi.Clean = false;
        SS.GenerateAll(Sketch.Gen.All);
        return g;
    }

    /// <summary>A new sketch in a workplane through a point, parallel to the active view's nearest
    /// coordinate plane; or a copy of a workplane, when one is given.</summary>
    public Group NewSketch(uint pointOrWorkplane)
    {
        Check();
        Select(pointOrWorkplane);
        SS.GW.MenuGroup(Command.GroupWrkpl);
        return ActiveGroup;
    }

    /// <summary>A new sketch in 3d.</summary>
    public Group NewSketch3d()
    {
        Check();
        SS.GW.ClearSelection();
        SS.GW.MenuGroup(Command.Group3d);
        return ActiveGroup;
    }

    /// <summary>The entities of a group (points, lines, faces, the workplane…).</summary>
    public IEnumerable<Entity> EntitiesOf(Group g) => SS.SK.Entities.Where(e => e.Group == g.H);

    // ---- analysis ----------------------------------------------------------------------------------
    public double Volume { get { ActiveGroup.GenerateDisplayItems(SS.SK); return ActiveGroup.DisplayMesh?.CalculateVolume() ?? 0; } }
    public double Area => ActiveGroup.PolyErrorHow == PolyError.Good ? Math.Abs(ActiveGroup.PolyLoops.SignedArea()) : 0;
    public int DegreesOfFreedom => ActiveGroup.SolvedDof;

    // ---- CAM -------------------------------------------------------------------------------------------
    /// <summary>Generate a CAM toolpath for the active group, as the CAM menu does, with the
    /// operation's settings changed by <paramref name="settings"/>; it becomes the shown toolpath.</summary>
    public CamResult Cam(CamOp op, Action<CamSettings> settings = null)
    {
        Check();
        CamInput input = CamJob.CollectInput();
        CamSettings s = CamJob.SettingsFor(op, input);
        settings?.Invoke(s);
        CamResult r = CamJob.Generate(s, input);
        CamJob.SetCurrent(r);
        CamJob.ShowToolpath = true;
        SS.GW.Invalidate(true);
        return r;
    }

    /// <summary>Write the shown toolpath (or <paramref name="result"/>) as G-code.</summary>
    public void ExportGCode(string file, CamResult result = null)
    {
        Check();
        CamResult r = result ?? CamJob.Current ?? throw new InvalidOperationException("There is no toolpath to export.");
        CamJob.WriteGCode(r, Resolve(file));
    }

    // ---- Image Relief ----------------------------------------------------------------------------------
    /// <summary>Relief from Image: the relief mesh of a grayscale image, saved as STL and linked as a
    /// new group. The width follows the image's aspect ratio unless given.</summary>
    public Group Relief(string image, double length = 100, double? width = null, double height = 5, double baseThickness = 1,
                        int resolution = 300, bool invert = false, bool closed = true)
    {
        Check();
        image = Resolve(image);
        var (iw, ih) = ReliefMesh.ImageSize(image);
        var v = new ReliefSize(length, width ?? length * ih / (double)iw, height, baseThickness, resolution, invert, closed, width == null);
        string stl = ReliefJob.StlPathFor(image);
        ReliefJob.WriteStl(image, v, stl);
        return ReliefJob.Link(stl);
    }

    /// <summary>G-code for Relief: the toolpath of a relief (or of the active group's solid), with
    /// the settings changed by <paramref name="settings"/>, written to <paramref name="file"/>.</summary>
    public ReliefGCodeResult ReliefGCode(string file, Action<ReliefGCodeSettings> settings = null, Group relief = null)
    {
        Check();
        var s = new ReliefGCodeSettings { File = Resolve(file) };
        settings?.Invoke(s);
        s.File = Resolve(s.File);
        List<ReliefMeshSource> meshes = ReliefJob.MeshSources();
        ReliefMeshSource src = relief != null
            ? meshes.FirstOrDefault(m => ReferenceEquals(m.Mesh, relief.ThisMesh))
            : meshes.LastOrDefault(m => !m.Label.StartsWith("Solid model", StringComparison.Ordinal)) ?? meshes.LastOrDefault();
        if(src == null) throw new InvalidOperationException("There is no mesh to make G-code for.");
        ReliefGCodeResult r = ReliefJob.GenerateGCode(src.Mesh, s, src.Title, msg => _output("  " + msg));
        if(s.Preview) {
            CamJob.SetCurrent(CamJob.FromProgram(r.Text, r.Origin, r.Stats.Safe, s.Feed, CamOp.DropCutter));
            CamJob.ShowToolpath = true;
            SS.GW.Invalidate(true);
        }
        return r;
    }
}
