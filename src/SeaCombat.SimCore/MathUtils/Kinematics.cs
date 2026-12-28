namespace SeaCombat.SimCore.MathUtils;

public static class Kinematics
{
    public const double KnotToMps = 0.514444;
    public const double MpsToKnot = 1.0 / KnotToMps;
    public const double SeaLevelMachMps = 340.3;

    /// <summary>
    /// Standard radar horizon with 4/3 Earth refraction approximation:
    /// R = 4120 * (sqrt(max(h1,1)) + sqrt(max(h2,1))) meters.
    /// </summary>
    public static double RadarHorizonMeters(double h1Meters, double h2Meters)
    {
        var s1 = System.Math.Sqrt(System.Math.Max(h1Meters, 1.0));
        var s2 = System.Math.Sqrt(System.Math.Max(h2Meters, 1.0));
        return 4120.0 * (s1 + s2);
    }

    /// <summary>
    /// Solves (|v_t|^2 - v_m^2) t^2 + 2 (r · v_t) t + |r|^2 = 0 for smallest positive intercept time.
    /// </summary>
    public static double? SolveLeadIntercept(Vec2 relPos, Vec2 targetVel, double interceptorSpeed)
    {
        if (interceptorSpeed <= 1e-6) return null;

        var a = targetVel.LengthSquared - interceptorSpeed * interceptorSpeed;
        var b = 2.0 * Vec2.Dot(relPos, targetVel);
        var c = relPos.LengthSquared;

        if (c <= 1e-9) return 0.0;

        if (System.Math.Abs(a) < 1e-9)
        {
            if (System.Math.Abs(b) < 1e-9) return null;
            var tLin = -c / b;
            return tLin > 0.0 ? tLin : null;
        }

        var disc = b * b - 4.0 * a * c;
        if (disc < 0.0) return null;

        var sqrtDisc = System.Math.Sqrt(disc);
        var t1 = (-b - sqrtDisc) / (2.0 * a);
        var t2 = (-b + sqrtDisc) / (2.0 * a);

        double? best = null;
        if (t1 > 0.0) best = t1;
        if (t2 > 0.0 && (!best.HasValue || t2 < best.Value)) best = t2;
        return best;
    }

    /// <summary>
    /// Solves 3D lead intercept (|v_t|^2 - v_m^2) t^2 + 2 (r · v_t) t + |r|^2 = 0
    /// for the smallest positive intercept time.
    /// </summary>
    public static double? SolveLeadIntercept3D(
        Vec2 relPos2D,
        double relZ,
        Vec2 targetVel2D,
        double targetVz,
        double interceptorSpeed)
    {
        if (interceptorSpeed <= 1e-6) return null;

        var v2 = targetVel2D.LengthSquared + targetVz * targetVz;
        var a = v2 - interceptorSpeed * interceptorSpeed;
        var rDotV = relPos2D.X * targetVel2D.X + relPos2D.Y * targetVel2D.Y + relZ * targetVz;
        var b = 2.0 * rDotV;
        var c = relPos2D.LengthSquared + relZ * relZ;

        if (c <= 1e-9) return 0.0;

        if (System.Math.Abs(a) < 1e-9)
        {
            if (System.Math.Abs(b) < 1e-9) return null;
            var tLin = -c / b;
            return tLin > 0.0 ? tLin : null;
        }

        var disc = b * b - 4.0 * a * c;
        if (disc < 0.0) return null;

        var sqrtDisc = System.Math.Sqrt(disc);
        var t1 = (-b - sqrtDisc) / (2.0 * a);
        var t2 = (-b + sqrtDisc) / (2.0 * a);

        double? best = null;
        if (t1 > 0.0) best = t1;
        if (t2 > 0.0 && (!best.HasValue || t2 < best.Value)) best = t2;
        return best;
    }

    /// <summary>
    /// Closest Euclidean distance from the origin (0, 0, 0) to the 3D segment P0 -> P1.
    /// </summary>
    public static double SegmentPointDistance3D(
        double x0, double y0, double z0,
        double x1, double y1, double z1)
    {
        var dx = x1 - x0;
        var dy = y1 - y0;
        var dz = z1 - z0;
        var lenSq = dx * dx + dy * dy + dz * dz;
        if (lenSq <= 1e-12)
            return System.Math.Sqrt(x0 * x0 + y0 * y0 + z0 * z0);

        var t = -(x0 * dx + y0 * dy + z0 * dz) / lenSq;
        t = System.Math.Clamp(t, 0.0, 1.0);
        var cx = x0 + t * dx;
        var cy = y0 + t * dy;
        var cz = z0 + t * dz;
        return System.Math.Sqrt(cx * cx + cy * cy + cz * cz);
    }

    public static double NormalizeAngle(double angleRad)
    {
        var a = (angleRad + System.Math.PI) % (2.0 * System.Math.PI);
        if (a < 0.0) a += 2.0 * System.Math.PI;
        return a - System.Math.PI;
    }

    public static double TurnToward(double currentRad, double targetRad, double maxDeltaRad)
    {
        var diff = NormalizeAngle(targetRad - currentRad);
        if (System.Math.Abs(diff) <= maxDeltaRad) return targetRad;
        return NormalizeAngle(currentRad + System.Math.Sign(diff) * maxDeltaRad);
    }

    /// <summary>
    /// Signed bearing angle in [-pi, pi] relative to shooter's heading.
    /// |rel| > 155 deg corresponds to rear baffles blind cone.
    /// </summary>
    public static double RelativeBearingRad(double headingRad, Vec2 from, Vec2 to)
    {
        var absAngle = (to - from).AngleRad;
        return NormalizeAngle(absAngle - headingRad);
    }
}
