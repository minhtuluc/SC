using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;
using SeaCombat.SimCore.Systems;

namespace SeaCombat.SimCore;

public sealed class BattleEngine
{
    private readonly SimDatabase _db;

    public BattleEngine(SimDatabase db)
    {
        _db = db;
    }

    public (BattleReport Report, ReplayDocument? Replay) RunBattle(
        ScenarioSpec scenario,
        int seed,
        bool recordReplay = false,
        double replayIntervalS = 1.0)
    {
        var world = new BattleWorld(_db, scenario, seed, recordReplay);
        var snapshots = recordReplay ? new List<ReplaySnapshot>() : null;
        var nextSnapshotS = 0.0;
        var lastSnapshotS = -1e9;
        var adaptiveCombatInterval = scenario.AdaptiveReplayCombatIntervalS;

        while (world.TimeS < scenario.MaxMatchDurationS)
        {
            world.TickCount++;
            world.Dt = ComputeAdaptiveDt(world);

            // 10-stage deterministic tick loop (with dynamic environmental & operational incidents)
            IncidentSystem.Update(world);
            MovementSystem.Update(world);
            if (!scenario.AdaptiveDtEnabled)
            {
                SensorSystem.Update(world);
                AiSystem.Update(world);
            }
            else
            {
                const double UnitScanIntervalS = 3.0;
                const double FullAiIntervalS = 4.0;
                var doUnitScan = world.TickCount == 1 || world.TimeS >= world.NextUnitSensorScanS;
                var unitScanDt = doUnitScan ? System.Math.Max(world.Dt, world.TimeS - world.LastUnitSensorScanS) : 0.0;
                SensorSystem.Update(world, runUnitScan: doUnitScan, unitScanDt: unitScanDt);
                if (doUnitScan)
                {
                    world.LastUnitSensorScanS = world.TimeS;
                    world.NextUnitSensorScanS = world.TimeS + UnitScanIntervalS;
                }
                var doFullAi = world.TickCount == 1 || world.TimeS >= world.NextFullAiUpdateS;
                if (doFullAi)
                {
                    AiSystem.Update(world);
                    world.NextFullAiUpdateS = world.TimeS + FullAiIntervalS;
                }
                else
                {
                    AiSystem.UpdateTacticalIamdOnly(world);
                }
            }
            CombatSystem.UpdateMunitionsAndIamd(world);
            UpdateObjectivesAndCleanup(world);

            if (recordReplay)
            {
                if (adaptiveCombatInterval is { } combatInt && combatInt > 0.0 && combatInt < replayIntervalS)
                {
                    var inCombat = world.Munitions.Any(m => m.IsActive);
                    var cnt = snapshots!.Count;
                    var effCombatStep = cnt > 1400
                        ? System.Math.Max(combatInt * 4.0, replayIntervalS)
                        : (cnt > 900 ? System.Math.Max(combatInt * 2.0, 30.0) : combatInt);
                    var effQuietStep = cnt > 1400
                        ? System.Math.Max(replayIntervalS * 2.0, 300.0)
                        : replayIntervalS;
                    var targetStep = inCombat ? effCombatStep : effQuietStep;
                    if (cnt == 0 || (world.TimeS - lastSnapshotS) >= targetStep - 1e-6)
                    {
                        snapshots.Add(CaptureSnapshot(world, compact: true, isFinal: false));
                        lastSnapshotS = world.TimeS;
                    }
                }
                else if (world.TimeS >= nextSnapshotS)
                {
                    snapshots!.Add(CaptureSnapshot(world, compact: false, isFinal: false));
                    nextSnapshotS += replayIntervalS;
                }
            }

            if (CheckVictory(world))
                break;

            world.TimeS += world.Dt;
        }

        if (world.Winner == BattleWinner.None)
            ResolveTimeout(world);

        var useCompactReplay = recordReplay && adaptiveCombatInterval is { } ci && ci > 0.0;
        if (recordReplay)
            snapshots!.Add(CaptureSnapshot(world, compact: useCompactReplay, isFinal: true));

        var report = BuildReport(world);
        ReplayDocument? replay = null;
        if (recordReplay)
        {
            List<ReplayUnitMeta>? unitMeta = null;
            if (useCompactReplay)
            {
                unitMeta = world.Units.Select(u => new ReplayUnitMeta
                {
                    Id = u.Id,
                    Callsign = u.Callsign,
                    PlatformId = u.Spec.Id,
                    RoleTags = u.Spec.RoleTags,
                    Team = (int)u.Team,
                    Domain = u.Spec.Domain.ToString().ToLowerInvariant(),
                    RadarRangeM = System.Math.Round(u.MaxRadarRangeM, 0)
                }).ToList();
            }
            replay = new ReplayDocument
            {
                ScenarioId = scenario.Id,
                Description = scenario.Description,
                Seed = seed,
                WidthM = scenario.WidthM,
                HeightM = scenario.HeightM,
                TeamAName = scenario.TeamA.Name,
                TeamBName = scenario.TeamB.Name,
                Winner = world.Winner.ToString(),
                EndReason = world.EndReason,
                DurationS = System.Math.Round(world.TimeS, 1),
                StrictFogOfWar = scenario.StrictFogOfWar,
                InitialPlaybookA = world.TacticalStates[0].InitialPlaybook.ToString(),
                InitialPlaybookB = world.TacticalStates[1].InitialPlaybook.ToString(),
                FinalPlaybookA = world.TacticalStates[0].ActivePlaybook.ToString(),
                FinalPlaybookB = world.TacticalStates[1].ActivePlaybook.ToString(),
                PlaybookSwitchesA = world.TacticalStates[0].SwitchCount,
                PlaybookSwitchesB = world.TacticalStates[1].SwitchCount,
                ObjectiveX = scenario.ObjectiveZone?.X ?? scenario.WidthM * 0.5,
                ObjectiveY = scenario.ObjectiveZone?.Y ?? scenario.HeightM * 0.5,
                ObjectiveRadiusM = scenario.ObjectiveZone?.RadiusM ?? 25000.0,
                MissionProfile = scenario.MissionGoal?.Profile ?? "standard",
                MissionGoal = scenario.MissionGoal,
                Islands = scenario.Islands.ToList(),
                BathymetryZones = scenario.BathymetryZones.Count > 0 ? scenario.BathymetryZones.ToList() : null,
                CampaignScore = world.CampaignScore,
                UnitMeta = unitMeta,
                Snapshots = snapshots!,
                Events = world.Events
            };
        }

        return (report, replay);
    }

