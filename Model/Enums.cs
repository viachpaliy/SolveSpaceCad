// The enumerations of the SolveSpace sketch, with the same numeric values as
// in the original (src/sketch.h), since they are what the .slvs file stores.
namespace SolveSpaceCad.Model;

public enum GroupType : int
{
    Drawing3d = 5000,
    DrawingWorkplane = 5001,
    Extrude = 5100,
    Lathe = 5101,
    Revolve = 5102,
    Helix = 5103,
    Rotate = 5200,
    Translate = 5201,
    Linked = 5300,
}

public enum GroupSubtype : int
{
    None = 0,
    WorkplaneByPointOrtho = 6000,
    WorkplaneByLineSegments = 6001,
    WorkplaneByPointNormal = 6002,
    OneSided = 7000,
    TwoSided = 7001,
    OneSkewed = 7004,
    TwoSkewed = 7005,
}

public enum CombineAs : int
{
    Union = 0,
    Difference = 1,
    Assemble = 2,
    Intersection = 3,
}

public enum RequestType : int
{
    None = 0,
    Workplane = 100,
    DatumPoint = 101,
    LineSegment = 200,
    Cubic = 300,
    CubicPeriodic = 301,
    Circle = 400,
    ArcOfCircle = 500,
    TtfText = 600,
    Image = 700,
    NamedParameter = 800,
    NamedConstParam = 801,
    NamedLinkParam = 802,
}

public enum EntityType : int
{
    None = 0,
    PointIn3d = 2000,
    PointIn2d = 2001,
    PointNTrans = 2010,
    PointNRotTrans = 2011,
    PointNCopy = 2012,
    PointNRotAa = 2013,
    PointNRotAxisTrans = 2014,

    NormalIn3d = 3000,
    NormalIn2d = 3001,
    NormalNCopy = 3010,
    NormalNRot = 3011,
    NormalNRotAa = 3012,

    Distance = 4000,
    DistanceNCopy = 4001,

    FaceNormalPt = 5000,
    FaceXprod = 5001,
    FaceNRotTrans = 5002,
    FaceNTrans = 5003,
    FaceNRotAa = 5004,
    FaceRotNormalPt = 5005,
    FaceNRotAxisTrans = 5006,

    Workplane = 10000,
    LineSegment = 11000,
    Cubic = 12000,
    CubicPeriodic = 12001,
    Circle = 13000,
    ArcOfCircle = 14000,
    TtfText = 15000,
    Image = 16000,
}

public enum ConstraintType : int
{
    PointsCoincident = 20,
    PtPtDistance = 30,
    PtPlaneDistance = 31,
    PtLineDistance = 32,
    PtFaceDistance = 33,
    ProjPtDistance = 34,
    PtInPlane = 41,
    PtOnLine = 42,
    PtOnFace = 43,
    EqualLengthLines = 50,
    LengthRatio = 51,
    EqLenPtLineD = 52,
    EqPtLnDistances = 53,
    EqualAngle = 54,
    EqualLineArcLen = 55,
    LengthDifference = 56,
    Symmetric = 60,
    SymmetricHoriz = 61,
    SymmetricVert = 62,
    SymmetricLine = 63,
    AtMidpoint = 70,
    Horizontal = 80,
    Vertical = 81,
    Diameter = 90,
    PtOnCircle = 100,
    SameOrientation = 110,
    Angle = 120,
    Parallel = 121,
    Perpendicular = 122,
    ArcLineTangent = 123,
    CubicLineTangent = 124,
    CurveCurveTangent = 125,
    CircleLineTangent = 126,
    EqualRadius = 130,
    WhereDragged = 200,
    ArcArcLenRatio = 210,
    ArcLineLenRatio = 211,
    ArcArcDifference = 212,
    ArcLineDifference = 213,
    Comment = 1000,
    Relation = 1001,
}

public enum PolyError
{
    Good = 0,
    NotClosed = 1,
    NotCoplanar = 2,
    SelfIntersecting = 3,
    ZeroLenEdge = 4,
}

public enum StipplePattern : int
{
    Continuous = 0,
    ShortDash = 1,
    Dash = 2,
    LongDash = 3,
    DashDot = 4,
    DashDotDot = 5,
    Dot = 6,
    Freehand = 7,
    Zigzag = 8,
}

public enum SolveStatus
{
    Okay,
    DidntConverge,
    RedundantOkay,
    RedundantDidntConverge,
    TooManyUnknowns,
    UnknownName,
}

/// <summary>Handle arithmetic, exactly as in src/sketch.h.</summary>
public static class H_
{
    public const uint ReferencesGroup = 1;
    public const uint ReferenceXY = 1, ReferenceYZ = 2, ReferenceZX = 3;
    public const uint FreeIn3d = 0, NoEntity = 0;

    public static uint GroupEntity(uint g, int i) => 0x80000000u | (g << 16) | (uint)i;
    public static uint GroupParam(uint g, int i) => 0x80000000u | (g << 16) | (uint)i;
    public static uint RequestEntity(uint r, int i) => (r << 16) | (uint)i;
    public static uint RequestParam(uint r, int i) => (r << 16) | (uint)i;
    public static uint ConstraintParam(uint c, int i) => c | 0x40000000u | (uint)i;
    public static uint NamedParam(uint r) => RequestParam(r, 64);

    public static bool IsFromRequest(uint e) => (e & 0x80000000u) == 0;
    public static uint EntityRequest(uint e) => e >> 16;
    public static uint EntityGroup(uint e) => (e >> 16) & 0x3fff;
    public static bool IsFromReferences(uint r) => r == ReferenceXY || r == ReferenceYZ || r == ReferenceZX;
}
