using System.Globalization;
using System.Text;
using SolveSpace.CAM;
using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpace.Surfaces;
using SolveSpaceCad.Model;
using SolveSpaceCad.UI;

namespace SolveSpaceCad.Cam;

/// <summary>
/// The machine's coordinate system in the model: the origin and the X, Y and Z axes. It is the
/// active workplane, or the model's own axes when no workplane is active.
/// </summary>
public readonly record struct MachineFrame(Vector Origin, Vector U, Vector V, Vector N)
{
    public static readonly MachineFrame ModelAxes = new(Vector.Zero, Vector.UnitX, Vector.UnitY, Vector.UnitZ);

    public Vector ToMachine(Vector p)
    {
        Vector d = p.Minus(Origin);
        return new Vector(d.Dot(U), d.Dot(V), d.Dot(N));
    }

    public Vector ToModel(Vector p) => Origin.Plus(U.ScaledBy(p.X)).Plus(V.ScaledBy(p.Y)).Plus(N.ScaledBy(p.Z));
}

/// <summary>What an operation works on, taken from the sketch on the UI thread.</summary>
public sealed class CamInput
{
    public MachineFrame Frame = MachineFrame.ModelAxes;
    /// <summary>The curves, in machine coordinates.</summary>
    public SBezierList Curves = new();
    /// <summary>The triangles of the solid model, in machine coordinates.</summary>
    public List<(Vector a, Vector b, Vector c)> Triangles = new();
    public bool FromSelection;
    public string WorkplaneName;
    public double ModelZMin = double.NaN, ModelZMax = double.NaN;
    public bool HasModel => Triangles.Count > 0;
}

/// <summary>One straight move of the toolpath, in model coordinates, for the preview.</summary>
public readonly record struct ToolpathSegment(Vector A, Vector B, bool Rapid);

/// <summary>A generated toolpath: the program, and the preview drawn in the graphics window.</summary>
public sealed class CamResult
{
    public CamSettings Settings;
    public Toolpath Path;
    public MachineFrame Frame;
    public List<ToolpathSegment> Segments = new();
    public double CutLength, RapidLength, CutMinutes;
    /// <summary>A whole program made elsewhere (Image Relief); exported as it is.</summary>
    public string Program;
}

/// <summary>
/// The CAM module: builds toolpaths with SolveSpace.Net.CAM from the active group's sketch or
/// solid, keeps the last one for the preview, and writes it as G-code.
/// </summary>
public static class CamJob
{
    const double ChordTol = 0.01;
    const int MaxPreviewSegments = 400_000;

    static readonly Dictionary<CamOp, CamSettings> _settings = new();

    /// <summary>The last generated toolpath, or null.</summary>
    public static CamResult Current { get; private set; }
    public static bool ShowToolpath { get; set; } = true;

    /// <summary>The settings last used for this operation (each operation keeps its own).</summary>
    public static CamSettings SettingsFor(CamOp op, CamInput input)
    {
        if(_settings.TryGetValue(op, out CamSettings s)) return s.Clone();
        s = CamSettings.Defaults(op);
        if(s.Is3d && input.HasModel) {
            s.Top = Math.Round(input.ModelZMax, 3);
            s.Bottom = Math.Round(input.ModelZMin, 3);
            s.SafeHeight = Math.Round(input.ModelZMax + 5, 3);
        }
        return s;
    }

    public static void Remember(CamSettings s) => _settings[s.Op] = s.Clone();

    public static void Clear() => Current = null;

    public static void SetCurrent(CamResult r) => Current = r;

    /// <summary>A finished G-code program as the current toolpath: its moves are drawn in the model,
    /// with the work zero at <paramref name="workZero"/>, and CAM → Export G-code writes it as it is.</summary>
    public static CamResult FromProgram(string gcode, Vector workZero, double safeZ, double feed, CamOp op)
    {
        var s = CamSettings.Defaults(op);
        s.SafeHeight = safeZ; s.Feed = feed;
        var r = new CamResult {
            Settings = s, Path = Toolpath.ParseGCode(gcode), Program = gcode,
            Frame = new MachineFrame(workZero, Vector.UnitX, Vector.UnitY, Vector.UnitZ),
        };
        BuildPreview(r);
        return r;
    }

