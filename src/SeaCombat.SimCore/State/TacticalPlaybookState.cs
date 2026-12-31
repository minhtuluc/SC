using SeaCombat.SimCore.Data;

namespace SeaCombat.SimCore.State;

public enum OperationalPlaybook
{
    StandardDoctrine,
    FlankPincer,
    EmconAmbush,
    SeadBaitAndStrike,
    FeintAndFlank,
    DistributedVanguard,
    CounterIsrSweep,
    SaturationAlphaStrike,
    BastionDefense,
    SubmarineWolfpack,
    IslandShadowAmbush,
    AswHunterKiller
}

public readonly record struct PostureProfile(
    double CapDepthMult,
    double SurfaceStandoffMult,
    bool HoldDefensiveAnchor,
    bool PreferIslandCover,
    bool EnableLfasScreen,
    double NuclearSubSprintMps,
    double SskTransitMps,
    bool SuppressSubVlfNearThreat,
    double WithdrawLossDelta,
    double WithdrawCollapseDelta,
    double AmmoReserveMult,
    bool PrioritizeHvuAirDefense);

public static class PostureRules
{
    private static readonly PostureProfile FleetClashProfile = new(
        CapDepthMult: 1.00,
        SurfaceStandoffMult: 1.00,
        HoldDefensiveAnchor: false,
        PreferIslandCover: false,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 7.2,
        SskTransitMps: 3.85,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: 0.0,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: false);

    private static readonly PostureProfile ExpeditionaryStrikeProfile = new(
        CapDepthMult: 1.16,
        SurfaceStandoffMult: 0.92,
        HoldDefensiveAnchor: false,
        PreferIslandCover: false,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 7.2,
        SskTransitMps: 3.85,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: 0.05,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: false);

    private static readonly PostureProfile BastionHoldProfile = new(
        CapDepthMult: 0.80,
        SurfaceStandoffMult: 1.12,
        HoldDefensiveAnchor: true,
        PreferIslandCover: true,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 5.5,
        SskTransitMps: 3.2,
        SuppressSubVlfNearThreat: true,
        WithdrawLossDelta: 0.10,
        WithdrawCollapseDelta: 0.08,
        AmmoReserveMult: 1.20,
        PrioritizeHvuAirDefense: true);

    private static readonly PostureProfile ConvoyEscortProfile = new(
        CapDepthMult: 0.70,
        SurfaceStandoffMult: 1.00,
        HoldDefensiveAnchor: true,
        PreferIslandCover: false,
        EnableLfasScreen: true,
        NuclearSubSprintMps: 6.0,
        SskTransitMps: 3.85,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: 0.12,
        WithdrawCollapseDelta: 0.12,
        AmmoReserveMult: 1.15,
        PrioritizeHvuAirDefense: true);

    private static readonly PostureProfile RaiderStrikeProfile = new(
        CapDepthMult: 1.05,
        SurfaceStandoffMult: 1.06,
        HoldDefensiveAnchor: false,
        PreferIslandCover: false,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 7.2,
        SskTransitMps: 3.85,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: -0.05,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 0.65,
        PrioritizeHvuAirDefense: false);

    private static readonly PostureProfile StraitBreakoutProfile = new(
        CapDepthMult: 1.08,
        SurfaceStandoffMult: 0.65,
        HoldDefensiveAnchor: false,
        PreferIslandCover: false,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 7.2,
        SskTransitMps: 3.85,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: 0.06,
        WithdrawCollapseDelta: 0.05,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: false);

    private static readonly PostureProfile LittoralAmbushProfile = new(
        CapDepthMult: 0.82,
        SurfaceStandoffMult: 0.95,
        HoldDefensiveAnchor: false,
        PreferIslandCover: true,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 5.2,
        SskTransitMps: 3.2,
        SuppressSubVlfNearThreat: true,
        WithdrawLossDelta: 0.0,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: false);

