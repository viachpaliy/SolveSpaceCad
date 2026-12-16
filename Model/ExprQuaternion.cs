using SolveSpace.Geometry;
using SolveSpace.Sketch.Solver;

namespace SolveSpaceCad.Model;

/// <summary>A quaternion of symbolic expressions; a port of ExprQuaternion (src/expr.cpp).</summary>
public readonly struct ExprQuaternion
{
    public readonly Expr W, Vx, Vy, Vz;

    public ExprQuaternion(Expr w, Expr vx, Expr vy, Expr vz) { W = w; Vx = vx; Vy = vy; Vz = vz; }

    public static ExprQuaternion From(Quaternion q) =>
        new(Expr.From(q.W), Expr.From(q.Vx), Expr.From(q.Vy), Expr.From(q.Vz));

    public ExprVector RotationU()
    {
        Expr two = Expr.From(2);
        Expr x = W.Square().Plus(Vx.Square()).Minus(Vy.Square()).Minus(Vz.Square());
        Expr y = two.Times(W.Times(Vz)).Plus(two.Times(Vx.Times(Vy)));
        Expr z = two.Times(Vx.Times(Vz)).Minus(two.Times(W.Times(Vy)));
        return new ExprVector(x, y, z);
    }

    public ExprVector RotationV()
    {
        Expr two = Expr.From(2);
        Expr x = two.Times(Vx.Times(Vy)).Minus(two.Times(W.Times(Vz)));
        Expr y = W.Square().Minus(Vx.Square()).Plus(Vy.Square()).Minus(Vz.Square());
        Expr z = two.Times(W.Times(Vx)).Plus(two.Times(Vy.Times(Vz)));
        return new ExprVector(x, y, z);
    }

    public ExprVector RotationN()
    {
        Expr two = Expr.From(2);
        Expr x = two.Times(W.Times(Vy)).Plus(two.Times(Vx.Times(Vz)));
        Expr y = two.Times(Vy.Times(Vz)).Minus(two.Times(W.Times(Vx)));
        Expr z = W.Square().Minus(Vx.Square()).Minus(Vy.Square()).Plus(Vz.Square());
        return new ExprVector(x, y, z);
    }

    public ExprVector Rotate(ExprVector p) =>
        RotationU().ScaledBy(p.X).Plus(RotationV().ScaledBy(p.Y)).Plus(RotationN().ScaledBy(p.Z));

    public ExprQuaternion Times(ExprQuaternion b)
    {
        Expr sa = W, sb = b.W;
        var va = new ExprVector(Vx, Vy, Vz);
        var vb = new ExprVector(b.Vx, b.Vy, b.Vz);
        Expr w = sa.Times(sb).Minus(va.Dot(vb));
        ExprVector vr = vb.ScaledBy(sa).Plus(va.ScaledBy(sb)).Plus(va.Cross(vb));
        return new ExprQuaternion(w, vr.X, vr.Y, vr.Z);
    }

    public Expr Magnitude() =>
        W.Square().Plus(Vx.Square()).Plus(Vy.Square()).Plus(Vz.Square()).Sqrt();
}

/// <summary>Small helpers for the symbolic algebra.</summary>
public static class Ex
{
    public static Expr C(double v) => Expr.From(v);
    public static ExprVector V(Vector v) => ExprVector.From(v);
    public static ExprVector V(double x, double y, double z) => new(Expr.From(x), Expr.From(y), Expr.From(z));
}

/// <summary>An equation for the solver, with the constraint (or 0) that it came from.</summary>
public readonly record struct Eq(Expr E, uint Owner);