    // ---- input ---------------------------------------------------------------------------
    /// <summary>
    /// The curves and the solid of the active group, in the coordinates of the active workplane.
    /// The curves are the selected entities, or else every entity of the group's sketch (for an
    /// extrusion, lathe, revolve or helix, the sketch it was made from).
    /// </summary>
    public static CamInput CollectInput()
    {
        Sketch sk = SS.SK;
        var input = new CamInput();
        Group ag = sk.GetGroupOrNull(sk.ActiveGroup);
        if(ag == null) return input;

        Group sketchGroup = ag;
        if(ag.Type is GroupType.Extrude or GroupType.Lathe or GroupType.Revolve or GroupType.Helix)
            sketchGroup = sk.GetGroupOrNull(ag.OpA) ?? ag;

        // The machine's axes: the active workplane, or else the sketch's own workplane.
        uint wp = SS.GW.LockedInWorkplane() ? SS.GW.ActiveWorkplane() : sketchGroup.ActiveWorkplane;
        Entity w = wp != H_.FreeIn3d ? sk.GetEntityOrNull(wp) : null;
        if(w != null && w.IsWorkplane) {
            Entity n = w.NormalEntity;
            input.Frame = new MachineFrame(w.WorkplaneGetOffset(), n.NormalU(), n.NormalV(), n.NormalN());
            input.WorkplaneName = w.DescriptionString();
        }

        // The curves.
        var world = new SBezierList();
        SS.GW.GroupSelection();
        foreach(uint he in SS.GW.Gs.Entity) {
            Entity e = sk.GetEntityOrNull(he);
            if(e == null || e.IsWorkplane) continue;
            e.GenerateBezierCurves(world);
        }
        input.FromSelection = world.L.Count > 0;
        if(!input.FromSelection) {
            foreach(Entity e in sk.Entities) {
                if(e.Group != sketchGroup.H || e.Construction || e.ForceHidden || e.IsWorkplane) continue;
                e.GenerateBezierCurves(world);
            }
        }
        foreach(SBezier sb in world.L) {
            SBezier c = sb.Clone();
            for(int i = 0; i <= c.Deg; i++) c.Ctrl[i] = input.Frame.ToMachine(sb.Ctrl[i]);
            input.Curves.L.Add(c);
        }

        // The solid.
        ag.GenerateDisplayItems(sk);
        SMesh m = ag.DisplayMesh;
        if(m != null) {
            double zmin = double.MaxValue, zmax = double.MinValue;
            foreach(STriangle t in m.L) {
                Vector a = input.Frame.ToMachine(t.A), b = input.Frame.ToMachine(t.B), c = input.Frame.ToMachine(t.C);
                input.Triangles.Add((a, b, c));
                zmin = Math.Min(zmin, Math.Min(a.Z, Math.Min(b.Z, c.Z)));
                zmax = Math.Max(zmax, Math.Max(a.Z, Math.Max(b.Z, c.Z)));
            }
            if(input.HasModel) { input.ModelZMin = zmin; input.ModelZMax = zmax; }
        }
        return input;
    }

    // ---- generation (may run on a worker thread) ------------------------------------------
    public static MillingCutter MakeCutter(CamSettings s) => s.Tool switch {
        ToolShape.BallEndMill => new BallCutter(s.ToolDiameter, s.ToolLength),
        ToolShape.VBit => new ConeCutter(s.ToolDiameter, s.VAngle / 2 * Math.PI / 180, s.ToolLength),
        _ => new CylCutter(s.ToolDiameter, s.ToolLength),
    };

    public static CamResult Generate(CamSettings s, CamInput input)
    {
        Validate(s, input);
        MillingCutter cutter = MakeCutter(s);
        Toolpath tp;
        try {
            tp = Run(s, input, cutter);
        } catch(ArgumentException ex) {
            // Bad input for the operation, such as open curves for a pocket: tell the user.
            throw new InvalidOperationException(ex.Message, ex);
        }
        if(tp == null || tp.Count == 0)
            throw new InvalidOperationException("The operation made no toolpath. Check that the tool fits the shape and the depths.");
        var r = new CamResult { Settings = s.Clone(), Path = tp, Frame = input.Frame };
        BuildPreview(r);
        return r;
    }

    static Toolpath Run(CamSettings s, CamInput input, MillingCutter cutter) =>
        s.Op switch {
            CamOp.FaceMilling => FaceMill(s, input, cutter),
            CamOp.Pocket => PocketOp(s, input, cutter),
            CamOp.Adaptive => AdaptiveOp(s, input, cutter),
            CamOp.Contour => ContourOp(s, input, cutter),
            CamOp.Drilling => DrillOp(s, input),
            CamOp.Engraving => EngraveOp(s, input),
            CamOp.VCarving => VCarveOp(s, input, cutter),
            CamOp.DropCutter => DropCutterOp(s, input, cutter),
            CamOp.Waterline => WaterlineOp(s, input, cutter),
            _ => throw new InvalidOperationException("Unknown operation."),
        };

