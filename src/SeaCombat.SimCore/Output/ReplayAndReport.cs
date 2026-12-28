using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Output;

public sealed class UnitReport
{
    public string Callsign { get; init; } = string.Empty;
    public string Team { get; init; } = string.Empty;
    public string Faction { get; init; } = string.Empty;
    public string PlatformId { get; init; } = string.Empty;
    public string Domain { get; init; } = string.Empty;
    public string Outcome { get; init; } = string.Empty; // survived | mission_killed | sunk
    public double HullPct { get; init; }
    public double DamageDealt { get; init; }
    public int Kills { get; init; }
    public int MissionKillsInflicted { get; init; }
    public int ShotsFired { get; init; }
    public int InterceptsScored { get; init; }
    public double AmmoCostBurned { get; init; }
    public int AmmoRemaining { get; init; }
    public double BatteryPct { get; init; }
    public double SnorkelTimeS { get; init; }
    public string KilledBy { get; init; } = string.Empty;
}

public sealed class AiSanityReport
{
    public double WastedExpensiveSamVsDronePct { get; init; }
    public double OverkillVsMissionKillPct { get; init; }
    public double UndetectedSubHighSpeedPct { get; init; }
    public bool PassedAll => WastedExpensiveSamVsDronePct < 10.0 && OverkillVsMissionKillPct < 5.0 && UndetectedSubHighSpeedPct < 5.0;
}

public sealed class BattleReport
{
    public string ScenarioId { get; init; } = string.Empty;
    public int Seed { get; init; }
    public string Winner { get; init; } = string.Empty;
    public string EndReason { get; init; } = string.Empty;
    public double DurationS { get; init; }
    public double FirstDetectionTeamAS { get; init; }
    public double FirstDetectionTeamBS { get; init; }
    public double TotalAmmoCostTeamA { get; init; }
    public double TotalAmmoCostTeamB { get; init; }
    public double ObjectiveScoreA { get; init; }
    public double ObjectiveScoreB { get; init; }
    public List<UnitReport> Units { get; init; } = new();
    public List<WeaponStats> WeaponsTeamA { get; init; } = new();
    public List<WeaponStats> WeaponsTeamB { get; init; } = new();
    public AiSanityReport AiSanity { get; init; } = new();
    public Dictionary<string, int> IncidentsTriggered { get; init; } = new();
    public int TotalIncidents => IncidentsTriggered.Values.Sum();
}

public sealed class ReplayUnitFrame
{
    public int Id { get; init; }
    public string Callsign { get; init; } = string.Empty;
    public int Team { get; init; }
    public string Domain { get; init; } = string.Empty;
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double Heading { get; init; }
    public double HullPct { get; init; }
    public bool MissionKilled { get; init; }
    public bool Sunk { get; init; }
    public bool RadarOn { get; init; }
    public double RadarRangeM { get; init; }
    public bool Snorkel { get; init; }
    public double BatteryPct { get; init; }
    public int AmmoLeft { get; init; }
}

public sealed class ReplayMunitionFrame
{
    public int Id { get; init; }
    public string WeaponId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public int Team { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
}

public sealed class ReplayTrackFrame
{
    public int TargetId { get; init; }
    public int Level { get; init; } // 1=bearing, 2=coarse, 3=fire_control
    public double X { get; init; }
    public double Y { get; init; }
    public string Domain { get; init; } = string.Empty;
    public double UncertaintyM { get; init; }
}

public sealed class ReplaySnapshot
{
    public double TimeS { get; init; }
    public bool DuctingActive { get; init; }
    public bool SquallActive { get; init; }
    public bool CecBlackoutA { get; init; }
    public bool CecBlackoutB { get; init; }
    public List<ReplayUnitFrame> Units { get; init; } = new();
    public List<ReplayMunitionFrame> Munitions { get; init; } = new();
    public List<ReplayTrackFrame> TracksA { get; init; } = new();
    public List<ReplayTrackFrame> TracksB { get; init; } = new();
}

public sealed class ReplayDocument
{
    public string ScenarioId { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public int Seed { get; init; }
    public double WidthM { get; init; }
    public double HeightM { get; init; }
    public string TeamAName { get; init; } = string.Empty;
    public string TeamBName { get; init; } = string.Empty;
    public string Winner { get; init; } = string.Empty;
    public double DurationS { get; init; }
    public double ObjectiveX { get; init; }
    public double ObjectiveY { get; init; }
    public double ObjectiveRadiusM { get; init; }
    public List<ReplaySnapshot> Snapshots { get; init; } = new();
    public List<SimEvent> Events { get; init; } = new();
}
