using SolveSpace.Geometry;
using SolveSpace.Sketch;
using SolveSpaceCad.Model;

namespace SolveSpaceCad.UI;

/// <summary>The view: an orthographic projection, as GraphicsWindow::ProjectPoint does it.</summary>
public sealed class Camera
{
    public double Width = 800, Height = 600, Scale = 5;
    public Vector Offset = Vector.Zero, ProjRight = Vector.UnitX, ProjUp = Vector.UnitY;

    public Vector Normal => ProjRight.Cross(ProjUp);

    public Camera Clone() => (Camera)MemberwiseClone();

    /// <summary>Screen coordinates in pixels, origin at the center, y up.</summary>
    public Point2d ProjectPoint(Vector p)
    {
        p = p.Plus(Offset);
        return new Point2d(p.Dot(ProjRight) * Scale, p.Dot(ProjUp) * Scale);
    }

    /// <summary>Distance toward the viewer, in pixels.</summary>
    public double Depth(Vector p) => p.Plus(Offset).Dot(Normal) * Scale;

    public Vector UnProjectPoint(Point2d p) =>
        Offset.ScaledBy(-1).Plus(ProjRight.ScaledBy(p.X / Scale)).Plus(ProjUp.ScaledBy(p.Y / Scale));

    public Avalonia.Point ToScreen(Point2d p) => new(Width / 2 + p.X, Height / 2 - p.Y);
    public Point2d FromScreen(Avalonia.Point p) => new(p.X - Width / 2, Height / 2 - p.Y);
}

/// <summary>How a line is drawn (Canvas::Stroke).</summary>
public struct Stroke
{
    public RgbaColor Color;
    public double Width;        // pixels
    public StipplePattern Stipple;
    public double StippleScale;
    public int ZIndex;
    public bool Front;          // drawn above everything (Layer::FRONT)

    public static Stroke From(Sketch sk, uint hs, double scale)
    {
        Style s = sk.GetStyle(hs);
        return new Stroke {
            Color = s.Color, Width = Math.Max(0.5, s.WidthPx(scale)), Stipple = s.StippleType,
            StippleScale = s.StippleScale, ZIndex = s.ZIndex,
        };
    }
}

/// <summary>
/// The drawing target of the sketch (Canvas in src/render/render.h): the same drawing code renders
/// the overlay and computes what is under the mouse, as ObjectPicker does.
/// </summary>
public abstract class Canvas
{
    public Camera Camera;

    public abstract void DrawLine(Vector a, Vector b, in Stroke s);
    public abstract void DrawQuad(Vector a, Vector b, Vector c, Vector d, RgbaColor fill, int zIndex);
    public abstract void DrawPoint(Vector p, in Stroke s);

    public virtual void DrawEdges(SEdgeList el, in Stroke s)
    {
        foreach(SEdge e in el.L) DrawLine(e.A, e.B, s);
    }

    /// <summary>A filled region of closed contours (the even-odd rule).</summary>
    public virtual void DrawPolygon(SPolygon poly, RgbaColor fill) { }

    public void DrawVectorText(string text, double height, Vector o, Vector u, Vector v, Stroke s)
    {
        VectorFont.Instance.Trace(height, o, u, v, text, (a, b) => DrawLine(a, b, s));
    }
}

/// <summary>Collects the primitives in screen space; the overlay control paints them in z order.</summary>
public sealed class RenderCanvas : Canvas
{
    public enum Kind { Line, Quad, Point, Polygon }

    public struct Prim
    {
        public Kind Kind;
        public Avalonia.Point A, B, C, D;
        public Stroke Stroke;
        public RgbaColor Fill;
        public int Z;
        public int Seq;
        public List<Avalonia.Point[]> Contours;
    }

    public readonly List<Prim> Prims = new();
    int _seq;

    public override void DrawLine(Vector a, Vector b, in Stroke s) =>
        Prims.Add(new Prim {
            Kind = Kind.Line, A = Camera.ToScreen(Camera.ProjectPoint(a)), B = Camera.ToScreen(Camera.ProjectPoint(b)),
            Stroke = s, Z = s.ZIndex + (s.Front ? 100 : 0), Seq = _seq++,
        });

    public override void DrawQuad(Vector a, Vector b, Vector c, Vector d, RgbaColor fill, int zIndex) =>
        Prims.Add(new Prim {
            Kind = Kind.Quad, A = Camera.ToScreen(Camera.ProjectPoint(a)), B = Camera.ToScreen(Camera.ProjectPoint(b)),
            C = Camera.ToScreen(Camera.ProjectPoint(c)), D = Camera.ToScreen(Camera.ProjectPoint(d)),
            Fill = fill, Z = zIndex + 100, Seq = _seq++,
        });

