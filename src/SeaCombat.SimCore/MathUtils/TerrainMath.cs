using SeaCombat.SimCore.Data;

namespace SeaCombat.SimCore.MathUtils;

public static class TerrainMath
{
    private const double EffectiveEarthRadiusM = 8490000.0; // 4/3 Earth radius

    public static bool IsPointInIsland(
        IReadOnlyList<IslandObstacleSpec> islands,
        Vec2 p,
        double bufferM,
        out IslandObstacleSpec? hit)
    {
        for (var i = 0; i < islands.Count; i++)
        {
            var isl = islands[i];
            var r = isl.RadiusM + bufferM;
            var dx = p.X - isl.X;
            var dy = p.Y - isl.Y;
            if (dx * dx + dy * dy <= r * r)
            {
                hit = isl;
                return true;
            }
        }
        hit = null;
        return false;
    }

    public static Vec2 PushOutOfIslands(
        IReadOnlyList<IslandObstacleSpec> islands,
        Vec2 p,
        double minClearanceM = 500.0)
    {
        if (islands.Count == 0) return p;
        var cur = p;
        for (var pass = 0; pass < 2; pass++)
        {
            for (var i = 0; i < islands.Count; i++)
            {
                var isl = islands[i];
                var center = new Vec2(isl.X, isl.Y);
                var delta = cur - center;
                var minR = isl.RadiusM + minClearanceM;
                var distSq = delta.LengthSquared;
                if (distSq < minR * minR)
                {
                    var dir = distSq > 1e-4 ? delta * (1.0 / System.Math.Sqrt(distSq)) : new Vec2(0.0, 1.0);
                    cur = center + dir * (minR + 5.0);
                }
            }
        }
        return cur;
    }

    public static bool IsLineBlockedByIsland(
        IReadOnlyList<IslandObstacleSpec> islands,
        Vec2 a,
        double altA,
        Vec2 b,
        double altB,
        bool acousticOnly = false)
    {
        if (islands.Count == 0) return false;
        var ab = b - a;
        var lenSq = ab.LengthSquared;
        if (lenSq < 1.0) return false;
        var dTotal = System.Math.Sqrt(lenSq);

        for (var i = 0; i < islands.Count; i++)
        {
            var isl = islands[i];
            var ac = new Vec2(isl.X - a.X, isl.Y - a.Y);
            var t = System.Math.Clamp((ac.X * ab.X + ac.Y * ab.Y) / lenSq, 0.0, 1.0);
            var closestX = a.X + ab.X * t;
            var closestY = a.Y + ab.Y * t;
            var dx = isl.X - closestX;
            var dy = isl.Y - closestY;
            if (dx * dx + dy * dy >= isl.RadiusM * isl.RadiusM)
                continue;

            if (acousticOnly)
                return true;

            var d1 = dTotal * t;
            var d2 = dTotal * (1.0 - t);
            var drop = (d1 * d2) / (2.0 * EffectiveEarthRadiusM);
            var lineAlt = altA + (altB - altA) * t - drop;
            if (lineAlt < isl.ElevationM)
                return true;
        }
        return false;
    }

