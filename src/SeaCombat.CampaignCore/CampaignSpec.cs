using System.Text.Json.Serialization;
using SeaCombat.SimCore.Data;

namespace SeaCombat.CampaignCore;

public sealed class CampaignDefinitionSpec
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public int TurnDays { get; set; } = 14;
    public int MaxTurns { get; set; } = 14;
    public bool UseCalendarDays { get; set; } = false;
    public int MaxCampaignDays { get; set; } = 900;
    public int InterludeDaysQuiet { get; set; } = 30;
    public int InterludeDaysStandard { get; set; } = 45;
    public int InterludeDaysMajor { get; set; } = 60;
    public int InterludeDaysExhausting { get; set; } = 75;
    public double ExternalSupplyFactor { get; set; } = 0.0;
    public int StartNodeIndex { get; set; } = 0;
    public AntiStalemateRulesSpec AntiStalemate { get; set; } = new();
    public RepairRulesSpec RepairRules { get; set; } = new();
    public CampaignFactionSpec TeamA { get; set; } = new();
    public CampaignFactionSpec TeamB { get; set; } = new();
    public List<CampaignNodeSpec> Nodes { get; set; } = new();
    public OpeningBattleSpec OpeningBattle { get; set; } = new();
}

public sealed class AntiStalemateRulesSpec
{
    public int MinReadyCombatShipsForBattle { get; set; } = 3;
    public double MinAmmoFractionForBattle { get; set; } = 0.25;
    public double BlockadePenaltyInner { get; set; } = 0.15;
    public double BlockadePenaltyHome { get; set; } = 0.30;
    public int HomeBlockadeExtraRepairTurns { get; set; } = 1;
    public int HomeBlockadeExtraRepairDays { get; set; } = 30;
    public double AirbaseRegenQuietPct { get; set; } = 35.0;
    public double AirbaseRegenAttackedPct { get; set; } = 20.0;
    public double AirbaseRegenQuietPer30Days { get; set; } = 40.0;
    public double AirbaseRegenAttackedPer30Days { get; set; } = 20.0;
    public double FleetCollapseValueRatio { get; set; } = 0.25;
    public int FleetCollapseMinShips { get; set; } = 4;
    public int FleetCollapseConsecutiveTurns { get; set; } = 2;
    public double LogisticsCollapseAmmoRatio { get; set; } = 0.10;
    public int LogisticsCollapseConsecutiveTurns { get; set; } = 2;
    public double StrategicVictoryMarginPoints { get; set; } = 12.0;
    public double DrawMarginPoints { get; set; } = 3.5;
}

public sealed class RepairRulesSpec
{
    public double Tier0MinHullPct { get; set; } = 85.0;
    public double Tier0MinSubsystemPct { get; set; } = 75.0;
    public double Tier1MinHullPct { get; set; } = 65.0;
    public double Tier1MinSubsystemPct { get; set; } = 50.0;
    public double Tier2MinHullPct { get; set; } = 40.0;
    public double Tier2MinSubsystemPct { get; set; } = 50.0;
    public double FieldHealAwayPct { get; set; } = 15.0;

    public int Tier1TurnsSmall { get; set; } = 1;
    public int Tier1TurnsMedium { get; set; } = 1;
    public int Tier1TurnsCapital { get; set; } = 2;

    public int Tier2TurnsSmall { get; set; } = 2;
    public int Tier2TurnsMedium { get; set; } = 3;
    public int Tier2TurnsCapital { get; set; } = 4;

    public int Tier3TurnsSmall { get; set; } = 4;
    public int Tier3TurnsMedium { get; set; } = 5;
    public int Tier3TurnsCapital { get; set; } = 8;

    public int AwayTransitExtraTurns { get; set; } = 1;

    public int Tier1DaysSmall { get; set; } = 20;
    public int Tier1DaysMedium { get; set; } = 28;
    public int Tier1DaysCapital { get; set; } = 45;

    public int Tier2DaysSmall { get; set; } = 60;
    public int Tier2DaysMedium { get; set; } = 90;
    public int Tier2DaysCapital { get; set; } = 140;

    public int Tier3DaysSmall { get; set; } = 120;
    public int Tier3DaysMedium { get; set; } = 180;
    public int Tier3DaysCapital { get; set; } = 270;

