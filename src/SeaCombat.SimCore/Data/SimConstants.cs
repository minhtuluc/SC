namespace SeaCombat.SimCore.Data;

public sealed class SimConstants
{
    public double TickDtS { get; set; } = 0.5;
    public double ThermoclinePenaltyMult { get; set; } = 0.30;
    public double ActiveSonarCounterDetectMult { get; set; } = 2.2;
    public double BaffleHalfAngleDeg { get; set; } = 25.0;
    public double BafflePenaltyDb { get; set; } = 18.0;
    public double CavitationJumpDb { get; set; } = 20.0;
    public double SnorkelNoiseDb { get; set; } = 25.0;
    public double SnorkelRcsM2 { get; set; } = 2.0;
    public double PassiveSonarRefRangeM { get; set; } = 6000.0;
    public double PassiveSonarSnrOffsetDb { get; set; } = 32.0;
    public double PassiveSonarSensGainDb { get; set; } = 18.0;
    public double TowedSonarSelfNoiseMult { get; set; } = 0.30;
    public double TowedSonarDiBonusDb { get; set; } = 6.0;
    public double SubSonarDiBonusDb { get; set; } = 5.0;
    public double SonobuoySnrOffsetDb { get; set; } = 36.0;
    public double ActiveSonarRefRangeM { get; set; } = 14000.0;
    public double SonarSpeedNoiseSlope { get; set; } = 0.08;
    public double QuietSpeedKt { get; set; } = 6.0;
    public double SelfNoiseSlope { get; set; } = 1.15;
    public double SelfNoiseThresholdKt { get; set; } = 12.0;

    // Damage coefficients (from SIM_MATH_AND_SCHEMA_SPEC.md)
    public double WarheadScale { get; set; } = 3.2;
    public double KineticEnergyCoeff { get; set; } = 2.8e-7;
    public double TopsideDamageMult { get; set; } = 1.0;
    public double LightTorpDamageMult { get; set; } = 1.5;
    public double MineDamageMult { get; set; } = 1.8;
    public double HeavyTorpUnderKeelMult { get; set; } = 2.6;
    public double MissionKillScoreWeight { get; set; } = 0.70;
    public double OngoingFireRatio { get; set; } = 0.025;
    public double HullMissionKillPct { get; set; } = 0.25;

    // Track decay & ESM triangulation
    public double TrackTtlS { get; set; } = 45.0;
    public double TriangulationMinDeg { get; set; } = 10.0;
    public double TriangulationMaxDeg { get; set; } = 170.0;
    public double EsmRangeMinMult { get; set; } = 1.5;
    public double EsmRangeMaxMult { get; set; } = 2.0;

    // Submarine battery/AIP tuning
    public double SubHotelPowerKw { get; set; } = 120.0;
    public double SubDragPowerCoeff { get; set; } = 1.8;
    public double SnorkelThresholdPct { get; set; } = 15.0;
    public double SnorkelExitPct { get; set; } = 75.0;

    // Weather factors
    public double IrWeatherClear { get; set; } = 1.0;
    public double IrWeatherOvercast { get; set; } = 0.65;
    public double IrWeatherStorm { get; set; } = 0.30;
    public double LaserWeatherClear { get; set; } = 1.0;
    public double LaserWeatherOvercast { get; set; } = 0.55;
    public double LaserWeatherStorm { get; set; } = 0.15;

    // Physics realism tuning (multipath, look-down clutter, Pk uncertainty factors)
    public bool ObservableOnlyTewa { get; set; } = true;
    public double SeaSkimMultipathMult { get; set; } = 0.68;
    public double LookDownNonAewClutterMult { get; set; } = 0.52;
    public double SaturationPkPenaltyPerRatio { get; set; } = 0.28;
    public double CrossingAspectPkPenalty { get; set; } = 0.22;
    public double OuterRangePkFloor { get; set; } = 0.58;
    public double StealthLockRcsThresholdM2 { get; set; } = 0.05;
    public double StealthLockPkMult { get; set; } = 0.72;
    public double MaxJamSamPkPenalty { get; set; } = 0.25;
    public double SamStallSpeedMps { get; set; } = 350.0;
    public double MaxMissileAccelMps2 { get; set; } = 120.0;
    public double MaxMissileClimbMps { get; set; } = 400.0;
    public double PlasmaDriftMaxM { get; set; } = 180.0;

    // Munition hit radius
    public double ShipHitRadiusM { get; set; } = 120.0;
    public double AirHitRadiusM { get; set; } = 90.0;
    public double SubHitRadiusM { get; set; } = 100.0;
}