    public override void DrawPoint(Vector p, in Stroke s) =>
        Prims.Add(new Prim {
            Kind = Kind.Point, A = Camera.ToScreen(Camera.ProjectPoint(p)), Stroke = s,
            Z = s.ZIndex + (s.Front ? 100 : 0), Seq = _seq++,
        });

    public override void DrawPolygon(SPolygon poly, RgbaColor fill)
    {
        var cs = new List<Avalonia.Point[]>();
        foreach(SContour c in poly.L) cs.Add(c.Points.Select(p => Camera.ToScreen(Camera.ProjectPoint(p))).ToArray());
        Prims.Add(new Prim { Kind = Kind.Polygon, Contours = cs, Fill = fill, Z = -10, Seq = _seq++ });
    }

    public void Sort() => Prims.Sort((x, y) => x.Z != y.Z ? x.Z.CompareTo(y.Z) : x.Seq.CompareTo(y.Seq));
}

/// <summary>ObjectPicker: the distance from the mouse to what would be drawn.</summary>
public sealed class PickCanvas : Canvas
{
    public Point2d Point;
    public double SelRadius = 10;
    public double MinDistance;
    public int MaxZIndex;
    public double MinDepth;
    /// <summary>Of the closest thing drawn: the point of it closest to the mouse, on the screen,
    /// and its depth toward the viewer (to tell whether a solid hides it).</summary>
    public Point2d MinAt;
    public double MinAtDepth;

    void DoCompare(double distance, int zIndex, double depth, Point2d at, double atDepth)
    {
        if(distance > SelRadius) return;
        if((zIndex == MaxZIndex && distance < MinDistance) || zIndex > MaxZIndex) {
            MinDistance = distance;
            MaxZIndex = zIndex;
            MinDepth = depth;
            MinAt = at;
            MinAtDepth = atDepth;
        }
    }

    public override void DrawLine(Vector a, Vector b, in Stroke s)
    {
        Point2d ap = Camera.ProjectPoint(a), bp = Camera.ProjectPoint(b);
        double d = Point.DistanceToLine(ap, bp.Minus(ap), true) - s.Width / 2;
        // The point of the segment closest to the mouse (the projection is orthographic, so the
        // same fraction along it in 3d).
        double dx = bp.X - ap.X, dy = bp.Y - ap.Y, len2 = dx * dx + dy * dy;
        double t = len2 > 1e-12 ? Math.Clamp(((Point.X - ap.X) * dx + (Point.Y - ap.Y) * dy) / len2, 0, 1) : 0;
        Vector p = a.Plus(b.Minus(a).ScaledBy(t));
        DoCompare(Math.Max(0, d), s.ZIndex, -Math.Max(Camera.Depth(a), Camera.Depth(b)), Camera.ProjectPoint(p), Camera.Depth(p));
    }

    public override void DrawQuad(Vector a, Vector b, Vector c, Vector d, RgbaColor fill, int zIndex)
    {
        Point2d[] q = { Camera.ProjectPoint(a), Camera.ProjectPoint(b), Camera.ProjectPoint(c), Camera.ProjectPoint(d) };
        bool inside = true;
        double min = double.MaxValue;
        int sign = 0;
        for(int i = 0; i < 4; i++) {
            Point2d p0 = q[i], p1 = q[(i + 1) % 4];
            double cr = (p1.X - p0.X) * (Point.Y - p0.Y) - (p1.Y - p0.Y) * (Point.X - p0.X);
            int sg = Math.Sign(cr);
            if(sg != 0) { if(sign == 0) sign = sg; else if(sg != sign) inside = false; }
            min = Math.Min(min, Point.DistanceToLine(p0, p1.Minus(p0), true));
        }
        double qd = Math.Max(Math.Max(Camera.Depth(a), Camera.Depth(b)), Math.Max(Camera.Depth(c), Camera.Depth(d)));
        DoCompare(inside ? 0 : min, zIndex, -Camera.Depth(a), Point, qd);
    }

    public override void DrawPoint(Vector p, in Stroke s)
    {
        double d = Point.DistanceTo(Camera.ProjectPoint(p)) - s.Width / 2;
        DoCompare(Math.Max(0, d), s.ZIndex, -Camera.Depth(p), Camera.ProjectPoint(p), Camera.Depth(p));
    }

    public bool Pick(Action draw)
    {
        MinDistance = double.MaxValue;
        MaxZIndex = int.MinValue;
        MinDepth = double.MaxValue;
        draw();
        return MinDistance < SelRadius;
    }
}
