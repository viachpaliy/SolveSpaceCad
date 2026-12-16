using SolveSpace.Geometry;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>TextWindow::DescribeSelection (src/describescreen.cpp).</summary>
public sealed partial class TextWindow
{
    const string PtAsStr = "(%Fi%s%E, %Fi%s%E, %Fi%s%E)";
    const string PtAsNum = "(%Fi%3%E, %Fi%3%E, %Fi%3%E)";

    static object[] Co(Vector p) => new object[] { SS.MmToString(p.X), SS.MmToString(p.Y), SS.MmToString(p.Z) };
    static object[] CoNum(Vector p) => new object[] { p.X, p.Y, p.Z };
    static object[] Cat(params object[][] parts) => parts.SelectMany(x => x).ToArray();

    Vector PointNum(uint hp) => SK.GetEntity(hp).PointGetNum();

    void DescribeSelection()
    {
        Printf(false, "");
        GroupedSelection gs = GW.Gs;

        if(gs.N == 1 && (gs.Points == 1 || gs.Entities == 1)) {
            Entity e = SK.GetEntity(gs.Points == 1 ? gs.Point[0] : gs.Entity[0]);
            DescribeEntity(e);

            Group g = SK.GetGroupOrNull(e.Group);
            Printf(false, "");
            Printf(false, "%FtIN GROUP%E      %s", g?.DescriptionString() ?? "?");
            if(e.Workplane == H_.FreeIn3d || !SK.EntityExists(e.Workplane)) {
                Printf(false, "%FtNOT LOCKED IN WORKPLANE%E");
            } else {
                Printf(false, "%FtIN WORKPLANE%E  %s", SK.GetEntity(e.Workplane).DescriptionString());
            }
            if(e.Style != 0) Printf(false, "%FtIN STYLE%E     %s", SK.GetStyle(e.Style).DescriptionString());
            else Printf(false, "%FtIN STYLE%E     none");
            if(e.Construction) Printf(false, "%FtCONSTRUCTION");

            var lhc = SK.Constraints.Where(c => c.PtA == e.H || c.PtB == e.H || c.EntityA == e.H || c.EntityB == e.H
                                                 || c.EntityC == e.H || c.EntityD == e.H).ToList();
            if(lhc.Count > 0) {
                Printf(true, "%FtCONSTRAINED BY:%E");
                int a = 0;
                foreach(Constraint c in lhc) {
                    Printf(false, "%Bp   %Fl%Ll%D%f%h%s%E %s", (a & 1) != 0 ? 'd' : 'a', c.H,
                        (LinkFunction)ScreenSelectConstraint, (LinkFunction)ScreenHoverConstraint,
                        c.DescriptionString(), c.Reference ? "(ref)" : "");
                    a++;
                }
            }
        } else if(gs.N == 2 && gs.Points == 2) {
            Printf(false, "%FtTWO POINTS");
            Vector p0 = PointNum(gs.Point[0]), p1 = PointNum(gs.Point[1]);
            Printf(true, "   at " + PtAsStr, Co(p0));
            Printf(false, "      " + PtAsStr, Co(p1));
            Vector dv = p1.Minus(p0);
            Printf(true, "  d = %Fi%s", SS.MmToString(dv.Magnitude()));
            Printf(false, "  d(x, y, z) = " + PtAsStr, Co(dv));
        } else if(gs.N == 2 && gs.Points == 1 && gs.CirclesOrArcs == 1) {
            Entity ec = SK.GetEntity(gs.Entity[0]);
            Printf(false, ec.Type == EntityType.Circle ? "%FtPOINT AND A CIRCLE" : "%FtPOINT AND AN ARC");
            Vector p = PointNum(gs.Point[0]);
            Printf(true, "        pt at " + PtAsStr, Co(p));
            Vector c = PointNum(ec.Point[0]);
            Printf(true, "     center = " + PtAsStr, Co(c));
            double r = ec.CircleGetRadiusNum();
            Printf(false, "   diameter =  %Fi%s", SS.MmToString(r * 2));
            Printf(false, "     radius =  %Fi%s", SS.MmToString(r));
            Printf(true, "   distance = %Fi%s", SS.MmToString(p.Minus(c).Magnitude() - r));
        } else if(gs.N == 2 && gs.Faces == 1 && gs.Points == 1) {
            Printf(false, "%FtA POINT AND A PLANE FACE");
            Vector pt = PointNum(gs.Point[0]);
            Printf(true, "        point = " + PtAsStr, Co(pt));
            Entity f = SK.GetEntity(gs.Face[0]);
            Vector n = f.FaceGetNormalNum().WithMagnitude(1), pl = f.FaceGetPointNum();
            Printf(false, " plane normal = " + PtAsNum, CoNum(n));
            Printf(false, "   plane thru = " + PtAsStr, Co(pl));
            Printf(true, "     distance = %Fi%s", SS.MmToString(pt.Minus(pl).Dot(n)));
        } else if(gs.N == 2 && gs.Vectors == 2) {
            Printf(false, "%FtTWO VECTORS");
            Vector v0 = SK.GetEntity(gs.Vector[0]).VectorGetNum().WithMagnitude(1);
            Vector v1 = SK.GetEntity(gs.Vector[1]).VectorGetNum().WithMagnitude(1);
            Printf(true, "  vectorA = " + PtAsNum, CoNum(v0));
            Printf(false, "  vectorB = " + PtAsNum, CoNum(v1));
            double theta = Math.Acos(Math.Clamp(v0.Dot(v1), -1, 1));
            Printf(true, "    angle = %Fi%2%E degrees", theta * 180 / Math.PI);
            while(theta < Math.PI / 2) theta += Math.PI;
            while(theta > Math.PI / 2) theta -= Math.PI;
            Printf(false, " or angle = %Fi%2%E (mod 180)", Math.Abs(theta * 180 / Math.PI));
        } else if(gs.N == 2 && gs.Faces == 2) {
            Printf(false, "%FtTWO PLANE FACES");
            Entity f0 = SK.GetEntity(gs.Face[0]), f1 = SK.GetEntity(gs.Face[1]);
            Vector n0 = f0.FaceGetNormalNum().WithMagnitude(1), n1 = f1.FaceGetNormalNum().WithMagnitude(1);
            Vector p0 = f0.FaceGetPointNum(), p1 = f1.FaceGetPointNum();
            Printf(true, " planeA normal = " + PtAsNum, CoNum(n0));
            Printf(false, "   planeA thru = " + PtAsStr, Co(p0));
            Printf(true, " planeB normal = " + PtAsNum, CoNum(n1));
            Printf(false, "   planeB thru = " + PtAsStr, Co(p1));
            double theta = Math.Acos(Math.Clamp(n0.Dot(n1), -1, 1));
            Printf(true, "         angle = %Fi%2%E degrees", theta * 180 / Math.PI);
            while(theta < Math.PI / 2) theta += Math.PI;
            while(theta > Math.PI / 2) theta -= Math.PI;
            Printf(false, "      or angle = %Fi%2%E (mod 180)", Math.Abs(theta * 180 / Math.PI));
            if(Math.Abs(theta) < 0.01) {
                Printf(true, "      distance = %Fi%s", SS.MmToString(p1.Minus(p0).Dot(n0)));
            }
        } else if(gs.N == 0 && gs.Constraints == 1) {
            Constraint c = SK.GetConstraintOrNull(gs.Constraint[0]);
            if(c != null) DescribeConstraint(c);
        } else {
            int n = GW.SelectionList.Count;
            Printf(false, "%FtSELECTED:%E %d item%s", n, n == 1 ? "" : "s");
        }

        if(gs.N > 0 || gs.Constraints > 0) {
            Printf(true, "%Fl%f%Ll(unselect all)%E", (LinkFunction)((_, _) => { GW.ClearSelection(); GW.Invalidate(); SS.ScheduleShowTW(); }));
        }
    }