    static void Validate(CamSettings s, CamInput input)
    {
        if(s.ToolDiameter <= 0) throw new InvalidOperationException("The tool diameter must be greater than zero.");
        if(s.Feed <= 0 || s.PlungeFeed <= 0) throw new InvalidOperationException("The feeds must be greater than zero.");
        if(s.Bottom > s.Top) throw new InvalidOperationException("The bottom must not be above the top.");
        if(s.SafeHeight <= s.Top) throw new InvalidOperationException("The safe height must be above the top.");
        if(s.Is3d) {
            if(!input.HasModel) throw new InvalidOperationException("The active group has no solid model to machine.");
        } else if(input.Curves.L.Count == 0 && !(s.Op == CamOp.FaceMilling && input.HasModel)) {
            throw new InvalidOperationException("There are no curves to machine. Select entities, or activate a group with a sketch.");
        }
        if(s.Op == CamOp.VCarving && s.Tool != ToolShape.VBit)
            throw new InvalidOperationException("V-carving needs a V-bit.");
        if(s.Tool == ToolShape.VBit && (s.VAngle <= 0 || s.VAngle >= 180))
            throw new InvalidOperationException("The V-bit angle must be between 0 and 180 degrees.");
    }

    static double? StepDownOrNull(CamSettings s) => s.StepDown > 0 ? s.StepDown : null;
    static double StepDownOrFull(CamSettings s) => s.StepDown > 0 ? s.StepDown : Math.Max(s.Top - s.Bottom, 1e-3);

    static Toolpath FaceMill(CamSettings s, CamInput input, MillingCutter cutter)
    {
        FaceMilling f;
        if(input.Curves.L.Count > 0) f = FaceMilling.FromCurves(input.Curves, ChordTol);
        else {
            BBox bb = STLSurf.FromTriangles(input.Triangles).Bb;
            f = new FaceMilling(bb.MinP.X, bb.MinP.Y, bb.MaxP.X, bb.MaxP.Y);
        }
        f.SetCutter(cutter);
        f.Top = s.Top; f.Bottom = s.Bottom; f.StepDown = StepDownOrNull(s);
        if(s.Stepover > 0) f.Stepover = s.Stepover;
        f.Angle = s.Angle; f.Climb = s.Climb;
        f.Feed = s.Feed; f.PlungeFeed = s.PlungeFeed; f.SafeHeight = s.SafeHeight;
        f.Run();
        return f.GetPath();
    }