    public static double ComputeIslandAvoidanceHeading(
        IReadOnlyList<IslandObstacleSpec> islands,
        Vec2 pos,
        double desiredHeadingRad,
        double lookaheadM = 24000.0,
        double bufferM = 3500.0)
    {
        if (islands.Count == 0) return desiredHeadingRad;
        var dir = Vec2.FromAngle(desiredHeadingRad);
        var rayEnd = pos + dir * lookaheadM;
        var ab = rayEnd - pos;
        var lenSq = ab.LengthSquared;

        IslandObstacleSpec? nearest = null;
        var nearestDist = double.MaxValue;
        var insideAny = false;

        for (var i = 0; i < islands.Count; i++)
        {
            var isl = islands[i];
            var center = new Vec2(isl.X, isl.Y);
            var avoidR = isl.RadiusM + bufferM;
            var dCenter = Vec2.Distance(pos, center);
            if (dCenter > lookaheadM + avoidR) continue;

            if (dCenter <= avoidR)
            {
                insideAny = true;
                if (dCenter - isl.RadiusM < nearestDist)
                {
                    nearestDist = dCenter - isl.RadiusM;
                    nearest = isl;
                }
                continue;
            }

            if (lenSq < 1.0) continue;
            var ac = center - pos;
            var t = System.Math.Clamp((ac.X * ab.X + ac.Y * ab.Y) / lenSq, 0.0, 1.0);
            var closest = pos + ab * t;
            var perpSq = (center - closest).LengthSquared;
            if (perpSq < avoidR * avoidR)
            {
                var along = t * lookaheadM;
                if (!insideAny && along < nearestDist)
                {
                    nearestDist = along;
                    nearest = isl;
                }
            }
        }

        if (nearest is null) return desiredHeadingRad;

        var nCenter = new Vec2(nearest.X, nearest.Y);
        var toCenter = nCenter - pos;
        var dist = System.Math.Max(toCenter.Length, 1.0);
        var avoidRadius = nearest.RadiusM + bufferM;

        if (dist <= avoidRadius)
        {
            // Push tangentially around the island with consistent N/S hemisphere commitment
            var outDir = (pos - nCenter) * (1.0 / dist);
            var tangA = new Vec2(-outDir.Y, outDir.X);
            var tangB = new Vec2(outDir.Y, -outDir.X);
            var northTang = tangA.Y >= tangB.Y ? tangA : tangB;
            var southTang = tangA.Y >= tangB.Y ? tangB : tangA;
            var leftScore = Vec2.Dot(tangA, dir);
            var rightScore = Vec2.Dot(tangB, dir);
            var chosenTang = System.Math.Abs(leftScore - rightScore) < 0.35
                ? (pos.Y >= nCenter.Y ? northTang : southTang)
                : (leftScore > rightScore ? tangA : tangB);
            var blend = outDir * 0.45 + chosenTang * 1.15;
            return blend.AngleRad;
        }

        var baseAngle = toCenter.AngleRad;
        var spread = System.Math.Asin(System.Math.Clamp((avoidRadius + 800.0) / dist, 0.0, 0.98));
        var hLeft = Kinematics.NormalizeAngle(baseAngle + spread);
        var hRight = Kinematics.NormalizeAngle(baseAngle - spread);
        var dLeft = System.Math.Abs(Kinematics.NormalizeAngle(hLeft - desiredHeadingRad));
        var dRight = System.Math.Abs(Kinematics.NormalizeAngle(hRight - desiredHeadingRad));

        // Deterministic hemisphere tie-break using world Y (never flips east vs west!)
        if (System.Math.Abs(dLeft - dRight) < 0.30)
        {
            var northHeading = System.Math.Sin(hLeft) >= System.Math.Sin(hRight) ? hLeft : hRight;
            var southHeading = System.Math.Sin(hLeft) >= System.Math.Sin(hRight) ? hRight : hLeft;
            return pos.Y >= nCenter.Y ? northHeading : southHeading;
        }

        return dLeft < dRight ? hLeft : hRight;
    }

    public static double RequiredFlightAltitudeOverIslands(
        IReadOnlyList<IslandObstacleSpec> islands,
        Vec2 pos,
        Vec2 nextPos,
        double clearanceM = 50.0,
        double lookaheadMarginM = 1000.0)
    {
        if (islands.Count == 0) return 0.0;
        var ab = nextPos - pos;
        var lenSq = ab.LengthSquared;
        var maxReq = 0.0;

        for (var i = 0; i < islands.Count; i++)
        {
            var isl = islands[i];
            var r = isl.RadiusM + lookaheadMarginM;
            var hit = false;
            if (lenSq < 1.0)
            {
                var dx = pos.X - isl.X;
                var dy = pos.Y - isl.Y;
                hit = dx * dx + dy * dy <= r * r;
            }
            else
            {
                var ac = new Vec2(isl.X - pos.X, isl.Y - pos.Y);
                var t = System.Math.Clamp((ac.X * ab.X + ac.Y * ab.Y) / lenSq, 0.0, 1.0);
                var cx = pos.X + ab.X * t;
                var cy = pos.Y + ab.Y * t;
                var dx = isl.X - cx;
                var dy = isl.Y - cy;
                hit = dx * dx + dy * dy <= r * r;
            }

            if (hit)
                maxReq = System.Math.Max(maxReq, isl.ElevationM + clearanceM);
        }

        return maxReq;
    }
}
