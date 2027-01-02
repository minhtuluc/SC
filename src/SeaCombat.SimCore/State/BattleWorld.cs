using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.Output;

namespace SeaCombat.SimCore.State;

public sealed class BattleWorld
{
    public SimDatabase Db { get; }
    public ScenarioSpec Scenario { get; }
    public SeededRng Rng { get; }
    public int Seed { get; }
    public double BaseDt { get; }
    public double Dt { get; set; }
    public double TimeS { get; set; }
    public int TickCount { get; set; }
    public int TacticalTicks { get; set; }
    public int OperationalTicks { get; set; }
    public bool RecordReplay { get; }

    public List<UnitState> Units { get; } = new();
    public List<MunitionState> Munitions { get; } = new();
    public List<SonobuoyState> Sonobuoys { get; } = new();
    public FactionTrackTable[] Tracks { get; }
    public List<SimEvent> Events { get; } = new();
    public Dictionary<string, WeaponStats> WeaponStatsByTeamAndId { get; } = new(StringComparer.OrdinalIgnoreCase);

    public BattleWinner Winner { get; set; } = BattleWinner.None;
    public string EndReason { get; set; } = string.Empty;
    public double FirstDetectionTeamAS { get; set; } = -1.0;
    public double FirstDetectionTeamBS { get; set; } = -1.0;
    public double ObjectiveScoreA { get; set; }
    public double ObjectiveScoreB { get; set; }
    public double NextSatSweepA { get; set; }
    public double NextSatSweepB { get; set; }
    public double NextFullAiUpdateS { get; set; }
    public double NextUnitSensorScanS { get; set; }
    public double LastUnitSensorScanS { get; set; }

    // Fleet tactical withdrawal & combat loss tracking
    public bool[] TeamWithdrawing { get; } = new bool[2];
    public double[] TeamWithdrawStartedAtS { get; } = new[] { -1.0, -1.0 };
    public double[] InitialCombatTonnage { get; } = new double[2];
    public double BothWinchesterSinceS { get; set; } = -1.0;

    // Layer 1-3 Trickster & Adaptive Tactical Playbook state (100% deterministic via Rng)
    public TeamTacticalState[] TacticalStates { get; } = new TeamTacticalState[2];