    private static void UpdateObjectivesAndCleanup(BattleWorld world)
    {
        if (world.Scenario.ObjectiveZone is { } oz)
        {
            var center = new Vec2(oz.X, oz.Y);
            var hasSurface = world.Units.Any(u => u.IsOperational && !u.IsStationarySite && u.Spec.Domain == Domain.Surface);
            var aIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamA && !u.IsStationarySite
                && (hasSurface ? u.Spec.Domain == Domain.Surface : u.Spec.Domain != Domain.Air)
                && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            var bIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamB && !u.IsStationarySite
                && (hasSurface ? u.Spec.Domain == Domain.Surface : u.Spec.Domain != Domain.Air)
                && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            if (aIn && !bIn) world.ObjectiveScoreA += oz.PointsPerS * world.Dt;
            else if (bIn && !aIn) world.ObjectiveScoreB += oz.PointsPerS * world.Dt;
        }

        // Prune dead munitions periodically to keep lists lean during Monte Carlo
        if (world.TickCount % 20 == 0)
            world.PruneInactiveMunitions();
    }

    private static double ComputeAdaptiveDt(BattleWorld world)
    {
        if (!world.Scenario.AdaptiveDtEnabled)
        {
            world.TacticalTicks++;
            return world.BaseDt;
        }

        // 3-Tier Adaptive dt:
        //   Tier 1 (BaseDt 0.5s): terminal/air-combat/hypersonic/ballistic ordnance, active burning/flooding, or imminent launch
        //   Tier 2 (min(2.0, opDt)): long-range subsonic cruise/torpedo in flight or close/FC track
        //   Tier 3 (opDt): quiet transit / long-range search / deck turnaround
        var tactical = false;
        var alert = false;
        for (var i = 0; i < world.Munitions.Count; i++)
        {
            var m = world.Munitions[i];
            if (!m.IsActive) continue;
            if (m.IsInterceptor || m.IsAntiAirUnitSam || m.Spec.Type == WeaponType.Aam || m.Spec.IsHypersonic || m.Spec.IsBallistic)
            {
                tactical = true;
                break;
            }
            var remDist = Vec2.Distance(m.Pos, m.TargetPos);
            if (m.Spec.IsSubsurfaceWeapon ? remDist <= 15000.0 : remDist <= 100000.0)
            {
                tactical = true;
                break;
            }
            alert = true;
        }

        var nextBoundary = world.Scenario.MaxMatchDurationS;
        if (!tactical)
        {
            for (var i = 0; i < world.Units.Count; i++)
            {
                var u = world.Units[i];
                if (!u.HasArrived)
                {
                    if (u.ArrivalTimeS > world.TimeS && u.ArrivalTimeS < nextBoundary)
                        nextBoundary = u.ArrivalTimeS;
                    continue;
                }
                if (!u.IsAlive) continue;
                if (u.OngoingDps > 0.0) { tactical = true; break; }
                for (var p = 0; p < u.PendingLaunches.Count; p++)
                {
                    var rt = u.PendingLaunches[p].ReadyTimeS;
                    if (rt <= world.TimeS + 2.5) { tactical = true; break; }
                    if (rt > world.TimeS && rt < nextBoundary) nextBoundary = rt;
                }
                if (tactical) break;
            }
        }
        else
        {
            for (var i = 0; i < world.Units.Count; i++)
            {
                var u = world.Units[i];
                if (!u.HasArrived && u.ArrivalTimeS > world.TimeS && u.ArrivalTimeS < nextBoundary)
                    nextBoundary = u.ArrivalTimeS;
            }
        }

        if (!tactical && !alert)
        {
            for (var t = 0; t <= 1 && !alert; t++)
            {
                var enemyTracks = world.Tracks[t].UnitTracks;
                if (enemyTracks.Count == 0) continue;
                var team = t == 0 ? TeamId.TeamA : TeamId.TeamB;
                foreach (var tr in enemyTracks.Values)
                {
                    if (tr.Level == TrackLevel.FireControl) { alert = true; break; }
                    if (tr.Domain == Domain.Air)
                    {
                        const double AirCloseSq = 220000.0 * 220000.0;
                        for (var i = 0; i < world.Units.Count; i++)
                        {
                            var u = world.Units[i];
                            if (u.Team != team || !u.IsOperational) continue;
                            if (u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Rearming) continue;
                            var dx = u.Pos.X - tr.EstimatedPos.X;
                            var dy = u.Pos.Y - tr.EstimatedPos.Y;
                            if (dx * dx + dy * dy <= AirCloseSq) { alert = true; break; }
                        }
                    }
                    else
                    {
                        const double SeaCloseSq = 60000.0 * 60000.0;
                        for (var i = 0; i < world.Units.Count; i++)
                        {
                            var u = world.Units[i];
                            if (u.Team != team || !u.IsOperational || u.Spec.Domain == Domain.Air) continue;
                            var dx = u.Pos.X - tr.EstimatedPos.X;
                            var dy = u.Pos.Y - tr.EstimatedPos.Y;
                            if (dx * dx + dy * dy <= SeaCloseSq) { alert = true; break; }
                        }
                    }
                    if (alert) break;
                }
            }
        }

        double dt;
        var opDt = System.Math.Clamp(world.Scenario.OperationalDtS, world.BaseDt, 10.0);
        if (tactical)
        {
            world.TacticalTicks++;
            dt = world.BaseDt;
        }
        else
        {
            dt = alert ? System.Math.Min(2.0, opDt) : opDt;
            world.OperationalTicks++;
        }

        // Deterministic event-boundary clamp so echelon arrivals, sat passes, launches, and incidents never skip past their exact trigger time
        if (world.Scenario.EnableSatIsr)
        {
            if (world.NextSatSweepA > world.TimeS && world.NextSatSweepA < nextBoundary) nextBoundary = world.NextSatSweepA;
            if (world.NextSatSweepB > world.TimeS && world.NextSatSweepB < nextBoundary) nextBoundary = world.NextSatSweepB;
        }
        if (!world.DuctingRolled && world.NextDuctingTriggerS > world.TimeS && world.NextDuctingTriggerS < nextBoundary) nextBoundary = world.NextDuctingTriggerS;
        if (!world.SquallRolled && world.NextSquallTriggerS > world.TimeS && world.NextSquallTriggerS < nextBoundary) nextBoundary = world.NextSquallTriggerS;
        if (!world.BiologicsRolled && world.NextBiologicsTriggerS > world.TimeS && world.NextBiologicsTriggerS < nextBoundary) nextBoundary = world.NextBiologicsTriggerS;
        if (!world.CecBlackoutRolled && world.NextCecBlackoutTriggerS > world.TimeS && world.NextCecBlackoutTriggerS < nextBoundary) nextBoundary = world.NextCecBlackoutTriggerS;

        if (world.TimeS + dt > nextBoundary)
            dt = System.Math.Max(world.BaseDt, nextBoundary - world.TimeS);

        return dt;
    }

