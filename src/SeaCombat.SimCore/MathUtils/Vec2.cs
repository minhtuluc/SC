namespace SeaCombat.SimCore.MathUtils;

public readonly record struct Vec2(double X, double Y)
{
    public static readonly Vec2 Zero = new(0.0, 0.0);

    public double LengthSquared => X * X + Y * Y;
    public double Length => System.Math.Sqrt(LengthSquared);
    public double AngleRad => System.Math.Atan2(Y, X);

    public Vec2 Normalized()
    {
        var len = Length;
        return len > 1e-9 ? new Vec2(X / len, Y / len) : Zero;
    }

    public static Vec2 operator +(Vec2 a, Vec2 b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2 operator -(Vec2 a, Vec2 b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2 operator *(Vec2 a, double s) => new(a.X * s, a.Y * s);
    public static Vec2 operator *(double s, Vec2 a) => new(a.X * s, a.Y * s);

    public static double Dot(Vec2 a, Vec2 b) => a.X * b.X + a.Y * b.Y;
    public static double Distance(Vec2 a, Vec2 b) => (a - b).Length;
    public static double DistanceSquared(Vec2 a, Vec2 b) => (a - b).LengthSquared;

    public static Vec2 FromAngle(double angleRad, double length = 1.0) =>
        new(System.Math.Cos(angleRad) * length, System.Math.Sin(angleRad) * length);

    /// <summary>
    /// Minimum Euclidean distance from point P to segment AB.
    /// Prevents high-speed (Mach 3-8) munitions from tunneling past targets between fixed ticks.
    /// </summary>
    public static double SegmentPointDistance(Vec2 a, Vec2 b, Vec2 p)
    {
        var ab = b - a;
        var lenSq = ab.LengthSquared;
        if (lenSq <= 1e-12)
            return Distance(a, p);
        var t = System.Math.Clamp(Dot(p - a, ab) / lenSq, 0.0, 1.0);
        var closest = a + ab * t;
        return Distance(closest, p);
    }
}
