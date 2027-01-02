using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;

namespace SeaCombat.CampaignCore;

public enum ShipStatus
{
    Ready,
    AfloatRepair,
    InDrydock,
    QueuedDrydock,
    Sunk,
    InSurge,
    InPipeline
}

public sealed class PersistentShip
{
    public string ShipId { get; set; } = string.Empty;
    public string Callsign { get; set; } = string.Empty;
    public string PlatformId { get; set; } = string.Empty;
    public string? AllyFaction { get; set; }
    public bool UsesLocalDrydock { get; set; }
    public bool IsCapital { get; set; }
    public bool RequiresNuclearDock { get; set; }
    public bool IsLogisticsHvu { get; set; }
    public bool IsSubmarine { get; set; }
    public bool IsSsk { get; set; }
    public bool IsCarrier { get; set; }
    public bool IsAawEscort { get; set; }
    public bool IsAswEscort { get; set; }
    public double DisplacementTons { get; set; }
    public double HullValueWeight { get; set; }

    public ShipStatus Status { get; set; } = ShipStatus.Ready;
    public int ReadyOnTurn { get; set; } = 1;
    public int ReadyOnDay { get; set; } = 1;
    public int RepairTurnsRemaining { get; set; }
    public int TransitTurnsRemaining { get; set; }
    public double RepairDaysRemaining { get; set; }
    public double TransitDaysRemaining { get; set; }
    public int DamageTier { get; set; }

    public double HullPct { get; set; } = 100.0;
    public double SensorsPct { get; set; } = 100.0;
    public double WeaponsPct { get; set; } = 100.0;
    public double PropulsionPct { get; set; } = 100.0;
    public double FlightDeckPct { get; set; } = 100.0;

    public int BattlesFought { get; set; }
    public int Kills { get; set; }
}

public sealed class PersistentAirbase
{
    public int NodeIndex { get; set; }
    public string AirbaseId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public double RunwayIntegrityPct { get; set; } = 100.0;
    public bool AttackedThisTurn { get; set; }
}

