using SolveSpace.Geometry;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

// Constraint::DoLayout and its helpers, from src/drawconstraint.cpp.
public sealed partial class GraphicsWindow
{
    uint ConstraintStyle(Constraint c) => c.DispStyle != 0 ? c.DispStyle : Style.Constraint;

    double ConstraintTextHeight(Constraint c) => SK.GetStyle(ConstraintStyle(c)).TextHeightPx(Cam.Scale) / Cam.Scale;

    Vector ProjectInto(Vector p, uint wrkpl)
    {
        Entity w = SK.GetEntity(wrkpl);
        Vector p0 = w.WorkplaneGetOffset();
        Vector u = w.NormalEntity.NormalU(), v = w.NormalEntity.NormalV();
        Vector d = p.Minus(p0);
        return p0.Plus(u.ScaledBy(d.Dot(u))).Plus(v.ScaledBy(d.Dot(v)));
    }

    Vector ProjectVectorInto(Vector p, uint wrkpl)
    {
        Entity w = SK.GetEntity(wrkpl);
        Vector u = w.NormalEntity.NormalU(), v = w.NormalEntity.NormalV();
        return u.ScaledBy(p.Dot(u)).Plus(v.ScaledBy(p.Dot(v)));
    }

    /// <summary>Constraint::Label.</summary>
    public string ConstraintLabel(Constraint c)
    {
        Group g = SK.GetGroupOrNull(c.Group);
        bool showExpression = c.HasExpression && !c.Reference && !(g != null && g.AllDimsReference);
        string result;
        if(c.Type == ConstraintType.Relation) {
            result = c.HasExpression ? c.Expression : I18n.T("NEW RELATION -- DOUBLE-CLICK TO EDIT");
        } else if(showExpression) {
            if(c.Type == ConstraintType.Angle) result = c.Expression + "°";
            else if(c.Type is ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio or ConstraintType.ArcLineLenRatio)
                result = c.Expression + ":1";
            else if(c.Type == ConstraintType.Diameter) result = (c.Other ? "R" : "⌀") + c.Expression;
            else result = c.Expression;
        } else if(c.Type == ConstraintType.Angle) {
            result = SS.DegreeToString(c.ValA) + "°";
        } else if(c.Type is ConstraintType.LengthRatio or ConstraintType.ArcArcLenRatio or ConstraintType.ArcLineLenRatio) {
            result = c.ValA.ToString("0.000", SS.Inv) + ":1";
        } else if(c.Type == ConstraintType.Comment) {
            result = c.Comment;
        } else if(c.Type == ConstraintType.Diameter) {
            result = !c.Other ? "⌀" + SS.MmToString(c.ValA) : "R" + SS.MmToString(c.ValA / 2);
        } else {
            result = SS.MmToString(Math.Abs(c.ValA));
        }
        if(c.Reference) result += " REF";
        return result;
    }

    // The state of one DoLayout call.
    sealed class Lay
    {
        public Constraint C;
        public Canvas Canvas;
        public Stroke Stroke;
        public RgbaColor Fill;
        public List<Vector> Refs;
        public string Label;
    }

    void DoLine(Lay l, Vector a, Vector b) => l.Canvas.DrawLine(a, b, l.Stroke);

    void DoStippledLine(Lay l, Vector a, Vector b)
    {
        Stroke s = l.Stroke;
        s.Stipple = StipplePattern.ShortDash;
        s.StippleScale = 4.0;
        l.Canvas.DrawLine(a, b, s);
    }

    void DoLabel(Lay l, Vector refp, out Vector labelPos, Vector gr, Vector gu)
    {
        Constraint c = l.C;
        string s = l.Label;
        double th = ConstraintTextHeight(c);
        VectorFont font = VectorFont.Instance;
        double swidth = font.GetWidth(th, s), sheight = font.GetCapHeight(th);

        if((c.Type == ConstraintType.Comment || c.Type == ConstraintType.Relation) && c.DispStyle != 0) {
            Style st = SK.GetStyle(c.DispStyle);
            double rads = st.TextAngle * Math.PI / 180;
            double cs = Math.Cos(rads), sn = Math.Sin(rads);
            Vector pr = gr, pu = gu;
            gr = pr.ScaledBy(cs).Plus(pu.ScaledBy(sn));
            gu = pr.ScaledBy(-sn).Plus(pu.ScaledBy(cs));
            uint o = st.TextOrigin;
            if((o & 0x01) != 0) refp = refp.Plus(gr.WithMagnitude(swidth / 2));     // LEFT
            if((o & 0x02) != 0) refp = refp.Minus(gr.WithMagnitude(swidth / 2));    // RIGHT
            if((o & 0x04) != 0) refp = refp.Plus(gu.WithMagnitude(sheight / 2));    // BOT
            if((o & 0x08) != 0) refp = refp.Minus(gu.WithMagnitude(sheight / 2));   // TOP
        }
        Vector origin = refp.Minus(gr.WithMagnitude(swidth / 2)).Minus(gu.WithMagnitude(sheight / 2));
        l.Canvas.DrawVectorText(s, th, origin, gr.WithMagnitude(1), gu.WithMagnitude(1), l.Stroke);
        labelPos = origin;
    }

    void DoProjectedPoint(Lay l, ref Vector r, Vector n, Vector o)
    {
        double d = r.DistanceToPlane(n, o);
        Vector p = r.Minus(n.ScaledBy(d));
        DoStippledLine(l, p, r);
        r = p;
    }

    void DoProjectedPoint(Lay l, ref Vector r)
    {
        Vector p = ProjectInto(r, l.C.Workplane);
        DoStippledLine(l, p, r);
        r = p;
    }

