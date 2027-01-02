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
    public double SensorsPct { get; init; } = 100.0;
    public double WeaponsPct { get; init; } = 100.0;
    public double PropulsionPct { get; init; } = 100.0;
    public double FlightDeckHpPct { get; init; } = 100.0;
    public bool IsAirbase { get; init; }
    public string? HomeAirbaseId { get; init; }
    public double DamageDealt { get; init; }
    public int Kills { get; init; }
    public int MissionKillsInflicted { get; init; }
    public int ShotsFired { get; init; }
    public int InterceptsScored { get; init; }
    public double AmmoCostBurned { get; init; }
    public int AmmoRemaining { get; init; }
    public Dictionary<string, Dictionary<string, int>> RemainingAmmoByMount { get; init; } = new();
    public Dictionary<string, int> RemainingAviationOrdnance { get; init; } = new();
    public Dictionary<string, int> AviationOrdnanceCookedOff { get; init; } = new();
    public double BatteryPct { get; init; }
    public double SnorkelTimeS { get; init; }
    public string KilledBy { get; init; } = string.Empty;
}

public sealed class AiSanityReport
{
    public double? WastedExpensiveSamVsDronePct { get; init; }
    public bool HasCheapDroneThreats { get; init; }
    public double OverkillVsMissionKillPct { get; init; }
    public double UndetectedSubHighSpeedPct { get; init; }
    public bool PassedAll => (!WastedExpensiveSamVsDronePct.HasValue || WastedExpensiveSamVsDronePct.Value < 10.0)
                             && OverkillVsMissionKillPct < 5.0
                             && UndetectedSubHighSpeedPct < 5.0;
}

public sealed class CampaignScoreBreakdown
{
    public double TotalA { get; init; }
    public double TotalB { get; init; }
    public double CapitalA { get; init; }
    public double CapitalB { get; init; }
    public double SeaControlA { get; init; }
    public double SeaControlB { get; init; }
    public double AirSuperiorityA { get; init; }
    public double AirSuperiorityB { get; init; }
    public double LogisticsA { get; init; }
    public double LogisticsB { get; init; }
}

public sealed class ReplayWeatherFrontFrame
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public double X { get; init; }
    public double Y { get; init; }
    public double RadiusM { get; init; }
    public string Weather { get; init; } = string.Empty;
    public int SeaStateAdd { get; init; }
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
    public CampaignScoreBreakdown? CampaignScore { get; init; }
    public string PostureTeamA { get; init; } = string.Empty;
    public string PostureTeamB { get; init; } = string.Empty;
    public string PlaybookTeamA { get; init; } = string.Empty;
    public string PlaybookTeamB { get; init; } = string.Empty;
    public string InitialPlaybookTeamA { get; init; } = string.Empty;
    public string InitialPlaybookTeamB { get; init; } = string.Empty;
    public int PlaybookSwitchesA { get; init; }
    public int PlaybookSwitchesB { get; init; }
    public int TacticalTicks { get; init; }
    public int OperationalTicks { get; init; }
    public int DrfmGhostShotsWasted { get; init; }
    public int DrfmGhostDistractions { get; init; }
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
    public string PlatformId { get; init; } = string.Empty;
    public IReadOnlyList<string> RoleTags { get; init; } = Array.Empty<string>();
    public int Team { get; init; }
    public string Domain { get; init; } = string.Empty;
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double Heading { get; init; }
    public double SpeedMps { get; init; }
    public double HullPct { get; init; }
    public double SensorsPct { get; init; } = 100.0;
    public double WeaponsPct { get; init; } = 100.0;
    public double PropulsionPct { get; init; } = 100.0;
    public double FlightDeckHpPct { get; init; }
    public bool MissionKilled { get; init; }
    public bool Sunk { get; init; }
    public bool RadarOn { get; init; }
    public bool JammingOn { get; init; }
    public bool ActiveSonarOn { get; init; }
    public bool IsFeint { get; init; }
    public double RadarRangeM { get; init; }
    public bool Snorkel { get; init; }
    public double BatteryPct { get; init; }
    public double FuelPct { get; init; } = 100.0;
    public string AirState { get; init; } = "airborne";
    public int HomeShipId { get; init; } = -1;
    public int AmmoLeft { get; init; }
}

