using SolveSpace.Geometry;

namespace SolveSpaceCad.Model;

/// <summary>A user request for a primitive (line, circle...), see src/request.cpp.</summary>
public sealed class Request
{
    public uint H;
    public RequestType Type;
    public int ExtraPoints;
    public uint Workplane;
    public uint Group;
    public uint Style;
    public bool Construction;
    public string Str = "";
    public string Font = "";
    public string File = "";
    public double AspectRatio;
    public string Expression = "";
    public int Tag;

    public Request Clone() => (Request)MemberwiseClone();

    public bool IsNamedParam => Type == RequestType.NamedParameter || Type == RequestType.NamedConstParam;
    public bool IsLinkParam => Type == RequestType.NamedLinkParam;
    public bool HasExpression => !string.IsNullOrEmpty(Expression);

    public const double NamedParamDefault = 5.0;

    private static readonly (RequestType req, EntityType ent, int pts, bool extra, bool normal, bool dist)[] Map =
    {
        (RequestType.Workplane,     EntityType.Workplane,     1, false, true,  false),
        (RequestType.DatumPoint,    EntityType.None,          1, false, false, false),
        (RequestType.LineSegment,   EntityType.LineSegment,   2, false, false, false),
        (RequestType.Cubic,         EntityType.Cubic,         4, true,  false, false),
        (RequestType.CubicPeriodic, EntityType.CubicPeriodic, 3, true,  false, false),
        (RequestType.Circle,        EntityType.Circle,        1, false, true,  true ),
        (RequestType.ArcOfCircle,   EntityType.ArcOfCircle,   3, false, true,  false),
        (RequestType.TtfText,       EntityType.TtfText,       4, false, true,  false),
        (RequestType.Image,         EntityType.Image,         4, false, true,  false),
    };

    public static bool GetRequestInfo(RequestType req, int extraPoints, out EntityType ent, out int pts,
                                      out bool hasNormal, out bool hasDistance)
    {
        foreach(var m in Map) {
            if(m.req != req) continue;
            ent = m.ent; pts = m.pts + (m.extra ? extraPoints : 0);
            hasNormal = m.normal; hasDistance = m.dist;
            return true;
        }
        ent = EntityType.None; pts = 0; hasNormal = hasDistance = false;
        return false;
    }

    public static bool GetEntityInfo(EntityType ent, int extraPoints, out int pts, out bool hasNormal,
                                     out bool hasDistance)
    {
        foreach(var m in Map) {
            if(m.ent != ent || ent == EntityType.None) continue;
            pts = m.pts + (m.extra ? extraPoints : 0);
            hasNormal = m.normal; hasDistance = m.dist;
            return true;
        }
        pts = 0; hasNormal = hasDistance = false;
        return false;
    }

    public static RequestType RequestForEntity(EntityType ent)
    {
        foreach(var m in Map) if(m.ent == ent && ent != EntityType.None) return m.req;
        return RequestType.None;
    }