    private static bool CheckVictory(BattleWorld world)
    {
        // Only require neutralizing combatant Surface/Subsurface units (don't drag out chasing a lone ISR UAV!)
        // Reserve echelons not yet arrived keep their team alive in multi-day campaigns.
        var aAlive = world.Units.Any(u => (u.IsOperational || (!u.HasArrived && u.ArrivalTimeS < world.Scenario.MaxMatchDurationS)) && u.Team == TeamId.TeamA && !u.IsStationarySite && u.Spec.Domain is Domain.Surface or Domain.Subsurface);
        var bAlive = world.Units.Any(u => (u.IsOperational || (!u.HasArrived && u.ArrivalTimeS < world.Scenario.MaxMatchDurationS)) && u.Team == TeamId.TeamB && !u.IsStationarySite && u.Spec.Domain is Domain.Surface or Domain.Subsurface);

        // Wait until in-flight offensive munitions resolve before calling victory if one side just lost last ship
        var pendingOffensive = world.Munitions.Any(m => m.IsActive && !m.IsInterceptor);

        if (!aAlive && !bAlive)
        {
            world.Winner = BattleWinner.Draw;
            world.EndReason = "mutual_elimination";
            return true;
        }
        if (!bAlive && !pendingOffensive)
        {
            world.Winner = BattleWinner.TeamA;
            world.EndReason = "enemy_neutralized";
            return true;
        }
        if (!aAlive && !pendingOffensive)
        {
            world.Winner = BattleWinner.TeamB;
            world.EndReason = "enemy_neutralized";
            return true;
        }

        // Custom Mission Profile victory checks
        if (world.Scenario.MissionGoal is { } mg && !string.Equals(mg.Profile, "standard", StringComparison.OrdinalIgnoreCase))
        {
            var isTeamAAttacker = string.Equals(mg.AttackerTeam, "team_a", StringComparison.OrdinalIgnoreCase);
            var atkTeam = isTeamAAttacker ? TeamId.TeamA : TeamId.TeamB;
            var defTeam = isTeamAAttacker ? TeamId.TeamB : TeamId.TeamA;
            var atkWinner = isTeamAAttacker ? BattleWinner.TeamA : BattleWinner.TeamB;
            var defWinner = isTeamAAttacker ? BattleWinner.TeamB : BattleWinner.TeamA;
            var goalPos = new Vec2(mg.GoalX, mg.GoalY);

            if (string.Equals(mg.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase))
            {
                var convoyAll = world.Units.Where(u => u.Team == atkTeam && u.Spec.RoleTags.Contains("convoy", StringComparer.OrdinalIgnoreCase)).ToList();
                if (convoyAll.Count > 0)
                {
                    var reqCount = (int)System.Math.Ceiling(convoyAll.Count * mg.RequiredSurvivalRatio);
                    var aliveConvoy = convoyAll.Where(u => u.IsAlive && !u.IsMissionKilled).ToList();
                    var arrivedConvoy = aliveConvoy.Count(u => Vec2.Distance(u.Pos, goalPos) <= mg.GoalRadiusM);
                    if (arrivedConvoy >= reqCount)
                    {
                        world.Winner = atkWinner;
                        world.EndReason = "convoy_arrived";
                        return true;
                    }
                    if (aliveConvoy.Count < reqCount && !pendingOffensive)
                    {
                        world.Winner = defWinner;
                        world.EndReason = "convoy_destroyed";
                        return true;
                    }
                }
            }
            else if (string.Equals(mg.Profile, "strait_breakout", StringComparison.OrdinalIgnoreCase))
            {
                var atkCombat = world.Units.Where(u => u.Team == atkTeam && u.Spec.Domain == Domain.Surface && !u.IsCoastalTel && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
                if (atkCombat.Count > 0)
                {
                    var reqCount = (int)System.Math.Ceiling(atkCombat.Count * mg.RequiredSurvivalRatio);
                    var arrived = atkCombat.Count(u => u.IsOperational && Vec2.Distance(u.Pos, goalPos) <= mg.GoalRadiusM);
                    if (arrived >= reqCount)
                    {
                        world.Winner = atkWinner;
                        world.EndReason = "breakout_succeeded";
                        return true;
                    }
                }
            }
            else if (string.Equals(mg.Profile, "asw_barrier_hunt", StringComparison.OrdinalIgnoreCase))
            {
                var subsAll = world.Units.Where(u => u.Team == atkTeam && u.Spec.Domain == Domain.Subsurface).ToList();
                if (subsAll.Count > 0)
                {
                    var reqCount = (int)System.Math.Ceiling(subsAll.Count * mg.RequiredSurvivalRatio);
                    var opSubs = subsAll.Where(u => u.IsOperational).ToList();
                    var escaped = opSubs.Count(u => (isTeamAAttacker ? u.Pos.X >= mg.GoalX : u.Pos.X <= mg.GoalX));
                    if (escaped >= reqCount)
                    {
                        world.Winner = atkWinner;
                        world.EndReason = "subs_escaped_barrier";
                        return true;
                    }
                    if (opSubs.Count < reqCount && !pendingOffensive)
                    {
                        world.Winner = defWinner;
                        world.EndReason = "subs_neutralized";
                        return true;
                    }
                }
            }
        }

        if (world.Scenario.WithdrawalRules is { Enabled: true } wr)
        {
            var pendingOff = world.Munitions.Any(m =>
                m.IsActive && !m.IsInterceptor && !m.IsAntiAirUnitSam
                && (m.Spec.IsHypersonic || m.Spec.IsBallistic || Vec2.Distance(m.Pos, m.TargetPos) <= 250000.0));
            bool HasPreWithdrawPendingOff(double wdStartS, TeamId? withdrawingTeam)
            {
                var cutoffS = wdStartS + wr.DisengageDurationS;
                if (world.TimeS - cutoffS >= 300.0) return false;
                if (world.Munitions.Any(m =>
                    m.IsActive && !m.IsInterceptor && !m.IsAntiAirUnitSam
                    && (m.Spec.IsSubsurfaceWeapon
                        || (m.LaunchedAtS <= wdStartS + 60.0
                            && (m.Spec.IsHypersonic || m.Spec.IsBallistic || Vec2.Distance(m.Pos, m.TargetPos) <= 180000.0)))))
                    return true;

                // Keep battle active if withdrawing team has an operational torpedo-armed sub closing within 55 km of an enemy surface combatant
                bool HasCloseSubAmbush(TeamId subTeam) =>
                    world.Units.Any(s => s.IsOperational && s.Team == subTeam && s.Spec.Domain == Domain.Subsurface
                        && s.Mounts.Any(mt => mt.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Torpedo))
                        && world.Units.Any(e => e.IsOperational && e.Team != subTeam && e.Spec.Domain == Domain.Surface
                            && !e.IsCoastalTel && Vec2.Distance(s.Pos, e.Pos) <= 55000.0));

                return withdrawingTeam.HasValue
                    ? HasCloseSubAmbush(withdrawingTeam.Value)
                    : (HasCloseSubAmbush(TeamId.TeamA) || HasCloseSubAmbush(TeamId.TeamB));
            }
            var aWithdrawing = world.TeamWithdrawing[0];
            var bWithdrawing = world.TeamWithdrawing[1];

            if (aWithdrawing && !bWithdrawing && world.TimeS - world.TeamWithdrawStartedAtS[0] >= wr.DisengageDurationS
                && !HasPreWithdrawPendingOff(world.TeamWithdrawStartedAtS[0], TeamId.TeamA))
            {
                world.Winner = BattleWinner.TeamB;
                world.EndReason = "enemy_withdrew";
                return true;
            }
            if (bWithdrawing && !aWithdrawing && world.TimeS - world.TeamWithdrawStartedAtS[1] >= wr.DisengageDurationS
                && !HasPreWithdrawPendingOff(world.TeamWithdrawStartedAtS[1], TeamId.TeamB))
            {
                world.Winner = BattleWinner.TeamA;
                world.EndReason = "enemy_withdrew";
                return true;
            }
            if (aWithdrawing && bWithdrawing
                && world.TimeS - world.TeamWithdrawStartedAtS[0] >= wr.DisengageDurationS
                && world.TimeS - world.TeamWithdrawStartedAtS[1] >= wr.DisengageDurationS
                && !HasPreWithdrawPendingOff(System.Math.Max(world.TeamWithdrawStartedAtS[0], world.TeamWithdrawStartedAtS[1]), null))
            {
                ResolveTimeout(world);
                world.EndReason = "mutual_withdrawal";
                return true;
            }

            if (!pendingOff)
            {
                // Dual-winchester stalemate guard (skip while future reinforcements are still scheduled)
                if (world.TimeS >= 3600.0 && !world.Units.Any(u => !u.HasArrived && u.ArrivalTimeS < world.Scenario.MaxMatchDurationS))
                {
                    var surfA = world.Units.Where(u => u.IsOperational && u.Team == TeamId.TeamA && !u.IsCoastalTel && u.Spec.Domain == Domain.Surface).ToList();
                    var surfB = world.Units.Where(u => u.IsOperational && u.Team == TeamId.TeamB && !u.IsCoastalTel && u.Spec.Domain == Domain.Surface).ToList();
                    var aAshm = world.Units.Where(u => u.IsOperational && u.Team == TeamId.TeamA && !u.IsCoastalTel)
                        .Sum(u => u.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type == WeaponType.Ashm).Sum(kv => kv.Value)));
                    var bAshm = world.Units.Where(u => u.IsOperational && u.Team == TeamId.TeamB && !u.IsCoastalTel)
                        .Sum(u => u.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type == WeaponType.Ashm).Sum(kv => kv.Value)));
                    var minDist = double.MaxValue;
                    foreach (var sa in surfA)
                        foreach (var sb in surfB)
                            minDist = System.Math.Min(minDist, Vec2.Distance(sa.Pos, sb.Pos));