    private static readonly PostureProfile BarrierDefenseProfile = new(
        CapDepthMult: 0.85,
        SurfaceStandoffMult: 1.05,
        HoldDefensiveAnchor: true,
        PreferIslandCover: false,
        EnableLfasScreen: true,
        NuclearSubSprintMps: 5.6,
        SskTransitMps: 3.2,
        SuppressSubVlfNearThreat: false,
        WithdrawLossDelta: 0.0,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: true);

    private static readonly PostureProfile StealthBreakoutProfile = new(
        CapDepthMult: 0.85,
        SurfaceStandoffMult: 1.00,
        HoldDefensiveAnchor: false,
        PreferIslandCover: false,
        EnableLfasScreen: false,
        NuclearSubSprintMps: 6.2,
        SskTransitMps: 3.5,
        SuppressSubVlfNearThreat: true,
        WithdrawLossDelta: 0.0,
        WithdrawCollapseDelta: 0.0,
        AmmoReserveMult: 1.0,
        PrioritizeHvuAirDefense: false);

    public static PostureProfile GetProfile(TeamPosture posture) => posture switch
    {
        TeamPosture.ExpeditionaryStrike => ExpeditionaryStrikeProfile,
        TeamPosture.BastionHold => BastionHoldProfile,
        TeamPosture.ConvoyEscort => ConvoyEscortProfile,
        TeamPosture.RaiderStrike => RaiderStrikeProfile,
        TeamPosture.StraitBreakout => StraitBreakoutProfile,
        TeamPosture.LittoralAmbush => LittoralAmbushProfile,
        TeamPosture.BarrierDefense => BarrierDefenseProfile,
        TeamPosture.StealthBreakout => StealthBreakoutProfile,
        _ => FleetClashProfile
    };

    public static bool IsPlaybookAllowed(TeamPosture posture, OperationalPlaybook pb) => posture switch
    {
        TeamPosture.ExpeditionaryStrike => pb is not (OperationalPlaybook.BastionDefense or OperationalPlaybook.IslandShadowAmbush),
        TeamPosture.BastionHold => pb is not (OperationalPlaybook.DistributedVanguard or OperationalPlaybook.FeintAndFlank),
        TeamPosture.ConvoyEscort => pb is OperationalPlaybook.AswHunterKiller
            or OperationalPlaybook.BastionDefense
            or OperationalPlaybook.StandardDoctrine
            or OperationalPlaybook.EmconAmbush
            or OperationalPlaybook.IslandShadowAmbush,
        TeamPosture.RaiderStrike => pb is not (OperationalPlaybook.BastionDefense or OperationalPlaybook.AswHunterKiller or OperationalPlaybook.DistributedVanguard),
        TeamPosture.StraitBreakout => pb is not (OperationalPlaybook.BastionDefense or OperationalPlaybook.IslandShadowAmbush),
        TeamPosture.LittoralAmbush => pb is OperationalPlaybook.IslandShadowAmbush
            or OperationalPlaybook.EmconAmbush
            or OperationalPlaybook.SubmarineWolfpack
            or OperationalPlaybook.BastionDefense
            or OperationalPlaybook.FeintAndFlank
            or OperationalPlaybook.FlankPincer
            or OperationalPlaybook.StandardDoctrine,
        TeamPosture.BarrierDefense => pb is OperationalPlaybook.AswHunterKiller
            or OperationalPlaybook.BastionDefense
            or OperationalPlaybook.EmconAmbush
            or OperationalPlaybook.StandardDoctrine
            or OperationalPlaybook.SubmarineWolfpack
            or OperationalPlaybook.FlankPincer
            or OperationalPlaybook.IslandShadowAmbush,
        TeamPosture.StealthBreakout => pb is OperationalPlaybook.SubmarineWolfpack
            or OperationalPlaybook.EmconAmbush
            or OperationalPlaybook.FlankPincer
            or OperationalPlaybook.StandardDoctrine,
        _ => true
    };