public sealed class CampaignFactionState
{
    public TeamId Team { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Faction { get; init; } = string.Empty;
    public CampaignFactionSpec Spec { get; init; } = null!;

    public List<PersistentShip> Ships { get; } = new();
    public Dictionary<string, PersistentAirbase> AirbasesByKey { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, int> AirframesAvailable { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> AirframesLost { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> AirframesReinforced { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> AirframeProdCarry { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, int> OrdnanceStock { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, double> OrdnanceProdCarry { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> OrdnanceProducedTotal { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> OrdnanceFiredTotal { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> OrdnanceLostSunkTotal { get; } = new(StringComparer.OrdinalIgnoreCase);

    public double InitialCombatValue { get; set; }
    public double InitialStrategicAmmoScore { get; set; }
    public int InitialAllyShipCount { get; set; }
    public bool AllyAttritionCapReached { get; set; }
    public int ConsecutiveBelowFleetCollapse { get; set; }
    public int ConsecutiveBelowLogisticsCollapse { get; set; }
    public int CumulativeDrydockQueueOverflowTurns { get; set; }
    public int MaxDrydockQueueDepth { get; set; }
    public bool ExportRequisitionApplied { get; set; }
    public int CumulativeBlockadePenaltyTurns { get; set; }
    public int TurnsOnEnemyHalf { get; set; }
}

public sealed class CampaignTurnRecord
{
    public int Turn { get; init; }
    public int DayStart { get; init; }
    public int InterludeDaysAfter { get; set; }
    public int IndustrialPhaseA { get; init; } = 1;
    public int IndustrialPhaseB { get; init; } = 1;
    public int NodeIndex { get; init; }
    public string NodeId { get; init; } = string.Empty;
    public bool BattleFought { get; init; }
    public string? YieldedBy { get; init; }
    public int? BattleSeed { get; init; }
    public string Winner { get; init; } = string.Empty;
    public string EndReason { get; init; } = string.Empty;
    public double DurationS { get; init; }
    public int NextNodeIndex { get; init; }

    public int DeployedShipsA { get; init; }
    public int DeployedShipsB { get; init; }
    public int DeployedAirA { get; init; }
    public int DeployedAirB { get; init; }
    public int SunkShipsA { get; init; }
    public int SunkShipsB { get; init; }
    public int SunkAirA { get; init; }
    public int SunkAirB { get; init; }
    public int DrydockEntriesA { get; init; }
    public int DrydockEntriesB { get; init; }
    public int DrydockQueueEndA { get; init; }
    public int DrydockQueueEndB { get; init; }
    public double BlockadePenaltyA { get; init; }
    public double BlockadePenaltyB { get; init; }
    public int ReadyShipsEndA { get; init; }
    public int ReadyShipsEndB { get; init; }
    public int AmmoLoadedA { get; init; }
    public int AmmoLoadedB { get; init; }
    public int AmmoReturnedA { get; init; }
    public int AmmoReturnedB { get; init; }
    public int AmmoLostSunkA { get; init; }
    public int AmmoLostSunkB { get; init; }
    public int AmmoFiredA { get; init; }
    public int AmmoFiredB { get; init; }
    public int AmmoConservationErrorA { get; init; }
    public int AmmoConservationErrorB { get; init; }
    public bool AiSanityPassed { get; init; }
    public double? WastedSamPct { get; init; }
    public double OverkillPct { get; init; }
    public double UndetSubFastPct { get; init; }
    public string? ReplayFile { get; init; }
    public List<string> Notes { get; init; } = new();
    public List<string> DeployedCallsignsA { get; init; } = new();
    public List<string> DeployedCallsignsB { get; init; } = new();
    public List<string> SunkCallsignsA { get; init; } = new();
    public List<string> SunkCallsignsB { get; init; } = new();
    public Dictionary<string, double> AirbaseIntegrityEnd { get; init; } = new();
}

public sealed class CampaignStrategicScore
{
    public double TotalA { get; init; }
    public double TotalB { get; init; }
    public double FrontlineA { get; init; }
    public double FrontlineB { get; init; }
    public double FleetValueA { get; init; }
    public double FleetValueB { get; init; }
    public double BlockadeControlA { get; init; }
    public double BlockadeControlB { get; init; }
    public double LogisticsReservesA { get; init; }
    public double LogisticsReservesB { get; init; }
}

public sealed class CampaignOutcomeReport
{
    public string CampaignId { get; init; } = string.Empty;
    public int Seed { get; init; }
    public string Winner { get; init; } = string.Empty; // TeamA | TeamB | Draw
    public string VictoryType { get; init; } = string.Empty; // DecisivePush | FleetCollapse | LogisticsCollapse | MutualExhaustion | StrategicVictory | TrueStalemate
    public int TurnsPlayed { get; init; }
    public int TotalDaysElapsed { get; init; }
    public int FinalNodeIndex { get; init; }
    public CampaignStrategicScore SettlementScore { get; init; } = new();
    public int TotalBattlesFought { get; init; }
    public int TotalSingleDraws { get; init; }
    public int TotalOperationalYields { get; init; }
    public int TotalAmmoConservationError { get; init; }
    public int TotalSunkShipsA { get; init; }
    public int TotalSunkShipsB { get; init; }
    public Dictionary<string, int> SunkByClassA { get; init; } = new();
    public Dictionary<string, int> SunkByClassB { get; init; } = new();
    public Dictionary<string, int> RemainingStockA { get; init; } = new();
    public Dictionary<string, int> RemainingStockB { get; init; } = new();
    public Dictionary<string, int> RemainingAirA { get; init; } = new();
    public Dictionary<string, int> RemainingAirB { get; init; } = new();
    public int DrydockOverflowTurnsA { get; init; }
    public int DrydockOverflowTurnsB { get; init; }
    public int MaxDrydockQueueA { get; init; }
    public int MaxDrydockQueueB { get; init; }
    public List<string> BottleneckWeaponsA { get; init; } = new();
    public List<string> BottleneckWeaponsB { get; init; } = new();
    public List<CampaignTurnRecord> Turns { get; init; } = new();
}

public sealed class CampaignWorldState
{
    public CampaignDefinitionSpec Spec { get; init; } = null!;
    public int Seed { get; init; }
    public int CurrentTurn { get; set; } = 1;
    public int CurrentDay { get; set; } = 1;
    public int CurrentNodeIndex { get; set; }
    public int LastNodeIndex { get; set; }
    public int ConsecutiveMutualYields { get; set; }
    public CampaignFactionState TeamA { get; init; } = null!;
    public CampaignFactionState TeamB { get; init; } = null!;
    public List<CampaignTurnRecord> Turns { get; } = new();
}

public sealed class ComposedBattleContext
{
    public ScenarioSpec Scenario { get; init; } = null!;
    public Dictionary<string, PersistentShip> ShipByCallsignA { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PersistentShip> ShipByCallsignB { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> AirPlatformByCallsignA { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> AirPlatformByCallsignB { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> LoadedAmmoA { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> LoadedAmmoB { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public int DeployedShipsA => ShipByCallsignA.Count;
    public int DeployedShipsB => ShipByCallsignB.Count;
    public int DeployedAirA => AirPlatformByCallsignA.Count;
    public int DeployedAirB => AirPlatformByCallsignB.Count;
    public List<string> Notes { get; } = new();
}
