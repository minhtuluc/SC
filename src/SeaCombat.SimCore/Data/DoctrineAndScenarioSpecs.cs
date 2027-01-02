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

public sealed class AirbaseSiteSpec
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    [JsonPropertyName("runway_hp")]
    public double RunwayHp { get; set; } = 320.0;
    [JsonPropertyName("repair_time_s")]
    public double RepairTimeS { get; set; } = 21600.0;
    [JsonPropertyName("launch_interval_s")]
    public double LaunchIntervalS { get; set; } = 45.0;
    [JsonPropertyName("is_forward_island")]
    public bool IsForwardIsland { get; set; }
    [JsonPropertyName("initial_runway_hp_pct")]
    public double? InitialRunwayHpPct { get; set; }
    [JsonPropertyName("aviation_ordnance_overrides")]
    public Dictionary<string, int>? AviationOrdnanceOverrides { get; set; }
}

public sealed class CampaignLogisticsSpec
{
    public bool Enabled { get; set; }
    [JsonPropertyName("finite_aviation_magazines")]
    public bool FiniteAviationMagazines { get; set; } = true;
    [JsonPropertyName("carrier_air_magazine_mult")]
    public double CarrierAirMagazineMult { get; set; } = 3.5;
    [JsonPropertyName("airbase_magazine_mult")]
    public double AirbaseMagazineMult { get; set; } = 4.0;
    [JsonPropertyName("strike_wave_cycle_s")]
    public double StrikeWaveCycleS { get; set; } = 14400.0;
    [JsonPropertyName("enable_unrep")]
    public bool EnableUnrep { get; set; } = true;
    [JsonPropertyName("unrep_trigger_ammo_ratio")]
    public double UnrepTriggerAmmoRatio { get; set; } = 0.22;
    [JsonPropertyName("unrep_replenish_fraction")]
    public double UnrepReplenishFraction { get; set; } = 0.55;
    [JsonPropertyName("unrep_duration_s")]
    public double UnrepDurationS { get; set; } = 5400.0;
    [JsonPropertyName("unrep_supply_points_per_hvu")]
    public int UnrepSupplyPointsPerHvu { get; set; } = 600;
    [JsonPropertyName("carrier_field_repair_rate_per_hour")]
    public double CarrierFieldRepairRatePerHour { get; set; } = 0.14;
}