    static Toolpath PocketOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        Pocket p = Pocket.FromCurves(input.Curves, ChordTol);
        p.SetCutter(cutter);
        if(s.Stepover > 0) p.Stepover = Math.Min(s.Stepover, s.ToolDiameter);
        p.Pattern = s.Zigzag ? PocketPattern.Zigzag : PocketPattern.Offset;
        p.Angle = s.Angle; p.Allowance = s.Allowance; p.Climb = s.Climb;
        p.SetDepths(s.Top, s.Bottom, StepDownOrFull(s));
        p.Feed = s.Feed; p.PlungeFeed = s.PlungeFeed; p.SafeHeight = s.SafeHeight;
        p.Run();
        return p.GetPath();
    }

    static Toolpath AdaptiveOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        AdaptiveClearing a = AdaptiveClearing.FromCurves(input.Curves, ChordTol);
        a.SetCutter(cutter);
        if(s.Stepover > 0) a.Stepover = s.Stepover;
        a.Allowance = s.Allowance; a.Climb = s.Climb;
        a.SetDepths(s.Top, s.Bottom, StepDownOrFull(s));
        a.Feed = s.Feed; a.PlungeFeed = s.PlungeFeed; a.SafeHeight = s.SafeHeight;
        a.Run();
        return a.GetPath();
    }

    static Toolpath ContourOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        ContourMilling c = ContourMilling.FromCurves(input.Curves, ChordTol);
        c.SetCutter(cutter);
        c.Top = s.Top; c.Bottom = s.Bottom; c.StepDown = StepDownOrNull(s);
        c.MaterialInside = s.OutsideOfShape;
        c.Allowance = s.Allowance; c.Climb = s.Climb;
        c.TabCount = Math.Max(0, s.TabCount); c.TabHeight = s.TabHeight;
        c.Feed = s.Feed; c.PlungeFeed = s.PlungeFeed; c.SafeHeight = s.SafeHeight;
        c.Run();
        return c.GetPath();
    }

    static Toolpath DrillOp(CamSettings s, CamInput input)
    {
        Drilling d = Drilling.FromCurves(input.Curves);
        if(d.Holes.Count == 0) throw new InvalidOperationException("There are no full circles to drill.");
        d.Cycle = s.Cycle;
        d.Top = s.Top; d.Bottom = s.Bottom;
        if(s.Cycle is DrillCycle.Peck or DrillCycle.ChipBreak) d.PeckDepth = s.PeckDepth > 0 ? s.PeckDepth : null;
        d.Feed = s.Feed; d.SafeHeight = s.SafeHeight;
        d.SpindleSpeed = s.SpindleSpeed;
        d.ToolDiameter = s.ToolDiameter;
        d.Run();
        return d.GetPath();
    }

    static Toolpath EngraveOp(CamSettings s, CamInput input)
    {
        Engraving e = Engraving.FromCurves(input.Curves, ChordTol);
        e.Top = s.Top; e.Depth = s.Top - s.Bottom; e.StepDown = StepDownOrNull(s);
        e.Feed = s.Feed; e.PlungeFeed = s.PlungeFeed; e.SafeHeight = s.SafeHeight;
        e.Run();
        return e.GetPath();
    }

    static Toolpath VCarveOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        VCarving v = VCarving.FromCurves(input.Curves, ChordTol);
        v.SetCutter(cutter);
        v.Top = s.Top;
        if(s.Top - s.Bottom > 0) v.MaxDepth = s.Top - s.Bottom;
        if(s.Stepover > 0) v.Stepover = s.Stepover;
        v.Climb = s.Climb;
        v.Feed = s.Feed; v.PlungeFeed = s.PlungeFeed; v.SafeHeight = s.SafeHeight;
        v.Run();
        return v.GetPath();
    }

    static Toolpath DropCutterOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        STLSurf surf = STLSurf.FromTriangles(input.Triangles);
        return CamOperations.DropCutterPath(surf, cutter, stepover: s.Stepover > 0 ? s.Stepover : s.ToolDiameter * 0.1,
            angle: s.Angle, sampling: s.Sampling > 0 ? s.Sampling : 0.3, minZ: s.Bottom,
            safeHeight: s.SafeHeight, feed: s.Feed, plungeFeed: s.PlungeFeed);
    }

    static Toolpath WaterlineOp(CamSettings s, CamInput input, MillingCutter cutter)
    {
        STLSurf surf = STLSurf.FromTriangles(input.Triangles);
        // The top level is just below the top: a waterline at the very top touches nothing.
        double top = Math.Min(s.Top, input.ModelZMax - 1e-3);
        List<double> levels = CamOperations.ZLevels(top, s.Bottom, StepDownOrFull(s));
        return CamOperations.WaterlinePath(surf, cutter, levels, sampling: s.Sampling > 0 ? s.Sampling : 0.5,
            safeHeight: s.SafeHeight, feed: s.Feed, plungeFeed: s.PlungeFeed, climb: s.Climb);
    }

    // ---- preview ----------------------------------------------------------------------------
    /// <summary>The moves of the program as straight segments in the model: arcs and helixes are
    /// split into short lines, canned cycles into the moves they stand for.</summary>
    static void BuildPreview(CamResult r)
    {
        Toolpath tp = r.Path.HasCannedCycles ? r.Path.ExpandCannedCycles() : r.Path;
        double x = 0, y = 0, z = r.Settings.SafeHeight;
        bool known = false;
        double feed = r.Settings.Feed;
        void Seg(Vector a, Vector b, bool rapid)
        {
            double len = b.Minus(a).Magnitude();
            if(rapid) r.RapidLength += len;
            else { r.CutLength += len; r.CutMinutes += len / Math.Max(feed, 1e-6); }
            if(r.Segments.Count < MaxPreviewSegments)
                r.Segments.Add(new ToolpathSegment(r.Frame.ToModel(a), r.Frame.ToModel(b), rapid));
        }
        foreach(ToolpathCommand c in tp.Commands) {
            if(!c.IsMove) continue;
            if(c.F.HasValue) feed = c.F.Value;
            var from = new Vector(x, y, z);
            double nx = c.X ?? x, ny = c.Y ?? y, nz = c.Z ?? z;
            var to = new Vector(nx, ny, nz);
            string name = c.NormalizedName;
            bool arc = (name is "G2" or "G3") && (c.I.HasValue || c.J.HasValue);
            if(!known) {
                // The first move starts from an unknown position: draw nothing up to it.
                x = nx; y = ny; z = nz;
                known = c.X.HasValue && c.Y.HasValue;
                continue;
            }
            if(arc) {
                double cx = x + (c.I ?? 0), cy = y + (c.J ?? 0);
                double rad = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                double a0 = Math.Atan2(y - cy, x - cx), a1 = Math.Atan2(ny - cy, nx - cx);
                bool ccw = name == "G3";
                double sweep = ccw ? a1 - a0 : a0 - a1;
                while(sweep <= 1e-9) sweep += 2 * Math.PI;
                int n = Math.Clamp((int)Math.Ceiling(sweep * rad / 0.5), 4, 360);
                Vector prev = from;
                for(int i = 1; i <= n; i++) {
                    double t = (double)i / n;
                    double ang = a0 + (ccw ? 1 : -1) * sweep * t;
                    Vector p = i == n ? to : new Vector(cx + rad * Math.Cos(ang), cy + rad * Math.Sin(ang), z + (nz - z) * t);
                    Seg(prev, p, false);
                    prev = p;
                }
            } else if(!from.Equals(to)) {
                Seg(from, to, name == "G0");
            }
            x = nx; y = ny; z = nz;
        }
    }

    // ---- G-code -------------------------------------------------------------------------------
    /// <summary>The whole program: a header (units, spindle), the moves, and an end.</summary>
    public static string ProgramText(CamResult r)
    {
        if(r.Program != null) return r.Program;
        CamSettings s = r.Settings;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        string name = SS.SaveFile != null ? Path.GetFileNameWithoutExtension(SS.SaveFile) : "untitled";
        sb.AppendLine($"(SolveSpace CAD: {CamSettings.Title(s.Op)} of {Sanitize(name)})");
        string tool = s.Op == CamOp.Drilling ? "drill" : s.Tool switch {
            ToolShape.BallEndMill => "ball end mill", ToolShape.VBit => string.Format(inv, "{0:0.##} deg V-bit", s.VAngle),
            _ => "flat end mill",
        };
        sb.AppendLine(string.Format(inv, "(Tool: {0:0.###} mm {1})", s.ToolDiameter, tool));
        sb.AppendLine(string.Format(inv, "(Top Z{0:0.###}, bottom Z{1:0.###}, safe Z{2:0.###})", s.Top, s.Bottom, s.SafeHeight));
        sb.AppendLine("G21 G90 G17 G40 G49 G80 G94");
        sb.AppendLine(string.Format(inv, "G0 Z{0:0.###}", s.SafeHeight));
        if(s.SpindleSpeed > 0) sb.AppendLine(string.Format(inv, "M3 S{0:0}", s.SpindleSpeed));
        string moves = r.Path.ToGCode(4).TrimEnd();
        sb.Append(moves).AppendLine();
        string retract = string.Format(inv, "G0 Z{0:0.###}", s.SafeHeight);
        if(!moves.EndsWith(retract, StringComparison.Ordinal)) sb.AppendLine(retract);
        if(s.SpindleSpeed > 0) sb.AppendLine("M5");
        sb.AppendLine("M30");
        return sb.ToString();
    }

    static string Sanitize(string s) => s.Replace('(', '[').Replace(')', ']');

    public static void WriteGCode(CamResult r, string file) => File.WriteAllText(file, ProgramText(r));

    public static string Summary(CamResult r)
    {
        var inv = CultureInfo.InvariantCulture;
        int lines = r.Path.Count;
        double rapidMin = r.RapidLength / 5000.0;   // a typical rapid rate, for the estimate
        return string.Format(inv,
            "{0}: {1} moves.\nCutting {2:0.#} mm, rapid {3:0.#} mm.\nEstimated time: {4:0.#} min.",
            CamSettings.Title(r.Settings.Op), lines, r.CutLength, r.RapidLength, r.CutMinutes + rapidMin)
            + (r.Segments.Count >= MaxPreviewSegments ? "\nThe preview shows only part of the toolpath." : "");
    }
}