    void DescribeEntity(Entity e)
    {
        if(e.IsPoint) {
            Printf(false, "%FtPOINT%E at " + PtAsStr, Co(e.PointGetNum()));
            return;
        }
        if(e.IsNormal) {
            Quaternion q = e.NormalGetNum();
            Printf(false, "%FtNORMAL / COORDINATE SYSTEM%E");
            Printf(true, "  basis n = " + PtAsNum, CoNum(q.RotationN()));
            Printf(false, "        u = " + PtAsNum, CoNum(q.RotationU()));
            Printf(false, "        v = " + PtAsNum, CoNum(q.RotationV()));
            return;
        }
        if(e.IsFace) {
            Printf(false, "%FtPLANE FACE%E");
            Printf(true, "   normal = " + PtAsNum, CoNum(e.FaceGetNormalNum()));
            Printf(false, "     thru = " + PtAsStr, Co(e.FaceGetPointNum()));
            return;
        }
        switch(e.Type) {
            case EntityType.Workplane:
                Printf(false, "%FtWORKPLANE%E");
                Printf(true, "   origin = " + PtAsStr, Co(PointNum(e.Point[0])));
                Printf(true, "   normal = " + PtAsNum, CoNum(e.NormalEntity.NormalN()));
                break;
            case EntityType.LineSegment: {
                Vector p0 = PointNum(e.Point[0]), p1 = PointNum(e.Point[1]);
                Printf(false, "%FtLINE SEGMENT%E");
                Printf(true, "   thru " + PtAsStr, Co(p0));
                Printf(false, "        " + PtAsStr, Co(p1));
                Printf(true, "   len = %Fi%s%E", SS.MmToString(p1.Minus(p0).Magnitude()));
                break;
            }
            case EntityType.Cubic:
            case EntityType.CubicPeriodic: {
                int pts = (e.Type == EntityType.Cubic ? 4 : 3) + e.ExtraPoints;
                Printf(false, "%FtCUBIC BEZIER CURVE%E");
                for(int i = 0; i < pts; i++) Printf(i == 0, "   p%d = " + PtAsStr, Cat(new object[] { i }, Co(PointNum(e.Point[i]))));
                break;
            }
            case EntityType.ArcOfCircle: {
                Printf(false, "%FtARC OF A CIRCLE%E");
                Printf(true, "     center = " + PtAsStr, Co(PointNum(e.Point[0])));
                Printf(true, "  endpoints = " + PtAsStr, Co(PointNum(e.Point[1])));
                Printf(false, "              " + PtAsStr, Co(PointNum(e.Point[2])));
                double r = e.CircleGetRadiusNum();
                Printf(true, "   diameter =  %Fi%s", SS.MmToString(r * 2));
                Printf(false, "     radius =  %Fi%s", SS.MmToString(r));
                e.ArcGetAngles(out _, out _, out double dtheta);
                Printf(false, "    arc len =  %Fi%s", SS.MmToString(dtheta * r));
                break;
            }
            case EntityType.Circle: {
                Printf(false, "%FtCIRCLE%E");
                Printf(true, "     center = " + PtAsStr, Co(PointNum(e.Point[0])));
                double r = e.CircleGetRadiusNum();
                Printf(true, "   diameter =  %Fi%s", SS.MmToString(r * 2));
                Printf(false, "     radius =  %Fi%s", SS.MmToString(r));
                break;
            }
            case EntityType.TtfText:
                Printf(false, "%FtTRUETYPE FONT TEXT%E");
                Printf(true, "  font = '%Fi%s%E'", e.Font);
                if(H_.IsFromRequest(e.H)) {
                    uint hr = H_.EntityRequest(e.H);
                    Printf(false, "  text = '%Fi%s%E' %Fl%Ll%f%D[change]%E", e.Str,
                        (LinkFunction)((_, v) => ShowEditControl(10, SK.GetRequestOrNull(v)?.Str ?? "", s => {
                            Request r = SK.GetRequestOrNull(v);
                            if(r == null) return;
                            SS.UndoRemember();
                            r.Str = s;
                            SK.MarkGroupDirty(r.Group);
                            SS.GenerateAll(Sketch.Gen.Regen);
                        })), hr);
                } else {
                    Printf(false, "  text = '%Fi%s%E'", e.Str);
                }
                break;
            case EntityType.Image:
                Printf(false, "%FtIMAGE%E");
                Printf(true, "  file = '%Fi%s%E'", e.File);
                break;
            default:
                Printf(true, "%Ft?? ENTITY%E");
                break;
        }
    }