                    if (aAshm == 0 && bAshm == 0 && minDist > 60000.0)
                    {
                        if (world.BothWinchesterSinceS < 0.0)
                            world.BothWinchesterSinceS = world.TimeS;
                        else if (world.TimeS - world.BothWinchesterSinceS >= 600.0)
                        {
                            ResolveTimeout(world);
                            world.EndReason = "mutual_winchester";
                            return true;
                        }
                    }
                    else
                    {
                        world.BothWinchesterSinceS = -1.0;
                    }
                }
            }
        }
        return false;
    }

    private static void ResolveTimeout(BattleWorld world)
    {
        var mkWeight = world.Db.Constants.MissionKillScoreWeight;
        var ammoBurnedA = world.Units.Where(u => u.Team == TeamId.TeamA).Sum(u => u.AmmoCostBurned);
        var ammoBurnedB = world.Units.Where(u => u.Team == TeamId.TeamB).Sum(u => u.AmmoCostBurned);

        if (world.Scenario.CampaignScoring is { Enabled: true } cs)
        {
            static double CapitalWeight(UnitState u)
            {
                if (u.Spec.IsCarrier) return 3.0;
                if (u.Spec.RoleTags.Contains("lha", StringComparer.OrdinalIgnoreCase)
                    || u.Spec.RoleTags.Contains("lhd", StringComparer.OrdinalIgnoreCase)
                    || u.Spec.Id.Contains("076", StringComparison.OrdinalIgnoreCase))
                    return 2.0;
                if (u.Spec.RoleTags.Contains("cruiser", StringComparer.OrdinalIgnoreCase)
                    || u.Spec.Id.Contains("SSN", StringComparison.OrdinalIgnoreCase)
                    || u.Spec.Id.Contains("SSGN", StringComparison.OrdinalIgnoreCase))
                    return 1.5;
                return 1.0;
            }

            double WeightedLossPct(TeamId targetTeam, out double weightedInflicted, out double weightedTotal)
            {
                weightedInflicted = 0.0;
                weightedTotal = 0.0;
                foreach (var u in world.Units)
                {
                    if (u.Team != targetTeam || u.IsAirbase || u.IsCoastalTel || u.Spec.Domain is not (Domain.Surface or Domain.Subsurface)) continue;
                    var w = CapitalWeight(u) * System.Math.Max(u.Spec.HullHp, 100.0);
                    var baseHp = u.InitialHullHp > 0.0 ? u.InitialHullHp : u.Spec.HullHp;
                    var dmgFrac = u.IsSunk ? 1.0 : (u.IsMissionKilled ? mkWeight : System.Math.Clamp((baseHp - u.HullHp) / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0));
                    weightedTotal += w;
                    weightedInflicted += w * System.Math.Clamp(dmgFrac, 0.0, 1.0);
                }
                return weightedTotal > 0.0 ? 100.0 * weightedInflicted / weightedTotal : 0.0;
            }

            double SurvTon(TeamId tm) => world.Units
                .Where(u => u.Team == tm && u.IsOperational && !u.IsStationarySite && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
                .Sum(u => u.Spec.DisplacementTons);

            double AirKillPct(TeamId enemyTeam)
            {
                var enemyAir = world.Units.Where(u => u.Team == enemyTeam && u.Spec.Domain == Domain.Air).ToList();
                return enemyAir.Count > 0 ? 100.0 * enemyAir.Count(u => u.IsSunk) / enemyAir.Count : 0.0;
            }

            double DeckAvailPct(TeamId myTeam)
            {
                var decks = world.Units.Where(u => u.Team == myTeam && (u.Spec.IsCarrier || u.IsAirbase)).ToList();
                if (decks.Count == 0) return 100.0;
                var sum = decks.Sum(u => u.IsSunk ? 0.0 : (u.FlightDeckHp <= 0.0 ? 0.35 : 1.0));
                return 100.0 * sum / decks.Count;
            }

            double LogHvuSurvPct(TeamId myTeam)
            {
                var hvus = world.Units.Where(u => u.Team == myTeam && !u.IsAirbase && !u.IsCoastalTel
                    && (u.Spec.RoleTags.Contains("hvu", StringComparer.OrdinalIgnoreCase)
                        || u.Spec.RoleTags.Contains("logistics", StringComparer.OrdinalIgnoreCase)
                        || u.Spec.RoleTags.Contains("amphib", StringComparer.OrdinalIgnoreCase)
                        || u.Spec.Id.Contains("Logistics", StringComparison.OrdinalIgnoreCase))).ToList();
                if (hvus.Count == 0) return 100.0;
                var sum = hvus.Sum(u => u.IsSunk ? 0.0 : (u.IsMissionKilled ? 0.35 : 1.0));
                return 100.0 * sum / hvus.Count;
            }

            var capA = WeightedLossPct(TeamId.TeamB, out var infA, out _);
            var capB = WeightedLossPct(TeamId.TeamA, out var infB, out _);

            var oz = world.Scenario.ObjectiveZone;
            var maxObjRef = oz is not null && oz.PointsPerS > 0.0
                ? System.Math.Max(world.Scenario.MaxMatchDurationS * oz.PointsPerS * 0.50, 1.0)
                : 1.0;
            var objTot = System.Math.Max(world.ObjectiveScoreA + world.ObjectiveScoreB, maxObjRef);
            var objShareA = System.Math.Clamp(50.0 + 50.0 * (world.ObjectiveScoreA - world.ObjectiveScoreB) / objTot, 0.0, 100.0);
            var objShareB = 100.0 - objShareA;
            var tonA = SurvTon(TeamId.TeamA);
            var tonB = SurvTon(TeamId.TeamB);
            var tonTot = tonA + tonB;
            var tonShareA = tonTot > 0.0 ? 100.0 * tonA / tonTot : 50.0;
            var tonShareB = tonTot > 0.0 ? 100.0 * tonB / tonTot : 50.0;
            var seaA = 0.50 * objShareA + 0.50 * tonShareA;
            var seaB = 0.50 * objShareB + 0.50 * tonShareB;

            var airA = 0.50 * AirKillPct(TeamId.TeamB) + 0.50 * DeckAvailPct(TeamId.TeamA);
            var airB = 0.50 * AirKillPct(TeamId.TeamA) + 0.50 * DeckAvailPct(TeamId.TeamB);

            var effA = 100.0 * infA / System.Math.Max(infA + 0.12 * ammoBurnedA, 1.0);
            var effB = 100.0 * infB / System.Math.Max(infB + 0.12 * ammoBurnedB, 1.0);
            var logA = 0.60 * LogHvuSurvPct(TeamId.TeamA) + 0.40 * effA;
            var logB = 0.60 * LogHvuSurvPct(TeamId.TeamB) + 0.40 * effB;

            var totA = cs.CapitalAttritionWeight * capA + cs.SeaControlWeight * seaA
                + cs.AirSuperiorityWeight * airA + cs.LogisticsSustainmentWeight * logA;
            var totB = cs.CapitalAttritionWeight * capB + cs.SeaControlWeight * seaB
                + cs.AirSuperiorityWeight * airB + cs.LogisticsSustainmentWeight * logB;

            world.CampaignScore = new CampaignScoreBreakdown
            {
                TotalA = System.Math.Round(totA, 1),
                TotalB = System.Math.Round(totB, 1),
                CapitalA = System.Math.Round(capA, 1),
                CapitalB = System.Math.Round(capB, 1),
                SeaControlA = System.Math.Round(seaA, 1),
                SeaControlB = System.Math.Round(seaB, 1),
                AirSuperiorityA = System.Math.Round(airA, 1),
                AirSuperiorityB = System.Math.Round(airB, 1),
                LogisticsA = System.Math.Round(logA, 1),
                LogisticsB = System.Math.Round(logB, 1)
            };

            var diff = totA - totB;
            if (diff >= cs.DrawMarginPoints)
            {
                world.Winner = BattleWinner.TeamA;
                world.EndReason = "timeout_score";
            }
            else if (diff <= -cs.DrawMarginPoints)
            {
                world.Winner = BattleWinner.TeamB;
                world.EndReason = "timeout_score";
            }
            else
            {
                world.Winner = BattleWinner.Draw;
                world.EndReason = "timeout_draw";
            }
            return;
        }

        var scoreA = world.Units.Where(u => u.Team == TeamId.TeamB)
            .Sum(u => u.IsAirbase
                ? (u.FlightDeckHp <= 0.0 ? 0.5 : System.Math.Clamp(((u.InitialHullHp > 0.0 ? u.InitialHullHp : u.Spec.HullHp) - u.HullHp) / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0)) * u.Spec.HullHp
                : (u.IsSunk ? 1.0 : (u.IsMissionKilled ? mkWeight : System.Math.Clamp(((u.InitialHullHp > 0.0 ? u.InitialHullHp : u.Spec.HullHp) - u.HullHp) / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0))) * u.Spec.HullHp)
            + world.ObjectiveScoreA - 0.10 * ammoBurnedA;
        var scoreB = world.Units.Where(u => u.Team == TeamId.TeamA)
            .Sum(u => u.IsAirbase
                ? (u.FlightDeckHp <= 0.0 ? 0.5 : System.Math.Clamp(((u.InitialHullHp > 0.0 ? u.InitialHullHp : u.Spec.HullHp) - u.HullHp) / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0)) * u.Spec.HullHp
                : (u.IsSunk ? 1.0 : (u.IsMissionKilled ? mkWeight : System.Math.Clamp(((u.InitialHullHp > 0.0 ? u.InitialHullHp : u.Spec.HullHp) - u.HullHp) / System.Math.Max(u.Spec.HullHp, 1.0), 0.0, 1.0))) * u.Spec.HullHp)
            + world.ObjectiveScoreB - 0.10 * ammoBurnedB;

        if (scoreA > scoreB * 1.10)
        {
            world.Winner = BattleWinner.TeamA;
            world.EndReason = "timeout_score";
        }
        else if (scoreB > scoreA * 1.10)
        {
            world.Winner = BattleWinner.TeamB;
            world.EndReason = "timeout_score";
        }
        else
        {
            world.Winner = BattleWinner.Draw;
            world.EndReason = "timeout_draw";
        }
    }

    private static BattleReport BuildReport(BattleWorld world)
    {
        var unitReports = world.Units.Select(u => new UnitReport
        {
            Callsign = u.Callsign,
            Team = u.Team.ToString(),
            Faction = u.Faction,
            PlatformId = u.Spec.Id,
            Domain = u.Spec.Domain.ToString().ToLowerInvariant(),
            Outcome = !u.HasArrived ? "not_arrived" : (u.IsSunk ? "sunk" : (u.IsMissionKilled ? "mission_killed" : "survived")),
            HullPct = System.Math.Round(100.0 * u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0), 1),
            SensorsPct = System.Math.Round(100.0 * u.SensorHealthRatio, 1),
            WeaponsPct = System.Math.Round(100.0 * u.WeaponsHealthRatio, 1),
            PropulsionPct = System.Math.Round(100.0 * u.PropulsionHealthRatio, 1),
            FlightDeckHpPct = u.Spec.Subsystems.FlightDeck > 0.0
                ? System.Math.Round(100.0 * System.Math.Clamp(u.FlightDeckHp / u.Spec.Subsystems.FlightDeck, 0.0, 1.0), 1)
                : 100.0,
            IsAirbase = u.IsAirbase,
            HomeAirbaseId = u.HomeAirbaseId,
            DamageDealt = System.Math.Round(u.DamageDealt, 1),
            Kills = u.Kills,
            MissionKillsInflicted = u.MissionKillsInflicted,
            ShotsFired = u.ShotsFired,
            InterceptsScored = u.InterceptsScored,
            AmmoCostBurned = System.Math.Round(u.AmmoCostBurned, 1),
            AmmoRemaining = u.RemainingTotalAmmo(),
            RemainingAmmoByMount = BuildRemainingAmmoByMountWithPending(u),
            RemainingAviationOrdnance = new Dictionary<string, int>(u.AviationOrdnanceStock, StringComparer.OrdinalIgnoreCase),
            AviationOrdnanceCookedOff = new Dictionary<string, int>(u.AviationOrdnanceCookedOff, StringComparer.OrdinalIgnoreCase),
            BatteryPct = System.Math.Round(u.BatteryPct, 1),
            SnorkelTimeS = System.Math.Round(u.SnorkelTimeS, 1),
            KilledBy = string.IsNullOrEmpty(u.KilledByWeaponId) ? "" : $"{u.KilledByCallsign} ({u.KilledByWeaponId})"
        }).ToList();

        var totalSubTime = world.Units
            .Where(u => u.Spec.Domain == Domain.Subsurface && u.Spec.BatteryAipSpec?.Type != SubmarinePowerType.Nuclear)
            .Sum(u => System.Math.Max(1.0, world.TimeS));
        var badSubTime = world.Units.Sum(u => u.UndetectedHighSpeedTimeS);

        var hasCheapDrones = world.CheapDroneThreatsSpawned > 0
            || world.Units.Any(u => u.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid =>
                world.Db.Weapons[wid].Type == WeaponType.OwaUav && world.Db.Weapons[wid].AmmoCost <= 5.0)));

        var sanity = new AiSanityReport
        {
            HasCheapDroneThreats = hasCheapDrones,
            WastedExpensiveSamVsDronePct = (hasCheapDrones && world.TotalSamShots > 0)
                ? System.Math.Round(100.0 * world.TotalExpensiveSamVsCheapDrone / world.TotalSamShots, 2)
                : null,
            OverkillVsMissionKillPct = world.TotalSalvoShotsVsValidTarget > 0 ? System.Math.Round(100.0 * world.TotalOverkillShots / world.TotalSalvoShotsVsValidTarget, 2) : 0.0,
            UndetectedSubHighSpeedPct = totalSubTime > 0 ? System.Math.Round(100.0 * badSubTime / totalSubTime, 2) : 0.0
        };

        return new BattleReport
        {
            ScenarioId = world.Scenario.Id,
            Seed = world.Seed,
            Winner = world.Winner.ToString(),
            EndReason = world.EndReason,
            DurationS = System.Math.Round(world.TimeS, 1),
            FirstDetectionTeamAS = System.Math.Round(world.FirstDetectionTeamAS, 1),
            FirstDetectionTeamBS = System.Math.Round(world.FirstDetectionTeamBS, 1),
            TotalAmmoCostTeamA = System.Math.Round(world.Units.Where(u => u.Team == TeamId.TeamA).Sum(u => u.AmmoCostBurned), 1),
            TotalAmmoCostTeamB = System.Math.Round(world.Units.Where(u => u.Team == TeamId.TeamB).Sum(u => u.AmmoCostBurned), 1),
            ObjectiveScoreA = System.Math.Round(world.ObjectiveScoreA, 1),
            ObjectiveScoreB = System.Math.Round(world.ObjectiveScoreB, 1),
            CampaignScore = world.CampaignScore,
            PostureTeamA = world.TacticalStates[0].Posture.ToString(),
            PostureTeamB = world.TacticalStates[1].Posture.ToString(),
            InitialPlaybookTeamA = world.TacticalStates[0].InitialPlaybook.ToString(),
            InitialPlaybookTeamB = world.TacticalStates[1].InitialPlaybook.ToString(),
            PlaybookTeamA = world.TacticalStates[0].ActivePlaybook.ToString(),
            PlaybookTeamB = world.TacticalStates[1].ActivePlaybook.ToString(),
            PlaybookSwitchesA = world.TacticalStates[0].SwitchCount,
            PlaybookSwitchesB = world.TacticalStates[1].SwitchCount,
            TacticalTicks = world.TacticalTicks,
            OperationalTicks = world.OperationalTicks,
            DrfmGhostShotsWasted = world.DrfmGhostShotsWasted,
            DrfmGhostDistractions = world.DrfmGhostDistractions,
            Units = unitReports,
            WeaponsTeamA = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamA|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            WeaponsTeamB = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamB|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            AiSanity = sanity,
            IncidentsTriggered = new Dictionary<string, int>(world.IncidentCounts, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static Dictionary<string, Dictionary<string, int>> BuildRemainingAmmoByMountWithPending(UnitState u)
    {
        var map = u.Mounts.ToDictionary(
            m => m.MountId,
            m => m.Ammo.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase),
            StringComparer.OrdinalIgnoreCase);
        // Missiles queued in PendingLaunches have been deducted from Mount.Ammo but have not left the launcher yet.
        foreach (var pl in u.PendingLaunches)
        {
            if (!map.TryGetValue(pl.MountId, out var mountMap))
            {
                mountMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                map[pl.MountId] = mountMap;
            }
            mountMap[pl.Weapon.Id] = mountMap.GetValueOrDefault(pl.Weapon.Id) + 1;
        }
        return map;
    }

    private static ReplaySnapshot CaptureSnapshot(BattleWorld world, bool compact = false, bool isFinal = false)
    {
        var tsA = world.TacticalStates[0];
        var tsB = world.TacticalStates[1];

        var datums = new List<ReplaySubDatumFrame>();
        for (var tm = 0; tm <= 1; tm++)
        {
            foreach (var d in world.Tracks[tm].FlamingDatums)
            {
                if (world.TimeS - d.TimeS <= 240.0)
                {
                    datums.Add(new ReplaySubDatumFrame
                    {
                        Team = tm,
                        X = System.Math.Round(d.Pos.X, 0),
                        Y = System.Math.Round(d.Pos.Y, 0),
                        TimeS = System.Math.Round(d.TimeS, 1)
                    });
                }
            }
        }

        List<ReplayWeatherFrontFrame>? activeFronts = null;
        if (world.Scenario.WeatherFronts.Count > 0)
        {
            for (var i = 0; i < world.Scenario.WeatherFronts.Count; i++)
            {
                var wf = world.Scenario.WeatherFronts[i];
                if (BattleWorld.TryGetWeatherFrontPos(wf, world.TimeS, out var fPos))
                {
                    activeFronts ??= new List<ReplayWeatherFrontFrame>(world.Scenario.WeatherFronts.Count);
                    activeFronts.Add(new ReplayWeatherFrontFrame
                    {
                        Id = wf.Id,
                        Name = wf.Name,
                        X = System.Math.Round(fPos.X, 0),
                        Y = System.Math.Round(fPos.Y, 0),
                        RadiusM = wf.RadiusM,
                        Weather = wf.Weather,
                        SeaStateAdd = wf.SeaStateAdd
                    });
                }
            }
        }

        return new ReplaySnapshot
        {
            TimeS = System.Math.Round(world.TimeS, 1),
            DuctingActive = world.TimeS < world.ActiveDuctingUntilS,
            SquallActive = world.TimeS < world.ActiveSquallUntilS,
            CecBlackoutA = world.IsCecBlackout(TeamId.TeamA),
            CecBlackoutB = world.IsCecBlackout(TeamId.TeamB),
            PlaybookA = tsA.ActivePlaybook.ToString(),
            PlaybookB = tsB.ActivePlaybook.ToString(),
            DefensiveCapA = tsA.DefensiveCapMode,
            DefensiveCapB = tsB.DefensiveCapMode,
            HoldBackA = tsA.SurfaceHoldBackMode,
            HoldBackB = tsB.SurfaceHoldBackMode,
            WithdrawingA = world.TeamWithdrawing[0],
            WithdrawingB = world.TeamWithdrawing[1],
            LocalHour = world.Scenario.DiurnalCycle is { Enabled: true } ? System.Math.Round(world.LocalHourOfDay(), 2) : 0.0,
            DiurnalPhase = world.Scenario.DiurnalCycle is { Enabled: true } ? world.DiurnalPhase() : string.Empty,
            SatIsrStatus = world.Scenario.SatIsrDegradation is { Enabled: true } ? world.GetSatIsrStatus() : string.Empty,
            ActiveFronts = activeFronts,
            Units = world.Units
                .Where(u => u.HasArrived && (!compact || isFinal || !u.IsSunk || (world.TimeS - u.NeutralizedAtS) <= 600.0))
                .Select(u => new ReplayUnitFrame
            {
                Id = u.Id,
                Callsign = compact ? string.Empty : u.Callsign,
                PlatformId = compact ? string.Empty : u.Spec.Id,
                RoleTags = compact ? Array.Empty<string>() : u.Spec.RoleTags,
                Team = (int)u.Team,
                Domain = compact ? string.Empty : u.Spec.Domain.ToString().ToLowerInvariant(),
                X = System.Math.Round(u.Pos.X, 0),
                Y = System.Math.Round(u.Pos.Y, 0),
                Z = System.Math.Round(u.Z, 0),
                Heading = System.Math.Round(u.HeadingRad, 3),
                SpeedMps = System.Math.Round(u.SpeedMps, 1),
                HullPct = System.Math.Round(100.0 * u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0), 1),
                SensorsPct = System.Math.Round(100.0 * u.SensorHealthRatio, 0),
                WeaponsPct = System.Math.Round(100.0 * u.WeaponsHealthRatio, 0),
                PropulsionPct = System.Math.Round(100.0 * u.PropulsionHealthRatio, 0),
                FlightDeckHpPct = u.Spec.Subsystems.FlightDeck > 0
                    ? System.Math.Round(100.0 * System.Math.Clamp(u.FlightDeckHp / u.Spec.Subsystems.FlightDeck, 0.0, 1.0), 0)
                    : 0.0,
                MissionKilled = u.IsMissionKilled,
                Sunk = u.IsSunk,
                RadarOn = u.RadarActive,
                JammingOn = u.JammingActive,
                ActiveSonarOn = u.ActiveSonarOn,
                IsFeint = u.IsFeintElement,
                RadarRangeM = compact ? 0.0 : System.Math.Round(u.MaxRadarRangeM, 0),
                Snorkel = u.IsSnorkeling,
                BatteryPct = System.Math.Round(u.BatteryPct, 0),
                FuelPct = u.Spec.EnduranceS > 0
                    ? System.Math.Round(100.0 * System.Math.Clamp(u.FuelRemainingS / u.Spec.EnduranceS, 0.0, 1.0), 0)
                    : 100.0,
                AirState = u.AirState.ToString().ToLowerInvariant(),
                HomeShipId = u.HomeShipUnitId,
                AmmoLeft = u.RemainingTotalAmmo()
            }).ToList(),
            Munitions = world.Munitions.Where(m => m.IsActive).Select(m =>
            {
                string tgtLabel = string.Empty;
                double tgtX = m.TargetPos.X;
                double tgtY = m.TargetPos.Y;
                if (m.IsInterceptor)
                {
                    var tgtMun = world.GetMunition(m.InterceptTargetMunitionId);
                    tgtLabel = tgtMun is not null
                        ? $"{tgtMun.Spec.Id} #{tgtMun.Id}"
                        : $"#{m.InterceptTargetMunitionId}";
                    if (tgtMun is not null)
                    {
                        tgtX = tgtMun.Pos.X;
                        tgtY = tgtMun.Pos.Y;
                    }
                }
                else if (m.TargetUnitId >= 0)
                {
                    var tgtUnit = world.GetUnit(m.TargetUnitId);
                    tgtLabel = tgtUnit?.Callsign ?? $"#{m.TargetUnitId}";
                    if (tgtUnit is not null && !m.IsAntiAirUnitSam)
                    {
                        // Keep guided target_pos or live pos for vector display
                    }
                }

                var phaseName = m.Spec.Phases.Count > 0
                    ? m.Spec.Phases[System.Math.Clamp(m.PhaseIndex, 0, m.Spec.Phases.Count - 1)].Name
                    : "cruise";
                var tti = double.IsFinite(m.TimeToImpactEstimateS) && m.TimeToImpactEstimateS >= 0 && m.TimeToImpactEstimateS < 99999.0
                    ? System.Math.Round(m.TimeToImpactEstimateS, 1)
                    : (m.SpeedMps > 5.0
                        ? System.Math.Round(Vec2.Distance(m.Pos, new Vec2(tgtX, tgtY)) / m.SpeedMps, 1)
                        : -1.0);

                return new ReplayMunitionFrame
                {
                    Id = m.Id,
                    WeaponId = m.Spec.Id,
                    Type = m.Spec.Type.ToString().ToLowerInvariant(),
                    Team = (int)m.Team,
                    ShooterCallsign = m.ShooterCallsign,
                    TargetUnitId = m.TargetUnitId,
                    InterceptTargetMunitionId = m.InterceptTargetMunitionId,
                    TargetLabel = tgtLabel,
                    TargetX = System.Math.Round(tgtX, 0),
                    TargetY = System.Math.Round(tgtY, 0),
                    X = System.Math.Round(m.Pos.X, 0),
                    Y = System.Math.Round(m.Pos.Y, 0),
                    Z = System.Math.Round(m.Z, 0),
                    SpeedMps = System.Math.Round(m.SpeedMps, 1),
                    Heading = System.Math.Round(m.HeadingRad, 3),
                    PhaseName = phaseName,
                    FlightTimeS = System.Math.Round(m.FlightTimeS, 1),
                    TraveledM = System.Math.Round(m.TraveledM, 0),
                    TtiS = tti,
                    SeekerType = m.Spec.SeekerType.ToString().ToLowerInvariant(),
                    Midcourse = m.Spec.EffectiveMidcourseGuidance().ToString().ToLowerInvariant(),
                    IsInterceptor = m.IsInterceptor,
                    IsAntiAirSam = m.IsAntiAirUnitSam,
                    IsHypersonic = m.Spec.IsHypersonic,
                    IsBallistic = m.Spec.IsBallistic,
                    SeekerLocked = m.SeekerLocked,
                    DetectedByEnemy = m.DetectedByEnemy,
                    DatalinkJammed = m.DatalinkJammed,
                    JammedInsFallback = m.JammedInsFallback,
                    HomeOnJamLocked = m.HomeOnJamLocked,
                    SoftKillAttempted = m.SoftKillAttempted,
                    PendingInterceptors = m.PendingInterceptorIds.Count
                };
            }).ToList(),
            TracksA = MapTracks(world, world.Tracks[0].UnitTracks.Values),
            TracksB = MapTracks(world, world.Tracks[1].UnitTracks.Values),
            Sonobuoys = world.Sonobuoys
                .Where(sb => world.TimeS < sb.ExpiresAtS)
                .Select(sb => new ReplaySonobuoyFrame
                {
                    Id = sb.Id,
                    Team = (int)sb.Team,
                    X = System.Math.Round(sb.Pos.X, 0),
                    Y = System.Math.Round(sb.Pos.Y, 0),
                    RangeM = System.Math.Round(sb.MaxRangeM, 0)
                }).ToList(),
            SubDatums = datums
        };
    }

    private static List<ReplayTrackFrame> MapTracks(BattleWorld world, IEnumerable<TrackEntry> tracks) =>
        tracks.Select(t => new ReplayTrackFrame
        {
            TargetId = t.TargetUnitId,
            TargetCallsign = t.IsFalseGhost ? "GHOST" : (world.GetUnit(t.TargetUnitId)?.Callsign ?? string.Empty),
            Level = (int)t.Level,
            X = System.Math.Round(t.EstimatedPos.X, 0),
            Y = System.Math.Round(t.EstimatedPos.Y, 0),
            Domain = t.Domain.ToString().ToLowerInvariant(),
            UncertaintyM = System.Math.Round(t.UncertaintyM, 0),
            IsClassified = t.IsClassified,
            IsFalseGhost = t.IsFalseGhost,
            IsSubLaunchDatum = t.IsSubLaunchDatum,
            IsDeadReckoned = t.IsDeadReckoned,
            HasActiveEmitter = t.HasActiveEmitter
        }).ToList();
}
