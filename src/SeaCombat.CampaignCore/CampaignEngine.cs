using System.IO.Compression;
using System.Text.Json;
using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;

namespace SeaCombat.CampaignCore;

public sealed class CampaignEngine
{
    private readonly SimDatabase _db;
    private readonly BattleEngine _battleEngine;

    public CampaignEngine(SimDatabase db)
    {
        _db = db;
        _battleEngine = new BattleEngine(db);
    }

    public static CampaignDefinitionSpec LoadAndValidate(string path, SimDatabase db)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Campaign spec not found: {path}");
        var json = File.ReadAllText(path);
        var spec = JsonSerializer.Deserialize<CampaignDefinitionSpec>(json, DataLoader.JsonOptions)
                   ?? throw new InvalidDataException($"Failed to deserialize campaign spec: {path}");
        Validate(spec, db);
        return spec;
    }

    public static void Validate(CampaignDefinitionSpec spec, SimDatabase db)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(spec.Id)) errors.Add("Campaign id is required.");
        if (spec.Nodes.Count < 3 || spec.Nodes.Count % 2 == 0) errors.Add("Campaign must have an odd number of nodes >= 3.");
        if (!db.Doctrines.ContainsKey(spec.TeamA.Faction)) errors.Add($"TeamA faction '{spec.TeamA.Faction}' not found in doctrines.");
        if (!db.Doctrines.ContainsKey(spec.TeamB.Faction)) errors.Add($"TeamB faction '{spec.TeamB.Faction}' not found in doctrines.");

        var nodeIndices = spec.Nodes.Select(n => n.NodeIndex).ToHashSet();
        if (!nodeIndices.Contains(spec.StartNodeIndex)) errors.Add($"start_node_index {spec.StartNodeIndex} missing from nodes.");

        void CheckFaction(CampaignFactionSpec f, string label)
        {
            foreach (var g in f.InitialShips.Concat(f.SurgeQueue).Concat(f.PipelineQueue).Concat(f.ExportRequisitionShips))
            {
                if (!db.Platforms.ContainsKey(g.PlatformId))
                    errors.Add($"{label}: unknown platform_id '{g.PlatformId}'.");
                if (g.Count < 0)
                    errors.Add($"{label}: negative ship count for '{g.PlatformId}'.");
            }
            foreach (var (pid, cnt) in f.InitialAirframes)
            {
                if (!db.Platforms.ContainsKey(pid)) errors.Add($"{label}: unknown airframe '{pid}'.");
                if (cnt < 0) errors.Add($"{label}: negative airframe count for '{pid}'.");
            }
            foreach (var (wid, cnt) in f.InitialOrdnanceStock)
            {
                if (!db.Weapons.ContainsKey(wid)) errors.Add($"{label}: unknown weapon_id '{wid}'.");
                if (cnt < 0) errors.Add($"{label}: negative initial stock for '{wid}'.");
            }
            foreach (var op in f.OrdnanceProduction)
            {
                if (!db.Weapons.ContainsKey(op.WeaponId)) errors.Add($"{label}: unknown ordnance_production weapon_id '{op.WeaponId}'.");
            }
        }

        CheckFaction(spec.TeamA, "team_a");
        CheckFaction(spec.TeamB, "team_b");

        foreach (var e in spec.OpeningBattle.TeamA.Concat(spec.OpeningBattle.TeamB))
        {
            if (!db.Platforms.ContainsKey(e.PlatformId))
                errors.Add($"opening_battle: unknown platform_id '{e.PlatformId}'.");
        }

        foreach (var n in spec.Nodes)
        {
            if (string.Equals(n.MissionProfile, "asw_barrier_hunt", StringComparison.OrdinalIgnoreCase))
                errors.Add($"Node {n.NodeIndex}: 'asw_barrier_hunt' is forbidden for mixed fleets in CampaignCore (use 'standard' or 'strait_breakout').");
        }

        if (errors.Count > 0)
            throw new InvalidDataException($"Campaign validation failed:\n - {string.Join("\n - ", errors)}");
    }

    public CampaignOutcomeReport RunCampaign(
        CampaignDefinitionSpec spec,
        int seed,
        string? replayOutDir = null,
        double replayIntervalS = 60.0)
    {
        var world = InitializeWorld(spec, seed);
        if (!string.IsNullOrEmpty(replayOutDir))
            Directory.CreateDirectory(replayOutDir);

        var minNode = spec.Nodes.Min(n => n.NodeIndex);
        var maxNode = spec.Nodes.Max(n => n.NodeIndex);
        var nodeByIdx = spec.Nodes.ToDictionary(n => n.NodeIndex);

        string winner = "Draw";
        string victoryType = "TrueStalemate";
        var decided = false;

        for (var turn = 1; turn <= spec.MaxTurns; turn++)
        {
            if (spec.UseCalendarDays && world.CurrentDay > spec.MaxCampaignDays)
                break;

            world.CurrentTurn = turn;
            var node = nodeByIdx[world.CurrentNodeIndex];
            var dayStart = spec.UseCalendarDays ? world.CurrentDay : (turn - 1) * spec.TurnDays + 1;
            var phaseA = spec.UseCalendarDays ? GetIndustrialPhase(spec.TeamA, dayStart) : (turn >= spec.TeamA.WartimeSurgeTurn ? 2 : 1);
            var phaseB = spec.UseCalendarDays ? GetIndustrialPhase(spec.TeamB, dayStart) : (turn >= spec.TeamB.WartimeSurgeTurn ? 2 : 1);

            // Track turns spent on enemy half for blockade/settlement scoring
            if (world.CurrentNodeIndex > 0) world.TeamA.TurnsOnEnemyHalf++;
            else if (world.CurrentNodeIndex < 0) world.TeamB.TurnsOnEnemyHalf++;

            // Apply scheduled export requisitions (Phase 1)
            ApplyExportRequisitionIfDue(world.TeamA, turn);
            ApplyExportRequisitionIfDue(world.TeamB, turn);

            // Reset per-turn airbase attacked flags
            foreach (var ab in world.TeamA.AirbasesByKey.Values) ab.AttackedThisTurn = false;
            foreach (var ab in world.TeamB.AirbasesByKey.Values) ab.AttackedThisTurn = false;

            // 1) Pre-turn Operational Yield check
            var aCan = CampaignForceComposer.MeetsBattleMinimum(spec, world.TeamA, out var aFail);
            var bCan = CampaignForceComposer.MeetsBattleMinimum(spec, world.TeamB, out var bFail);

            if (!aCan && !bCan)
            {
                world.ConsecutiveMutualYields++;
                var notes = new List<string> { $"Mutual operational yield: TeamA ({aFail}), TeamB ({bFail})." };
                var mutualRec = new CampaignTurnRecord
                {
                    Turn = turn,
                    DayStart = dayStart,
                    IndustrialPhaseA = phaseA,
                    IndustrialPhaseB = phaseB,
                    NodeIndex = node.NodeIndex,
                    NodeId = node.Id,
                    BattleFought = false,
                    YieldedBy = "Both",
                    Winner = "Draw",
                    EndReason = "mutual_yield",
                    NextNodeIndex = world.CurrentNodeIndex,
                    ReadyShipsEndA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                    ReadyShipsEndB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                    AiSanityPassed = true,
                    Notes = notes
                };
                world.Turns.Add(mutualRec);
                if (world.ConsecutiveMutualYields >= 2)
                {
                    var score = ComputeStrategicSettlement(world);
                    winner = DecideSettlementWinner(score, spec.AntiStalemate.StrategicVictoryMarginPoints);
                    victoryType = "MutualExhaustion";
                    decided = true;
                    break;
                }
                var mutualDelta = spec.UseCalendarDays ? ComputeInterludeDays(spec, false, 0, 0, 0, 0.0) : spec.TurnDays;
                mutualRec.InterludeDaysAfter = mutualDelta;
                AdvanceInterlude(world, turn, node.NodeIndex, minNode, maxNode, mutualDelta);
                continue;
            }

            if (!aCan || !bCan)
            {
                world.ConsecutiveMutualYields = 0;
                var yieldedBy = !aCan ? "TeamA" : "TeamB";
                var reason = !aCan ? aFail : bFail;
                var nextNode = !aCan
                    ? Math.Max(minNode, world.CurrentNodeIndex - 1)
                    : Math.Min(maxNode, world.CurrentNodeIndex + 1);
                var yieldWin = !aCan ? "TeamB" : "TeamA";
                var notes = new List<string> { $"{yieldedBy} operationally yielded {node.Name} ({reason})." };

                // If yielding at own home bastion, the campaign is lost immediately
                if ((!aCan && world.CurrentNodeIndex == minNode) || (!bCan && world.CurrentNodeIndex == maxNode))
                {
                    world.Turns.Add(new CampaignTurnRecord
                    {
                        Turn = turn,
                        DayStart = dayStart,
                        NodeIndex = node.NodeIndex,
                        NodeId = node.Id,
                        BattleFought = false,
                        YieldedBy = yieldedBy,
                        Winner = yieldWin,
                        EndReason = "home_yield",
                        NextNodeIndex = nextNode,
                        ReadyShipsEndA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                        ReadyShipsEndB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                        AiSanityPassed = true,
                        Notes = notes
                    });
                    winner = yieldWin;
                    victoryType = "DecisivePush";
                    decided = true;
                    break;
                }

                world.CurrentNodeIndex = nextNode;
                var yieldRec = new CampaignTurnRecord
                {
                    Turn = turn,
                    DayStart = dayStart,
                    IndustrialPhaseA = phaseA,
                    IndustrialPhaseB = phaseB,
                    NodeIndex = node.NodeIndex,
                    NodeId = node.Id,
                    BattleFought = false,
                    YieldedBy = yieldedBy,
                    Winner = yieldWin,
                    EndReason = "operational_yield",
                    NextNodeIndex = nextNode,
                    ReadyShipsEndA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                    ReadyShipsEndB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                    AiSanityPassed = true,
                    Notes = notes
                };
                world.Turns.Add(yieldRec);
                var yieldDelta = spec.UseCalendarDays ? ComputeInterludeDays(spec, false, 0, 0, 0, 0.0) : spec.TurnDays;
                yieldRec.InterludeDaysAfter = yieldDelta;
                AdvanceInterlude(world, turn, node.NodeIndex, minNode, maxNode, yieldDelta);
                continue;
            }

            world.ConsecutiveMutualYields = 0;

            // 2) Compose battle (Turn 1 = hand-crafted OpeningBattle; Turn 2+ = adaptive force composer)
            var battleSeed = unchecked(seed * 1009 + turn * 7919 + node.NodeIndex * 31);
            var ctx = CampaignForceComposer.ComposeBattle(_db, world, node, useOpeningBattle: turn == 1, battleSeed);

            // 3) Run SimCore battle
            var recordReplay = !string.IsNullOrEmpty(replayOutDir);
            var (report, replay) = _battleEngine.RunBattle(ctx.Scenario, battleSeed, recordReplay: recordReplay, replayIntervalS: replayIntervalS);

            string? replayFile = null;
            if (recordReplay && replay is not null)
            {
                var fileName = $"turn_{turn:D2}_node_{node.NodeIndex:+0;-0;0}.replay.json.gz";
                var fullPath = Path.Combine(replayOutDir!, fileName);
                var replayOpts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };
                using (var fs = File.Create(fullPath))
                using (var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
                {
                    JsonSerializer.Serialize(gz, replay, replayOpts);
                }
                var scenPath = Path.Combine(replayOutDir!, $"turn_{turn:D2}_node_{node.NodeIndex:+0;-0;0}_scenario.json");
                File.WriteAllText(scenPath, JsonSerializer.Serialize(ctx.Scenario, DataLoader.JsonOptions));
                replayFile = fileName;
            }

            // 4) Reconcile aftermath for both teams (100% ordnance conservation audit)
            var homeBlockadeA = world.CurrentNodeIndex == minNode ? spec.AntiStalemate.HomeBlockadeExtraRepairTurns : 0;
            var homeBlockadeB = world.CurrentNodeIndex == maxNode ? spec.AntiStalemate.HomeBlockadeExtraRepairTurns : 0;
            var isAwayA = world.CurrentNodeIndex >= 1;
            var isAwayB = world.CurrentNodeIndex <= -1;
            var isHomeA = world.CurrentNodeIndex <= -2;
            var isHomeB = world.CurrentNodeIndex >= 2;

            var afterA = ReconcileTeamAftermathCore(spec, world.TeamA, TeamId.TeamA, node.NodeIndex, turn, dayStart, report, ctx.ShipByCallsignA, ctx.AirPlatformByCallsignA, ctx.LoadedAmmoA, isHomeA, isAwayA, homeBlockadeA, ctx.Notes);
            var afterB = ReconcileTeamAftermathCore(spec, world.TeamB, TeamId.TeamB, node.NodeIndex, turn, dayStart, report, ctx.ShipByCallsignB, ctx.AirPlatformByCallsignB, ctx.LoadedAmmoB, isHomeB, isAwayB, homeBlockadeB, ctx.Notes);

            // 5) Advance frontline
            var nextIdx = world.CurrentNodeIndex;
            if (string.Equals(report.Winner, nameof(BattleWinner.TeamA), StringComparison.OrdinalIgnoreCase))
                nextIdx = world.CurrentNodeIndex + 1;
            else if (string.Equals(report.Winner, nameof(BattleWinner.TeamB), StringComparison.OrdinalIgnoreCase))
                nextIdx = world.CurrentNodeIndex - 1;

            var decisiveWin = false;
            if (nextIdx > maxNode)
            {
                nextIdx = maxNode;
                winner = "TeamA";
                victoryType = "DecisivePush";
                decisiveWin = true;
            }
            else if (nextIdx < minNode)
            {
                nextIdx = minNode;
                winner = "TeamB";
                victoryType = "DecisivePush";
                decisiveWin = true;
            }

            var blockPenA = ComputeBlockadePenalty(spec, world.CurrentNodeIndex, isTeamA: true, minNode, maxNode);
            var blockPenB = ComputeBlockadePenalty(spec, world.CurrentNodeIndex, isTeamA: false, minNode, maxNode);

            var airbaseSnap = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            foreach (var (k, v) in world.TeamA.AirbasesByKey) airbaseSnap[$"A:{k}"] = Math.Round(v.RunwayIntegrityPct, 1);
            foreach (var (k, v) in world.TeamB.AirbasesByKey) airbaseSnap[$"B:{k}"] = Math.Round(v.RunwayIntegrityPct, 1);

            var turnRec = new CampaignTurnRecord
            {
                Turn = turn,
                DayStart = dayStart,
                IndustrialPhaseA = phaseA,
                IndustrialPhaseB = phaseB,
                NodeIndex = node.NodeIndex,
                NodeId = node.Id,
                BattleFought = true,
                BattleSeed = battleSeed,
                Winner = report.Winner,
                EndReason = report.EndReason,
                DurationS = report.DurationS,
                NextNodeIndex = nextIdx,
                DeployedShipsA = ctx.DeployedShipsA,
                DeployedShipsB = ctx.DeployedShipsB,
                DeployedAirA = ctx.DeployedAirA,
                DeployedAirB = ctx.DeployedAirB,
                SunkShipsA = afterA.SunkShips,
                SunkShipsB = afterB.SunkShips,
                SunkAirA = afterA.SunkAir,
                SunkAirB = afterB.SunkAir,
                DrydockEntriesA = afterA.DrydockEntries,
                DrydockEntriesB = afterB.DrydockEntries,
                DrydockQueueEndA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.QueuedDrydock),
                DrydockQueueEndB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.QueuedDrydock),
                BlockadePenaltyA = blockPenA,
                BlockadePenaltyB = blockPenB,
                ReadyShipsEndA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                ReadyShipsEndB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu),
                AmmoLoadedA = afterA.AmmoLoaded,
                AmmoLoadedB = afterB.AmmoLoaded,
                AmmoReturnedA = afterA.AmmoReturned,
                AmmoReturnedB = afterB.AmmoReturned,
                AmmoLostSunkA = afterA.AmmoLostSunk,
                AmmoLostSunkB = afterB.AmmoLostSunk,
                AmmoFiredA = afterA.AmmoFired,
                AmmoFiredB = afterB.AmmoFired,
                AmmoConservationErrorA = afterA.AmmoConservationError,
                AmmoConservationErrorB = afterB.AmmoConservationError,
                AiSanityPassed = report.AiSanity.PassedAll,
                WastedSamPct = report.AiSanity.WastedExpensiveSamVsDronePct,
                OverkillPct = report.AiSanity.OverkillVsMissionKillPct,
                UndetSubFastPct = report.AiSanity.UndetectedSubHighSpeedPct,
                ReplayFile = replayFile,
                Notes = ctx.Notes,
                DeployedCallsignsA = ctx.ShipByCallsignA.Keys.ToList(),
                DeployedCallsignsB = ctx.ShipByCallsignB.Keys.ToList(),
                SunkCallsignsA = afterA.SunkCallsigns,
                SunkCallsignsB = afterB.SunkCallsigns,
                AirbaseIntegrityEnd = airbaseSnap
            };
            world.Turns.Add(turnRec);

            world.LastNodeIndex = world.CurrentNodeIndex;
            world.CurrentNodeIndex = nextIdx;

            if (decisiveWin)
            {
                decided = true;
                break;
            }

            // 6) Check Fleet Collapse & Logistics Collapse
            if (CheckCollapse(spec, world, out var colWinner, out var colType))
            {
                winner = colWinner;
                victoryType = colType;
                decided = true;
                break;
            }

            // 7) End-of-turn interlude (+14d legacy OR dynamic 30/45/60/75d calendar operational pause)
            var deltaDays = spec.UseCalendarDays
                ? ComputeInterludeDays(spec, true, afterA.SunkShips, afterB.SunkShips, afterA.SunkFlattops + afterB.SunkFlattops, report.DurationS)
                : spec.TurnDays;
            turnRec.InterludeDaysAfter = deltaDays;
            AdvanceInterlude(world, turn, world.CurrentNodeIndex, minNode, maxNode, deltaDays);
        }

        var settlement = ComputeStrategicSettlement(world);
        if (!decided)
        {
            winner = DecideSettlementWinner(settlement, spec.AntiStalemate.StrategicVictoryMarginPoints);
            victoryType = winner == "Draw" ? "TrueStalemate" : "StrategicVictory";
        }

        var outcome = BuildOutcomeReport(world, winner, victoryType, settlement);
        if (!string.IsNullOrEmpty(replayOutDir))
        {
            File.WriteAllText(
                Path.Combine(replayOutDir, "campaign_aar.json"),
                JsonSerializer.Serialize(outcome, DataLoader.JsonOptions));
        }
        return outcome;
    }

    public (BattleReport Report, ReplayDocument? Replay, ComposedBattleContext Context) RunSingleNodeDiagnostic(
        CampaignDefinitionSpec spec,
        int nodeIndex,
        int seed,
        bool recordReplay = true,
        double replayIntervalS = 20.0)
    {
        var world = InitializeWorld(spec, seed);
        var node = spec.Nodes.FirstOrDefault(n => n.NodeIndex == nodeIndex)
                   ?? throw new ArgumentException($"Node index {nodeIndex} not found in campaign '{spec.Id}'.");
        world.CurrentNodeIndex = nodeIndex;
        world.CurrentTurn = nodeIndex == spec.OpeningBattle.NodeIndex ? 1 : 2;
        var ctx = CampaignForceComposer.ComposeBattle(_db, world, node, useOpeningBattle: false, seed);
        var (report, replay) = _battleEngine.RunBattle(ctx.Scenario, seed, recordReplay: recordReplay, replayIntervalS: replayIntervalS);
        return (report, replay, ctx);
    }

    private CampaignWorldState InitializeWorld(CampaignDefinitionSpec spec, int seed)
    {
        var a = BuildFactionState(spec, spec.TeamA, TeamId.TeamA);
        var b = BuildFactionState(spec, spec.TeamB, TeamId.TeamB);
        return new CampaignWorldState
        {
            Spec = spec,
            Seed = seed,
            CurrentTurn = 1,
            CurrentDay = 1,
            CurrentNodeIndex = spec.StartNodeIndex,
            LastNodeIndex = spec.StartNodeIndex,
            TeamA = a,
            TeamB = b
        };
    }

    private CampaignFactionState BuildFactionState(CampaignDefinitionSpec spec, CampaignFactionSpec fSpec, TeamId team)
    {
        var state = new CampaignFactionState
        {
            Team = team,
            Name = fSpec.Name,
            Faction = fSpec.Faction,
            Spec = fSpec
        };

        var idCounter = 1;
        void AddGroups(List<CampaignShipGroupSpec> groups, ShipStatus status)
        {
            foreach (var g in groups)
            {
                var pSpec = _db.Platforms[g.PlatformId];
                var prefix = string.IsNullOrWhiteSpace(g.CallsignPrefix) ? pSpec.Id : g.CallsignPrefix;
                for (var i = 1; i <= g.Count; i++)
                {
                    var ship = new PersistentShip
                    {
                        ShipId = $"{team}-{pSpec.Id}-{idCounter++}",
                        Callsign = g.Count == 1 && !string.IsNullOrWhiteSpace(g.CallsignPrefix) ? prefix : $"{prefix}-{i}",
                        PlatformId = pSpec.Id,
                        AllyFaction = g.AllyFaction,
                        IsCapital = pSpec.IsCarrier,
                        RequiresNuclearDock = RequiresNuclearDrydock(pSpec),
                        IsLogisticsHvu = pSpec.IsConvoy,
                        IsSubmarine = pSpec.Domain == Domain.Subsurface,
                        IsSsk = pSpec.Domain == Domain.Subsurface && pSpec.BatteryAipSpec?.Type != SubmarinePowerType.Nuclear,
                        IsCarrier = pSpec.IsCarrier,
                        IsAawEscort = pSpec.IsDdgOrIamd,
                        IsAswEscort = pSpec.IsAsw,
                        DisplacementTons = pSpec.DisplacementTons,
                        HullValueWeight = pSpec.IsCarrier ? 3.0 * pSpec.HullHp : (pSpec.Domain == Domain.Subsurface ? 1.5 * pSpec.HullHp : pSpec.HullHp),
                        Status = status,
                        ReadyOnTurn = status == ShipStatus.Ready ? 1 : g.ReadyOnTurn,
                        ReadyOnDay = status == ShipStatus.Ready ? 1 : (g.ReadyOnDay ?? ((g.ReadyOnTurn - 1) * spec.TurnDays + 1))
                    };
                    state.Ships.Add(ship);
                }
            }
        }

        AddGroups(fSpec.InitialShips, ShipStatus.Ready);
        AddGroups(fSpec.SurgeQueue, ShipStatus.InSurge);
        AddGroups(fSpec.PipelineQueue, ShipStatus.InPipeline);

        // Ensure unique callsigns across initial/surge/pipeline for the same platform
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in state.Ships)
        {
            if (seen.TryGetValue(s.Callsign, out var n))
            {
                seen[s.Callsign] = n + 1;
                s.Callsign = $"{s.Callsign}-{n + 1}";
            }
            else
            {
                seen[s.Callsign] = 1;
            }
        }

        foreach (var (pid, cnt) in fSpec.InitialAirframes)
            state.AirframesAvailable[pid] = cnt;

        foreach (var (wid, cnt) in fSpec.InitialOrdnanceStock)
            state.OrdnanceStock[wid] = cnt;

        state.InitialCombatValue = state.Ships
            .Where(s => !s.IsLogisticsHvu && s.Status is ShipStatus.Ready or ShipStatus.InSurge)
            .Sum(s => s.HullValueWeight);
        state.InitialAllyShipCount = state.Ships
            .Count(s => !string.IsNullOrEmpty(s.AllyFaction) && !s.IsLogisticsHvu && s.Status is ShipStatus.Ready or ShipStatus.InSurge);
        state.InitialStrategicAmmoScore = fSpec.OrdnanceProduction
            .Where(op => op.IsStrategic)
            .Sum(op => fSpec.InitialOrdnanceStock.GetValueOrDefault(op.WeaponId));

        return state;
    }

    private sealed record TeamAftermathStats(
        int SunkShips,
        int SunkAir,
        int DrydockEntries,
        int AmmoLoaded,
        int AmmoReturned,
        int AmmoLostSunk,
        int AmmoFired,
        int AmmoConservationError,
        List<string> SunkCallsigns,
        int SunkFlattops);

    private TeamAftermathStats ReconcileTeamAftermath(
        CampaignDefinitionSpec spec,
        CampaignFactionState faction,
        TeamId team,
        int nodeIndex,
        int turn,
        BattleReport report,
        Dictionary<string, PersistentShip> shipByCallsign,
        Dictionary<string, string> airByCallsign,
        Dictionary<string, int> loadedAmmo,
        bool isHomeBastion,
        bool isAwayFromHome,
        int homeBlockadeExtraTurns,
        List<string> notes)
        => ReconcileTeamAftermathCore(spec, faction, team, nodeIndex, turn, (turn - 1) * spec.TurnDays + 1, report, shipByCallsign, airByCallsign, loadedAmmo, isHomeBastion, isAwayFromHome, homeBlockadeExtraTurns, notes);

    private TeamAftermathStats ReconcileTeamAftermathCore(
        CampaignDefinitionSpec spec,
        CampaignFactionState faction,
        TeamId team,
        int nodeIndex,
        int turn,
        int currentDay,
        BattleReport report,
        Dictionary<string, PersistentShip> shipByCallsign,
        Dictionary<string, string> airByCallsign,
        Dictionary<string, int> loadedAmmo,
        bool isHomeBastion,
        bool isAwayFromHome,
        int homeBlockadeExtraTurns,
        List<string> notes)
    {
        var rules = spec.RepairRules;
        var teamStr = team.ToString();
        var tracked = new HashSet<string>(faction.Spec.InitialOrdnanceStock.Keys, StringComparer.OrdinalIgnoreCase);
        var untracked = new HashSet<string>(faction.Spec.UntrackedUtilityWeapons, StringComparer.OrdinalIgnoreCase);
        bool IsTracked(string wid) => tracked.Contains(wid) && !untracked.Contains(wid);

        var sunkShips = 0;
        var sunkFlattops = 0;
        var sunkAir = 0;
        var drydockEntries = 0;
        var sunkCallsigns = new List<string>();
        var returnedByWeapon = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lostSunkByWeapon = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var cookedOffByWeapon = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var firedTrackedTotal = 0;

        var teamUnitReports = report.Units.Where(u => string.Equals(u.Team, teamStr, StringComparison.OrdinalIgnoreCase)).ToList();

        // Track sunk aircraft to account for carrier/airbase ordnance integrity
        foreach (var ur in teamUnitReports)
        {
            if (ur.IsAirbase)
            {
                if (!string.IsNullOrEmpty(ur.HomeAirbaseId))
                {
                    var key = $"{nodeIndex}:{ur.HomeAirbaseId}";
                    if (faction.AirbasesByKey.TryGetValue(key, out var pAb))
                    {
                        if (ur.FlightDeckHpPct < pAb.RunwayIntegrityPct - 0.5)
                            pAb.AttackedThisTurn = true;
                        pAb.RunwayIntegrityPct = Math.Clamp(ur.FlightDeckHpPct, 0.0, 100.0);
                    }
                }
                foreach (var (wid, cnt) in ur.RemainingAviationOrdnance)
                {
                    if (!IsTracked(wid) || cnt <= 0) continue;
                    faction.OrdnanceStock[wid] = faction.OrdnanceStock.GetValueOrDefault(wid) + cnt;
                    returnedByWeapon[wid] = returnedByWeapon.GetValueOrDefault(wid) + cnt;
                }
                foreach (var (wid, cnt) in ur.AviationOrdnanceCookedOff)
                {
                    if (!IsTracked(wid) || cnt <= 0) continue;
                    lostSunkByWeapon[wid] = lostSunkByWeapon.GetValueOrDefault(wid) + cnt;
                    cookedOffByWeapon[wid] = cookedOffByWeapon.GetValueOrDefault(wid) + cnt;
                }
                continue;
            }

            var isSunk = string.Equals(ur.Outcome, "sunk", StringComparison.OrdinalIgnoreCase);
            var isMissionKill = string.Equals(ur.Outcome, "mission_killed", StringComparison.OrdinalIgnoreCase);
            firedTrackedTotal += CountTrackedShotsFired(ur, IsTracked);

            // Reconcile mount ammo + carrier aviation ordnance
            if (isSunk)
            {
                foreach (var ammoMap in ur.RemainingAmmoByMount.Values)
                    foreach (var (wid, cnt) in ammoMap)
                        if (IsTracked(wid) && cnt > 0)
                            lostSunkByWeapon[wid] = lostSunkByWeapon.GetValueOrDefault(wid) + cnt;
                foreach (var (wid, cnt) in ur.RemainingAviationOrdnance)
                    if (IsTracked(wid) && cnt > 0)
                        lostSunkByWeapon[wid] = lostSunkByWeapon.GetValueOrDefault(wid) + cnt;
            }
            else
            {
                foreach (var ammoMap in ur.RemainingAmmoByMount.Values)
                    foreach (var (wid, cnt) in ammoMap)
                        if (IsTracked(wid) && cnt > 0)
                        {
                            faction.OrdnanceStock[wid] = faction.OrdnanceStock.GetValueOrDefault(wid) + cnt;
                            returnedByWeapon[wid] = returnedByWeapon.GetValueOrDefault(wid) + cnt;
                        }
                foreach (var (wid, cnt) in ur.RemainingAviationOrdnance)
                    if (IsTracked(wid) && cnt > 0)
                    {
                        faction.OrdnanceStock[wid] = faction.OrdnanceStock.GetValueOrDefault(wid) + cnt;
                        returnedByWeapon[wid] = returnedByWeapon.GetValueOrDefault(wid) + cnt;
                    }
            }
            foreach (var (wid, cnt) in ur.AviationOrdnanceCookedOff)
            {
                if (!IsTracked(wid) || cnt <= 0) continue;
                lostSunkByWeapon[wid] = lostSunkByWeapon.GetValueOrDefault(wid) + cnt;
                cookedOffByWeapon[wid] = cookedOffByWeapon.GetValueOrDefault(wid) + cnt;
            }

            // Reconcile airframes
            if (airByCallsign.TryGetValue(ur.Callsign, out var airPid))
            {
                if (isSunk)
                {
                    sunkAir++;
                    faction.AirframesAvailable[airPid] = Math.Max(0, faction.AirframesAvailable.GetValueOrDefault(airPid) - 1);
                    faction.AirframesLost[airPid] = faction.AirframesLost.GetValueOrDefault(airPid) + 1;
                }
                continue;
            }

            // Reconcile persistent ships
            if (!shipByCallsign.TryGetValue(ur.Callsign, out var ship)) continue;
            ship.BattlesFought++;
            ship.Kills += ur.Kills;

            if (isSunk)
            {
                ship.Status = ShipStatus.Sunk;
                ship.HullPct = 0.0;
                ship.DamageTier = 4;
                sunkShips++;
                if (ship.IsCarrier) sunkFlattops++;
                sunkCallsigns.Add($"{ship.Callsign} ({ship.PlatformId})");
                continue;
            }

            ship.HullPct = Math.Clamp(ur.HullPct, 5.0, 100.0);
            ship.SensorsPct = Math.Clamp(ur.SensorsPct, 0.0, 100.0);
            ship.WeaponsPct = Math.Clamp(ur.WeaponsPct, 0.0, 100.0);
            ship.PropulsionPct = Math.Clamp(ur.PropulsionPct, 0.0, 100.0);
            ship.FlightDeckPct = Math.Clamp(ur.FlightDeckHpPct, 0.0, 100.0);

            var minSub = Math.Min(ship.SensorsPct, Math.Min(ship.WeaponsPct, ship.PropulsionPct));
            if (ship.IsCarrier) minSub = Math.Min(minSub, ship.FlightDeckPct);

            var isCapital = ship.IsCarrier;
            var isMedium = ship.IsAawEscort || (ship.IsSubmarine && !ship.IsSsk);

            int tier;
            if (isMissionKill || ship.HullPct < rules.Tier2MinHullPct || ship.PropulsionPct < 30.0 || (ship.IsCarrier && ship.FlightDeckPct < 30.0))
                tier = 3;
            else if (ship.HullPct < rules.Tier1MinHullPct || ship.SensorsPct < rules.Tier2MinSubsystemPct || ship.WeaponsPct < rules.Tier2MinSubsystemPct)
                tier = 2;
            else if (ship.HullPct < rules.Tier0MinHullPct || minSub < rules.Tier0MinSubsystemPct)
                tier = 1;
            else
                tier = 0;

            ship.DamageTier = tier;

            if (tier == 0)
            {
                var hasHvuAlive = teamUnitReports.Any(x => !string.Equals(x.Outcome, "sunk", StringComparison.OrdinalIgnoreCase) && x.PlatformId.Contains("Logistics", StringComparison.OrdinalIgnoreCase));
                if (isHomeBastion || !isAwayFromHome || hasHvuAlive)
                {
                    ship.HullPct = 100.0;
                    ship.SensorsPct = 100.0;
                    ship.WeaponsPct = 100.0;
                    ship.PropulsionPct = 100.0;
                    ship.FlightDeckPct = 100.0;
                }
                else
                {
                    ship.HullPct = Math.Min(100.0, ship.HullPct + rules.FieldHealAwayPct);
                    ship.SensorsPct = Math.Min(100.0, ship.SensorsPct + rules.FieldHealAwayPct);
                    ship.WeaponsPct = Math.Min(100.0, ship.WeaponsPct + rules.FieldHealAwayPct);
                    ship.PropulsionPct = Math.Min(100.0, ship.PropulsionPct + rules.FieldHealAwayPct);
                    ship.FlightDeckPct = Math.Min(100.0, ship.FlightDeckPct + rules.FieldHealAwayPct);
                }
                ship.Status = ShipStatus.Ready;
                continue;
            }

            var isAwayRepair = faction.Spec.AwayTransitThresholdNodeIndex.HasValue
                ? (team == TeamId.TeamA
                    ? nodeIndex >= faction.Spec.AwayTransitThresholdNodeIndex.Value
                    : nodeIndex <= faction.Spec.AwayTransitThresholdNodeIndex.Value)
                : isAwayFromHome;
            var inLocalRange = !ship.RequiresNuclearDock
                && (faction.Spec.LocalConventionalDrydockSlots > 0 || faction.Spec.LocalConventionalWartimeDrydockSlots > 0)
                && (!faction.Spec.LocalDrydockMinNodeIndex.HasValue || nodeIndex >= faction.Spec.LocalDrydockMinNodeIndex.Value)
                && (!faction.Spec.LocalDrydockMaxNodeIndex.HasValue || nodeIndex <= faction.Spec.LocalDrydockMaxNodeIndex.Value);
            var useLocal = tier >= 2 && inLocalRange;
            ship.UsesLocalDrydock = useLocal;

            if (spec.UseCalendarDays)
            {
                var baseDays = (double)(tier switch
                {
                    1 => isCapital ? rules.Tier1DaysCapital : (isMedium ? rules.Tier1DaysMedium : rules.Tier1DaysSmall),
                    2 => isCapital ? rules.Tier2DaysCapital : (isMedium ? rules.Tier2DaysMedium : rules.Tier2DaysSmall),
                    _ => isCapital ? rules.Tier3DaysCapital : (isMedium ? rules.Tier3DaysMedium : rules.Tier3DaysSmall)
                });
                var phase = GetIndustrialPhase(faction.Spec, currentDay);
                var speedRed = phase == 3 ? faction.Spec.Phase3RepairSpeedReduction : (phase == 2 ? faction.Spec.Phase2RepairSpeedReduction : 0.0);
                if (tier <= 2 && speedRed > 0.0)
                    baseDays = Math.Max(7.0, Math.Round(baseDays * (1.0 - speedRed)));
                if (tier >= 2 && homeBlockadeExtraTurns > 0)
                    baseDays += spec.AntiStalemate.HomeBlockadeExtraRepairDays;

                double transitDays = 0.0;
                if (useLocal)
                    transitDays = faction.Spec.LocalDockTransitDaysOverride ?? rules.LocalDockTransitDays;
                else if (tier >= 2 && isAwayRepair)
                    transitDays = faction.Spec.AwayTransitDaysOverride ?? rules.AwayTransitDays;

                ship.RepairDaysRemaining = baseDays;
                ship.TransitDaysRemaining = transitDays;
                ship.RepairTurnsRemaining = (int)Math.Ceiling(baseDays / Math.Max(1.0, spec.TurnDays));
                ship.TransitTurnsRemaining = (int)Math.Ceiling(transitDays / Math.Max(1.0, spec.TurnDays));
            }
            else
            {
                var baseTurns = tier switch
                {
                    1 => isCapital ? rules.Tier1TurnsCapital : (isMedium ? rules.Tier1TurnsMedium : rules.Tier1TurnsSmall),
                    2 => isCapital ? rules.Tier2TurnsCapital : (isMedium ? rules.Tier2TurnsMedium : rules.Tier2TurnsSmall),
                    _ => isCapital ? rules.Tier3TurnsCapital : (isMedium ? rules.Tier3TurnsMedium : rules.Tier3TurnsSmall)
                };

                if (tier <= 2 && turn >= faction.Spec.WartimeSurgeTurn)
                    baseTurns = Math.Max(1, (int)Math.Round(baseTurns * (1.0 - faction.Spec.WartimeRepairSpeedReduction)));

                var transit = (tier >= 2 && isAwayRepair && !inLocalRange)
                    ? (faction.Spec.AwayTransitExtraTurnsOverride ?? rules.AwayTransitExtraTurns)
                    : 0;
                ship.RepairTurnsRemaining = baseTurns + (tier >= 2 ? homeBlockadeExtraTurns : 0);
                ship.TransitTurnsRemaining = transit;
            }

            if (tier == 1)
            {
                ship.Status = ShipStatus.AfloatRepair;
            }
            else
            {
                ship.Status = ShipStatus.QueuedDrydock;
                drydockEntries++;
            }
        }

        // Compute exact tracked weapon conservation using SimCore WeaponStats fired counts
        var weaponStats = team == TeamId.TeamA ? report.WeaponsTeamA : report.WeaponsTeamB;
        var firedByWeapon = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var ws in weaponStats)
        {
            if (!IsTracked(ws.WeaponId)) continue;
            var expended = ws.Fired;
            firedByWeapon[ws.WeaponId] = firedByWeapon.GetValueOrDefault(ws.WeaponId) + expended;
            faction.OrdnanceFiredTotal[ws.WeaponId] = faction.OrdnanceFiredTotal.GetValueOrDefault(ws.WeaponId) + expended;
        }
        foreach (var (wid, cnt) in lostSunkByWeapon)
            faction.OrdnanceLostSunkTotal[wid] = faction.OrdnanceLostSunkTotal.GetValueOrDefault(wid) + cnt;

        var totalLoaded = loadedAmmo.Values.Sum();
        var totalReturned = returnedByWeapon.Values.Sum();
        var totalLostSunk = lostSunkByWeapon.Values.Sum();
        var totalFired = firedByWeapon.Values.Sum();
        var conservationErr = totalLoaded - totalReturned - totalLostSunk - totalFired;
        if (conservationErr != 0)
            notes.Add($"[{faction.Name}] AMMO CONSERVATION DRIFT={conservationErr} (loaded={totalLoaded}, ret={totalReturned}, sunk/cook={totalLostSunk}, fired={totalFired})");

        // Immediately assign queued drydock ships into any open slots so DrydockQueueEnd reflects actual queue overflow
        AssignDrydockSlots(spec, faction, turn, currentDay);
        UpdateAllyAttritionCap(faction);

        _ = firedTrackedTotal;
        return new TeamAftermathStats(sunkShips, sunkAir, drydockEntries, totalLoaded, totalReturned, totalLostSunk, totalFired, conservationErr, sunkCallsigns, sunkFlattops);
    }

    private static int CountTrackedShotsFired(UnitReport ur, Func<string, bool> isTracked)
    {
        _ = ur;
        _ = isTracked;
        return 0;
    }

    private static int GetIndustrialPhase(CampaignFactionSpec f, int day)
    {
        if (day >= f.Phase3StartDay) return 3;
        if (day >= f.Phase2StartDay) return 2;
        return 1;
    }

    private static int ComputeInterludeDays(CampaignDefinitionSpec spec, bool battleFought, int sunkA, int sunkB, int flattopsSunk, double durationS)
    {
        if (!battleFought) return spec.InterludeDaysQuiet;
        var totSunk = sunkA + sunkB;
        if (totSunk >= 16 || flattopsSunk >= 3 || durationS >= 36000.0) return spec.InterludeDaysExhausting;
        if (totSunk >= 10 || flattopsSunk >= 1) return spec.InterludeDaysMajor;
        if (totSunk >= 4) return spec.InterludeDaysStandard;
        return spec.InterludeDaysQuiet;
    }

    private static double IntegrateMonthlyRate(int startDay, int endDay, int p2Start, int p3Start, double r1, double r2, double r3)
    {
        if (endDay <= startDay) return 0.0;
        var d1 = Math.Max(0, Math.Min(endDay, p2Start) - startDay);
        var d2 = Math.Max(0, Math.Min(endDay, p3Start) - Math.Max(startDay, p2Start));
        var d3 = Math.Max(0, endDay - Math.Max(startDay, p3Start));
        return (d1 * r1 + d2 * r2 + d3 * r3) / 30.0;
    }

    private static void RestoreRepairedShip(PersistentShip s)
    {
        s.Status = ShipStatus.Ready;
        s.UsesLocalDrydock = false;
        s.RepairTurnsRemaining = 0;
        s.RepairDaysRemaining = 0.0;
        s.TransitTurnsRemaining = 0;
        s.TransitDaysRemaining = 0.0;
        s.DamageTier = 0;
        s.HullPct = 100.0;
        s.SensorsPct = 100.0;
        s.WeaponsPct = 100.0;
        s.PropulsionPct = 100.0;
        s.FlightDeckPct = 100.0;
    }

    private static void AssignDrydockSlots(CampaignDefinitionSpec spec, CampaignFactionState faction, int turn, int currentDay)
    {
        int totalSlots;
        int nucSlots;
        int localSlots;
        if (spec.UseCalendarDays)
        {
            var phase = GetIndustrialPhase(faction.Spec, currentDay);
            totalSlots = phase == 3
                ? (faction.Spec.Phase3DrydockSlots ?? faction.Spec.WartimeDrydockSlots)
                : (phase == 2 ? (faction.Spec.Phase2DrydockSlots ?? faction.Spec.WartimeDrydockSlots) : faction.Spec.BaseDrydockSlots);
            nucSlots = phase == 3
                ? (faction.Spec.Phase3NuclearDrydockSlots ?? faction.Spec.NuclearDrydockSlots)
                : faction.Spec.NuclearDrydockSlots;
            localSlots = phase >= 2 ? faction.Spec.LocalConventionalWartimeDrydockSlots : faction.Spec.LocalConventionalDrydockSlots;
        }
        else
        {
            totalSlots = turn >= faction.Spec.WartimeSurgeTurn ? faction.Spec.WartimeDrydockSlots : faction.Spec.BaseDrydockSlots;
            nucSlots = faction.Spec.NuclearDrydockSlots;
            localSlots = turn >= faction.Spec.WartimeSurgeTurn ? faction.Spec.LocalConventionalWartimeDrydockSlots : faction.Spec.LocalConventionalDrydockSlots;
        }

        var usedMain = faction.Ships.Count(s => s.Status == ShipStatus.InDrydock && !s.UsesLocalDrydock);
        var usedNuc = faction.Ships.Count(s => s.Status == ShipStatus.InDrydock && s.RequiresNuclearDock);
        var usedLocal = faction.Ships.Count(s => s.Status == ShipStatus.InDrydock && s.UsesLocalDrydock);

        var queued = faction.Ships
            .Where(s => s.Status == ShipStatus.QueuedDrydock && (spec.UseCalendarDays ? s.TransitDaysRemaining <= 0.0 : s.TransitTurnsRemaining <= 0))
            .OrderByDescending(s => s.HullValueWeight)
            .ThenBy(s => spec.UseCalendarDays ? s.RepairDaysRemaining : s.RepairTurnsRemaining)
            .ToList();

        foreach (var s in queued)
        {
            if (s.UsesLocalDrydock && !s.RequiresNuclearDock && localSlots > 0)
            {
                if (usedLocal >= localSlots) continue;
                s.Status = ShipStatus.InDrydock;
                usedLocal++;
                continue;
            }
            if (usedMain >= totalSlots) continue;
            if (s.RequiresNuclearDock && usedNuc >= nucSlots) continue;
            s.UsesLocalDrydock = false;
            s.Status = ShipStatus.InDrydock;
            usedMain++;
            if (s.RequiresNuclearDock) usedNuc++;
        }
    }

    private static void UpdateAllyAttritionCap(CampaignFactionState faction)
    {
        if (!faction.Spec.AllyAttritionCapRatio.HasValue || faction.InitialAllyShipCount <= 0)
            return;
        var allySunk = faction.Ships.Count(s => !string.IsNullOrEmpty(s.AllyFaction) && !s.IsLogisticsHvu && s.Status == ShipStatus.Sunk);
        faction.AllyAttritionCapReached = (double)allySunk / faction.InitialAllyShipCount >= faction.Spec.AllyAttritionCapRatio.Value;
    }

    public static bool RequiresNuclearDrydock(PlatformSpec pSpec)
    {
        if (pSpec.Domain == Domain.Subsurface)
            return pSpec.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear;
        if (pSpec.IsCarrier)
            return pSpec.Id is "CVN-78" or "CVN-68" or "CVN-91" or "CVN-004";
        return false;
    }

    private static double ComputeBlockadePenalty(CampaignDefinitionSpec spec, int nodeIndex, bool isTeamA, int minNode, int maxNode)
    {
        if (isTeamA)
        {
            if (nodeIndex <= minNode) return spec.AntiStalemate.BlockadePenaltyHome;
            if (nodeIndex == minNode + 1) return spec.AntiStalemate.BlockadePenaltyInner;
        }
        else
        {
            if (nodeIndex >= maxNode) return spec.AntiStalemate.BlockadePenaltyHome;
            if (nodeIndex == maxNode - 1) return spec.AntiStalemate.BlockadePenaltyInner;
        }
        return 0.0;
    }

    private static void AdvanceInterlude(CampaignWorldState world, int finishedTurn, int currentNodeIndex, int minNode, int maxNode, int deltaDays)
    {
        var nextTurn = finishedTurn + 1;
        var curDay = world.CurrentDay;
        if (world.Spec.UseCalendarDays)
        {
            var nextDay = curDay + deltaDays;
            TickFactionInterludeCalendar(world.Spec, world.TeamA, nextTurn, curDay, nextDay, deltaDays, currentNodeIndex, isTeamA: true, minNode, maxNode);
            TickFactionInterludeCalendar(world.Spec, world.TeamB, nextTurn, curDay, nextDay, deltaDays, currentNodeIndex, isTeamA: false, minNode, maxNode);
            world.CurrentDay = nextDay;
        }
        else
        {
            TickFactionInterlude(world.Spec, world.TeamA, finishedTurn, nextTurn, currentNodeIndex, isTeamA: true, minNode, maxNode);
            TickFactionInterlude(world.Spec, world.TeamB, finishedTurn, nextTurn, currentNodeIndex, isTeamA: false, minNode, maxNode);
        }
    }

    private static void TickFactionInterludeCalendar(
        CampaignDefinitionSpec spec,
        CampaignFactionState faction,
        int nextTurn,
        int currentDay,
        int nextDay,
        int deltaDays,
        int nodeIndex,
        bool isTeamA,
        int minNode,
        int maxNode)
    {
        var blockPen = ComputeBlockadePenalty(spec, nodeIndex, isTeamA, minNode, maxNode);
        var prodMult = 1.0 - blockPen;
        if (blockPen > 0.0) faction.CumulativeBlockadePenaltyTurns++;

        // 1) Tick active repairs & transit (recording carry-over days after arrival)
        var arrivalCarry = new List<(PersistentShip Ship, double Carry)>();
        foreach (var s in faction.Ships)
        {
            if (s.Status == ShipStatus.QueuedDrydock && s.TransitDaysRemaining > 0.0)
            {
                var used = Math.Min(s.TransitDaysRemaining, deltaDays);
                s.TransitDaysRemaining -= used;
                var left = deltaDays - used;
                if (left > 0.0) arrivalCarry.Add((s, left));
                s.TransitTurnsRemaining = (int)Math.Ceiling(s.TransitDaysRemaining / Math.Max(1.0, spec.TurnDays));
                continue;
            }
            if (s.Status is ShipStatus.AfloatRepair or ShipStatus.InDrydock)
            {
                s.RepairDaysRemaining -= deltaDays;
                if (s.RepairDaysRemaining <= 0.0)
                    RestoreRepairedShip(s);
                else
                    s.RepairTurnsRemaining = (int)Math.Ceiling(s.RepairDaysRemaining / Math.Max(1.0, spec.TurnDays));
            }
        }

        // 2) Move newly-arrived & queued ships into drydock slots; apply leftover repair days after arrival
        AssignDrydockSlots(spec, faction, nextTurn, nextDay);
        var freedAny = false;
        foreach (var (s, carry) in arrivalCarry)
        {
            if (s.Status != ShipStatus.InDrydock) continue;
            s.RepairDaysRemaining -= carry;
            if (s.RepairDaysRemaining <= 0.0)
            {
                RestoreRepairedShip(s);
                freedAny = true;
            }
            else
            {
                s.RepairTurnsRemaining = (int)Math.Ceiling(s.RepairDaysRemaining / Math.Max(1.0, spec.TurnDays));
            }
        }
        if (freedAny)
            AssignDrydockSlots(spec, faction, nextTurn, nextDay);

        var queueDepth = faction.Ships.Count(s => s.Status == ShipStatus.QueuedDrydock);
        if (queueDepth > 0)
        {
            faction.CumulativeDrydockQueueOverflowTurns++;
            if (queueDepth > faction.MaxDrydockQueueDepth) faction.MaxDrydockQueueDepth = queueDepth;
        }

        // 3) Release surge & pipeline ships by calendar day (ally attrition cap halts ally surge)
        UpdateAllyAttritionCap(faction);
        var isHomeBlockaded = (isTeamA && nodeIndex <= minNode) || (!isTeamA && nodeIndex >= maxNode);
        var delayDays = (int)Math.Round(deltaDays * 0.25);
        foreach (var s in faction.Ships)
        {
            if (s.Status == ShipStatus.InSurge && s.ReadyOnDay <= nextDay)
            {
                if (faction.AllyAttritionCapReached && !string.IsNullOrEmpty(s.AllyFaction))
                    continue;
                s.Status = ShipStatus.Ready;
            }
            else if (s.Status == ShipStatus.InPipeline)
            {
                if (isHomeBlockaded)
                    s.ReadyOnDay += delayDays;
                if (s.ReadyOnDay <= nextDay)
                    s.Status = ShipStatus.Ready;
            }
        }

        // 4) Continuous 3-phase ordnance production integrated over [currentDay, nextDay)
        var p2Start = faction.Spec.Phase2StartDay;
        var p3Start = faction.Spec.Phase3StartDay;
        foreach (var op in faction.Spec.OrdnanceProduction)
        {
            var extMult = op.IsExternalImport ? spec.ExternalSupplyFactor : 1.0;
            double addRaw;
            if (op.Phase1Per30Days.HasValue || op.Phase2Per30Days.HasValue || op.Phase3Per30Days.HasValue)
            {
                var r1 = op.Phase1Per30Days ?? op.Phase1PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r2 = op.Phase2Per30Days ?? op.Phase2PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r3 = op.Phase3Per30Days ?? r2;
                addRaw = IntegrateMonthlyRate(currentDay, nextDay, p2Start, p3Start, r1, r2, r3) * prodMult * extMult;
            }
            else
            {
                var r1 = op.Phase1PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r2 = op.Phase2PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                addRaw = IntegrateMonthlyRate(currentDay, nextDay, p2Start, p3Start, r1, r2, r2) * prodMult * extMult;
            }
            var acc = faction.OrdnanceProdCarry.GetValueOrDefault(op.WeaponId) + addRaw;
            var whole = (int)Math.Floor(acc + 1e-9);
            faction.OrdnanceProdCarry[op.WeaponId] = acc - whole;
            if (whole > 0)
            {
                faction.OrdnanceStock[op.WeaponId] = faction.OrdnanceStock.GetValueOrDefault(op.WeaponId) + whole;
                faction.OrdnanceProducedTotal[op.WeaponId] = faction.OrdnanceProducedTotal.GetValueOrDefault(op.WeaponId) + whole;
            }
        }

        // 5) Continuous 3-phase airframe production
        foreach (var ap in faction.Spec.AirframeProduction)
        {
            var alreadyReinf = faction.AirframesReinforced.GetValueOrDefault(ap.PlatformId);
            if (ap.MaxReinforcementTotal > 0 && alreadyReinf >= ap.MaxReinforcementTotal) continue;
            var extMult = ap.IsExternalImport ? spec.ExternalSupplyFactor : 1.0;
            double addRaw;
            if (ap.Phase1Per30Days.HasValue || ap.Phase2Per30Days.HasValue || ap.Phase3Per30Days.HasValue)
            {
                var r1 = ap.Phase1Per30Days ?? ap.Phase1PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r2 = ap.Phase2Per30Days ?? ap.Phase2PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r3 = ap.Phase3Per30Days ?? r2;
                addRaw = IntegrateMonthlyRate(currentDay, nextDay, p2Start, p3Start, r1, r2, r3) * prodMult * extMult;
            }
            else
            {
                var r1 = ap.Phase1PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                var r2 = ap.Phase2PerTurn * (30.0 / Math.Max(1.0, spec.TurnDays));
                addRaw = IntegrateMonthlyRate(currentDay, nextDay, p2Start, p3Start, r1, r2, r2) * prodMult * extMult;
            }
            var acc = faction.AirframeProdCarry.GetValueOrDefault(ap.PlatformId) + addRaw;
            var whole = (int)Math.Floor(acc + 1e-9);
            faction.AirframeProdCarry[ap.PlatformId] = acc - whole;
            if (whole > 0)
            {
                if (ap.MaxReinforcementTotal > 0)
                    whole = Math.Min(whole, ap.MaxReinforcementTotal - alreadyReinf);
                faction.AirframesAvailable[ap.PlatformId] = faction.AirframesAvailable.GetValueOrDefault(ap.PlatformId) + whole;
                faction.AirframesReinforced[ap.PlatformId] = alreadyReinf + whole;
            }
        }

        // 6) Base operational capacity regeneration scaled by deltaDays / 30
        var monthFrac = deltaDays / 30.0;
        foreach (var ab in faction.AirbasesByKey.Values)
        {
            if (ab.RunwayIntegrityPct >= 100.0) continue;
            var rate = ab.AttackedThisTurn ? spec.AntiStalemate.AirbaseRegenAttackedPer30Days : spec.AntiStalemate.AirbaseRegenQuietPer30Days;
            ab.RunwayIntegrityPct = Math.Min(100.0, ab.RunwayIntegrityPct + rate * monthFrac);
        }
    }

    private static void TickFactionInterlude(
        CampaignDefinitionSpec spec,
        CampaignFactionState faction,
        int finishedTurn,
        int nextTurn,
        int nodeIndex,
        bool isTeamA,
        int minNode,
        int maxNode)
    {
        var blockPen = ComputeBlockadePenalty(spec, nodeIndex, isTeamA, minNode, maxNode);
        var prodMult = 1.0 - blockPen;
        if (blockPen > 0.0) faction.CumulativeBlockadePenaltyTurns++;

        // 1) Tick active afloat & drydock repairs + transit
        foreach (var s in faction.Ships)
        {
            if (s.Status == ShipStatus.QueuedDrydock && s.TransitTurnsRemaining > 0)
            {
                s.TransitTurnsRemaining--;
                continue;
            }
            if (s.Status is ShipStatus.AfloatRepair or ShipStatus.InDrydock)
            {
                s.RepairTurnsRemaining--;
                if (s.RepairTurnsRemaining <= 0)
                {
                    s.Status = ShipStatus.Ready;
                    s.UsesLocalDrydock = false;
                    s.RepairTurnsRemaining = 0;
                    s.DamageTier = 0;
                    s.HullPct = 100.0;
                    s.SensorsPct = 100.0;
                    s.WeaponsPct = 100.0;
                    s.PropulsionPct = 100.0;
                    s.FlightDeckPct = 100.0;
                }
            }
        }

        // 2) Move newly-freed drydock slots from queue & track overflow
        AssignDrydockSlots(spec, faction, nextTurn, (nextTurn - 1) * spec.TurnDays + 1);
        var queueDepth = faction.Ships.Count(s => s.Status == ShipStatus.QueuedDrydock);
        if (queueDepth > 0)
        {
            faction.CumulativeDrydockQueueOverflowTurns++;
            if (queueDepth > faction.MaxDrydockQueueDepth) faction.MaxDrydockQueueDepth = queueDepth;
        }

        // 3) Release surge & pipeline ships (home blockade delays pipeline delivery by 1 turn; ally attrition cap halts ally surge!)
        UpdateAllyAttritionCap(faction);
        var isHomeBlockaded = (isTeamA && nodeIndex <= minNode) || (!isTeamA && nodeIndex >= maxNode);
        foreach (var s in faction.Ships)
        {
            if (s.Status == ShipStatus.InSurge && s.ReadyOnTurn <= nextTurn)
            {
                if (faction.AllyAttritionCapReached && !string.IsNullOrEmpty(s.AllyFaction))
                    continue;
                s.Status = ShipStatus.Ready;
            }
            else if (s.Status == ShipStatus.InPipeline)
            {
                if (isHomeBlockaded)
                    s.ReadyOnTurn++;
                if (s.ReadyOnTurn <= nextTurn)
                    s.Status = ShipStatus.Ready;
            }
        }

        // 4) Ordnance production (Phase 1 vs Phase 2 Wartime Surge PPP × Autonomy, scaled by Blockade & ExternalSupplyFactor)
        var isSurge = finishedTurn >= faction.Spec.WartimeSurgeTurn;
        foreach (var op in faction.Spec.OrdnanceProduction)
        {
            var baseRate = isSurge ? op.Phase2PerTurn : op.Phase1PerTurn;
            var extMult = op.IsExternalImport ? spec.ExternalSupplyFactor : 1.0;
            var addRaw = baseRate * prodMult * extMult;
            var acc = faction.OrdnanceProdCarry.GetValueOrDefault(op.WeaponId) + addRaw;
            var whole = (int)Math.Floor(acc + 1e-9);
            faction.OrdnanceProdCarry[op.WeaponId] = acc - whole;
            if (whole > 0)
            {
                faction.OrdnanceStock[op.WeaponId] = faction.OrdnanceStock.GetValueOrDefault(op.WeaponId) + whole;
                faction.OrdnanceProducedTotal[op.WeaponId] = faction.OrdnanceProducedTotal.GetValueOrDefault(op.WeaponId) + whole;
            }
        }

        // 5) Airframe production
        foreach (var ap in faction.Spec.AirframeProduction)
        {
            var alreadyReinf = faction.AirframesReinforced.GetValueOrDefault(ap.PlatformId);
            if (ap.MaxReinforcementTotal > 0 && alreadyReinf >= ap.MaxReinforcementTotal) continue;
            var baseRate = isSurge ? ap.Phase2PerTurn : ap.Phase1PerTurn;
            var extMult = ap.IsExternalImport ? spec.ExternalSupplyFactor : 1.0;
            var addRaw = baseRate * prodMult * extMult;
            var acc = faction.AirframeProdCarry.GetValueOrDefault(ap.PlatformId) + addRaw;
            var whole = (int)Math.Floor(acc + 1e-9);
            faction.AirframeProdCarry[ap.PlatformId] = acc - whole;
            if (whole > 0)
            {
                if (ap.MaxReinforcementTotal > 0)
                    whole = Math.Min(whole, ap.MaxReinforcementTotal - alreadyReinf);
                faction.AirframesAvailable[ap.PlatformId] = faction.AirframesAvailable.GetValueOrDefault(ap.PlatformId) + whole;
                faction.AirframesReinforced[ap.PlatformId] = alreadyReinf + whole;
            }
        }

        // 6) Airbase runway repair regeneration
        foreach (var ab in faction.AirbasesByKey.Values)
        {
            if (ab.RunwayIntegrityPct >= 100.0) continue;
            var regen = ab.AttackedThisTurn ? spec.AntiStalemate.AirbaseRegenAttackedPct : spec.AntiStalemate.AirbaseRegenQuietPct;
            ab.RunwayIntegrityPct = Math.Min(100.0, ab.RunwayIntegrityPct + regen);
        }
    }

    private void ApplyExportRequisitionIfDue(CampaignFactionState faction, int turn)
    {
        if (faction.ExportRequisitionApplied || turn != faction.Spec.ExportRequisitionTurn) return;
        faction.ExportRequisitionApplied = true;
        foreach (var (wid, qty) in faction.Spec.ExportRequisitionOrdnanceBonus)
        {
            if (qty <= 0) continue;
            faction.OrdnanceStock[wid] = faction.OrdnanceStock.GetValueOrDefault(wid) + qty;
            faction.OrdnanceProducedTotal[wid] = faction.OrdnanceProducedTotal.GetValueOrDefault(wid) + qty;
        }
        var nextId = faction.Ships.Count + 1;
        foreach (var g in faction.Spec.ExportRequisitionShips)
        {
            var pSpec = _db.Platforms[g.PlatformId];
            var prefix = string.IsNullOrWhiteSpace(g.CallsignPrefix) ? pSpec.Id : g.CallsignPrefix;
            for (var i = 1; i <= g.Count; i++)
            {
                faction.Ships.Add(new PersistentShip
                {
                    ShipId = $"{faction.Team}-REQ-{pSpec.Id}-{nextId++}",
                    Callsign = $"{prefix}-REQ{i}",
                    PlatformId = pSpec.Id,
                    IsCapital = pSpec.IsCarrier,
                    RequiresNuclearDock = RequiresNuclearDrydock(pSpec),
                    IsLogisticsHvu = pSpec.IsConvoy,
                    IsSubmarine = pSpec.Domain == Domain.Subsurface,
                    IsSsk = pSpec.Domain == Domain.Subsurface && pSpec.BatteryAipSpec?.Type != SubmarinePowerType.Nuclear,
                    IsCarrier = pSpec.IsCarrier,
                    IsAawEscort = pSpec.IsDdgOrIamd,
                    IsAswEscort = pSpec.IsAsw,
                    DisplacementTons = pSpec.DisplacementTons,
                    HullValueWeight = pSpec.HullHp,
                    Status = ShipStatus.Ready,
                    ReadyOnTurn = turn
                });
            }
        }
    }

    private static bool CheckCollapse(CampaignDefinitionSpec spec, CampaignWorldState world, out string winner, out string victoryType)
    {
        var anti = spec.AntiStalemate;
        winner = "Draw";
        victoryType = string.Empty;

        double NearReadyValue(CampaignFactionState f) => f.Ships
            .Where(s => !s.IsLogisticsHvu && (s.Status == ShipStatus.Ready || (s.Status is ShipStatus.AfloatRepair or ShipStatus.InDrydock && (spec.UseCalendarDays ? s.RepairDaysRemaining <= 45.0 : s.RepairTurnsRemaining <= 2))))
            .Sum(s => s.HullValueWeight);

        int NearReadyCount(CampaignFactionState f) => f.Ships
            .Count(s => !s.IsLogisticsHvu && (s.Status == ShipStatus.Ready || (s.Status is ShipStatus.AfloatRepair or ShipStatus.InDrydock && (spec.UseCalendarDays ? s.RepairDaysRemaining <= 45.0 : s.RepairTurnsRemaining <= 2))));

        var aValRatio = NearReadyValue(world.TeamA) / Math.Max(1.0, world.TeamA.InitialCombatValue);
        var bValRatio = NearReadyValue(world.TeamB) / Math.Max(1.0, world.TeamB.InitialCombatValue);
        var aCnt = NearReadyCount(world.TeamA);
        var bCnt = NearReadyCount(world.TeamB);

        if (aValRatio < anti.FleetCollapseValueRatio || aCnt < anti.FleetCollapseMinShips)
            world.TeamA.ConsecutiveBelowFleetCollapse++;
        else world.TeamA.ConsecutiveBelowFleetCollapse = 0;

        if (bValRatio < anti.FleetCollapseValueRatio || bCnt < anti.FleetCollapseMinShips)
            world.TeamB.ConsecutiveBelowFleetCollapse++;
        else world.TeamB.ConsecutiveBelowFleetCollapse = 0;

        var aFleetCol = aValRatio < anti.FleetCollapseValueRatio || world.TeamA.ConsecutiveBelowFleetCollapse >= anti.FleetCollapseConsecutiveTurns;
        var bFleetCol = bValRatio < anti.FleetCollapseValueRatio || world.TeamB.ConsecutiveBelowFleetCollapse >= anti.FleetCollapseConsecutiveTurns;

        if (aFleetCol && !bFleetCol) { winner = "TeamB"; victoryType = "FleetCollapse"; return true; }
        if (bFleetCol && !aFleetCol) { winner = "TeamA"; victoryType = "FleetCollapse"; return true; }
        if (aFleetCol && bFleetCol) { winner = aValRatio >= bValRatio ? "TeamA" : "TeamB"; victoryType = "FleetCollapse"; return true; }

        var aAmmo = CampaignForceComposer.ComputeStrategicAmmoFraction(world.TeamA);
        var bAmmo = CampaignForceComposer.ComputeStrategicAmmoFraction(world.TeamB);
        if (aAmmo < anti.LogisticsCollapseAmmoRatio && world.CurrentNodeIndex < 0)
            world.TeamA.ConsecutiveBelowLogisticsCollapse++;
        else world.TeamA.ConsecutiveBelowLogisticsCollapse = 0;

        if (bAmmo < anti.LogisticsCollapseAmmoRatio && world.CurrentNodeIndex > 0)
            world.TeamB.ConsecutiveBelowLogisticsCollapse++;
        else world.TeamB.ConsecutiveBelowLogisticsCollapse = 0;

        if (world.TeamA.ConsecutiveBelowLogisticsCollapse >= anti.LogisticsCollapseConsecutiveTurns)
        { winner = "TeamB"; victoryType = "LogisticsCollapse"; return true; }
        if (world.TeamB.ConsecutiveBelowLogisticsCollapse >= anti.LogisticsCollapseConsecutiveTurns)
        { winner = "TeamA"; victoryType = "LogisticsCollapse"; return true; }

        return false;
    }

    private static CampaignStrategicScore ComputeStrategicSettlement(CampaignWorldState world)
    {
        var minNode = world.Spec.Nodes.Min(n => n.NodeIndex);
        var maxNode = world.Spec.Nodes.Max(n => n.NodeIndex);
        var span = Math.Max(1.0, maxNode - minNode);

        // 45% Frontline position
        var frontFracA = (world.CurrentNodeIndex - minNode) / span;
        var frontA = 45.0 * frontFracA;
        var frontB = 45.0 * (1.0 - frontFracA);

        // 30% Surviving combat fleet value
        double FleetVal(CampaignFactionState f) =>
            f.Ships.Where(s => !s.IsLogisticsHvu && s.Status != ShipStatus.Sunk && s.Status != ShipStatus.InPipeline)
                   .Sum(s => s.HullValueWeight * (s.Status == ShipStatus.Ready ? 1.0 : 0.70))
            / Math.Max(1.0, f.InitialCombatValue);
        var fvA = Math.Min(1.2, FleetVal(world.TeamA));
        var fvB = Math.Min(1.2, FleetVal(world.TeamB));
        var fvTot = Math.Max(0.01, fvA + fvB);
        var fleetScoreA = 30.0 * (fvA / fvTot);
        var fleetScoreB = 30.0 * (fvB / fvTot);

        // 15% Cumulative turns pushing onto enemy half
        var halfTot = world.TeamA.TurnsOnEnemyHalf + world.TeamB.TurnsOnEnemyHalf;
        var blkA = halfTot > 0 ? 15.0 * world.TeamA.TurnsOnEnemyHalf / halfTot : 7.5;
        var blkB = halfTot > 0 ? 15.0 * world.TeamB.TurnsOnEnemyHalf / halfTot : 7.5;

        // 10% Remaining strategic ammo + airframes
        double ReserveScore(CampaignFactionState f)
        {
            var ammoF = CampaignForceComposer.ComputeStrategicAmmoFraction(f);
            var initAir = Math.Max(1, f.Spec.InitialAirframes.Values.Sum());
            var curAir = (double)f.AirframesAvailable.Values.Sum() / initAir;
            return 0.6 * Math.Min(1.2, ammoF) + 0.4 * Math.Min(1.2, curAir);
        }
        var rA = ReserveScore(world.TeamA);
        var rB = ReserveScore(world.TeamB);
        var rTot = Math.Max(0.01, rA + rB);
        var logA = 10.0 * (rA / rTot);
        var logB = 10.0 * (rB / rTot);

        return new CampaignStrategicScore
        {
            FrontlineA = Math.Round(frontA, 1),
            FrontlineB = Math.Round(frontB, 1),
            FleetValueA = Math.Round(fleetScoreA, 1),
            FleetValueB = Math.Round(fleetScoreB, 1),
            BlockadeControlA = Math.Round(blkA, 1),
            BlockadeControlB = Math.Round(blkB, 1),
            LogisticsReservesA = Math.Round(logA, 1),
            LogisticsReservesB = Math.Round(logB, 1),
            TotalA = Math.Round(frontA + fleetScoreA + blkA + logA, 1),
            TotalB = Math.Round(frontB + fleetScoreB + blkB + logB, 1)
        };
    }

    private static string DecideSettlementWinner(CampaignStrategicScore score, double margin)
    {
        var diff = score.TotalA - score.TotalB;
        if (diff >= margin) return "TeamA";
        if (diff <= -margin) return "TeamB";
        return "Draw";
    }

    private static CampaignOutcomeReport BuildOutcomeReport(CampaignWorldState world, string winner, string victoryType, CampaignStrategicScore settlement)
    {
        List<string> FindBottlenecks(CampaignFactionState f) => f.Spec.OrdnanceProduction
            .Where(op => op.IsStrategic)
            .Select(op => (op.WeaponId, Init: f.Spec.InitialOrdnanceStock.GetValueOrDefault(op.WeaponId), Cur: f.OrdnanceStock.GetValueOrDefault(op.WeaponId)))
            .Where(x => x.Init > 0 && (double)x.Cur / x.Init < 0.25)
            .OrderBy(x => (double)x.Cur / x.Init)
            .Select(x => $"{x.WeaponId} ({x.Cur}/{x.Init})")
            .ToList();

        return new CampaignOutcomeReport
        {
            CampaignId = world.Spec.Id,
            Seed = world.Seed,
            Winner = winner,
            VictoryType = victoryType,
            TurnsPlayed = world.Turns.Count,
            TotalDaysElapsed = world.Spec.UseCalendarDays
                ? (world.Turns.Count == 1 && world.CurrentDay == 1 ? 1 : Math.Max(1, world.CurrentDay - 1))
                : world.Turns.Count * world.Spec.TurnDays,
            FinalNodeIndex = world.CurrentNodeIndex,
            SettlementScore = settlement,
            TotalBattlesFought = world.Turns.Count(t => t.BattleFought),
            TotalSingleDraws = world.Turns.Count(t => t.BattleFought && string.Equals(t.Winner, "Draw", StringComparison.OrdinalIgnoreCase)),
            TotalOperationalYields = world.Turns.Count(t => !t.BattleFought),
            TotalAmmoConservationError = world.Turns.Sum(t => Math.Abs(t.AmmoConservationErrorA) + Math.Abs(t.AmmoConservationErrorB)),
            TotalSunkShipsA = world.TeamA.Ships.Count(s => s.Status == ShipStatus.Sunk),
            TotalSunkShipsB = world.TeamB.Ships.Count(s => s.Status == ShipStatus.Sunk),
            SunkByClassA = world.TeamA.Ships.Where(s => s.Status == ShipStatus.Sunk).GroupBy(s => s.PlatformId).ToDictionary(g => g.Key, g => g.Count()),
            SunkByClassB = world.TeamB.Ships.Where(s => s.Status == ShipStatus.Sunk).GroupBy(s => s.PlatformId).ToDictionary(g => g.Key, g => g.Count()),
            RemainingStockA = new Dictionary<string, int>(world.TeamA.OrdnanceStock, StringComparer.OrdinalIgnoreCase),
            RemainingStockB = new Dictionary<string, int>(world.TeamB.OrdnanceStock, StringComparer.OrdinalIgnoreCase),
            RemainingAirA = new Dictionary<string, int>(world.TeamA.AirframesAvailable, StringComparer.OrdinalIgnoreCase),
            RemainingAirB = new Dictionary<string, int>(world.TeamB.AirframesAvailable, StringComparer.OrdinalIgnoreCase),
            DrydockOverflowTurnsA = world.TeamA.CumulativeDrydockQueueOverflowTurns,
            DrydockOverflowTurnsB = world.TeamB.CumulativeDrydockQueueOverflowTurns,
            MaxDrydockQueueA = world.TeamA.MaxDrydockQueueDepth,
            MaxDrydockQueueB = world.TeamB.MaxDrydockQueueDepth,
            BottleneckWeaponsA = FindBottlenecks(world.TeamA),
            BottleneckWeaponsB = FindBottlenecks(world.TeamB),
            Turns = world.Turns.ToList()
        };
    }
}