public sealed class ReplayMunitionFrame
{
    public int Id { get; init; }
    public string WeaponId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public int Team { get; init; }
    public string ShooterCallsign { get; init; } = string.Empty;
    public int TargetUnitId { get; init; } = -1;
    public int InterceptTargetMunitionId { get; init; } = -1;
    public string TargetLabel { get; init; } = string.Empty;
    public double TargetX { get; init; }
    public double TargetY { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double Z { get; init; }
    public double SpeedMps { get; init; }
    public double Heading { get; init; }
    public string PhaseName { get; init; } = "cruise";
    public double FlightTimeS { get; init; }
    public double TraveledM { get; init; }
    public double TtiS { get; init; } = -1.0;
    public string SeekerType { get; init; } = string.Empty;
    public string Midcourse { get; init; } = string.Empty;
    public bool IsInterceptor { get; init; }
    public bool IsAntiAirSam { get; init; }
    public bool IsHypersonic { get; init; }
    public bool IsBallistic { get; init; }
    public bool SeekerLocked { get; init; }
    public bool DetectedByEnemy { get; init; }
    public bool DatalinkJammed { get; init; }
    public bool JammedInsFallback { get; init; }
    public bool HomeOnJamLocked { get; init; }
    public bool SoftKillAttempted { get; init; }
    public int PendingInterceptors { get; init; }
}

public sealed class ReplayTrackFrame
{
    public int TargetId { get; init; }
    public string TargetCallsign { get; init; } = string.Empty;
    public int Level { get; init; } // 1=bearing, 2=coarse, 3=fire_control
    public double X { get; init; }
    public double Y { get; init; }
    public string Domain { get; init; } = string.Empty;
    public double UncertaintyM { get; init; }
    public bool IsClassified { get; init; }
    public bool IsFalseGhost { get; init; }
    public bool IsSubLaunchDatum { get; init; }
    public bool IsDeadReckoned { get; init; }
    public bool HasActiveEmitter { get; init; }
}

public sealed class ReplaySonobuoyFrame
{
    public int Id { get; init; }
    public int Team { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double RangeM { get; init; }
}

public sealed class ReplaySubDatumFrame
{
    public int Team { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public double TimeS { get; init; }
}

public sealed class ReplaySnapshot
{
    public double TimeS { get; init; }
    public bool DuctingActive { get; init; }
    public bool SquallActive { get; init; }
    public bool CecBlackoutA { get; init; }
    public bool CecBlackoutB { get; init; }
    public string PlaybookA { get; init; } = string.Empty;
    public string PlaybookB { get; init; } = string.Empty;
    public bool DefensiveCapA { get; init; }
    public bool DefensiveCapB { get; init; }
    public bool HoldBackA { get; init; }
    public bool HoldBackB { get; init; }
    public bool WithdrawingA { get; init; }
    public bool WithdrawingB { get; init; }
    public double LocalHour { get; init; }
    public string DiurnalPhase { get; init; } = string.Empty;
    public string SatIsrStatus { get; init; } = string.Empty;
    public List<ReplayWeatherFrontFrame>? ActiveFronts { get; init; }
    public List<ReplayUnitFrame> Units { get; init; } = new();
    public List<ReplayMunitionFrame> Munitions { get; init; } = new();
    public List<ReplayTrackFrame> TracksA { get; init; } = new();
    public List<ReplayTrackFrame> TracksB { get; init; } = new();
    public List<ReplaySonobuoyFrame> Sonobuoys { get; init; } = new();
    public List<ReplaySubDatumFrame> SubDatums { get; init; } = new();
}

public sealed class ReplayUnitMeta
{
    public int Id { get; init; }
    public string Callsign { get; init; } = string.Empty;
    public string PlatformId { get; init; } = string.Empty;
    public IReadOnlyList<string> RoleTags { get; init; } = Array.Empty<string>();
    public int Team { get; init; }
    public string Domain { get; init; } = string.Empty;
    public double RadarRangeM { get; init; }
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
    public string EndReason { get; init; } = string.Empty;
    public double DurationS { get; init; }
    public bool StrictFogOfWar { get; init; }
    public string InitialPlaybookA { get; init; } = string.Empty;
    public string InitialPlaybookB { get; init; } = string.Empty;
    public string FinalPlaybookA { get; init; } = string.Empty;
    public string FinalPlaybookB { get; init; } = string.Empty;
    public int PlaybookSwitchesA { get; init; }
    public int PlaybookSwitchesB { get; init; }
    public double ObjectiveX { get; init; }
    public double ObjectiveY { get; init; }
    public double ObjectiveRadiusM { get; init; }
    public string MissionProfile { get; init; } = "standard";
    public Data.MissionGoalSpec? MissionGoal { get; init; }
    public List<Data.IslandObstacleSpec> Islands { get; init; } = new();
    public List<Data.BathymetryZoneSpec>? BathymetryZones { get; init; }
    public CampaignScoreBreakdown? CampaignScore { get; init; }
    public List<ReplayUnitMeta>? UnitMeta { get; init; }
    public List<ReplaySnapshot> Snapshots { get; init; } = new();
    public List<SimEvent> Events { get; init; } = new();
}