    void DescribeConstraint(Constraint c)
    {
        string desc = c.DescriptionString();
        if(c.Type == ConstraintType.Comment) {
            Printf(false, "%FtCOMMENT%E  %s", desc);
            if(c.PtA != 0 && SK.EntityExists(c.PtA)) {
                Printf(true, "  attached to point at: " + PtAsStr, Co(PointNum(c.PtA)));
                Vector dv = c.DispOffset;
                Printf(false, "    distance = %Fi%s", SS.MmToString(dv.Magnitude()));
                Printf(false, "    d(x, y, z) = " + PtAsStr, Co(dv));
            }
        } else if(c.HasLabel) {
            Printf(false, c.Reference ? "%FtREFERENCE%E  %s" : "%FtDIMENSION%E  %s", desc);
            Printf(true, "  %Fd%f%D%Ll%s  reference", (LinkFunction)((_, v) => {
                Constraint cc = SK.GetConstraintOrNull(v);
                if(cc == null) return;
                SS.UndoRemember();
                cc.Reference = !cc.Reference;
                SK.MarkGroupDirty(cc.Group);
                SS.GenerateAll();
            }), c.H, c.Reference ? CheckTrue : CheckFalse);
        } else {
            Printf(false, "%FtCONSTRAINT%E  %s", desc);
        }
        if(c.DispStyle != 0) Printf(false, "%FtIN STYLE%E          %s", SK.GetStyle(c.DispStyle).DescriptionString());
        else Printf(false, "%FtIN STYLE%E          none");
    }
}