    public static TeamPosture ResolvePosture(ScenarioSpec scenario, TeamId team, List<UnitState> myUnits, List<UnitState> mySurface)
    {
        var spawn = team == TeamId.TeamA ? scenario.TeamA : scenario.TeamB;
        if (spawn.Posture != TeamPosture.Auto)
            return spawn.Posture;

        if (scenario.MissionGoal is { } mg)
        {
            var isAtk = (string.Equals(mg.AttackerTeam, "team_a", StringComparison.OrdinalIgnoreCase) ? TeamId.TeamA : TeamId.TeamB) == team;
            if (string.Equals(mg.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase))
                return isAtk ? TeamPosture.ConvoyEscort : TeamPosture.RaiderStrike;
            if (string.Equals(mg.Profile, "strait_breakout", StringComparison.OrdinalIgnoreCase))
                return isAtk ? TeamPosture.StraitBreakout : TeamPosture.LittoralAmbush;
            if (string.Equals(mg.Profile, "asw_barrier_hunt", StringComparison.OrdinalIgnoreCase))
                return isAtk ? TeamPosture.StealthBreakout : TeamPosture.BarrierDefense;
        }

        if (mySurface.Count == 0 && myUnits.Any(u => u.Spec.Domain == Domain.Subsurface))
            return TeamPosture.StealthBreakout;

        if (string.Equals(scenario.MapBand, "littoral", StringComparison.OrdinalIgnoreCase) && scenario.Islands.Count > 0)
            return TeamPosture.LittoralAmbush;

        return TeamPosture.FleetClash;
    }
}

public sealed class TeamTacticalState
{
    public TeamId Team { get; init; }
    public TeamPosture Posture { get; set; } = TeamPosture.FleetClash;
    public OperationalPlaybook InitialPlaybook { get; set; } = OperationalPlaybook.StandardDoctrine;
    public OperationalPlaybook ActivePlaybook { get; set; } = OperationalPlaybook.StandardDoctrine;

    // Layer 1: Playbook geometry & timing parameters (seeded deterministically via world.Rng)
    public int FeintSideSign { get; set; } = 1;       // +1 North, -1 South
    public double FlankAngleRad { get; set; } = 0.72; // 35-55 deg (~0.61-0.96 rad)
    public double BaitLeadTimeS { get; set; } = 75.0; // 60-90 s bait-before-punch stagger
    public int AmbushIslandIndex { get; set; } = -1;  // Index into Scenario.Islands for IslandShadowAmbush
    public double VanguardPushM { get; set; } = 35000.0; // 28-45 km forward SAG vanguard push
    public double BastionHoldFrac { get; set; } = 0.45;  // 0.38-0.55 standoff factor for BastionDefense
    public double SprintDriftCycleS { get; set; } = 420.0; // 360-480 s sprint-and-drift ASW cycle
    public double SprintDriftPhaseS { get; set; }

    // Layer 2: Bounded tactical randomization parameters
    public double CapDepthOffsetM { get; set; }
    public double CapLateralBiasM { get; set; }
    public double IsrSweepAngleOffsetRad { get; set; }
    public double IsrDepthMult { get; set; } = 1.0;
    public double AewLateralBiasM { get; set; }
    public double ZigZagLegPeriodS { get; set; } = 360.0;
    public double ZigZagAmplitudeRad { get; set; } = 0.24;
    public double ZigZagPhaseOffsetS { get; set; }
    public int ZigZagSign { get; set; } = 1;
    public double BlinkCycleS { get; set; } = 110.0;
    public double BlinkDurationS { get; set; } = 28.0;
    public double CarrierBoxOffsetXM { get; set; }
    public double CarrierBoxOffsetYM { get; set; }

    // Layer 3: Mid-battle adaptive state switch (strictly FOW-safe)
    public double NextEvalAtS { get; set; } = 120.0;
    public double LastSwitchAtS { get; set; } = -1000.0;
    public int SwitchCount { get; set; }
    public bool DefensiveCapMode { get; set; }
    public bool SurfaceHoldBackMode { get; set; }
    public bool AsymmetricAmbushMode { get; set; }
    public double AsymmetricAmbushSinceS { get; set; } = -1.0;
    public int InitialAewCount { get; set; }
    public int InitialAirCombatCount { get; set; }
    public int InitialCarrierCount { get; set; }
    public int InitialDdgCount { get; set; }
    public List<string> SwitchHistory { get; } = new();
}