public sealed class TaskGroupWaypointSpec
{
    [JsonPropertyName("time_s")]
    public double TimeS { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class TaskGroupSpec
{
    public string Id { get; set; } = string.Empty;
    public TaskGroupRole Role { get; set; } = TaskGroupRole.Auto;
    public double PatrolX { get; set; }
    public double PatrolY { get; set; }
    public double PatrolRadiusM { get; set; } = 60000.0;
    public double EscortRingRadiusM { get; set; } = 42000.0;
    public List<TaskGroupWaypointSpec> Waypoints { get; set; } = new();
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
    public string? TaskGroupId { get; set; }
    [JsonPropertyName("arrival_time_s")]
    public double? ArrivalTimeS { get; set; }
    [JsonPropertyName("home_base_x_m")]
    public double? HomeBaseXM { get; set; }
    [JsonPropertyName("home_base_y_m")]
    public double? HomeBaseYM { get; set; }
    [JsonPropertyName("home_airbase_id")]
    public string? HomeAirbaseId { get; set; }
    [JsonPropertyName("initial_hull_pct")]
    public double? InitialHullPct { get; set; }
    [JsonPropertyName("initial_sensors_pct")]
    public double? InitialSensorsPct { get; set; }
    [JsonPropertyName("initial_weapons_pct")]
    public double? InitialWeaponsPct { get; set; }
    [JsonPropertyName("initial_propulsion_pct")]
    public double? InitialPropulsionPct { get; set; }
    [JsonPropertyName("initial_flight_deck_pct")]
    public double? InitialFlightDeckPct { get; set; }
    [JsonPropertyName("ammo_overrides")]
    public Dictionary<string, Dictionary<string, int>>? AmmoOverrides { get; set; }
    [JsonPropertyName("aviation_ordnance_overrides")]
    public Dictionary<string, int>? AviationOrdnanceOverrides { get; set; }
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
    public List<TaskGroupSpec> TaskGroups { get; set; } = new();
    public List<AirbaseSiteSpec> Airbases { get; set; } = new();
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

public sealed class WeatherFrontSpec
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("start_time_s")]
    public double StartTimeS { get; set; }
    [JsonPropertyName("end_time_s")]
    public double EndTimeS { get; set; }
    [JsonPropertyName("start_x")]
    public double StartX { get; set; }
    [JsonPropertyName("start_y")]
    public double StartY { get; set; }
    [JsonPropertyName("end_x")]
    public double EndX { get; set; }
    [JsonPropertyName("end_y")]
    public double EndY { get; set; }
    [JsonPropertyName("radius_m")]
    public double RadiusM { get; set; } = 220000.0;
    public string Weather { get; set; } = "storm"; // clear | overcast | storm
    [JsonPropertyName("sea_state_add")]
    public int SeaStateAdd { get; set; } = 2;
    [JsonPropertyName("ambient_noise_add_db")]
    public double AmbientNoiseAddDb { get; set; } = 4.0;
}

public sealed class DiurnalCycleSpec
{
    public bool Enabled { get; set; }
    [JsonPropertyName("start_local_hour")]
    public double StartLocalHour { get; set; } = 6.0;
    [JsonPropertyName("night_eo_mult")]
    public double NightEoMult { get; set; } = 0.35;
    [JsonPropertyName("night_ir_contrast_mult")]
    public double NightIrContrastMult { get; set; } = 1.12;
    [JsonPropertyName("night_deck_interval_mult")]
    public double NightDeckIntervalMult { get; set; } = 1.30;
    [JsonPropertyName("night_ducting_bonus_mult")]
    public double NightDuctingBonusMult { get; set; } = 1.08;
}

public sealed class BathymetryZoneSpec
{
    public string Name { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    [JsonPropertyName("radius_m")]
    public double RadiusM { get; set; }
    [JsonPropertyName("water_depth_m")]
    public double WaterDepthM { get; set; } = 220.0;
    [JsonPropertyName("thermocline_depth_m")]
    public double ThermoclineDepthM { get; set; } = -65.0;
    [JsonPropertyName("ambient_noise_db")]
    public double AmbientNoiseDb { get; set; } = 75.0;
    [JsonPropertyName("active_sonar_reverb_mult")]
    public double ActiveSonarReverbMult { get; set; } = 0.78;
}

public sealed class SatIsrDegradationSpec
{
    public bool Enabled { get; set; }
    [JsonPropertyName("degrade_start_s")]
    public double DegradeStartS { get; set; } = 64800.0;
    [JsonPropertyName("full_denial_at_s")]
    public double FullDenialAtS { get; set; } = 194400.0;
    [JsonPropertyName("max_revisit_mult")]
    public double MaxRevisitMult { get; set; } = 3.5;
    [JsonPropertyName("min_swath_fraction")]
    public double MinSwathFraction { get; set; } = 0.45;
    [JsonPropertyName("min_pass_prob")]
    public double MinPassProb { get; set; } = 0.30;
}

public sealed class CampaignScoringSpec
{
    public bool Enabled { get; set; }
    [JsonPropertyName("capital_attrition_weight")]
    public double CapitalAttritionWeight { get; set; } = 0.40;
    [JsonPropertyName("sea_control_weight")]
    public double SeaControlWeight { get; set; } = 0.25;
    [JsonPropertyName("air_superiority_weight")]
    public double AirSuperiorityWeight { get; set; } = 0.20;
    [JsonPropertyName("logistics_sustainment_weight")]
    public double LogisticsSustainmentWeight { get; set; } = 0.15;
    [JsonPropertyName("draw_margin_points")]
    public double DrawMarginPoints { get; set; } = 4.0;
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
    [JsonPropertyName("adaptive_dt_enabled")]
    public bool AdaptiveDtEnabled { get; set; }
    [JsonPropertyName("tactical_dt_s")]
    public double? TacticalDtS { get; set; }
    [JsonPropertyName("operational_dt_s")]
    public double OperationalDtS { get; set; } = 4.0;
    [JsonPropertyName("sat_revisit_override_s")]
    public double? SatRevisitOverrideS { get; set; }
    [JsonPropertyName("sat_swath_width_m")]
    public double? SatSwathWidthM { get; set; }
    [JsonPropertyName("adaptive_replay_combat_interval_s")]
    public double? AdaptiveReplayCombatIntervalS { get; set; }
    [JsonPropertyName("campaign_logistics")]
    public CampaignLogisticsSpec? CampaignLogistics { get; set; }
    [JsonPropertyName("weather_fronts")]
    public List<WeatherFrontSpec> WeatherFronts { get; set; } = new();
    [JsonPropertyName("diurnal_cycle")]
    public DiurnalCycleSpec? DiurnalCycle { get; set; }
    [JsonPropertyName("bathymetry_zones")]
    public List<BathymetryZoneSpec> BathymetryZones { get; set; } = new();
    [JsonPropertyName("campaign_scoring")]
    public CampaignScoringSpec? CampaignScoring { get; set; }
    [JsonPropertyName("sat_isr_degradation")]
    public SatIsrDegradationSpec? SatIsrDegradation { get; set; }
    public List<IslandObstacleSpec> Islands { get; set; } = new();
    public MissionGoalSpec? MissionGoal { get; set; }
    public WithdrawalRulesSpec? WithdrawalRules { get; set; }
    public ObjectiveZoneSpec? ObjectiveZone { get; set; }
    public TeamSpawnSpec TeamA { get; set; } = new();
    public TeamSpawnSpec TeamB { get; set; } = new();

