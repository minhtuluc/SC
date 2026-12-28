namespace SeaCombat.SimCore.MathUtils;

/// <summary>
/// Deterministic Xoshiro256** PRNG seeded via SplitMix64.
/// Ensures identical battle outcomes across runs and threads for the same seed.
/// </summary>
public sealed class SeededRng
{
    private ulong _s0, _s1, _s2, _s3;

    public SeededRng(int seed) : this((ulong)seed) { }

    public SeededRng(ulong seed)
    {
        _s0 = SplitMix64(ref seed);
        _s1 = SplitMix64(ref seed);
        _s2 = SplitMix64(ref seed);
        _s3 = SplitMix64(ref seed);
    }

    private static ulong SplitMix64(ref ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        var z = x;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    private static ulong RotL(ulong x, int k) => (x << k) | (x >> (64 - k));

    public ulong NextUInt64()
    {
        var result = RotL(_s1 * 5, 7) * 9;
        var t = _s1 << 17;
        _s2 ^= _s0;
        _s3 ^= _s1;
        _s1 ^= _s2;
        _s0 ^= _s3;
        _s2 ^= t;
        _s3 = RotL(_s3, 45);
        return result;
    }

    /// <summary>Uniform double in [0, 1).</summary>
    public double NextDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    public double NextRange(double min, double max) => min + (max - min) * NextDouble();

    public bool Chance(double probability)
    {
        if (probability <= 0.0) return false;
        if (probability >= 1.0) return true;
        return NextDouble() < probability;
    }

    public double NextGaussian(double mean = 0.0, double stdDev = 1.0)
    {
        var u1 = System.Math.Max(1e-12, NextDouble());
        var u2 = NextDouble();
        var z0 = System.Math.Sqrt(-2.0 * System.Math.Log(u1)) * System.Math.Cos(2.0 * System.Math.PI * u2);
        return mean + z0 * stdDev;
    }
}
