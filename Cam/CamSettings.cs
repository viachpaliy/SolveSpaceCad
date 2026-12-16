using SolveSpace.CAM;

namespace SolveSpaceCad.Cam;

/// <summary>The machining operations offered in the CAM menu.</summary>
public enum CamOp
{
    // 2.5D, from the curves of the sketch
    FaceMilling, Pocket, Adaptive, Contour, Drilling, Engraving, VCarving,
    // 3D, from the solid model
    DropCutter, Waterline,
}

public enum ToolShape { FlatEndMill, BallEndMill, VBit }

/// <summary>
/// The settings of one CAM operation: the tool, the depths, the feeds and the options of the
/// operation. Lengths are in millimeters, feeds in mm/min, angles in degrees. Heights are
/// along the machine's Z axis, which is the normal of the active workplane (or the model's Z).
/// </summary>
public sealed class CamSettings
{
    public CamOp Op;

    // Tool
    public ToolShape Tool = ToolShape.FlatEndMill;
    public double ToolDiameter = 6;
    public double ToolLength = 30;
    /// <summary>The included angle of a V-bit, as tool catalogs give it (90 for a 90° bit).</summary>
    public double VAngle = 90;

    // Heights
    public double Top = 0;
    public double Bottom = -3;
    public double StepDown = 1;
    public double SafeHeight = 5;

    // Feeds and speeds
    public double Feed = 800;
    public double PlungeFeed = 200;
    public double SpindleSpeed = 12000;

    // Operation options
    public double Stepover = 2.4;
    public double Allowance = 0;
    public bool Climb = true;
    public bool Zigzag;                 // Pocket: zigzag instead of offset rings
    public double Angle;                // Pocket zigzag, face milling, drop-cutter raster
    public bool OutsideOfShape = true;  // Contour: cut round the outside (false: inside a pocket)
    public int TabCount;                // Contour
    public double TabHeight = 1;        // Contour
    public DrillCycle Cycle = DrillCycle.Peck;
    public double PeckDepth = 2;
    public double Sampling = 0.3;       // 3D operations

    public bool Is3d => Op is CamOp.DropCutter or CamOp.Waterline;

    public CamSettings Clone() => (CamSettings)MemberwiseClone();

    public static string Title(CamOp op) => op switch {
        CamOp.FaceMilling => "Face Milling",
        CamOp.Pocket => "Pocket",
        CamOp.Adaptive => "Adaptive Clearing",
        CamOp.Contour => "Contour (Profile)",
        CamOp.Drilling => "Drilling",
        CamOp.Engraving => "Engraving",
        CamOp.VCarving => "V-Carving",
        CamOp.DropCutter => "3D Finishing (Drop Cutter)",
        CamOp.Waterline => "3D Waterline",
        _ => op.ToString(),
    };

    /// <summary>Reasonable starting values for each operation.</summary>
    public static CamSettings Defaults(CamOp op)
    {
        var s = new CamSettings { Op = op };
        switch(op) {
            case CamOp.FaceMilling:
                s.ToolDiameter = 25; s.Top = 1; s.Bottom = 0; s.StepDown = 0.5; s.Stepover = 17.5; s.Feed = 1200;
                break;
            case CamOp.Adaptive:
                s.Stepover = 1.2; s.StepDown = 3; s.Feed = 1500;
                break;
            case CamOp.Contour:
                s.StepDown = 1.5;
                break;
            case CamOp.Drilling:
                s.ToolDiameter = 5; s.Bottom = -10; s.Feed = 150; s.SpindleSpeed = 3000;
                break;
            case CamOp.Engraving:
                s.Tool = ToolShape.VBit; s.ToolDiameter = 3; s.Bottom = -0.3; s.StepDown = 0.3; s.Feed = 600;
                break;
            case CamOp.VCarving:
                s.Tool = ToolShape.VBit; s.ToolDiameter = 6; s.Bottom = -3; s.Stepover = 0.5; s.Feed = 600;
                break;
            case CamOp.DropCutter:
                s.Tool = ToolShape.BallEndMill; s.Stepover = 0.5; s.Angle = 0; s.Feed = 1200;
                break;
            case CamOp.Waterline:
                s.StepDown = 1; s.Feed = 1200;
                break;
        }
        return s;
    }
}