    /// <summary>Generate the entities and parameters of this request (Request::Generate).</summary>
    public void Generate(Sketch sketch)
    {
        switch(Type) {
            case RequestType.TtfText:
            case RequestType.Image:
                if(AspectRatio == 0) AspectRatio = 1.0;
                break;
            case RequestType.NamedParameter:
            case RequestType.NamedConstParam:
            case RequestType.NamedLinkParam:
                sketch.AddParam(H_.NamedParam(H), NamedParamDefault);
                return;
        }

        if(!GetRequestInfo(Type, ExtraPoints, out EntityType et, out int points, out bool hasNormal,
                           out bool hasDistance)) return;

        var e = new Entity {
            Sk = sketch, Type = et, ExtraPoints = ExtraPoints, Group = Group, Style = Style,
            Workplane = Workplane, Construction = Construction, Str = Str, Font = Font, File = File,
            AspectRatio = AspectRatio, H = H_.RequestEntity(H, 0),
        };

        for(int i = 0; i < points; i++) {
            var p = new Entity {
                Sk = sketch, Workplane = Workplane, Group = Group, Style = Style,
                Construction = e.Construction,
                H = H_.RequestEntity(H, i + (et != EntityType.None ? 1 : 0)),
            };
            if(Workplane == H_.FreeIn3d) {
                p.Type = EntityType.PointIn3d;
                for(int k = 0; k < 3; k++) {
                    p.Param[k] = H_.RequestParam(H, 16 + 3 * i + k);
                    sketch.AddParam(p.Param[k], 0);
                }
            } else {
                p.Type = EntityType.PointIn2d;
                for(int k = 0; k < 2; k++) {
                    p.Param[k] = H_.RequestParam(H, 16 + 3 * i + k);
                    sketch.AddParam(p.Param[k], 0);
                }
            }
            sketch.AddEntity(p);
            e.Point[i] = p.H;
        }
        if(hasNormal) {
            var n = new Entity {
                Sk = sketch, Workplane = Workplane, H = H_.RequestEntity(H, 32), Group = Group,
                Style = Style, Construction = e.Construction,
            };
            if(Workplane == H_.FreeIn3d) {
                n.Type = EntityType.NormalIn3d;
                for(int k = 0; k < 4; k++) {
                    n.Param[k] = H_.RequestParam(H, 32 + k);
                    sketch.AddParam(n.Param[k], 0);
                }
            } else {
                n.Type = EntityType.NormalIn2d;
            }
            n.Point[0] = e.Point[0];
            sketch.AddEntity(n);
            e.Normal = n.H;
        }
        if(hasDistance) {
            var d = new Entity {
                Sk = sketch, Workplane = Workplane, H = H_.RequestEntity(H, 64), Group = Group,
                Style = Style, Type = EntityType.Distance,
            };
            d.Param[0] = H_.RequestParam(H, 64);
            sketch.AddParam(d.Param[0], 0);
            sketch.AddEntity(d);
            e.Distance = d.H;
        }
        if(et != EntityType.None) sketch.AddEntity(e);
    }

    public string DescriptionString()
    {
        string s;
        if(H == H_.ReferenceXY) s = "#XY";
        else if(H == H_.ReferenceYZ) s = "#YZ";
        else if(H == H_.ReferenceZX) s = "#ZX";
        else s = Type switch {
            RequestType.Workplane => "workplane",
            RequestType.DatumPoint => "datum-point",
            RequestType.LineSegment => "line-segment",
            RequestType.Cubic => "cubic-bezier",
            RequestType.CubicPeriodic => "periodic-cubic",
            RequestType.Circle => "circle",
            RequestType.ArcOfCircle => "arc-of-circle",
            RequestType.TtfText => "ttf-text",
            RequestType.Image => "image",
            RequestType.NamedParameter or RequestType.NamedConstParam => "parameter",
            RequestType.NamedLinkParam => "linked-parameter",
            _ => "???",
        };
        return $"r{H:x3}-{s}";
    }

    public int IndexOfPoint(uint he)
    {
        if(Type == RequestType.DatumPoint) return he == H_.RequestEntity(H, 0) ? 0 : -1;
        for(int i = 0; i < Entity.MaxPoints; i++) if(he == H_.RequestEntity(H, i + 1)) return i;
        return -1;
    }
}

/// <summary>A line style (src/style.cpp).</summary>
public sealed class Style
{
    public const uint NoStyle = 0, ActiveGrp = 1, Construction = 2, InactiveGrp = 3, Datum = 4,
        SolidEdge = 5, Constraint = 6, Selected = 7, Hovered = 8, ContourFill = 9, Normals = 10,
        Analyze = 11, DrawError = 12, DimSolid = 13, HiddenEdge = 14, Outline = 15, FirstCustom = 0x100;

    public uint H;
    public string Name = "";
    public double Width;
    public int WidthAs;          // 0 = pixels, 1 = mm
    public double TextHeight = 11.5;
    public int TextHeightAs;
    public double TextAngle;
    public uint TextOrigin;
    public RgbaColor Color;
    public RgbaColor FillColor = RgbaColor.FromFloat(0.3f, 0.3f, 0.3f);
    public bool Filled;
    public bool Visible = true;
    public bool Exportable = true;
    public StipplePattern StippleType;
    public double StippleScale = 15.0;
    public int ZIndex;

