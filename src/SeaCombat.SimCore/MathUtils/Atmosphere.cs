namespace SeaCombat.SimCore.MathUtils;

/// <summary>
/// Simplified ISA 1976 atmospheric model for realistic altitude-dependent
/// speed of sound, true Mach number, and aerodynamic drag density scaling.
/// </summary>
public static class Atmosphere
{
    public const double SeaLevelTempK = 288.15;
    public const double SeaLevelSoundMps = 340.3;
    public const double TropopauseAltM = 11000.0;
    public const double TropopauseSoundMps = 295.1;
    public const double GravityMps2 = 9.80665;

    public static double SpeedOfSoundMps(double altitudeM)
    {
        var z = System.Math.Clamp(altitudeM, 0.0, 50000.0);
        if (z <= TropopauseAltM)
        {
            var temp = SeaLevelTempK - 0.0065 * z;
            return System.Math.Sqrt(1.4 * 287.05 * temp);
        }
        return TropopauseSoundMps;
    }

    public static double AirDensityRatio(double altitudeM)
    {
        var z = System.Math.Clamp(altitudeM, 0.0, 60000.0);
        double ratio;
        if (z <= TropopauseAltM)
        {
            ratio = System.Math.Pow(1.0 - 2.25577e-5 * z, 4.256);
        }
        else
        {
            ratio = 0.2971 * System.Math.Exp(-(z - TropopauseAltM) / 6341.6);
        }
        return System.Math.Clamp(ratio, 0.01, 1.0);
    }

    public static double TrueMach(double speedMps, double altitudeM) =>
        speedMps / SpeedOfSoundMps(altitudeM);
}
