using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;

namespace SeaCombat.SimCore.State;

public sealed class BattleWorld
{
    public SimDatabase Db { get; }
    public ScenarioSpec Scenario { get; }
    public SeededRng Rng { get; }
    public int Seed { get; }
    public double Dt { get; }
    public double TimeS { get; set; }
    public int TickCount { get; set; }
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
    public List<FalseSonarContact> FalseContacts { get; } = new();
    public List<FalseRadarContact> FalseRadarContacts { get; } = new();
    public int NextFalseRadarId { get; set; } = 8000;
    public Dictionary<string, double> BattleWeaponPkShift { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> IncidentCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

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
        Dt = db.Constants.TickDtS;
        RecordReplay = recordReplay;
        Tracks = new[]
        {
            new FactionTrackTable { Team = TeamId.TeamA },
            new FactionTrackTable { Team = TeamId.TeamB }
        };

        var satDelay = scenario.FirstSatSweepDelayS ?? 0.0;
        NextSatSweepA = satDelay + GetDoctrine(TeamId.TeamA).SatRevisitS * 0.45;
        NextSatSweepB = satDelay + GetDoctrine(TeamId.TeamB).SatRevisitS * 0.45;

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

        if (Scenario.WidthM >= 1200000.0)
        {
            foreach (var team in new[] { TeamId.TeamA, TeamId.TeamB })
            {
                var carriers = Units.Where(u => u.Team == team && u.Spec.IsCarrier).ToList();
                if (carriers.Count == 0) continue;
                foreach (var u in Units)
                {
                    if (u.Team != team || u.Spec.Domain != Domain.Surface || u.Spec.IsCarrier || u.Spec.IsConvoy || u.Spec.IsUsv || u.IsCoastalTel)
                        continue;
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
        }

        InitialCombatTonnage[0] = Units
            .Where(u => u.Team == TeamId.TeamA && !u.IsCoastalTel && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
            .Sum(u => u.Spec.DisplacementTons);
        InitialCombatTonnage[1] = Units
            .Where(u => u.Team == TeamId.TeamB && !u.IsCoastalTel && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
            .Sum(u => u.Spec.DisplacementTons);

        TacticalStates[0] = InitializeTacticalState(TeamId.TeamA);
        TacticalStates[1] = InitializeTacticalState(TeamId.TeamB);
    }

    public TeamTacticalState GetTacticalState(TeamId team) => TacticalStates[(int)team];

    private TeamTacticalState InitializeTacticalState(TeamId team)
    {
        var doc = GetDoctrine(team);
        var myUnits = Units.Where(u => u.Team == team).ToList();
        var mySurface = myUnits.Where(u => u.Spec.Domain == Domain.Surface && !u.IsCoastalTel && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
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

    public double ComputeCombatLossRatio(TeamId team, bool requireBdaConfirmed = false)
    {
        var lostTonnage = 0.0;
        foreach (var u in Units)
        {
            if (u.Team != team || u.IsCoastalTel || u.Spec.Domain is not (Domain.Surface or Domain.Subsurface)) continue;
            if (requireBdaConfirmed && Scenario.StrictFogOfWar && !u.EverDetected) continue;
            var hullRatio = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0);
            if (u.IsSunk && (!requireBdaConfirmed || TimeS >= u.MissionKillConfirmedAtS))
                lostTonnage += 1.0 * u.Spec.DisplacementTons;
            else if (u.IsMissionKilled && (!requireBdaConfirmed || TimeS >= u.MissionKillConfirmedAtS))
                lostTonnage += 0.75 * u.Spec.DisplacementTons;
            else if (!requireBdaConfirmed && hullRatio < 0.50)
                lostTonnage += 0.40 * (1.0 - hullRatio) * u.Spec.DisplacementTons;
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

            var initZ = us.InitialZM ?? spec.DefaultAltitudeM;
            if (spec.Domain == Domain.Subsurface)
                initZ = System.Math.Max(initZ, -(Scenario.WaterDepthM - 20.0));

            var unit = new UnitState
            {
                Id = _nextUnitId++,
                Callsign = us.Callsign,
                Team = team,
                Faction = spawn.Faction,
                Spec = spec,
                Pos = new Vec2(spawn.AnchorXM + us.OffsetXM, spawn.AnchorYM + us.OffsetYM),
                Z = initZ,
                TargetZ = initZ,
                HeadingRad = headingRad,
                TargetHeadingRad = headingRad,
                SpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                TargetSpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                HullHp = spec.HullHp,
                SensorsHp = spec.Subsystems.Sensors,
                WeaponsHp = spec.Subsystems.Weapons,
                PropulsionHp = spec.Subsystems.Propulsion,
                FlightDeckHp = spec.Subsystems.FlightDeck,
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
            if (spec.LoadoutPresets.TryGetValue(us.Loadout, out var preset))
            {
                foreach (var mSpec in spec.LaunchMounts)
                {
                    var rt = new MountRuntimeState
                    {
                        MountId = mSpec.MountId,
                        MountClass = mSpec.MountClass
                    };
                    if (preset.TryGetValue(mSpec.MountId, out var ammoMap))
                    {
                        foreach (var (wid, count) in ammoMap)
                        {
                            rt.Ammo[wid] = count;
                            rt.InitialAmmo[wid] = count;
                        }
                    }
                    unit.Mounts.Add(rt);
                }
            }
            unit.InitialTotalAmmo = unit.RemainingTotalAmmo();
            if (spec.Domain == Domain.Subsurface && unit.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => !Db.Weapons[wid].IsSubsurfaceWeapon)))
            {
                unit.NextCommsPeekS = 90.0 + (unit.Id % 4) * 35.0;
            }
            Units.Add(unit);
        }

        // Assign HomeShipUnitId for carrier-embarked air & helicopters; strictly separate land-based aircraft
        var teamShips = Units.Where(u => u.Team == team && u.Spec.Domain == Domain.Surface && !u.IsCoastalTel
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
                air.HomeAirbasePos = new Vec2(
                    team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0,
                    System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
            }
            else if (isCarrierTag && teamCarriers.Count > 0)
            {
                var isFixedWingAew = air.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase) && air.Spec.MaxSpeedMps > 120.0;
                var compatible = isFixedWingAew
                    ? teamCarriers.Where(cv => cv.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals).ToList()
                    : teamCarriers;
                if (compatible.Count > 0)
                {
                    air.HomeShipUnitId = compatible.OrderBy(s => Vec2.Distance(s.Pos, air.Pos)).First().Id;
                }
                else
                {
                    air.IsLandBasedAir = true;
                    air.HomeShipUnitId = -1;
                    air.HomeAirbasePos = new Vec2(
                        team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0,
                        System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
                }
            }
            else if (isHeliTag && teamShips.Count > 0)
            {
                air.HomeShipUnitId = teamShips.OrderBy(s => Vec2.Distance(s.Pos, air.Pos)).First().Id;
            }
            else
            {
                air.IsLandBasedAir = true;
                air.HomeShipUnitId = -1;
                air.HomeAirbasePos = new Vec2(
                    team == TeamId.TeamA ? 15000.0 : Scenario.WidthM - 15000.0,
                    System.Math.Clamp(air.Pos.Y, 30000.0, Scenario.HeightM - 30000.0));
            }
        }

        // Apply optional EMALS/deck launch delays for embarked standby & hangar aircraft
        foreach (var us in spawn.Units)
        {
            if (us.LaunchDelayS is not > 0.0) continue;
            var air = Units.FirstOrDefault(u => u.Team == team && string.Equals(u.Callsign, us.Callsign, StringComparison.OrdinalIgnoreCase));
            if (air is null || air.Spec.Domain != Domain.Air) continue;
            air.AirState = AirMissionState.Rearming;
            air.RearmReadyAtS = us.LaunchDelayS.Value;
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
        }
    }
}