    int DoLineTrimmedAgainstBox(Lay l, Vector refp, Vector a, Vector b, bool extend = true)
    {
        double th = ConstraintTextHeight(l.C);
        double pixels = 1.0 / Cam.Scale;
        double swidth = VectorFont.Instance.GetWidth(th, l.Label) + 8 * pixels,
               sheight = VectorFont.Instance.GetCapHeight(th) + 8 * pixels;
        return DoLineTrimmedAgainstBox(l, refp, a, b, extend, Cam.ProjRight, Cam.ProjUp, swidth, sheight);
    }

    int DoLineTrimmedAgainstBox(Lay l, Vector refp, Vector a, Vector b, bool extend, Vector gr, Vector gu,
                                double swidth, double sheight)
    {
        var planes = new (Vector n, double d)[4];
        planes[0] = (gu.ScaledBy(-1), -(gu.Dot(refp) + sheight / 2));
        planes[1] = (gu, gu.Dot(refp) - sheight / 2);
        planes[2] = (gr, gr.Dot(refp) - swidth / 2);
        planes[3] = (gr.ScaledBy(-1), -(gr.Dot(refp) + swidth / 2));

        double tmin = double.MaxValue, tmax = double.MinValue;
        Vector dl = b.Minus(a);
        for(int i = 0; i < 4; i++) {
            Vector p = Vector.AtIntersectionOfPlaneAndLine(planes[i].n, planes[i].d, a, b, out bool parallel);
            if(parallel) continue;
            int j;
            for(j = 0; j < 4; j++) {
                double d = planes[j].n.Dot(p) - planes[j].d;
                if(d < -Eps.Length) break;
            }
            if(j < 4) continue;
            double t = p.Minus(a).DivProjected(dl);
            tmin = Math.Min(t, tmin);
            tmax = Math.Max(t, tmax);
        }

        if(tmin >= 0.0 && tmin <= 1.0 && tmax >= 0.0 && tmax <= 1.0) {
            DoLine(l, a, a.Plus(dl.ScaledBy(tmin)));
            DoLine(l, a.Plus(dl.ScaledBy(tmax)), b);
            return 0;
        }
        if(tmin >= 0.0 && tmin <= 1.0) { DoLine(l, a, a.Plus(dl.ScaledBy(tmin))); return 0; }
        if(tmax >= 0.0 && tmax <= 1.0) { DoLine(l, a.Plus(dl.ScaledBy(tmax)), b); return 0; }
        if(tmax < 0.0 && tmax > double.MinValue) {
            if(extend) a = a.Plus(dl.ScaledBy(tmax));
            DoLine(l, a, b);
            return 1;
        }
        if(tmin > 1.0 && tmin < double.MaxValue) {
            if(extend) b = a.Plus(dl.ScaledBy(tmin));
            DoLine(l, a, b);
            return -1;
        }
        if(tmin == double.MaxValue) { DoLine(l, a, b); return 0; }
        return 0;
    }

    void DoArrow(Lay l, Vector p, Vector dir, Vector n, double width, double angle, double da)
    {
        dir = dir.WithMagnitude(width / Math.Cos(angle));
        dir = dir.RotatedAbout(n, da);
        DoLine(l, p, p.Plus(dir.RotatedAbout(n, angle)));
        DoLine(l, p, p.Plus(dir.RotatedAbout(n, -angle)));
    }

    void DoLineWithArrows(Lay l, Vector refp, Vector a, Vector b, bool onlyOneExt)
    {
        double pixels = 1.0 / Cam.Scale;
        Vector ab = a.Minus(b), ar = a.Minus(refp);
        Vector n = ab.Cross(ar);
        Vector outv = ab.Cross(n).WithMagnitude(1);
        outv = outv.ScaledBy(-outv.Dot(ar));
        Vector ae = a.Plus(outv), be = b.Plus(outv);

        DoLine(l, a, ae.Plus(outv.WithMagnitude(10 * pixels)));
        if(!onlyOneExt) DoLine(l, b, be.Plus(outv.WithMagnitude(10 * pixels)));

        int within = DoLineTrimmedAgainstBox(l, refp, ae, be);
        double theta = 18 * Math.PI / 180;
        Vector arrow = be.Minus(ae).WithMagnitude(13 * pixels);
        if(within != 0) {
            arrow = arrow.ScaledBy(-1);
            Vector seg = be.Minus(ae).WithMagnitude(18 * pixels);
            if(within < 0) DoLine(l, ae, ae.Minus(seg));
            if(within > 0) DoLine(l, be, be.Plus(seg));
        }
        DoArrow(l, ae, arrow, n, 13.0 * pixels, theta, 0.0);
        DoArrow(l, be, arrow.Negated(), n, 13.0 * pixels, theta, 0.0);
    }

    void DoEqualLenTicks(Lay l, Vector a, Vector b, Vector gn, out Vector refp)
    {
        Vector m = a.ScaledBy(1.0 / 3).Plus(b.ScaledBy(2.0 / 3));
        refp = m;
        Vector ab = a.Minus(b);
        Vector n = gn.Cross(ab).WithMagnitude(10 / Cam.Scale);
        DoLine(l, m.Minus(n), m.Plus(n));
    }

    void DoEqualRadiusTicks(Lay l, uint he, out Vector refp)
    {
        Entity circ = SK.GetEntity(he);
        Vector center = SK.GetEntity(circ.Point[0]).PointGetNum();
        double r = circ.CircleGetRadiusNum();
        Quaternion q = circ.NormalEntity.NormalGetNum();
        Vector u = q.RotationU(), v = q.RotationV();
        double theta;
        if(circ.Type == EntityType.Circle) theta = Math.PI / 2;
        else { circ.ArcGetAngles(out double ta, out _, out double dt); theta = ta + dt / 2; }
        Vector d = u.ScaledBy(Math.Cos(theta)).Plus(v.ScaledBy(Math.Sin(theta))).ScaledBy(r);
        Vector p = center.Plus(d);
        refp = p;
        Vector tick = d.WithMagnitude(10 / Cam.Scale);
        DoLine(l, p.Plus(tick), p.Minus(tick));
    }