    public ScenarioSpec ShallowCloneWithOverrides(
        bool? enableSatIsr = null,
        double? satRevisitOverrideS = null,
        double? satSwathWidthM = null,
        double? maxMatchDurationS = null)
    {
        return new ScenarioSpec
        {
            Id = Id,
            Description = Description,
            MapBand = MapBand,
            WidthM = WidthM,
            HeightM = HeightM,
            WaterDepthM = WaterDepthM,
            ThermoclineDepthM = ThermoclineDepthM,
            AmbientNoiseDb = AmbientNoiseDb,
            SeaState = SeaState,
            Weather = Weather,
            MaxMatchDurationS = maxMatchDurationS ?? MaxMatchDurationS,
            FirstSatSweepDelayS = FirstSatSweepDelayS,
            EnableSatIsr = enableSatIsr ?? EnableSatIsr,
            EnableSbirsWarning = EnableSbirsWarning,
            StrictFogOfWar = StrictFogOfWar,
            AdaptiveDtEnabled = AdaptiveDtEnabled,
            TacticalDtS = TacticalDtS,
            OperationalDtS = OperationalDtS,
            SatRevisitOverrideS = satRevisitOverrideS ?? SatRevisitOverrideS,
            SatSwathWidthM = satSwathWidthM ?? SatSwathWidthM,
            AdaptiveReplayCombatIntervalS = AdaptiveReplayCombatIntervalS,
            CampaignLogistics = CampaignLogistics,
            WeatherFronts = WeatherFronts,
            DiurnalCycle = DiurnalCycle,
            BathymetryZones = BathymetryZones,
            CampaignScoring = CampaignScoring,
            SatIsrDegradation = SatIsrDegradation,
            Islands = Islands,
            MissionGoal = MissionGoal,
            WithdrawalRules = WithdrawalRules,
            ObjectiveZone = ObjectiveZone,
            TeamA = TeamA,
            TeamB = TeamB
        };
    }
}
