using System.Text.Json.Serialization;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Data;

public sealed class DoctrineSpec
{
    public string Faction { get; set; } = string.Empty;
    public double EmconAggressiveness { get; set; } = 0.5;
    public int SalvoSizeTarget { get; set; } = 6;
    public double UseShootShootLookBelowS { get; set; } = 40.0;
    public double RiskTolerance { get; set; } = 0.6;
    public double SwarmPriority { get; set; } = 0.5;
    public double AswCaution { get; set; } = 0.5;
    public double AmmoConservationRatio { get; set; } = 0.2;
    public double SatRevisitS { get; set; } = 240.0;
    public string SatMode { get; set; } = "sar_eo";
}

public sealed class UnitSpawnSpec
{
    public string Callsign { get; set; } = string.Empty;
    public string PlatformId { get; set; } = string.Empty;
    public string Loadout { get; set; } = "balanced";
    [JsonPropertyName("offset_x_m")]
    public double OffsetXM { get; set; }
    [JsonPropertyName("offset_y_m")]
    public double OffsetYM { get; set; }
    [JsonPropertyName("initial_z_m")]
    public double? InitialZM { get; set; }
    [JsonPropertyName("launch_delay_s")]
    public double? LaunchDelayS { get; set; }
    [JsonPropertyName("launch_on_contact")]
    public bool LaunchOnContact { get; set; }
    [JsonPropertyName("is_land_based")]
    public bool? IsLandBased { get; set; }
}

public sealed class TeamSpawnSpec
{
    public string Name { get; set; } = string.Empty;
    public string Faction { get; set; } = string.Empty;
    [JsonPropertyName("anchor_x_m")]
    public double AnchorXM { get; set; }
    [JsonPropertyName("anchor_y_m")]
    public double AnchorYM { get; set; }
    public double HeadingDeg { get; set; }
    public TeamPosture Posture { get; set; } = TeamPosture.Auto;
    public List<UnitSpawnSpec> Units { get; set; } = new();
}

public sealed class ObjectiveZoneSpec
{
    public double X { get; set; }
    public double Y { get; set; }
    public double RadiusM { get; set; } = 25000.0;
    public double PointsPerS { get; set; } = 0.5;
}

public sealed class IslandObstacleSpec
{
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double RadiusM { get; set; }
    public double ElevationM { get; set; } = 150.0;
}

public sealed class MissionGoalSpec
{
    public string Profile { get; set; } = "standard"; // standard | convoy_escort | strait_breakout | asw_barrier_hunt
    public string AttackerTeam { get; set; } = "team_a"; // team_a | team_b
    public double GoalX { get; set; }
    public double GoalY { get; set; }
    public double GoalRadiusM { get; set; } = 35000.0;
    public double RequiredSurvivalRatio { get; set; } = 0.50;
}

public sealed class WithdrawalRulesSpec
{
    public bool Enabled { get; set; } = true;
    public double MinLossRatio { get; set; } = 0.35;
    public double MinLossGap { get; set; } = 0.22;
    public double CollapseLossRatio { get; set; } = 0.55;
    public double WinchesterLossRatio { get; set; } = 0.25;
    public double DisengageDurationS { get; set; } = 360.0;
}

public sealed class ScenarioSpec
{
    public string Id { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string MapBand { get; set; } = "regional_sea";
    public double WidthM { get; set; } = 450000.0;
    public double HeightM { get; set; } = 280000.0;
    public double WaterDepthM { get; set; } = 400.0;
    public double ThermoclineDepthM { get; set; } = -100.0;
    public double AmbientNoiseDb { get; set; } = 68.0;
    public int SeaState { get; set; } = 3;
    public string Weather { get; set; } = "clear"; // clear | overcast | storm
    public double MaxMatchDurationS { get; set; } = 5400.0;
    public double? FirstSatSweepDelayS { get; set; }
    public bool EnableSatIsr { get; set; } = true;
    public bool EnableSbirsWarning { get; set; } = true;
    public bool StrictFogOfWar { get; set; } = true;
    public List<IslandObstacleSpec> Islands { get; set; } = new();
    public MissionGoalSpec? MissionGoal { get; set; }
    public WithdrawalRulesSpec? WithdrawalRules { get; set; }
    public ObjectiveZoneSpec? ObjectiveZone { get; set; }
    public TeamSpawnSpec TeamA { get; set; } = new();
    public TeamSpawnSpec TeamB { get; set; } = new();
}