    public int AwayTransitDays { get; set; } = 15;
    public int LocalDockTransitDays { get; set; } = 5;
}

public sealed class CampaignShipGroupSpec
{
    public string PlatformId { get; set; } = string.Empty;
    public int Count { get; set; }
    public string? CallsignPrefix { get; set; }
    public int ReadyOnTurn { get; set; } = 1;
    public int? ReadyOnDay { get; set; }
    public string? AllyFaction { get; set; }
}

public sealed class AirframeProductionSpec
{
    public string PlatformId { get; set; } = string.Empty;
    public double Phase1PerTurn { get; set; }
    public double Phase2PerTurn { get; set; }
    public double? Phase1Per30Days { get; set; }
    public double? Phase2Per30Days { get; set; }
    public double? Phase3Per30Days { get; set; }
    public int MaxReinforcementTotal { get; set; } = 0;
    public bool IsExternalImport { get; set; }
}

public sealed class OrdnanceProductionSpec
{
    public string WeaponId { get; set; } = string.Empty;
    public double Phase1PerTurn { get; set; }
    public double Phase2PerTurn { get; set; }
    public double? Phase1Per30Days { get; set; }
    public double? Phase2Per30Days { get; set; }
    public double? Phase3Per30Days { get; set; }
    public bool IsExternalImport { get; set; }
    public bool IsStrategic { get; set; } = true;
}

public sealed class CampaignFactionSpec
{
    public string Name { get; set; } = string.Empty;
    public string Faction { get; set; } = string.Empty;
    public double GdpNominalTrillion { get; set; }
    public double GdpPppTrillion { get; set; }
    public double AutonomyIndex { get; set; } = 0.80;
    public double PrewarDefenseBudgetPppB { get; set; }

    public int BaseDrydockSlots { get; set; } = 6;
    public int WartimeDrydockSlots { get; set; } = 10;
    public int NuclearDrydockSlots { get; set; } = 2;
    public int Phase2StartDay { get; set; } = 91;
    public int Phase3StartDay { get; set; } = 271;
    public int? Phase2DrydockSlots { get; set; }
    public int? Phase3DrydockSlots { get; set; }
    public int? Phase3NuclearDrydockSlots { get; set; }
    public double Phase2RepairSpeedReduction { get; set; } = 0.15;
    public double Phase3RepairSpeedReduction { get; set; } = 0.25;
    public int? AwayTransitDaysOverride { get; set; }
    public int? LocalDockTransitDaysOverride { get; set; }
    public int LocalConventionalDrydockSlots { get; set; } = 0;
    public int LocalConventionalWartimeDrydockSlots { get; set; } = 0;
    public int? LocalDrydockMinNodeIndex { get; set; }
    public int? LocalDrydockMaxNodeIndex { get; set; }
    public string? AllyFaction { get; set; }
    public double? AllyAttritionCapRatio { get; set; }
    public int WartimeSurgeTurn { get; set; } = 5;
    public double WartimeSurgeMult { get; set; } = 2.0;
    public double WartimeRepairSpeedReduction { get; set; } = 0.20;
    public int? AwayTransitExtraTurnsOverride { get; set; }
    public int? AwayTransitThresholdNodeIndex { get; set; }

    public int ExportRequisitionTurn { get; set; } = 2;
    public Dictionary<string, int> ExportRequisitionOrdnanceBonus { get; set; } = new();
    public List<CampaignShipGroupSpec> ExportRequisitionShips { get; set; } = new();

    public List<CampaignShipGroupSpec> InitialShips { get; set; } = new();
    public List<CampaignShipGroupSpec> SurgeQueue { get; set; } = new();
    public List<CampaignShipGroupSpec> PipelineQueue { get; set; } = new();

    public Dictionary<string, int> InitialAirframes { get; set; } = new();
    public List<AirframeProductionSpec> AirframeProduction { get; set; } = new();

    public Dictionary<string, int> InitialOrdnanceStock { get; set; } = new();
    public List<OrdnanceProductionSpec> OrdnanceProduction { get; set; } = new();

    public List<string> UntrackedUtilityWeapons { get; set; } = new();
    public double ScarcityDowngradeRatio { get; set; } = 0.25;
}