    // Dynamic environmental & operational incident state
    public double ActiveDuctingUntilS { get; set; }
    public double ActiveSquallUntilS { get; set; }
    public double CecBlackoutTeamAUntilS { get; set; }
    public double CecBlackoutTeamBUntilS { get; set; }
    public bool DuctingRolled { get; set; }
    public bool SquallRolled { get; set; }
    public bool BiologicsRolled { get; set; }
    public bool CecBlackoutRolled { get; set; }
    public double NextDuctingTriggerS { get; set; } = -1;
    public double NextSquallTriggerS { get; set; } = -1;
    public double NextBiologicsTriggerS { get; set; } = -1;
    public double NextCecBlackoutTriggerS { get; set; } = -1;
    public HashSet<string> ActiveWeatherFrontIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string LastDiurnalPhase { get; set; } = "day";
    public string LastSatIsrTier { get; set; } = string.Empty;
    public CampaignScoreBreakdown? CampaignScore { get; set; }
    public List<FalseSonarContact> FalseContacts { get; } = new();
    public List<FalseRadarContact> FalseRadarContacts { get; } = new();
    public int NextFalseRadarId { get; set; } = 8000;
    public Dictionary<string, double> BattleWeaponPkShift { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> IncidentCounts { get; } = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _eventCountsByType = new(StringComparer.Ordinal);

    // AI Sanity KPI counters
    public int TotalSalvoShotsVsValidTarget { get; set; }
    public int TotalOverkillShots { get; set; }
    public int TotalExpensiveSamVsCheapDrone { get; set; }
    public int TotalSamShots { get; set; }
    public int CheapDroneThreatsSpawned { get; set; }
    public int DrfmGhostShotsWasted { get; set; }
    public int DrfmGhostDistractions { get; set; }
    public Dictionary<int, double> LastDrfmDistractLogByUnit { get; } = new();

    private int _nextUnitId = 1;
    private int _nextMunitionId = 1;
    private int _nextSonobuoyId = 1;

    private readonly Dictionary<int, UnitState> _unitById = new();
    private readonly Dictionary<int, MunitionState> _munitionById = new();
    private readonly Dictionary<string, TaskGroupSpec>[] _taskGroupsByTeam =
    {
        new(StringComparer.OrdinalIgnoreCase),
        new(StringComparer.OrdinalIgnoreCase)
    };
    private int _indexedMunCount;
    private int _indexedLastMunId = -1;

    internal List<UnitState>[]? CachedRadarJammers;
    internal List<UnitState>[]? CachedCommsJammers;
    internal List<(UnitState Unit, double RelayLosM, double RelayLosSq)>[]? CachedUnjammedAirRelays;
    internal List<UnitState>[]? CachedSurfaceCec1Ships;
    internal Dictionary<int, double>? CachedReaderCommsJam;
    internal Dictionary<(int DetectorId, int ReaderId), bool>? CachedRelayPair;

    public BattleWorld(SimDatabase db, ScenarioSpec scenario, int seed, bool recordReplay = false)
    {
        Db = db;
        Scenario = scenario;
        Seed = seed;
        Rng = new SeededRng(seed);
        BaseDt = scenario.TacticalDtS.HasValue
            ? System.Math.Clamp(scenario.TacticalDtS.Value, 0.25, 1.0)
            : db.Constants.TickDtS;
        Dt = BaseDt;
        RecordReplay = recordReplay;
        Tracks = new[]
        {
            new FactionTrackTable { Team = TeamId.TeamA },
            new FactionTrackTable { Team = TeamId.TeamB }
        };

        foreach (var tg in scenario.TeamA.TaskGroups)
            _taskGroupsByTeam[0][tg.Id] = tg;
        foreach (var tg in scenario.TeamB.TaskGroups)
            _taskGroupsByTeam[1][tg.Id] = tg;

        var satDelay = scenario.FirstSatSweepDelayS ?? 0.0;
        NextSatSweepA = satDelay + GetEffectiveSatRevisitS(TeamId.TeamA) * 0.45;
        NextSatSweepB = satDelay + GetEffectiveSatRevisitS(TeamId.TeamB) * 0.45;

        // Pre-sample per-battle epistemic Pk uncertainty per weapon (shared reality bias per weapon family)
        if (db.Incidents.Enabled && db.Incidents.EnablePkUncertainty)
        {
            foreach (var w in db.Weapons.Values)
            {
                if (w.PkUncertainty > 0.0)
                {
                    var shift = System.Math.Clamp(Rng.NextGaussian(0.0, w.PkUncertainty), -0.22, 0.22);
                    BattleWeaponPkShift[w.Id] = shift;
                }
            }
        }

        // Pre-roll match-level environmental & network incident windows deterministically
        if (db.Incidents.Enabled)
        {
            var inc = db.Incidents;
            var span = System.Math.Max(600.0, scenario.MaxMatchDurationS * 0.65);
            if (Rng.Chance(inc.EvaporationDuctProbPerMatch))
                NextDuctingTriggerS = Rng.NextRange(60.0, span);
            if (Rng.Chance(inc.SquallFrontProbPerMatch))
                NextSquallTriggerS = Rng.NextRange(120.0, span);
            if (Rng.Chance(inc.BiologicsFalseContactProbPerMatch))
                NextBiologicsTriggerS = Rng.NextRange(90.0, span);
            if (Rng.Chance(inc.CecBlackoutProbPerMatch))
                NextCecBlackoutTriggerS = Rng.NextRange(150.0, span);
        }

        SpawnTeam(TeamId.TeamA, scenario.TeamA);
        SpawnTeam(TeamId.TeamB, scenario.TeamB);

        foreach (var team in new[] { TeamId.TeamA, TeamId.TeamB })
        {
            var carriers = Units.Where(u => u.Team == team && u.Spec.IsCarrier).ToList();
            if (carriers.Count == 0) continue;
            foreach (var u in Units)
            {
                if (u.Team != team || u.Spec.Domain != Domain.Surface || u.Spec.IsCarrier || u.Spec.IsConvoy || u.Spec.IsUsv || u.IsStationarySite)
                    continue;
                if (!string.IsNullOrEmpty(u.TaskGroupId))
                {
                    var tgCarrier = carriers.FirstOrDefault(cv => string.Equals(cv.TaskGroupId, u.TaskGroupId, StringComparison.OrdinalIgnoreCase));
                    if (tgCarrier is not null)
                    {
                        u.EscortCarrierUnitId = tgCarrier.Id;
                        continue;
                    }
                    continue;
                }
                if (Scenario.WidthM < 1200000.0) continue;
                UnitState? nearestCv = null;
                var bestD = 130000.0;
                foreach (var cv in carriers)
                {
                    var d = Vec2.Distance(u.Pos, cv.Pos);
                    if (d <= bestD)
                    {
                        bestD = d;
                        nearestCv = cv;
                    }
                }
                if (nearestCv is not null)
                    u.EscortCarrierUnitId = nearestCv.Id;
            }
        }

        InitialCombatTonnage[0] = Units
            .Where(u => u.Team == TeamId.TeamA && CountsTowardCombatLoss(u))
            .Sum(u => u.Spec.DisplacementTons);
        InitialCombatTonnage[1] = Units
            .Where(u => u.Team == TeamId.TeamB && CountsTowardCombatLoss(u))
            .Sum(u => u.Spec.DisplacementTons);

        TacticalStates[0] = InitializeTacticalState(TeamId.TeamA);
        TacticalStates[1] = InitializeTacticalState(TeamId.TeamB);
        LastDiurnalPhase = DiurnalPhase();
        LastSatIsrTier = GetSatIsrStatus();
    }

    public TeamTacticalState GetTacticalState(TeamId team) => TacticalStates[(int)team];

    public TaskGroupSpec? GetTaskGroup(TeamId team, string? id) =>
        !string.IsNullOrEmpty(id) && _taskGroupsByTeam[(int)team].TryGetValue(id, out var tg) ? tg : null;

    public double GetSatIsrHealthFraction()
    {
        if (!Scenario.EnableSatIsr) return 0.0;
        var sd = Scenario.SatIsrDegradation;
        if (sd is not { Enabled: true }) return 1.0;
        if (TimeS < sd.DegradeStartS) return 1.0;
        if (TimeS >= sd.FullDenialAtS) return 0.0;
        return 1.0 - (TimeS - sd.DegradeStartS) / (sd.FullDenialAtS - sd.DegradeStartS);
    }

    public string GetSatIsrStatus()
    {
        if (!Scenario.EnableSatIsr) return "off";
        var h = GetSatIsrHealthFraction();
        if (h <= 0.0) return "denied";
        if (h > 0.95) return "limited";
        return h >= 0.45 ? "degraded" : "severely_degraded";
    }

    public double GetEffectiveSatRevisitS(TeamId team)
    {
        var baseRevisit = Scenario.SatRevisitOverrideS ?? GetDoctrine(team).SatRevisitS;
        if (Scenario.SatIsrDegradation is not { Enabled: true } sd) return baseRevisit;
        var h = GetSatIsrHealthFraction();
        return baseRevisit * (1.0 + (1.0 - h) * (sd.MaxRevisitMult - 1.0));
    }

    public double? GetEffectiveSatSwathWidthM()
    {
        if (!Scenario.SatSwathWidthM.HasValue) return null;
        var baseSwath = Scenario.SatSwathWidthM.Value;
        if (Scenario.SatIsrDegradation is not { Enabled: true } sd) return baseSwath;
        var h = GetSatIsrHealthFraction();
        return baseSwath * (1.0 - (1.0 - h) * (1.0 - sd.MinSwathFraction));
    }

    public double GetEffectiveSatPassProb()
    {
        var h = GetSatIsrHealthFraction();
        if (h <= 0.0) return 0.0;
        if (Scenario.SatIsrDegradation is not { Enabled: true } sd) return 1.0;
        return sd.MinPassProb + h * (1.0 - sd.MinPassProb);
    }

    private TeamTacticalState InitializeTacticalState(TeamId team)
    {
        var doc = GetDoctrine(team);
        var myUnits = Units.Where(u => u.Team == team).ToList();
        var mySurface = myUnits.Where(u => u.Spec.Domain == Domain.Surface && !u.IsStationarySite && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
        var mySubs = myUnits.Where(u => u.Spec.Domain == Domain.Subsurface).ToList();
        var aewCount = myUnits.Count(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase));
        var fighterCount = myUnits.Count(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("fighter", StringComparer.OrdinalIgnoreCase));
        var hasCarrier = mySurface.Any(u => u.Spec.RoleTags.Contains("carrier", StringComparer.OrdinalIgnoreCase));
        var hasBomber = myUnits.Any(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("bomber", StringComparer.OrdinalIgnoreCase));
        var hasVlraam = myUnits.Any(u => u.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid =>
        {
            var w = Db.Weapons[wid];
            return w.Type == WeaponType.Aam && w.MaxRangeM >= 200000.0;
        })));
        var hasAswAssets = mySurface.Any(u =>
                u.Sensors.Any(s => s.Type == SensorType.TowedSonar)
                || u.Spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase))
            || myUnits.Any(u => u.Spec.Domain == Domain.Air
                && (u.Spec.RoleTags.Contains("mpa", StringComparer.OrdinalIgnoreCase)
                    || u.Spec.RoleTags.Contains("helo", StringComparer.OrdinalIgnoreCase)));
        var hasArm = myUnits.Any(u => u.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => Db.Weapons[wid].Type == WeaponType.Arm)));
        var hasHypersonic = myUnits.Any(u => u.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => Db.Weapons[wid].IsHypersonic)));
        var hasCruise = myUnits.Any(u => u.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => Db.Weapons[wid].Type == WeaponType.Ashm && !Db.Weapons[wid].IsHypersonic)));
        var hasMixedAshm = hasHypersonic && hasCruise;
        var hasIslands = Scenario.Islands.Count > 0;
        var isLargeMap = Scenario.WidthM >= 1000000.0;
        var posture = PostureRules.ResolvePosture(Scenario, team, myUnits, mySurface);

        var wStd = 0.85;
        var wFlank = 0.95;
        var wEmcon = 0.95;
        var wSead = (hasArm || hasMixedAshm) ? 1.35 : 0.0;
        var wFeint = (mySurface.Count >= 2 || fighterCount >= 4) ? 0.90 : 0.15;
        var wVanguard = mySurface.Count >= 4 ? 1.15 : 0.0;
        var wCounterIsr = fighterCount >= 4 ? 1.10 : 0.0;
        var wAlpha = (mySurface.Count >= 3 && (hasHypersonic || hasCruise)) ? 1.00 : 0.0;
        var wBastion = mySurface.Count >= 2 ? (hasIslands || doc.RiskTolerance <= 0.65 ? 0.85 : 0.45) : 0.0;
        var wWolfpack = mySubs.Count >= 2 ? 1.15 : (mySubs.Count == 1 && mySurface.Count == 0 ? 1.0 : 0.0);
        var wIslandAmbush = (hasIslands && mySurface.Count >= 1) ? 1.45 : 0.0;
        var wAswHk = hasAswAssets ? 0.90 : 0.0;

        if (doc.EmconAggressiveness >= 0.65) wEmcon += 0.7;
        if (doc.EmconAggressiveness >= 0.60)
        {
            if (wVanguard > 0) wVanguard += 0.4;
            if (wIslandAmbush > 0) wIslandAmbush += 0.4;
        }
        if (doc.SalvoSizeTarget >= 10 || doc.RiskTolerance >= 0.70)
        {
            if (wSead > 0) wSead += 0.6;
            wFlank += 0.5;
            if (wAlpha > 0) wAlpha += 0.7;
        }
        if (doc.RiskTolerance <= 0.65 && wBastion > 0) wBastion += 0.5;
        if (doc.SwarmPriority >= 0.60 && wFeint > 0) wFeint += 0.5;
        if (doc.AswCaution >= 0.65 && wAswHk > 0) wAswHk += 0.4;

        // Faction identity playbook weights (Lion = RN/NATO ASW & disciplined IAMD; Bear = bastion & salvo mass)
        if (string.Equals(doc.Faction, "lion", StringComparison.OrdinalIgnoreCase))
        {
            if (wAswHk > 0) wAswHk += 0.55;
            wEmcon += 0.45;
            if (wBastion > 0) wBastion += 0.45;
            if (wCounterIsr > 0) wCounterIsr += 0.35;
        }
        else if (string.Equals(doc.Faction, "bear", StringComparison.OrdinalIgnoreCase))
        {
            if (wBastion > 0) wBastion += 0.60;
            if (wAlpha > 0) wAlpha += 0.55;
            if (wWolfpack > 0) wWolfpack += 0.55;
            if (wCounterIsr > 0) wCounterIsr += 0.45;
        }
        else if (string.Equals(doc.Faction, "griffin", StringComparison.OrdinalIgnoreCase))
        {
            if (wBastion > 0) wBastion += 0.45;
            wEmcon += 0.35;
            if (wAswHk > 0) wAswHk += 0.35;
            if (wCounterIsr > 0) wCounterIsr += 0.35;
        }
        else if (string.Equals(doc.Faction, "crane", StringComparison.OrdinalIgnoreCase))
        {
            if (wAswHk > 0) wAswHk += 0.60;
            if (wBastion > 0) wBastion += 0.55;
            wEmcon += 0.50;
            if (wCounterIsr > 0) wCounterIsr += 0.40;
        }
        else if (string.Equals(doc.Faction, "tiger", StringComparison.OrdinalIgnoreCase))
        {
            if (wAlpha > 0) wAlpha += 0.50;
            if (wVanguard > 0) wVanguard += 0.45;
            wFlank += 0.35;
            if (wBastion > 0) wBastion += 0.30;
        }
        else if (string.Equals(doc.Faction, "elephant", StringComparison.OrdinalIgnoreCase))
        {
            if (wAlpha > 0) wAlpha += 0.55;
            wFlank += 0.45;
            if (wIslandAmbush > 0) wIslandAmbush += 0.45;
            if (wAswHk > 0) wAswHk += 0.30;
        }

        if (hasIslands)
        {
            wEmcon += 0.5;
            wFlank += 0.6;
        }
        if (isLargeMap && wVanguard > 0) wVanguard += 0.6;
        if (hasCarrier)
        {
            if (wVanguard > 0) wVanguard += 0.4;
            if (wAlpha > 0) wAlpha += 0.4;
            if (wBastion > 0) wBastion += 0.25;
        }
        if (hasBomber && wAlpha > 0) wAlpha += 0.4;
        if (hasVlraam && wCounterIsr > 0) wCounterIsr += 0.6;
        if (aewCount > 0 && wCounterIsr > 0) wCounterIsr += 0.4;
        if (mySubs.Count >= 3 && wWolfpack > 0) wWolfpack += 0.4;

        // Apply TeamPosture playbook weight biases (subsumes MissionGoal biases without extra RNG draws)
        switch (posture)
        {
            case TeamPosture.ExpeditionaryStrike:
                wStd *= 0.65;
                if (wSead > 0) wSead += 0.7;
                if (wCounterIsr > 0) wCounterIsr += 0.5;
                if (wAlpha > 0) wAlpha += 0.5;
                wFlank += 0.4;
                if (wVanguard > 0) wVanguard += 0.4;
                break;
            case TeamPosture.BastionHold:
                wStd *= 0.55;
                if (wBastion > 0) wBastion += 1.1;
                wEmcon += 0.7;
                if (hasIslands && wIslandAmbush > 0) wIslandAmbush += 0.8;
                if (wCounterIsr > 0) wCounterIsr += 0.4;
                if (wAlpha > 0) wAlpha += 0.3;
                break;
            case TeamPosture.ConvoyEscort:
                wStd += 0.6;
                if (wAswHk > 0) wAswHk += 0.9;
                if (wBastion > 0) wBastion += 0.9;
                wEmcon += 0.4;
                break;
            case TeamPosture.RaiderStrike:
                wStd *= 0.60;
                if (wWolfpack > 0) wWolfpack += 0.8;
                wFlank += 0.7;
                if (wFeint > 0) wFeint += 0.6;
                if (wAlpha > 0) wAlpha += 0.5;
                wEmcon += 0.4;
                break;
            case TeamPosture.StraitBreakout:
                wStd *= 0.65;
                wFlank += 0.8;
                if (wSead > 0) wSead += 0.6;
                if (wFeint > 0) wFeint += 0.5;
                if (wAswHk > 0) wAswHk += 0.4;
                break;
            case TeamPosture.LittoralAmbush:
                wStd *= 0.50;
                if (hasIslands && wIslandAmbush > 0) wIslandAmbush += 1.2;
                wEmcon += 0.8;
                if (wWolfpack > 0) wWolfpack += 0.6;
                if (wBastion > 0) wBastion += 0.5;
                break;
            case TeamPosture.BarrierDefense:
                wStd *= 0.50;
                if (wAswHk > 0) wAswHk += 1.4;
                if (wBastion > 0) wBastion += 0.6;
                wEmcon += 0.6;
                break;
            case TeamPosture.StealthBreakout:
                wStd *= 0.50;
                if (wWolfpack > 0) wWolfpack += 1.0;
                wEmcon += 0.9;
                wFlank += 0.5;
                break;
        }

        if (mySurface.Count == 0 && mySubs.Count > 0)
        {
            wSead = 0.0;
            wFeint = 0.20;
            wBastion = 0.0;
            wVanguard = 0.0;
            wAlpha = 0.0;
            wIslandAmbush = 0.0;
            wAswHk = 0.0;
            wEmcon += 0.8;
            wFlank += 0.6;
        }

        if (fighterCount >= 6)
        {
            if (wFeint > 0) wFeint += 0.5;
            wFlank += 0.4;
        }

        var weights = new (OperationalPlaybook Pb, double W)[]
        {
            (OperationalPlaybook.StandardDoctrine, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.StandardDoctrine) ? wStd : 0.0),
            (OperationalPlaybook.FlankPincer, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.FlankPincer) ? wFlank : 0.0),
            (OperationalPlaybook.EmconAmbush, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.EmconAmbush) ? wEmcon : 0.0),
            (OperationalPlaybook.SeadBaitAndStrike, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.SeadBaitAndStrike) ? wSead : 0.0),
            (OperationalPlaybook.FeintAndFlank, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.FeintAndFlank) ? wFeint : 0.0),
            (OperationalPlaybook.DistributedVanguard, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.DistributedVanguard) ? wVanguard : 0.0),
            (OperationalPlaybook.CounterIsrSweep, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.CounterIsrSweep) ? wCounterIsr : 0.0),
            (OperationalPlaybook.SaturationAlphaStrike, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.SaturationAlphaStrike) ? wAlpha : 0.0),
            (OperationalPlaybook.BastionDefense, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.BastionDefense) ? wBastion : 0.0),
            (OperationalPlaybook.SubmarineWolfpack, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.SubmarineWolfpack) ? wWolfpack : 0.0),
            (OperationalPlaybook.IslandShadowAmbush, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.IslandShadowAmbush) ? wIslandAmbush : 0.0),
            (OperationalPlaybook.AswHunterKiller, PostureRules.IsPlaybookAllowed(posture, OperationalPlaybook.AswHunterKiller) ? wAswHk : 0.0)
        };
        var totalW = weights.Sum(x => x.W);
        var roll = totalW > 0.0 ? Rng.NextDouble() * totalW : 0.0;
        var acc = 0.0;
        var chosen = OperationalPlaybook.StandardDoctrine;
        foreach (var (pb, w) in weights)
        {
            if (w <= 0) continue;
            acc += w;
            if (roll <= acc)
            {
                chosen = pb;
                break;
            }
        }

        var teamSpawn = team == TeamId.TeamA ? Scenario.TeamA : Scenario.TeamB;
        var anchorPt = new Vec2(teamSpawn.AnchorXM, teamSpawn.AnchorYM);
        var ambushIslandIdx = -1;
        if (hasIslands)
        {
            var nearestIslands = Scenario.Islands
                .Select((isl, idx) => (Idx: idx, Dist: Vec2.Distance(anchorPt, new Vec2(isl.X, isl.Y))))
                .OrderBy(x => x.Dist)
                .Take(System.Math.Min(2, Scenario.Islands.Count))
                .ToList();
            var pickIdx = System.Math.Min(nearestIslands.Count - 1, (int)(Rng.NextDouble() * nearestIslands.Count));
            ambushIslandIdx = nearestIslands[pickIdx].Idx;
        }

        var feintSign = Rng.Chance(0.5) ? 1 : -1;
        var flankAngle = Rng.NextRange(35.0, 55.0) * System.Math.PI / 180.0;
        var baitLeadS = Rng.NextRange(60.0, 90.0);
        var vanguardPushM = Rng.NextRange(28000.0, 45000.0);
        var bastionHoldFrac = Rng.NextRange(0.38, 0.55);
        var sprintDriftCycleS = Rng.NextRange(360.0, 480.0);
        var sprintDriftPhaseS = Rng.NextRange(0.0, 360.0);
        var state = new TeamTacticalState
        {
            Team = team,
            Posture = posture,
            InitialPlaybook = chosen,
            ActivePlaybook = chosen,
            FeintSideSign = feintSign,
            FlankAngleRad = flankAngle,
            BaitLeadTimeS = baitLeadS,
            AmbushIslandIndex = ambushIslandIdx,
            VanguardPushM = vanguardPushM,
            BastionHoldFrac = bastionHoldFrac,
            SprintDriftCycleS = sprintDriftCycleS,
            SprintDriftPhaseS = sprintDriftPhaseS,
            CapDepthOffsetM = Rng.NextRange(isLargeMap ? -45000.0 : -18000.0, isLargeMap ? 55000.0 : 22000.0),
            CapLateralBiasM = Rng.NextRange(isLargeMap ? -38000.0 : -16000.0, isLargeMap ? 38000.0 : 16000.0),
            IsrSweepAngleOffsetRad = Rng.NextRange(-0.26, 0.26),
            IsrDepthMult = Rng.NextRange(0.88, 1.12),
            AewLateralBiasM = Rng.NextRange(isLargeMap ? -45000.0 : -18000.0, isLargeMap ? 45000.0 : 18000.0),
            ZigZagLegPeriodS = Rng.NextRange(270.0, 480.0),
            ZigZagAmplitudeRad = Rng.NextRange(0.16, 0.30),
            ZigZagPhaseOffsetS = Rng.NextRange(0.0, 300.0),
            ZigZagSign = Rng.Chance(0.5) ? 1 : -1,
            BlinkCycleS = Rng.NextRange(95.0, 145.0),
            BlinkDurationS = Rng.NextRange(22.0, 38.0),
            NextEvalAtS = 120.0,
            InitialAewCount = aewCount,
            InitialAirCombatCount = fighterCount,
            InitialCarrierCount = mySurface.Count(u => u.Spec.IsCarrier),
            InitialDdgCount = mySurface.Count(u => u.Spec.IsDdgOrIamd)
        };

        var teamName = teamSpawn.Name;
        var extra = chosen switch
        {
            OperationalPlaybook.IslandShadowAmbush when ambushIslandIdx >= 0 => $", island=#{ambushIslandIdx}",
            OperationalPlaybook.DistributedVanguard => $", vanguard={vanguardPushM / 1000.0:F0}km",
            OperationalPlaybook.BastionDefense => $", hold={bastionHoldFrac:F2}",
            OperationalPlaybook.AswHunterKiller => $", sprintDrift={sprintDriftCycleS:F0}s",
            _ => string.Empty
        };
        LogEvent("playbook_selected", team, $"{teamName} selected playbook {chosen} (posture={posture}, flank={flankAngle * 180.0 / System.Math.PI:F0}deg, feint={(feintSign > 0 ? "N" : "S")}, baitLead={baitLeadS:F0}s{extra})");
        state.CarrierBoxOffsetXM = Rng.NextRange(-20000.0, 25000.0);
        state.CarrierBoxOffsetYM = Rng.NextRange(-60000.0, 60000.0);
        return state;
    }

    private bool CountsTowardCombatLoss(UnitState u) =>
        !u.IsStationarySite
        && u.Spec.Domain is Domain.Surface or Domain.Subsurface
        && (!u.Spec.IsConvoy || string.Equals(Scenario.MissionGoal?.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase));

    public double ComputeCombatLossRatio(TeamId team, bool requireBdaConfirmed = false)
    {
        var lostTonnage = 0.0;
        foreach (var u in Units)
        {
            if (u.Team != team || !CountsTowardCombatLoss(u)) continue;
            if (requireBdaConfirmed && Scenario.StrictFogOfWar && !u.EverDetected) continue;
            var hullRatio = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0);
            if (u.IsSunk && (!requireBdaConfirmed || TimeS >= u.MissionKillConfirmedAtS))
                lostTonnage += 1.0 * u.Spec.DisplacementTons;
            else if (u.IsMissionKilled && (!requireBdaConfirmed || TimeS >= u.MissionKillConfirmedAtS))
                lostTonnage += 0.75 * u.Spec.DisplacementTons;
            else if (!requireBdaConfirmed && hullRatio < 0.50)
            {
                var startRatio = u.InitialHullHp > 0.0 ? System.Math.Clamp(u.InitialHullHp / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0) : 1.0;
                var deltaLost = System.Math.Max(0.0, startRatio - hullRatio);
                lostTonnage += 0.40 * deltaLost * u.Spec.DisplacementTons;
            }
        }
        return lostTonnage / System.Math.Max(InitialCombatTonnage[(int)team], 1.0);
    }

    public int AllocateMunitionId() => _nextMunitionId++;

    public int AllocateSonobuoyId() => _nextSonobuoyId++;

    public void RecordIncident(string key, TeamId? team, string message)
    {
        IncidentCounts[key] = IncidentCounts.GetValueOrDefault(key) + 1;
        LogEvent("incident", team, $"[INCIDENT:{key}] {message}");
    }

    public double GetBattlePkShift(string weaponId) =>
        BattleWeaponPkShift.TryGetValue(weaponId, out var s) ? s : 0.0;

    public int EffectiveSeaState() =>
        System.Math.Min(6, Scenario.SeaState + (TimeS < ActiveSquallUntilS ? Db.Incidents.SquallSeaStateAdd : 0));

    public WeatherType EffectiveWeather()
    {
        var baseW = GetWeather();
        if (TimeS >= ActiveSquallUntilS) return baseW;
        return baseW == WeatherType.Clear ? WeatherType.Overcast : WeatherType.Storm;
    }

    public static bool TryGetWeatherFrontPos(WeatherFrontSpec f, double timeS, out Vec2 pos)
    {
        if (timeS < f.StartTimeS || timeS > f.EndTimeS)
        {
            pos = Vec2.Zero;
            return false;
        }
        var span = f.EndTimeS - f.StartTimeS;
        var frac = span > 1e-6 ? System.Math.Clamp((timeS - f.StartTimeS) / span, 0.0, 1.0) : 0.0;
        pos = new Vec2(
            f.StartX + (f.EndX - f.StartX) * frac,
            f.StartY + (f.EndY - f.StartY) * frac);
        return true;
    }

    private static WeatherType ParseWeatherType(string? s) => (s ?? string.Empty).ToLowerInvariant() switch
    {
        "overcast" => WeatherType.Overcast,
        "storm" => WeatherType.Storm,
        _ => WeatherType.Clear
    };

    public WeatherType EffectiveWeatherAt(Vec2 pos)
    {
        var w = EffectiveWeather();
        var fronts = Scenario.WeatherFronts;
        if (fronts.Count == 0) return w;
        for (var i = 0; i < fronts.Count; i++)
        {
            var f = fronts[i];
            if (!TryGetWeatherFrontPos(f, TimeS, out var fPos)) continue;
            if (Vec2.DistanceSquared(pos, fPos) <= f.RadiusM * f.RadiusM)
            {
                var fw = ParseWeatherType(f.Weather);
                if (fw > w) w = fw;
            }
        }
        return w;
    }

    public int EffectiveSeaStateAt(Vec2 pos)
    {
        var baseSs = EffectiveSeaState();
        var fronts = Scenario.WeatherFronts;
        if (fronts.Count == 0) return baseSs;
        var addMax = 0;
        for (var i = 0; i < fronts.Count; i++)
        {
            var f = fronts[i];
            if (!TryGetWeatherFrontPos(f, TimeS, out var fPos)) continue;
            if (Vec2.DistanceSquared(pos, fPos) <= f.RadiusM * f.RadiusM && f.SeaStateAdd > addMax)
                addMax = f.SeaStateAdd;
        }
        return System.Math.Clamp(baseSs + addMax, 0, 6);
    }

    public double EffectiveWaterDepthAt(Vec2 pos)
    {
        var depth = Scenario.WaterDepthM;
        var zones = Scenario.BathymetryZones;
        if (zones.Count == 0) return depth;
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            var dx = pos.X - z.X;
            var dy = pos.Y - z.Y;
            if (dx * dx + dy * dy <= z.RadiusM * z.RadiusM && z.WaterDepthM < depth)
                depth = z.WaterDepthM;
        }
        return depth;
    }

    public double EffectiveThermoclineAt(Vec2 pos)
    {
        var zones = Scenario.BathymetryZones;
        if (zones.Count == 0) return Scenario.ThermoclineDepthM;
        var found = false;
        var shallowest = double.NegativeInfinity;
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            var dx = pos.X - z.X;
            var dy = pos.Y - z.Y;
            if (dx * dx + dy * dy <= z.RadiusM * z.RadiusM)
            {
                if (!found || z.ThermoclineDepthM > shallowest)
                {
                    shallowest = z.ThermoclineDepthM;
                    found = true;
                }
            }
        }
        return found ? shallowest : Scenario.ThermoclineDepthM;
    }

    public double EffectiveAmbientNoiseDbAt(Vec2 pos)
    {
        var nl = Scenario.AmbientNoiseDb;
        var zones = Scenario.BathymetryZones;
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            var dx = pos.X - z.X;
            var dy = pos.Y - z.Y;
            if (dx * dx + dy * dy <= z.RadiusM * z.RadiusM && z.AmbientNoiseDb > nl)
                nl = z.AmbientNoiseDb;
        }
        var fronts = Scenario.WeatherFronts;
        if (fronts.Count > 0)
        {
            var addMax = 0.0;
            for (var i = 0; i < fronts.Count; i++)
            {
                var f = fronts[i];
                if (!TryGetWeatherFrontPos(f, TimeS, out var fPos)) continue;
                if (Vec2.DistanceSquared(pos, fPos) <= f.RadiusM * f.RadiusM && f.AmbientNoiseAddDb > addMax)
                    addMax = f.AmbientNoiseAddDb;
            }
            nl += addMax;
        }
        return nl;
    }

    public double EffectiveActiveSonarReverbMultAt(Vec2 pos)
    {
        var zones = Scenario.BathymetryZones;
        if (zones.Count == 0) return 1.0;
        var mult = 1.0;
        for (var i = 0; i < zones.Count; i++)
        {
            var z = zones[i];
            var dx = pos.X - z.X;
            var dy = pos.Y - z.Y;
            if (dx * dx + dy * dy <= z.RadiusM * z.RadiusM && z.ActiveSonarReverbMult < mult)
                mult = z.ActiveSonarReverbMult;
        }
        return mult;
    }

    public double LocalHourOfDay()
    {
        var raw = (Scenario.DiurnalCycle?.StartLocalHour ?? 12.0) + TimeS / 3600.0;
        var mod = raw % 24.0;
        return mod < 0.0 ? mod + 24.0 : mod;
    }

    public double EffectiveNightFactor()
    {
        if (Scenario.DiurnalCycle is not { Enabled: true }) return 0.0;
        var h = LocalHourOfDay();
        if (h >= 6.0 && h < 18.0) return 0.0;
        if ((h >= 5.0 && h < 6.0) || (h >= 18.0 && h < 19.0)) return 0.5;
        return 1.0;
    }

    public string DiurnalPhase()
    {
        var nf = EffectiveNightFactor();
        return nf <= 0.0 ? "day" : (nf < 1.0 ? "twilight" : "night");
    }

    public double EffectiveNightIrContrastMult() =>
        Scenario.DiurnalCycle is { Enabled: true } dc
            ? 1.0 + EffectiveNightFactor() * (dc.NightIrContrastMult - 1.0)
            : 1.0;

    public double EffectiveDiurnalEoMult() =>
        Scenario.DiurnalCycle is { Enabled: true } dc
            ? 1.0 - EffectiveNightFactor() * (1.0 - dc.NightEoMult)
            : 1.0;

    public double EffectiveIrWeatherMultAt(Vec2 posA, Vec2 posB)
    {
        var c = Db.Constants;
        var wA = EffectiveWeatherAt(posA);
        var wB = EffectiveWeatherAt(posB);
        var worst = wA > wB ? wA : wB;
        var baseMult = worst switch
        {
            WeatherType.Overcast => c.IrWeatherOvercast,
            WeatherType.Storm => c.IrWeatherStorm,
            _ => c.IrWeatherClear
        };
        return baseMult * EffectiveNightIrContrastMult();
    }

    public bool IsCecBlackout(TeamId team) =>
        team == TeamId.TeamA ? TimeS < CecBlackoutTeamAUntilS : TimeS < CecBlackoutTeamBUntilS;

    public int EffectiveCecTier(UnitState u)
    {
        var tier = u.Spec.CecTier;
        if (IsCecBlackout(u.Team)) tier = System.Math.Min(3, tier + 1);
        if (TimeS < u.CicDisruptedUntilS) tier = System.Math.Min(3, tier + 1);
        return tier;
    }

    public DoctrineSpec GetDoctrine(TeamId team)
    {
        var faction = team == TeamId.TeamA ? Scenario.TeamA.Faction : Scenario.TeamB.Faction;
        return Db.Doctrines[faction];
    }

    public WeatherType GetWeather() => Scenario.Weather.ToLowerInvariant() switch
    {
        "overcast" => WeatherType.Overcast,
        "storm" => WeatherType.Storm,
        _ => WeatherType.Clear
    };

    public UnitState? GetUnit(int id)
    {
        if (_unitById.Count != Units.Count)
        {
            _unitById.Clear();
            foreach (var u in Units)
                _unitById[u.Id] = u;
        }
        return _unitById.TryGetValue(id, out var unit) ? unit : null;
    }

    public MunitionState? GetMunition(int id)
    {
        var count = Munitions.Count;
        if (count != _indexedMunCount || (count > 0 && Munitions[count - 1].Id != _indexedLastMunId))
        {
            if (count > _indexedMunCount && (_indexedMunCount == 0 || Munitions[_indexedMunCount - 1].Id == _indexedLastMunId))
            {
                for (var i = _indexedMunCount; i < count; i++)
                {
                    var item = Munitions[i];
                    _munitionById[item.Id] = item;
                }
            }
            else
            {
                _munitionById.Clear();
                for (var i = 0; i < count; i++)
                {
                    var item = Munitions[i];
                    _munitionById[item.Id] = item;
                }
            }
            _indexedMunCount = count;
            _indexedLastMunId = count > 0 ? Munitions[count - 1].Id : -1;
        }
        return _munitionById.TryGetValue(id, out var mun) ? mun : null;
    }

    public void PruneInactiveMunitions()
    {
        Munitions.RemoveAll(m => !m.IsActive);
        _munitionById.Clear();
        var count = Munitions.Count;
        for (var i = 0; i < count; i++)
        {
            var item = Munitions[i];
            _munitionById[item.Id] = item;
        }
        _indexedMunCount = count;
        _indexedLastMunId = count > 0 ? Munitions[count - 1].Id : -1;
    }

    internal void BuildJammerCaches()
    {
        var radar = new[] { new List<UnitState>(), new List<UnitState>() };
        var comms = new[] { new List<UnitState>(), new List<UnitState>() };
        foreach (var e in Units)
        {
            if (!e.IsOperational || !e.JammingActive || e.Spec.DecoysEw.EwJamPower <= 0.0 || e.SensorHealthRatio <= 0.05) continue;
            if (e.Spec.Domain == Domain.Air && e.AirState == AirMissionState.Rearming) continue;
            var t = (int)e.Team;
            radar[t].Add(e);
            if (e.Spec.DecoysEw.EwJamPower >= 1.2)
                comms[t].Add(e);
        }
        CachedRadarJammers = radar;
        CachedCommsJammers = comms;
    }

    internal void BuildRelayCachesForTeam(TeamId team)
    {
        CachedUnjammedAirRelays ??= new List<(UnitState Unit, double RelayLosM, double RelayLosSq)>[2];
        CachedSurfaceCec1Ships ??= new List<UnitState>[2];
        var t = (int)team;
        var enemyTeam = team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
        var relays = new List<(UnitState Unit, double RelayLosM, double RelayLosSq)>();
        var cec1Ships = new List<UnitState>();
        foreach (var u in Units)
        {
            if (!u.IsOperational || u.Team != team) continue;
            if (u.Spec.Domain == Domain.Air)
            {
                if (u.AirState != AirMissionState.Rearming && u.Z >= 3000.0
                    && Systems.SensorSystem.ComputeCommsJamOnPoint(this, u.Pos, enemyTeam) < 1.8)
                {
                    var los = Kinematics.RadarHorizonMeters(u.Z, 20.0) * 1.15;
                    relays.Add((u, los, los * los));
                }
            }
            else if (u.Spec.Domain == Domain.Surface && EffectiveCecTier(u) == 1 && u.RadarActive)
            {
                cec1Ships.Add(u);
            }
        }
        CachedUnjammedAirRelays[t] = relays;
        CachedSurfaceCec1Ships[t] = cec1Ships;
    }

    internal void RefreshCombatPhaseCaches()
    {
        if (CachedRadarJammers is not null)
        {
            BuildJammerCaches();
            BuildRelayCachesForTeam(TeamId.TeamA);
            BuildRelayCachesForTeam(TeamId.TeamB);
            CachedReaderCommsJam = null;
            CachedRelayPair = null;
        }
        else
        {
            ClearPhaseCaches();
        }
    }

    internal void ClearPhaseCaches()
    {
        CachedRadarJammers = null;
        CachedCommsJammers = null;
        CachedUnjammedAirRelays = null;
        CachedSurfaceCec1Ships = null;
        CachedReaderCommsJam = null;
        CachedRelayPair = null;
    }

    public WeaponStats GetOrCreateWeaponStats(TeamId team, WeaponSpec spec)
    {
        var key = $"{team}|{spec.Id}";
        if (!WeaponStatsByTeamAndId.TryGetValue(key, out var st))
        {
            st = new WeaponStats { WeaponId = spec.Id, Type = spec.Type.ToString().ToLowerInvariant() };
            WeaponStatsByTeamAndId[key] = st;
        }
        return st;
    }

    public void LogEvent(string type, TeamId? team, string message)
    {
        if (!RecordReplay && type is "detect" or "soft_kill")
            return;
        if (RecordReplay)
        {
            var count = _eventCountsByType.GetValueOrDefault(type);
            var typeCap = type switch
            {
                "esm_triangulate" => 2500,
                "detect_munition" => 2500,
                "sam_launch" => 5000,
                "sonobuoy_drop" => 1500,
                "detect" or "soft_kill" or "air_rtb" or "air_relaunch" or "air_rtb_complete" or "helo_rtb" or "helo_relaunch" or "deck_launch" => 3000,
                _ => int.MaxValue
            };
            if (count >= typeCap)
                return;
            if (typeCap != int.MaxValue && Events.Count >= 45000)
                return;
        }
        _eventCountsByType[type] = _eventCountsByType.GetValueOrDefault(type) + 1;
        Events.Add(new SimEvent
        {
            TimeS = System.Math.Round(TimeS, 1),
            Type = type,
            Team = team?.ToString() ?? "SYS",
            Message = message
        });
    }

    public void RegisterSubFlamingDatum(TeamId victimTeam, Vec2 pos, int suspectUnitId, double jitterM = 2200.0)
    {
        var table = Tracks[(int)victimTeam];
        var angle = Rng.NextDouble() * 2.0 * System.Math.PI;
        var dist = Rng.NextDouble() * jitterM;
        var noisyPos = new Vec2(
            System.Math.Clamp(pos.X + System.Math.Cos(angle) * dist, 1000.0, Scenario.WidthM - 1000.0),
            System.Math.Clamp(pos.Y + System.Math.Sin(angle) * dist, 1000.0, Scenario.HeightM - 1000.0));

        if (table.FlamingDatums.Any(d => d.SuspectUnitId == suspectUnitId && TimeS - d.TimeS < 30.0 && Vec2.Distance(d.Pos, noisyPos) < 5000.0))
            return;

        table.FlamingDatums.Add(new SubLaunchDatum
        {
            Pos = noisyPos,
            TimeS = TimeS,
            SuspectUnitId = suspectUnitId
        });
        LogEvent("sub_datum", victimTeam, $"Flaming datum detected near ({noisyPos.X / 1000.0:F0}, {noisyPos.Y / 1000.0:F0}) km");
    }

    private void SpawnTeam(TeamId team, TeamSpawnSpec spawn)
    {
        var headingRad = spawn.HeadingDeg * System.Math.PI / 180.0;
        var airbaseUnitById = new Dictionary<string, UnitState>(StringComparer.OrdinalIgnoreCase);
        var hostAviationOverridesById = new Dictionary<int, Dictionary<string, int>>();

        // Spawn destructible AirbaseSite infrastructure units (no changes required to platforms.json)
        foreach (var site in spawn.Airbases)
        {
            var abSpec = new PlatformSpec
            {
                Id = "Airbase-Site",
                Factions = new List<string> { spawn.Faction },
                Domain = Domain.Surface,
                RoleTags = new List<string> { "airbase", "infrastructure", "hvu" },
                DisplacementTons = 12000.0,
                DefaultAltitudeM = 35.0,
                MaxSpeedMps = 0.0,
                CruiseSpeedMps = 0.0,
                TurnRateRadS = 0.0,
                RcsM2 = 400.0,
                IrSignature = 2.0,
                HullHp = site.RunwayHp * 2.5,
                Subsystems = new SubsystemsHpSpec
                {
                    Sensors = 100.0,
                    Weapons = 100.0,
                    Propulsion = 100.0,
                    FlightDeck = site.RunwayHp
                },
                DamageControlRate = 4.0,
                CecTier = 1
            };
            var initRunwayPct = site.InitialRunwayHpPct.HasValue ? System.Math.Clamp(site.InitialRunwayHpPct.Value, 0.0, 100.0) : 100.0;
            var initAbHull = site.InitialRunwayHpPct.HasValue ? abSpec.HullHp * (0.4 + 0.6 * initRunwayPct / 100.0) : abSpec.HullHp;
            var abUnit = new UnitState
            {
                Id = _nextUnitId++,
                Callsign = string.IsNullOrWhiteSpace(site.Name) ? site.Id : site.Name,
                Team = team,
                Faction = spawn.Faction,
                Spec = abSpec,
                Pos = new Vec2(site.X, site.Y),
                Z = 0.0,
                TargetZ = 0.0,
                HeadingRad = headingRad,
                TargetHeadingRad = headingRad,
                InitialHullHp = initAbHull,
                HullHp = initAbHull,
                SensorsHp = abSpec.Subsystems.Sensors,
                WeaponsHp = abSpec.Subsystems.Weapons,
                PropulsionHp = abSpec.Subsystems.Propulsion,
                FlightDeckHp = site.RunwayHp * (initRunwayPct / 100.0),
                HomeAirbaseId = site.Id,
                AirbaseRepairTimeS = site.RepairTimeS,
                AirbaseLaunchIntervalS = site.LaunchIntervalS
            };
            Units.Add(abUnit);
            airbaseUnitById[site.Id] = abUnit;
            if (site.AviationOrdnanceOverrides is not null)
                hostAviationOverridesById[abUnit.Id] = site.AviationOrdnanceOverrides;
        }

        var unrepEnabled = Scenario.CampaignLogistics is { Enabled: true, EnableUnrep: true };
        var unrepPerHvu = Scenario.CampaignLogistics?.UnrepSupplyPointsPerHvu ?? 0;

        foreach (var us in spawn.Units)
        {
            var spec = Db.Platforms[us.PlatformId];
            var sensors = spec.SensorIds.Select(id => Db.Sensors[id]).ToList();
            var maxChannels = sensors.Sum(s => s.FireControlChannels);
            var primaryRadar = sensors.Where(s => s.Type == SensorType.ActiveRadar).OrderByDescending(s => s.MaxRangeM).FirstOrDefault();
            var maxRadar = primaryRadar?.MaxRangeM ?? 0.0;
            var maxRadarLpi = primaryRadar?.LpiFactor ?? 1.0;
            var hasTowed = sensors.Any(s => s.Type == SensorType.TowedSonar);
            var isStealthAir = spec.Domain == Domain.Air && spec.RoleTags.Contains("stealth", StringComparer.OrdinalIgnoreCase);

            var spawnPos = new Vec2(spawn.AnchorXM + us.OffsetXM, spawn.AnchorYM + us.OffsetYM);
            var initZ = us.InitialZM ?? spec.DefaultAltitudeM;
            if (spec.Domain == Domain.Subsurface)
                initZ = System.Math.Max(initZ, -(EffectiveWaterDepthAt(spawnPos) - 20.0));

            var initHullHp = us.InitialHullPct.HasValue
                ? spec.HullHp * (System.Math.Clamp(us.InitialHullPct.Value, 5.0, 100.0) / 100.0)
                : spec.HullHp;
            var initSensorsHp = us.InitialSensorsPct.HasValue
                ? spec.Subsystems.Sensors * (System.Math.Clamp(us.InitialSensorsPct.Value, 0.0, 100.0) / 100.0)
                : spec.Subsystems.Sensors;
            var initWeaponsHp = us.InitialWeaponsPct.HasValue
                ? spec.Subsystems.Weapons * (System.Math.Clamp(us.InitialWeaponsPct.Value, 0.0, 100.0) / 100.0)
                : spec.Subsystems.Weapons;
            var initPropHp = us.InitialPropulsionPct.HasValue
                ? spec.Subsystems.Propulsion * (System.Math.Clamp(us.InitialPropulsionPct.Value, 0.0, 100.0) / 100.0)
                : spec.Subsystems.Propulsion;
            var initDeckHp = us.InitialFlightDeckPct.HasValue
                ? spec.Subsystems.FlightDeck * (System.Math.Clamp(us.InitialFlightDeckPct.Value, 0.0, 100.0) / 100.0)
                : spec.Subsystems.FlightDeck;

            var arrivalS = us.ArrivalTimeS ?? 0.0;
            var unit = new UnitState
            {
                Id = _nextUnitId++,
                Callsign = us.Callsign,
                Team = team,
                Faction = spawn.Faction,
                Spec = spec,
                TaskGroupId = us.TaskGroupId,
                ArrivalTimeS = arrivalS,
                HasArrived = arrivalS <= 0.0,
                Pos = spawnPos,
                Z = initZ,
                TargetZ = initZ,
                HeadingRad = headingRad,
                TargetHeadingRad = headingRad,
                SpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                TargetSpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                InitialHullHp = initHullHp,
                HullHp = initHullHp,
                SensorsHp = initSensorsHp,
                WeaponsHp = initWeaponsHp,
                PropulsionHp = initPropHp,
                FlightDeckHp = initDeckHp,
                Sensors = sensors,
                RadarActive = spec.Domain == Domain.Air && maxRadar > 0 && !(Scenario.StrictFogOfWar && isStealthAir), // Stealth jets start LPI/EMCON silent in strict FOW
                JammingActive = !Scenario.StrictFogOfWar && spec.DecoysEw.EwJamPower > 0.0,
                MaxRadarLpiFactor = maxRadarLpi,
                TowedSonarDeployed = hasTowed && spec.Domain == Domain.Surface && spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase) && GetDoctrine(team).AswCaution >= 0.65,
                MaxFireControlChannels = System.Math.Max(maxChannels, spec.Domain == Domain.Surface ? 2 : 1),
                MaxRadarRangeM = maxRadar,
                ChaffIrAmmo = spec.DecoysEw.ChaffIrAmmo,
                ActiveRfDecoyAmmo = spec.DecoysEw.ActiveRfDecoyAmmo,
                AcousticDecoyAmmo = spec.DecoysEw.AcousticDecoyAmmo,
                BatteryPct = 100.0,
                AipRemainingS = spec.BatteryAipSpec?.AipEnduranceS ?? 0.0,
                FuelRemainingS = spec.EnduranceS,
                SonobuoysRemaining = spec.SonobuoyCapacity > 0
                    ? spec.SonobuoyCapacity
                    : (spec.Domain == Domain.Air && spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase) ? 16 : 0),
                CrankPreferenceSign = Rng.Chance(0.5) ? 1 : -1,
                CrankJitterRad = Rng.NextRange(-0.12, 0.12),
                NextCrankFlipS = Rng.NextRange(65.0, 115.0),
                MultiAxisApproachSign = Rng.Chance(0.5) ? 1 : -1,
                MultiAxisOffsetRad = Rng.NextRange(0.22, 0.52),
                RadarBlinkPhaseS = Rng.NextRange(0.0, 120.0),
                PatrolPhaseJitterM = Rng.NextRange(
                    Scenario.WidthM >= 1000000.0 ? -28000.0 : -18000.0,
                    Scenario.WidthM >= 1000000.0 ? 28000.0 : 18000.0)
            };

            // Load presets
            spec.LoadoutPresets.TryGetValue(us.Loadout, out var preset);
            foreach (var mSpec in spec.LaunchMounts)
            {
                var rt = new MountRuntimeState
                {
                    MountId = mSpec.MountId,
                    MountClass = mSpec.MountClass
                };
                if (us.AmmoOverrides is not null && us.AmmoOverrides.TryGetValue(mSpec.MountId, out var overrideMap))
                {
                    foreach (var (wid, count) in overrideMap)
                    {
                        if (!Db.Weapons.ContainsKey(wid)) continue;
                        var qty = System.Math.Max(0, count);
                        if (qty > 0)
                        {
                            rt.Ammo[wid] = qty;
                            rt.InitialAmmo[wid] = qty;
                        }
                    }
                }
                else if (preset is not null && preset.TryGetValue(mSpec.MountId, out var ammoMap))
                {
                    foreach (var (wid, count) in ammoMap)
                    {
                        rt.Ammo[wid] = count;
                        rt.InitialAmmo[wid] = count;
                    }
                }
                unit.Mounts.Add(rt);
            }
            if (us.AviationOrdnanceOverrides is not null)
                hostAviationOverridesById[unit.Id] = us.AviationOrdnanceOverrides;
            unit.InitialTotalAmmo = unit.RemainingTotalAmmo();
            if (spec.Domain == Domain.Subsurface && unit.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => !Db.Weapons[wid].IsSubsurfaceWeapon)))
            {
                unit.NextCommsPeekS = 90.0 + (unit.Id % 4) * 35.0;
            }
            if (spec.IsConvoy && unrepEnabled && unrepPerHvu > 0)
                unit.UnrepSupplyUnits = unrepPerHvu;
            Units.Add(unit);
        }

        // Assign HomeShipUnitId for carrier-embarked air & helicopters; strictly separate land-based aircraft
        var teamShips = Units.Where(u => u.Team == team && u.Spec.Domain == Domain.Surface && !u.IsStationarySite
                                         && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
        var teamCarriers = teamShips.Where(u => u.Spec.RoleTags.Contains("carrier", StringComparer.OrdinalIgnoreCase)).ToList();
        var spawnByCallsign = spawn.Units.ToDictionary(x => x.Callsign, StringComparer.OrdinalIgnoreCase);
        foreach (var air in Units.Where(u => u.Team == team && u.Spec.Domain == Domain.Air))
        {
            spawnByCallsign.TryGetValue(air.Callsign, out var uSpec);
            var isCarrierTag = air.Spec.RoleTags.Contains("carrier_air", StringComparer.OrdinalIgnoreCase);
            var isHeliTag = air.Spec.RoleTags.Contains("heli", StringComparer.OrdinalIgnoreCase);
            var explicitLand = uSpec?.IsLandBased == true || air.Callsign.Contains("LAND", StringComparison.OrdinalIgnoreCase);
            var isLandBased = explicitLand || (!isCarrierTag && !isHeliTag) || (isCarrierTag && !isHeliTag && teamCarriers.Count == 0);

            if (isLandBased)
            {
                air.IsLandBasedAir = true;
                air.HomeShipUnitId = -1;
                if (!string.IsNullOrEmpty(uSpec?.HomeAirbaseId) && airbaseUnitById.TryGetValue(uSpec.HomeAirbaseId, out var abUnit))
                {
                    air.HomeAirbaseId = uSpec.HomeAirbaseId;
                    air.HomeAirbaseUnitId = abUnit.Id;
                    air.HomeAirbasePos = abUnit.Pos;
                }
                else
                {
                    air.HomeAirbasePos = new Vec2(
                        uSpec?.HomeBaseXM ?? (team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0),
                        uSpec?.HomeBaseYM ?? System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
                }
            }
            else if (isCarrierTag && teamCarriers.Count > 0)
            {
                var isFixedWingAew = air.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase) && air.Spec.MaxSpeedMps > 120.0;
                var compatible = isFixedWingAew
                    ? teamCarriers.Where(cv => cv.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals).ToList()
                    : teamCarriers;
                if (compatible.Count > 0)
                {
                    var tgCompatible = !string.IsNullOrEmpty(air.TaskGroupId)
                        ? compatible.Where(cv => string.Equals(cv.TaskGroupId, air.TaskGroupId, StringComparison.OrdinalIgnoreCase)).ToList()
                        : new List<UnitState>();
                    var pickPool = tgCompatible.Count > 0 ? tgCompatible : compatible;
                    air.HomeShipUnitId = pickPool.OrderBy(s => Vec2.Distance(s.Pos, air.Pos)).First().Id;
                }
                else
                {
                    air.IsLandBasedAir = true;
                    air.HomeShipUnitId = -1;
                    air.HomeAirbasePos = new Vec2(
                        uSpec?.HomeBaseXM ?? (team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0),
                        uSpec?.HomeBaseYM ?? System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
                }
            }
            else if (isHeliTag && teamShips.Count > 0)
            {
                var tgShips = !string.IsNullOrEmpty(air.TaskGroupId)
                    ? teamShips.Where(s => string.Equals(s.TaskGroupId, air.TaskGroupId, StringComparison.OrdinalIgnoreCase)).ToList()
                    : new List<UnitState>();
                var pickPool = tgShips.Count > 0 ? tgShips : teamShips;
                air.HomeShipUnitId = pickPool.OrderBy(s => Vec2.Distance(s.Pos, air.Pos)).First().Id;
            }
            else
            {
                air.IsLandBasedAir = true;
                air.HomeShipUnitId = -1;
                air.HomeAirbasePos = new Vec2(
                    uSpec?.HomeBaseXM ?? (team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0),
                    uSpec?.HomeBaseYM ?? System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
            }
        }

        // Apply optional EMALS/deck launch delays for embarked standby & hangar aircraft
        foreach (var us in spawn.Units)
        {
            if (us.LaunchDelayS is not > 0.0) continue;
            var air = Units.FirstOrDefault(u => u.Team == team && string.Equals(u.Callsign, us.Callsign, StringComparison.OrdinalIgnoreCase));
            if (air is null || air.Spec.Domain != Domain.Air) continue;
            air.AirState = AirMissionState.Rearming;
            air.RearmReadyAtS = air.ArrivalTimeS > 0.0 ? air.ArrivalTimeS + us.LaunchDelayS.Value : us.LaunchDelayS.Value;
            air.LaunchOnContact = us.LaunchOnContact;
            air.HasLaunchedBefore = false;
            air.SpeedMps = 0.0;
            air.RadarActive = false;
            air.ActiveSonarOn = false;
            if (air.HomeShipUnitId > 0)
            {
                var home = GetUnit(air.HomeShipUnitId);
                if (home is not null)
                {
                    air.Pos = home.Pos;
                    air.Z = home.Z + 10.0;
                }
            }
            else if (air.IsLandBasedAir && air.HomeAirbaseUnitId > 0)
            {
                air.Pos = air.HomeAirbasePos;
                air.Z = 0.0;
            }
        }

        // Populate finite aviation ordnance magazines on carriers and airbases (opt-in via CampaignLogistics)
        if (Scenario.CampaignLogistics is { Enabled: true, FiniteAviationMagazines: true } cl)
        {
            foreach (var host in Units.Where(u => u.Team == team && (u.Spec.IsCarrier || u.IsAirbase)))
            {
                if (hostAviationOverridesById.TryGetValue(host.Id, out var exactStock))
                {
                    foreach (var (wid, cnt) in exactStock)
                    {
                        if (cnt > 0 && Db.Weapons.ContainsKey(wid))
                            host.AviationOrdnanceStock[wid] = cnt;
                    }
                    continue;
                }
                var mult = host.IsAirbase ? cl.AirbaseMagazineMult : cl.CarrierAirMagazineMult;
                var rawSums = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var air in Units.Where(a => a.Team == team && a.Spec.Domain == Domain.Air))
                {
                    var bound = host.IsAirbase ? air.HomeAirbaseUnitId == host.Id : air.HomeShipUnitId == host.Id;
                    if (!bound) continue;
                    foreach (var mt in air.Mounts)
                    {
                        foreach (var (wid, cnt) in mt.InitialAmmo)
                            rawSums[wid] = rawSums.GetValueOrDefault(wid) + cnt;
                    }
                }
                foreach (var (wid, sum) in rawSums)
                {
                    if (sum > 0)
                        host.AviationOrdnanceStock[wid] = System.Math.Max(1, (int)System.Math.Ceiling(sum * mult));
                }
            }
        }
    }
}