    public Style Clone() => (Style)MemberwiseClone();

    public static readonly (uint h, string prefix, RgbaColor color, double width, int z, bool exportable, StipplePattern stipple)[] Defaults =
    {
        (ActiveGrp,    "ActiveGrp",    RgbaColor.FromFloat(1.0f, 1.0f, 1.0f), 1.5, 4, true,  StipplePattern.Continuous),
        (Construction, "Construction", RgbaColor.FromFloat(0.1f, 0.7f, 0.1f), 1.5, 0, false, StipplePattern.Continuous),
        (InactiveGrp,  "InactiveGrp",  RgbaColor.FromFloat(0.5f, 0.3f, 0.0f), 1.5, 3, true,  StipplePattern.Continuous),
        (Datum,        "Datum",        RgbaColor.FromFloat(0.0f, 0.8f, 0.0f), 1.5, 0, true,  StipplePattern.Continuous),
        (SolidEdge,    "SolidEdge",    RgbaColor.FromFloat(0.8f, 0.8f, 0.8f), 1.0, 2, true,  StipplePattern.Continuous),
        (Constraint,   "Constraint",   RgbaColor.FromFloat(1.0f, 0.1f, 1.0f), 1.0, 0, true,  StipplePattern.Continuous),
        (Selected,     "Selected",     RgbaColor.FromFloat(1.0f, 0.0f, 0.0f), 1.5, 0, true,  StipplePattern.Continuous),
        (Hovered,      "Hovered",      RgbaColor.FromFloat(1.0f, 1.0f, 0.0f), 1.5, 0, true,  StipplePattern.Continuous),
        (ContourFill,  "ContourFill",  RgbaColor.FromFloat(0.0f, 0.1f, 0.1f), 1.0, 0, true,  StipplePattern.Continuous),
        (Normals,      "Normals",      RgbaColor.FromFloat(0.0f, 0.4f, 0.4f), 1.0, 0, true,  StipplePattern.Continuous),
        (Analyze,      "Analyze",      RgbaColor.FromFloat(0.0f, 1.0f, 1.0f), 3.0, 0, true,  StipplePattern.Continuous),
        (DrawError,    "DrawError",    RgbaColor.FromFloat(1.0f, 0.0f, 0.0f), 8.0, 0, true,  StipplePattern.Continuous),
        (DimSolid,     "DimSolid",     RgbaColor.FromFloat(0.1f, 0.1f, 0.1f), 1.0, 0, true,  StipplePattern.Continuous),
        (HiddenEdge,   "HiddenEdge",   RgbaColor.FromFloat(0.8f, 0.8f, 0.8f), 1.0, 1, true,  StipplePattern.Dash),
        (Outline,      "Outline",      RgbaColor.FromFloat(0.8f, 0.8f, 0.8f), 3.0, 5, true,  StipplePattern.Continuous),
    };

    public static Style CreateDefault(uint h)
    {
        foreach(var d in Defaults) {
            if(d.h != h) continue;
            return new Style {
                H = h, Name = d.prefix, Color = d.color, Width = d.width, ZIndex = d.z,
                Exportable = d.exportable, StippleType = d.stipple,
            };
        }
        var s = CreateDefault(ActiveGrp);
        s.H = h;
        return s;
    }

    public string DescriptionString() => $"s{H:x3}-{Name}";

    /// <summary>Style::ForEntity: the style the entity is drawn with.</summary>
    public static uint ForEntity(Entity e)
    {
        if(e.Style != 0) return e.Style;
        if(e.Group != e.Sk.ActiveGroup) return InactiveGrp;
        if(e.Construction) return Construction;
        return ActiveGrp;
    }

    /// <summary>Width in pixels, as Style::Width / Style::DefaultTextHeight do (mm styles scaled).</summary>
    public double WidthPx(double scale) => WidthAs == 1 ? Width * scale : Width;
    public double TextHeightPx(double scale) => TextHeightAs == 1 ? TextHeight * scale : TextHeight;
}