    bool DoLineExtend(Lay l, Vector p0, Vector p1, Vector pt, double salient)
    {
        Vector dir = p1.Minus(p0);
        double k = dir.Dot(pt.Minus(p0)) / dir.Dot(dir);
        Vector ptOnLine = p0.Plus(dir.ScaledBy(k));
        DoLine(l, pt, ptOnLine);
        Vector sd = dir.WithMagnitude(1.0).ScaledBy(salient);
        Vector from, to;
        if(k < 0.0) { from = p0; to = ptOnLine.Minus(sd); }
        else if(k > 1.0) { from = p1; to = ptOnLine.Plus(sd); }
        else return false;
        DoLine(l, from, to);
        return true;
    }

    void DoArcForAngle(Lay l, Vector a0, Vector da, Vector b0, Vector db, Vector offset, out Vector refp, bool trim)
    {
        Constraint c = l.C;
        double pixels = 1.0 / Cam.Scale;
        Vector gr = Cam.ProjRight, gu = Cam.ProjUp;
        if(c.Workplane != H_.FreeIn3d) {
            a0 = ProjectInto(a0, c.Workplane);
            b0 = ProjectInto(b0, c.Workplane);
            da = ProjectVectorInto(da, c.Workplane);
            db = ProjectVectorInto(db, c.Workplane);
        }
        Vector a1 = a0.Plus(da), b1 = b0.Plus(db);
        Vector pi = Vector.AtIntersectionOfLines(a0, a0.Plus(da), b0, b0.Plus(db), out bool skew, out _, out _);
        if(!skew) {
            refp = pi.Plus(offset);
            da = da.WithMagnitude(1);
            db = db.WithMagnitude(1);
            Vector norm = da.Cross(db);
            Vector dna = norm.Cross(da).WithMagnitude(1.0);
            Vector dnb = norm.Cross(db).WithMagnitude(1.0);
            double thetaf = Math.Acos(Math.Clamp(da.Dot(db), -1, 1));
            Vector m = da.ScaledBy(Math.Cos(thetaf / 2)).Plus(dna.ScaledBy(Math.Sin(thetaf / 2)));
            Vector rm = refp.Minus(pi);
            if(m.Dot(rm) < 0) {
                da = da.ScaledBy(-1); dna = dna.ScaledBy(-1);
                db = db.ScaledBy(-1); dnb = dnb.ScaledBy(-1);
            }
            double rda = rm.Dot(da), rdna = rm.Dot(dna);
            double r = Math.Max(Math.Sqrt(rda * rda + rdna * rdna), 15.0 * pixels);
            double th = ConstraintTextHeight(c);
            double swidth = VectorFont.Instance.GetWidth(th, l.Label) + 8 * pixels,
                   sheight = VectorFont.Instance.GetCapHeight(th) + 6 * pixels;
            double textR = Math.Sqrt(swidth * swidth + sheight * sheight) / 2.0;
            refp = pi.Plus(rm.WithMagnitude(Math.Max(rm.Magnitude(), 15 * pixels + textR)));

            Vector apa = da.ScaledBy(r).Plus(pi);
            Vector apb = da.ScaledBy(r * Math.Cos(thetaf)).Plus(dna.ScaledBy(r * Math.Sin(thetaf))).Plus(pi);
            double arrowW = 13 * pixels, arrowA = 18.0 * Math.PI / 180.0;
            bool arrowVisible = apb.Minus(apa).Magnitude() > 2.5 * arrowW;
            bool arrowRev = false;
            double extAngle = 18 * pixels / r;
            double addAngle = 0.0, startAngle = 0.0;
            if(c.HasLabel && rm.Dot(dnb) > 0.0) {
                Vector rmp = da.ScaledBy(rda).Plus(dna.ScaledBy(rdna)).WithMagnitude(1.0);
                addAngle = Math.Max(Math.Acos(Math.Clamp(rmp.Dot(db), -1, 1)), extAngle);
                if(arrowVisible) { startAngle = -extAngle; addAngle += extAngle; arrowRev = true; }
            }
            if(c.HasLabel && rm.Dot(dna) < 0.0) {
                Vector rmp = da.ScaledBy(rda).Plus(dna.ScaledBy(rdna)).WithMagnitude(1.0);
                startAngle = -Math.Max(Math.Acos(Math.Clamp(rmp.Dot(da), -1, 1)), extAngle);
                addAngle = -startAngle;
                if(arrowVisible) { addAngle += extAngle; arrowRev = true; }
            }
            Vector prev = default;
            const int n = 30;
            for(int i = 0; i <= n; i++) {
                double theta = startAngle + (i * (thetaf + addAngle)) / n;
                Vector p = da.ScaledBy(r * Math.Cos(theta)).Plus(dna.ScaledBy(r * Math.Sin(theta))).Plus(pi);
                if(i > 0) {
                    if(trim) DoLineTrimmedAgainstBox(l, refp, prev, p, false, gr, gu, swidth, sheight + 2 * pixels);
                    else DoLine(l, prev, p);
                }
                prev = p;
            }
            DoLineExtend(l, a0, a1, apa, 5.0 * pixels);
            DoLineExtend(l, b0, b1, apb, 5.0 * pixels);
            if(arrowVisible) {
                double angleCorr = arrowW / (2.0 * r);
                if(arrowRev) { dna = dna.ScaledBy(-1.0); angleCorr = -angleCorr; }
                DoArrow(l, apa, dna, norm, arrowW, arrowA, angleCorr);
                DoArrow(l, apb, dna, norm, arrowW, arrowA, thetaf + Math.PI - angleCorr);
            }
        } else {
            refp = a0.Plus(b0).ScaledBy(0.5).Plus(c.DispOffset);
            double textHeight = ConstraintTextHeight(c);
            Vector trans = refp.Plus(gu.ScaledBy(-1.5 * VectorFont.Instance.GetCapHeight(textHeight)));
            l.Canvas.DrawVectorText("angle between skew lines", textHeight, trans, gr, gu, l.Stroke);
        }
    }