public sealed class PlarfBatteryEntrySpec
{
    public string Loadout { get; set; } = "df21d_battery";
    public int Count { get; set; } = 1;
    public double StandoffDistanceM { get; set; } = 0.0;
}

public sealed class NodeSideCapsSpec
{
    public int MaxCarriers { get; set; } = 1;
    public int MaxSurfaceCombatants { get; set; } = 7;
    public int MaxSubmarines { get; set; } = 3;
    public int MaxLogisticsHvu { get; set; } = 1;
    public int? MaxAllyCarriers { get; set; }
    public int? MaxAllySurfaceCombatants { get; set; }
    public int? MaxAllySubmarines { get; set; }
    public int? MaxAllyLogisticsHvu { get; set; }
    public double BaseSupplyFactor { get; set; } = 0.80;
    public double SupplyBonusPerHvu { get; set; } = 0.15;
    public double MinWithdrawLossRatio { get; set; } = 0.35;
    public double MinWithdrawLossGap { get; set; } = 0.22;
    public double CollapseWithdrawLossRatio { get; set; } = 0.55;
    public double WinchesterWithdrawLossRatio { get; set; } = 0.25;
    public double DisengageDurationS { get; set; } = 300.0;
    public double CarrierAirMagazineMult { get; set; } = 2.0;
    public double AirbaseMagazineMult { get; set; } = 2.5;
    public bool AllowLittoralAssets { get; set; } = false;
    public Dictionary<string, int> LandAirCaps { get; set; } = new();
    public Dictionary<string, int> EdgeBomberCaps { get; set; } = new();
    public List<PlarfBatteryEntrySpec> PlarfBatteries { get; set; } = new();
    public List<AirbaseSiteSpec> Airbases { get; set; } = new();
}

public sealed class CampaignNodeSpec
{
    public int NodeIndex { get; set; }
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string MapBand { get; set; } = "open_ocean";
    public double WidthM { get; set; } = 560000.0;
    public double HeightM { get; set; } = 320000.0;
    public double WaterDepthM { get; set; } = 3200.0;
    public double ThermoclineDepthM { get; set; } = -100.0;
    public double AmbientNoiseDb { get; set; } = 68.0;
    public int SeaState { get; set; } = 4;
    public string Weather { get; set; } = "overcast";
    public double MaxMatchDurationS { get; set; } = 21600.0;
    public string MissionProfile { get; set; } = "standard"; // standard | strait_breakout
    public string? AttackerSide { get; set; } // team_a | team_b (optional; derived from moving side if null)
    public double ObjectiveRadiusM { get; set; } = 50000.0;
    public bool FavorsAsw { get; set; }
    public bool FavorsStrike { get; set; }
    public bool PreferSsk { get; set; }
    public bool AllowEdgeMpa { get; set; } = true;
    public bool EnableSatIsr { get; set; } = false;
    public bool EnableSbirsWarning { get; set; } = false;
    public double? SatRevisitOverrideS { get; set; }
    public double? SatSwathWidthM { get; set; }
    public SatIsrDegradationSpec? SatIsrDegradation { get; set; }
    public double? SubBarrierMinFracA { get; set; }
    public double? SubBarrierMaxFracA { get; set; }
    public double? SubBarrierMinFracB { get; set; }
    public double? SubBarrierMaxFracB { get; set; }
    public List<IslandObstacleSpec> Islands { get; set; } = new();
    public List<WeatherFrontSpec> WeatherFronts { get; set; } = new();
    public List<BathymetryZoneSpec> BathymetryZones { get; set; } = new();
    public NodeSideCapsSpec TeamACaps { get; set; } = new();
    public NodeSideCapsSpec TeamBCaps { get; set; } = new();
}

public sealed class OpeningUnitEntrySpec
{
    public string PlatformId { get; set; } = string.Empty;
    public string Loadout { get; set; } = "balanced";
    public bool IsLandBased { get; set; }
    public string? HomeAirbaseId { get; set; }
    public double? LaunchDelayS { get; set; }
    public double? ArrivalTimeS { get; set; }
}

public sealed class OpeningBattleSpec
{
    public int NodeIndex { get; set; } = 0;
    public List<OpeningUnitEntrySpec> TeamA { get; set; } = new();
    public List<OpeningUnitEntrySpec> TeamB { get; set; } = new();
}
