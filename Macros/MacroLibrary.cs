namespace SolveSpaceCad.Macros;

/// <summary>
/// The macros folder (%APPDATA%\SolveSpaceCad\Macros): the .csx files listed in the Macro menu.
/// The first time it is used it gets a few example macros.
/// </summary>
public static class MacroLibrary
{
    public static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolveSpaceCad", "Macros");

    /// <summary>The folder, created with the examples when it does not exist yet.</summary>
    public static string EnsureFolder()
    {
        string dir = Folder;
        if(!Directory.Exists(dir)) {
            Directory.CreateDirectory(dir);
            foreach(var (name, code) in Examples) File.WriteAllText(Path.Combine(dir, name), code);
        }
        return dir;
    }

    /// <summary>The macros of the folder, by name.</summary>
    public static List<string> List()
    {
        try {
            return Directory.GetFiles(EnsureFolder(), "*.csx").OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToList();
        } catch(Exception) {
            return new List<string>();
        }
    }

    /// <summary>The text of a new macro.</summary>
    public const string Template =
"""
// A C# macro for SolveSpaceCad. Everything of the macro API can be used without a prefix:
//   Print, Line, Circle, Rectangle, Extrude, NewSketch, Cam, Relief, Save, ...
// Press Ctrl+Space for the list, F5 to run. The whole run is undone with one Undo.

Print("Groups:", Groups.Count);

""";

    public static readonly (string Name, string Code)[] Examples = {
        ("Plate with holes.csx",
"""
// A 80 x 50 mm plate, 6 mm thick, with a hole near each corner.
double w = 80, h = 50, t = 6, d = 6, margin = 8;

New();
NewSketch(XY);
var r = Rectangle(0, 0, w, h);
Length(r.Bottom, w);
Length(r.Left, h);
Coincident(r.Bottom.Start, Origin);

foreach(var (x, y) in new[] { (margin, margin), (w - margin, margin), (w - margin, h - margin), (margin, h - margin) }) {
    var c = Circle(x, y, d / 2);
    Diameter(c, d);
}
Regenerate();
Print("Degrees of freedom:", DegreesOfFreedom);

Extrude(t);
Print("Volume:", Volume, "mm^3");
"""),
        ("Gear outline.csx",
"""
// A simple gear outline: a closed polyline of trapezoid teeth, then extruded.
int teeth = 18;
double rRoot = 30, rTip = 34, depth = 5;

New();
NewSketch(XY);
var pts = new List<(double, double)>();
for(int i = 0; i < teeth; i++) {
    double a = 2 * Math.PI * i / teeth, s = 2 * Math.PI / teeth;
    foreach(var (f, r) in new[] { (0.0, rRoot), (0.15, rTip), (0.45, rTip), (0.6, rRoot) })
        pts.Add((r * Math.Cos(a + f * s), r * Math.Sin(a + f * s)));
}
Polyline(true, pts.ToArray());
Circle(0, 0, 8);
Extrude(depth);
Print("Teeth:", teeth, " volume:", Volume, "mm^3");
"""),
        ("List the model.csx",
"""
// Print the groups of the sketch, with their requests, constraints and solve result.
foreach(var g in Groups) {
    int requests = Sketch.Requests.Count(r => r.Group == g.H);
    int constraints = Sketch.Constraints.Count(c => c.Group == g.H);
    Print($"{g.Name,-20} {g.Type,-18} requests: {requests,3}  constraints: {constraints,3}  dof: {g.SolvedDof}");
}
Print("Triangles of the active solid:", SS.TriangleCount());
"""),
        ("Pocket G-code.csx",
"""
// A pocket toolpath for the curves of the active group's sketch, written next to the sketch.
var r = Cam(CamOp.Pocket, s => {
    s.ToolDiameter = 3;
    s.StepDown = 1;
});
Print(CamJob.Summary(r));
string file = FileName != null ? Path.ChangeExtension(FileName, ".nc") : Resolve("pocket.nc");
ExportGCode(file);
Print("Written:", file);
"""),
        ("Slow loop.csx",
"""
// A long-running macro: await Yield() lets the window redraw and the Stop button work.
NewSketch3d();
for(int i = 0; i < 36; i++) {
    double a = i * Math.PI / 18;
    Line(At(0, 0), new Vector(40 * Math.Cos(a), 40 * Math.Sin(a), i));
    await Yield();
    await Task.Delay(50);
}
Print("Done");
"""),
    };
}