    /// <summary>Constraint::DoLayout: draw the constraint, and find where its label is.</summary>
    public void DrawConstraint(Constraint c, DrawAs how, Canvas canvas, out Vector labelPos, List<Vector> refs)
    {
        labelPos = default;
        if(!(how is DrawAs.Hovered or DrawAs.Selected) && !ConstraintIsVisible(c)) return;
        try {
            DoLayout(c, how, canvas, out labelPos, refs);
        } catch(Exception) {
            // An entity that's not there any more: nothing to draw.
        }
    }

    void DoLayout(Constraint c, DrawAs how, Canvas canvas, out Vector labelPos, List<Vector> refs)
    {
        labelPos = default;
        Vector gr = Cam.ProjRight.ScaledBy(1 / Cam.Scale);
        Vector gu = Cam.ProjUp.ScaledBy(1 / Cam.Scale);
        Vector gn = gr.Cross(gu).WithMagnitude(1 / Cam.Scale);
        double textHeight = ConstraintTextHeight(c);

        RgbaColor color = how switch {
            DrawAs.Hovered => StyleColor(Style.Hovered),
            DrawAs.Selected => StyleColor(Style.Selected),
            _ => StyleColor(ConstraintStyle(c)),
        };
        Stroke stroke = StyleStroke(ConstraintStyle(c));
        stroke.Front = true;
        stroke.Color = color;
        stroke.ZIndex = 4;
        var l = new Lay { C = c, Canvas = canvas, Stroke = stroke, Fill = color, Refs = refs, Label = ConstraintLabel(c) };

        Vector P(uint h) => SK.GetEntity(h).PointGetNum();

        switch(c.Type) {
            case ConstraintType.PtPtDistance: {
                Vector ap = P(c.PtA), bp = P(c.PtB);
                if(c.Workplane != H_.FreeIn3d) { DoProjectedPoint(l, ref ap); DoProjectedPoint(l, ref bp); }
                Vector refp = ap.Plus(bp).ScaledBy(0.5).Plus(c.DispOffset);
                refs?.Add(refp);
                DoLineWithArrows(l, refp, ap, bp, false);
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.ProjPtDistance: {
                Vector ap = P(c.PtA), bp = P(c.PtB), dp = bp.Minus(ap), pp = SK.GetEntity(c.EntityA).VectorGetNum();
                Vector refp = ap.Plus(bp).ScaledBy(0.5).Plus(c.DispOffset);
                refs?.Add(refp);
                pp = pp.WithMagnitude(1);
                double d = dp.Dot(pp);
                Vector bpp = ap.Plus(pp.ScaledBy(d));
                DoStippledLine(l, ap, bpp);
                DoStippledLine(l, bp, bpp);
                DoLineWithArrows(l, refp, ap, bpp, false);
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.PtFaceDistance:
            case ConstraintType.PtPlaneDistance: {
                Vector pt = P(c.PtA);
                Entity enta = SK.GetEntity(c.EntityA);
                Vector n, p;
                if(c.Type == ConstraintType.PtPlaneDistance) { n = enta.NormalEntity.NormalN(); p = enta.WorkplaneGetOffset(); }
                else { n = enta.FaceGetNormalNum(); p = enta.FaceGetPointNum(); }
                double d = p.Minus(pt).Dot(n);
                Vector closest = pt.Plus(n.WithMagnitude(d));
                Vector refp = closest.Plus(pt).ScaledBy(0.5).Plus(c.DispOffset);
                refs?.Add(refp);
                if(!pt.Equals(closest)) DoLineWithArrows(l, refp, pt, closest, true);
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.PtLineDistance: {
                Vector pt = P(c.PtA);
                Entity line = SK.GetEntity(c.EntityA);
                Vector lA = P(line.Point[0]), lB = P(line.Point[1]);
                Vector dl = lB.Minus(lA);
                if(c.Workplane != H_.FreeIn3d) {
                    lA = ProjectInto(lA, c.Workplane);
                    lB = ProjectInto(lB, c.Workplane);
                    DoProjectedPoint(l, ref pt);
                }
                Vector closest = pt.ClosestPointOnLine(lA, dl);
                Vector refp = closest.Plus(pt).ScaledBy(0.5).Plus(c.DispOffset);
                refs?.Add(refp);
                DoLabel(l, refp, out labelPos, gr, gu);
                if(!pt.Equals(closest)) {
                    DoLineWithArrows(l, refp, pt, closest, true);
                    Vector ab = pt.Minus(closest), ar = pt.Minus(refp);
                    Vector nn = ab.Cross(ar);
                    Vector outv = ab.Cross(nn).WithMagnitude(1);
                    outv = outv.ScaledBy(-outv.Dot(ar));
                    Vector be = closest.Plus(outv);
                    Vector np = lA.Minus(pt).Cross(lB.Minus(pt)).WithMagnitude(1.0);
                    DoProjectedPoint(l, ref be, np, pt);
                    double pixels = 1.0 / Cam.Scale;
                    Vector refClosest = refp.ClosestPointOnLine(lA, dl);
                    double ddl = dl.Dot(dl);
                    if(Math.Abs(ddl) > Eps.Length * Eps.Length) {
                        double t = refClosest.Minus(lA).Dot(dl) / ddl;
                        if(t < 0.0) DoLine(l, refClosest.Minus(dl.WithMagnitude(10.0 * pixels)), lA);
                        else if(t > 1.0) DoLine(l, refClosest.Plus(dl.WithMagnitude(10.0 * pixels)), lB);
                    }
                }
                if(c.Workplane != H_.FreeIn3d) {
                    Vector lAB = lA.Minus(lB);
                    double t = lA.Minus(closest).DivProjected(lAB);
                    Vector lA2 = P(line.Point[0]), lB2 = P(line.Point[1]);
                    Vector c2 = lA2.ScaledBy(1 - t).Plus(lB2.ScaledBy(t));
                    DoProjectedPoint(l, ref c2);
                }
                return;
            }
            case ConstraintType.Diameter: {
                Entity circle = SK.GetEntity(c.EntityA);
                Vector center = P(circle.Point[0]);
                Quaternion q = circle.NormalEntity.NormalGetNum();
                Vector n = q.RotationN().WithMagnitude(1);
                double r = circle.CircleGetRadiusNum();
                Vector refp = center.Plus(c.DispOffset);
                refp = refp.Minus(n.ScaledBy(n.Dot(refp) - n.Dot(center)));
                refs?.Add(refp);
                Vector mark = refp.Minus(center);
                mark = mark.WithMagnitude(mark.Magnitude() - r);
                DoLineTrimmedAgainstBox(l, refp, refp, refp.Minus(mark));
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.PointsCoincident: {
                RgbaColor fill = color;
                if(how == DrawAs.Default) {
                    RgbaColor cd = StyleColor(Style.Datum), cc = StyleColor(Style.Constraint);
                    var vd = new Vector(cd.RedF, cd.GreenF, cd.BlueF);
                    var vc = new Vector(cc.RedF, cc.GreenF, cc.BlueF).WithMagnitude(vd.Magnitude() * 0.9);
                    fill = RgbaColor.FromFloat((float)Math.Clamp(vc.X, 0, 1), (float)Math.Clamp(vc.Y, 0, 1), (float)Math.Clamp(vc.Z, 0, 1));
                }
                for(int a = 0; a < 2; a++) {
                    Vector r = Cam.ProjRight.ScaledBy((a + 1) / Cam.Scale);
                    Vector d = Cam.ProjUp.ScaledBy((2 - a) / Cam.Scale);
                    for(int i = 0; i < 2; i++) {
                        Vector p = P(i == 0 ? c.PtA : c.PtB);
                        refs?.Add(p);
                        canvas.DrawQuad(p.Plus(r).Plus(d), p.Plus(r).Minus(d), p.Minus(r).Minus(d), p.Minus(r).Plus(d), fill, 4);
                    }
                }
                return;
            }
            case ConstraintType.PtOnCircle:
            case ConstraintType.PtOnLine:
            case ConstraintType.PtOnFace:
            case ConstraintType.PtInPlane: {
                double s = 8 / Cam.Scale;
                Vector p = P(c.PtA);
                refs?.Add(p);
                Vector r, d;
                if(c.Type == ConstraintType.PtOnFace) {
                    Vector n = SK.GetEntity(c.EntityA).FaceGetNormalNum();
                    r = n.Normal(0); d = n.Normal(1);
                } else if(c.Type == ConstraintType.PtInPlane) {
                    Entity n = SK.GetEntity(c.EntityA).NormalEntity;
                    r = n.NormalU(); d = n.NormalV();
                } else {
                    r = gr; d = gu;
                    s *= 6.0 / 8;
                }
                r = r.WithMagnitude(s); d = d.WithMagnitude(s);
                DoLine(l, p.Plus(r).Plus(d), p.Plus(r).Minus(d));
                DoLine(l, p.Plus(r).Minus(d), p.Minus(r).Minus(d));
                DoLine(l, p.Minus(r).Minus(d), p.Minus(r).Plus(d));
                DoLine(l, p.Minus(r).Plus(d), p.Plus(r).Plus(d));
                return;
            }
            case ConstraintType.WhereDragged: {
                Vector p = P(c.PtA);
                refs?.Add(p);
                Vector u = p.Plus(gu.WithMagnitude(8 / Cam.Scale)).Plus(gr.WithMagnitude(8 / Cam.Scale));
                Vector uu = u.Minus(gu.WithMagnitude(5 / Cam.Scale)), ur = u.Minus(gr.WithMagnitude(5 / Cam.Scale));
                for(int i = 0; i < 4; i++) {
                    DoLine(l, u, uu);
                    DoLine(l, u, ur);
                    u = u.RotatedAbout(p, gn, Math.PI / 2);
                    ur = ur.RotatedAbout(p, gn, Math.PI / 2);
                    uu = uu.RotatedAbout(p, gn, Math.PI / 2);
                }
                return;
            }
            case ConstraintType.SameOrientation: {
                for(int i = 0; i < 2; i++) {
                    Entity e = SK.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    Quaternion q = e.NormalGetNum();
                    Vector n = q.RotationN().WithMagnitude(25 / Cam.Scale);
                    Vector u = q.RotationU().WithMagnitude(6 / Cam.Scale);
                    Vector p = P(e.Point[0]).Plus(n.WithMagnitude(10 / Cam.Scale));
                    refs?.Add(p);
                    DoLine(l, p.Plus(u), p.Minus(u).Plus(n));
                    DoLine(l, p.Minus(u), p.Plus(u).Plus(n));
                }
                return;
            }
            case ConstraintType.EqualAngle: {
                Entity a = SK.GetEntity(c.EntityA), b = SK.GetEntity(c.EntityB),
                       cc = SK.GetEntity(c.EntityC), d = SK.GetEntity(c.EntityD);
                Vector a0 = a.VectorGetStartPoint(), b0 = b.VectorGetStartPoint(),
                       c0 = cc.VectorGetStartPoint(), d0 = d.VectorGetStartPoint();
                Vector da = a.VectorGetNum(), db = b.VectorGetNum(), dc = cc.VectorGetNum(), dd = d.VectorGetNum();
                if(c.Other) { a0 = a0.Plus(da); da = da.ScaledBy(-1); }
                DoArcForAngle(l, a0, da, b0, db, da.WithMagnitude(40 / Cam.Scale), out Vector refp, false);
                refs?.Add(refp);
                DoArcForAngle(l, c0, dc, d0, dd, dc.WithMagnitude(40 / Cam.Scale), out refp, false);
                refs?.Add(refp);
                return;
            }
            case ConstraintType.Angle: {
                Entity a = SK.GetEntity(c.EntityA), b = SK.GetEntity(c.EntityB);
                Vector a0 = a.VectorGetStartPoint(), b0 = b.VectorGetStartPoint();
                Vector da = a.VectorGetNum(), db = b.VectorGetNum();
                if(c.Other) { a0 = a0.Plus(da); da = da.ScaledBy(-1); }
                DoArcForAngle(l, a0, da, b0, db, c.DispOffset, out Vector refp, true);
                DoLabel(l, refp, out labelPos, gr, gu);
                refs?.Add(refp);
                return;
            }
            case ConstraintType.Perpendicular: {
                Vector u = default, v = default, rn, ru;
                if(c.Workplane == H_.FreeIn3d) { rn = gn; ru = gu; }
                else {
                    Entity normal = SK.GetEntity(c.Workplane).NormalEntity;
                    rn = normal.NormalN(); ru = normal.NormalV();
                }
                for(int i = 0; i < 2; i++) {
                    Entity e = SK.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    if(i == 0) {
                        u = e.VectorGetNum().WithMagnitude(16 / Cam.Scale);
                        v = rn.Cross(u).WithMagnitude(16 / Cam.Scale);
                        if(Math.Abs(u.Dot(ru)) < Math.Abs(v.Dot(ru)) + Eps.Length) (u, v) = (v, u);
                        if(u.Dot(ru) < 0) u = u.ScaledBy(-1);
                    }
                    Vector p = e.VectorGetRefPoint();
                    Vector s = p.Plus(u).Plus(v);
                    DoLine(l, s, s.Plus(v));
                    Vector m = s.Plus(v.ScaledBy(0.5));
                    DoLine(l, m, m.Plus(u));
                    refs?.Add(m);
                }
                return;
            }
            case ConstraintType.CurveCurveTangent:
            case ConstraintType.CubicLineTangent:
            case ConstraintType.CircleLineTangent:
            case ConstraintType.ArcLineTangent: {
                Vector textAt, u, v;
                if(c.Type == ConstraintType.CircleLineTangent) {
                    Entity circle = SK.GetEntity(c.EntityA), line = SK.GetEntity(c.EntityB);
                    Entity norm = circle.NormalEntity;
                    Vector cc = P(circle.Point[0]), la = P(line.Point[0]), lb = P(line.Point[1]);
                    Vector d = lb.Minus(la), off = cc.Minus(la);
                    double len2 = d.Dot(d);
                    Vector foot = len2 > Eps.Length * Eps.Length ? la.Plus(d.ScaledBy(off.Dot(d) / len2)) : la;
                    Vector outv = foot.Minus(cc);
                    if(outv.Magnitude() < Eps.Length) outv = norm.NormalU();
                    Vector p = cc.Plus(outv.WithMagnitude(circle.CircleGetRadiusNum()));
                    textAt = p.Plus(outv.WithMagnitude(14 / Cam.Scale));
                    u = norm.NormalU(); v = norm.NormalV();
                } else if(c.Type == ConstraintType.ArcLineTangent) {
                    Entity arc = SK.GetEntity(c.EntityA);
                    Entity norm = arc.NormalEntity;
                    Vector cc = P(arc.Point[0]), p = P(arc.Point[c.Other ? 2 : 1]);
                    Vector r = p.Minus(cc);
                    textAt = p.Plus(r.WithMagnitude(14 / Cam.Scale));
                    u = norm.NormalU(); v = norm.NormalV();
                } else if(c.Type == ConstraintType.CubicLineTangent) {
                    Vector n;
                    if(c.Workplane == H_.FreeIn3d) { u = gr; v = gu; n = gn; }
                    else {
                        Entity wn = SK.GetEntity(c.Workplane).NormalEntity;
                        u = wn.NormalU(); v = wn.NormalV(); n = wn.NormalN();
                    }
                    Entity cubic = SK.GetEntity(c.EntityA);
                    Vector p = c.Other ? cubic.CubicGetFinishNum() : cubic.CubicGetStartNum();
                    Vector dir = SK.GetEntity(c.EntityB).VectorGetNum();
                    Vector outv = n.Cross(dir);
                    textAt = p.Plus(outv.WithMagnitude(14 / Cam.Scale));
                } else {
                    Entity wn = SK.GetEntity(c.Workplane).NormalEntity;
                    u = wn.NormalU(); v = wn.NormalV();
                    Vector n = wn.NormalN();
                    Entity eA = SK.GetEntity(c.EntityA);
                    Vector dir;
                    if(c.Other) {
                        textAt = eA.EndpointFinish();
                        if(eA.Type == EntityType.Cubic) dir = eA.CubicGetFinishTangentNum();
                        else dir = n.Cross(P(eA.Point[0]).Minus(P(eA.Point[2])));
                    } else {
                        textAt = eA.EndpointStart();
                        if(eA.Type == EntityType.Cubic) dir = eA.CubicGetStartTangentNum();
                        else dir = n.Cross(P(eA.Point[0]).Minus(P(eA.Point[1])));
                    }
                    dir = n.Cross(dir);
                    textAt = textAt.Plus(dir.WithMagnitude(14 / Cam.Scale));
                }
                Vector ex = VectorFont.Instance.GetExtents(textHeight, "T");
                canvas.DrawVectorText("T", textHeight, textAt.Minus(ex.ScaledBy(0.5)), u.WithMagnitude(1), v.WithMagnitude(1), stroke);
                refs?.Add(textAt);
                return;
            }
            case ConstraintType.Parallel: {
                for(int i = 0; i < 2; i++) {
                    Entity e = SK.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    Vector n = e.VectorGetNum().WithMagnitude(25 / Cam.Scale);
                    Vector u = gn.Cross(n).WithMagnitude(4 / Cam.Scale);
                    Vector p = e.VectorGetRefPoint();
                    DoLine(l, p.Plus(u), p.Plus(u).Plus(n));
                    DoLine(l, p.Minus(u), p.Minus(u).Plus(n));
                    refs?.Add(p.Plus(n.ScaledBy(0.5)));
                }
                return;
            }
            case ConstraintType.EqualRadius: {
                for(int i = 0; i < 2; i++) {
                    DoEqualRadiusTicks(l, i == 0 ? c.EntityA : c.EntityB, out Vector refp);
                    refs?.Add(refp);
                }
                return;
            }
            case ConstraintType.EqualLineArcLen: {
                Entity line = SK.GetEntity(c.EntityA);
                DoEqualLenTicks(l, P(line.Point[0]), P(line.Point[1]), gn, out Vector refp);
                refs?.Add(refp);
                DoEqualRadiusTicks(l, c.EntityB, out refp);
                refs?.Add(refp);
                return;
            }
            case ConstraintType.LengthRatio:
            case ConstraintType.LengthDifference:
            case ConstraintType.EqualLengthLines: {
                Vector a = default, b = default;
                for(int i = 0; i < 2; i++) {
                    Entity e = SK.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    a = P(e.Point[0]); b = P(e.Point[1]);
                    if(c.Workplane != H_.FreeIn3d) { DoProjectedPoint(l, ref a); DoProjectedPoint(l, ref b); }
                    DoEqualLenTicks(l, a, b, gn, out Vector refp);
                    refs?.Add(refp);
                }
                if(c.Type is ConstraintType.LengthRatio or ConstraintType.LengthDifference) {
                    Vector refp = a.Plus(b).ScaledBy(0.5).Plus(c.DispOffset);
                    DoLabel(l, refp, out labelPos, gr, gu);
                }
                return;
            }
            case ConstraintType.ArcArcLenRatio:
            case ConstraintType.ArcArcDifference: {
                Entity circle = SK.GetEntity(c.EntityA);
                Vector center = P(circle.Point[0]);
                Vector n = circle.NormalEntity.NormalGetNum().RotationN().WithMagnitude(1);
                DoEqualRadiusTicks(l, c.EntityA, out _);
                DoEqualRadiusTicks(l, c.EntityB, out _);
                Vector refp = center.Plus(c.DispOffset);
                refp = refp.Minus(n.ScaledBy(n.Dot(refp) - n.Dot(center)));
                refs?.Add(refp);
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.ArcLineLenRatio:
            case ConstraintType.ArcLineDifference: {
                Entity e = SK.GetEntity(c.EntityA);
                Vector a = P(e.Point[0]), b = P(e.Point[1]);
                DoEqualLenTicks(l, a, b, gn, out Vector refp);
                refs?.Add(refp);
                DoEqualRadiusTicks(l, c.EntityB, out refp);
                refs?.Add(refp);
                refp = a.Plus(b).ScaledBy(0.5).Plus(c.DispOffset);
                DoLabel(l, refp, out labelPos, gr, gu);
                return;
            }
            case ConstraintType.EqLenPtLineD: {
                Entity forLen = SK.GetEntity(c.EntityA);
                Vector a = P(forLen.Point[0]), b = P(forLen.Point[1]);
                if(c.Workplane != H_.FreeIn3d) { DoProjectedPoint(l, ref a); DoProjectedPoint(l, ref b); }
                DoEqualLenTicks(l, a, b, gn, out Vector refa);
                refs?.Add(refa);
                Entity ln = SK.GetEntity(c.EntityB);
                Vector la = P(ln.Point[0]), lb = P(ln.Point[1]), pt = P(c.PtA);
                if(c.Workplane != H_.FreeIn3d) {
                    DoProjectedPoint(l, ref pt);
                    la = ProjectInto(la, c.Workplane);
                    lb = ProjectInto(lb, c.Workplane);
                }
                Vector closest = pt.ClosestPointOnLine(la, lb.Minus(la));
                DoLine(l, pt, closest);
                DoEqualLenTicks(l, pt, closest, gn, out Vector refb);
                refs?.Add(refb);
                return;
            }
            case ConstraintType.EqPtLnDistances: {
                for(int i = 0; i < 2; i++) {
                    Entity ln = SK.GetEntity(i == 0 ? c.EntityA : c.EntityB);
                    Vector la = P(ln.Point[0]), lb = P(ln.Point[1]);
                    Vector pt = P(i == 0 ? c.PtA : c.PtB);
                    if(c.Workplane != H_.FreeIn3d) {
                        DoProjectedPoint(l, ref pt);
                        la = ProjectInto(la, c.Workplane);
                        lb = ProjectInto(lb, c.Workplane);
                    }
                    Vector closest = pt.ClosestPointOnLine(la, lb.Minus(la));
                    DoLine(l, pt, closest);
                    DoEqualLenTicks(l, pt, closest, gn, out Vector refp);
                    refs?.Add(refp);
                }
                return;
            }
            case ConstraintType.Symmetric:
            case ConstraintType.SymmetricHoriz:
            case ConstraintType.SymmetricVert:
            case ConstraintType.SymmetricLine: {
                Vector n;
                if(c.Type == ConstraintType.Symmetric) n = SK.GetEntity(c.EntityA).NormalEntity.NormalN();
                else if(c.Type == ConstraintType.SymmetricHoriz) n = SK.GetEntity(c.Workplane).NormalEntity.NormalU();
                else if(c.Type == ConstraintType.SymmetricVert) n = SK.GetEntity(c.Workplane).NormalEntity.NormalV();
                else {
                    Entity ln = SK.GetEntity(c.EntityA);
                    Vector la = ProjectInto(P(ln.Point[0]), c.Workplane), lb = ProjectInto(P(ln.Point[1]), c.Workplane);
                    n = lb.Minus(la);
                    Vector nw = SK.GetEntity(c.Workplane).NormalEntity.NormalN();
                    n = n.RotatedAbout(nw, Math.PI / 2);
                }
                Vector a = P(c.PtA), b = P(c.PtB);
                for(int i = 0; i < 2; i++) {
                    Vector tail = i == 0 ? a : b;
                    Vector d = (i == 0 ? b : a).Minus(tail);
                    d = n.ScaledBy(d.Dot(n));
                    d = d.WithMagnitude(20 / Cam.Scale);
                    Vector tip = tail.Plus(d);
                    DoLine(l, tail, tip);
                    d = d.WithMagnitude(9 / Cam.Scale);
                    DoLine(l, tip, tip.Minus(d.RotatedAbout(gn, 0.6)));
                    DoLine(l, tip, tip.Minus(d.RotatedAbout(gn, -0.6)));
                    refs?.Add(tip);
                }
                return;
            }
            case ConstraintType.AtMidpoint:
            case ConstraintType.Horizontal:
            case ConstraintType.Vertical:
                if(c.EntityA != 0) {
                    Vector r, u, n;
                    if(c.Workplane == H_.FreeIn3d) { r = gr; u = gu; n = gn; }
                    else {
                        Entity wn = SK.GetEntity(c.Workplane).NormalEntity;
                        r = wn.NormalU(); u = wn.NormalV(); n = r.Cross(u);
                    }
                    Entity e = SK.GetEntity(c.EntityA);
                    Vector a = P(e.Point[0]), b = P(e.Point[1]);
                    Vector m = a.ScaledBy(0.5).Plus(b.ScaledBy(0.5));
                    Vector offset = a.Minus(b).Cross(n).WithMagnitude(textHeight);
                    if(c.Type == ConstraintType.AtMidpoint) offset = offset.ScaledBy(-1);
                    string s = c.Type switch { ConstraintType.Horizontal => "H", ConstraintType.Vertical => "V", _ => "M" };
                    Vector o = m.Plus(offset).Plus(u.WithMagnitude(textHeight / 5));
                    Vector ex = VectorFont.Instance.GetExtents(textHeight, s);
                    Vector shift = r.WithMagnitude(ex.X).Plus(u.WithMagnitude(ex.Y));
                    canvas.DrawVectorText(s, textHeight, o.Minus(shift.ScaledBy(0.5)), r.WithMagnitude(1), u.WithMagnitude(1), stroke);
                    refs?.Add(o);
                } else {
                    Vector a = P(c.PtA), b = P(c.PtB);
                    Entity w = SK.GetEntity(c.Workplane);
                    Vector cu = w.NormalEntity.NormalU(), cv = w.NormalEntity.NormalV(), cn = w.NormalEntity.NormalN();
                    for(int i = 0; i < 2; i++) {
                        Vector o = i == 0 ? a : b;
                        Vector oo = i == 0 ? a.Minus(b) : b.Minus(a);
                        Vector d = c.Type == ConstraintType.Horizontal ? cu : cv;
                        if(oo.Dot(d) < 0) d = d.ScaledBy(-1);
                        Vector dp = cn.Cross(d);
                        d = d.WithMagnitude(14 / Cam.Scale);
                        Vector cc = o.Minus(d);
                        DoLine(l, o, cc);
                        d = d.WithMagnitude(3 / Cam.Scale);
                        dp = dp.WithMagnitude(2 / Cam.Scale);
                        canvas.DrawQuad(cc.Plus(d).Plus(dp), cc.Minus(d).Plus(dp), cc.Minus(d).Minus(dp), cc.Plus(d).Minus(dp), color, 4);
                        refs?.Add(cc);
                    }
                }
                return;

            case ConstraintType.Relation:
            case ConstraintType.Comment: {
                Vector u, v;
                if(c.Workplane == H_.FreeIn3d) { u = gr; v = gu; }
                else {
                    Entity norm = SK.GetEntity(c.Workplane).NormalEntity;
                    u = norm.NormalU(); v = norm.NormalV();
                }
                if(c.DispStyle != 0) {
                    RgbaColor col = l.Stroke.Color;
                    l.Stroke = StyleStroke(c.DispStyle);
                    l.Stroke.Front = true;
                    if(how != DrawAs.Default) l.Stroke.Color = col;
                }
                Vector refp = c.DispOffset;
                if(c.PtA != 0) refp = P(c.PtA).Plus(c.DispOffset);
                DoLabel(l, refp, out labelPos, u, v);
                refs?.Add(refp);
                return;
            }
        }
    }

    /// <summary>Constraint::GetLabelPos.</summary>
    public Vector ConstraintLabelPos(Constraint c)
    {
        var pc = new PickCanvas { Camera = Cam };
        DoLayout(c, DrawAs.Default, pc, out Vector p, null);
        return p;
    }
}
