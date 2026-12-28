namespace SeaCombat.SimCore.Data;

/// <summary>
/// Configurable random operational, mechanical, and environmental incidents
/// that introduce realistic friction and tail-risk swings in naval engagements.
/// </summary>
public sealed class IncidentConfig
{
    public bool Enabled { get; set; } = true;
    public bool EnablePkUncertainty { get; set; } = true;

    // Human & mechanical friction
    public double CrewReactionJitterMaxS { get; set; } = 3.5;
    public double WarheadDudProb { get; set; } = 0.025;
    public double VlsJamProbPerSalvo { get; set; } = 0.015;
    public double VlsJamDurationS { get; set; } = 35.0;
    public double RadarGlitchProbPerMin { get; set; } = 0.004;
    public double RadarGlitchDurationS { get; set; } = 25.0;
    public double LaserOverheatDwellThresholdS { get; set; } = 14.0;
    public double LaserOverheatCooldownS { get; set; } = 25.0;

    // Battle damage cascades
    public double PropulsionCasualtyProbOnHit { get; set; } = 0.08;
    public double PropulsionCasualtyDurationS { get; set; } = 120.0;
    public double SecondaryExplosionBaseProb { get; set; } = 0.10;
    public double SecondaryExplosionHullThresholdPct { get; set; } = 0.60;
    public double SecondaryExplosionDmgMult { get; set; } = 0.65;
    public double CicCriticalHitProb { get; set; } = 0.07;
    public double CicDisruptDurationS { get; set; } = 75.0;

    // Match-level environmental & network anomalies
    public double EvaporationDuctProbPerMatch { get; set; } = 0.22;
    public double EvaporationDuctHorizonMult { get; set; } = 1.35;
    public double EvaporationDuctDurationS { get; set; } = 300.0;
    public double SquallFrontProbPerMatch { get; set; } = 0.20;
    public int SquallSeaStateAdd { get; set; } = 2;
    public double SquallDurationS { get; set; } = 360.0;
    public double BiologicsFalseContactProbPerMatch { get; set; } = 0.30;
    public double BiologicsDurationS { get; set; } = 90.0;
    public double CecBlackoutProbPerMatch { get; set; } = 0.18;
    public double CecBlackoutDurationS { get; set; } = 65.0;

    public IncidentConfig Clone() => (IncidentConfig)MemberwiseClone();
}
