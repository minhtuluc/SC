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

        while (world.TimeS < scenario.MaxMatchDurationS)
        {
            world.TickCount++;

            // 10-stage deterministic tick loop (with dynamic environmental & operational incidents)
            IncidentSystem.Update(world);
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            UpdateObjectivesAndCleanup(world);

            if (recordReplay && world.TimeS >= nextSnapshotS)
            {
                snapshots!.Add(CaptureSnapshot(world));
                nextSnapshotS += replayIntervalS;
            }

            if (CheckVictory(world))
                break;

            world.TimeS += world.Dt;
        }

        if (world.Winner == BattleWinner.None)
            ResolveTimeout(world);

        if (recordReplay)
            snapshots!.Add(CaptureSnapshot(world));

        var report = BuildReport(world);
        ReplayDocument? replay = null;
        if (recordReplay)
        {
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
            var hasSurface = world.Units.Any(u => u.IsOperational && !u.IsCoastalTel && u.Spec.Domain == Domain.Surface);
            var aIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamA && !u.IsCoastalTel
                && (hasSurface ? u.Spec.Domain == Domain.Surface : u.Spec.Domain != Domain.Air)
                && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            var bIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamB && !u.IsCoastalTel
                && (hasSurface ? u.Spec.Domain == Domain.Surface : u.Spec.Domain != Domain.Air)
                && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            if (aIn && !bIn) world.ObjectiveScoreA += oz.PointsPerS * world.Dt;
            else if (bIn && !aIn) world.ObjectiveScoreB += oz.PointsPerS * world.Dt;
        }

        // Prune dead munitions periodically to keep lists lean during Monte Carlo
        if (world.TickCount % 20 == 0)
            world.PruneInactiveMunitions();
    }

    private static bool CheckVictory(BattleWorld world)
    {
        // Only require neutralizing combatant Surface/Subsurface units (don't drag out chasing a lone ISR UAV!)
        var aAlive = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamA && !u.IsCoastalTel && u.Spec.Domain is Domain.Surface or Domain.Subsurface);
        var bAlive = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamB && !u.IsCoastalTel && u.Spec.Domain is Domain.Surface or Domain.Subsurface);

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
                // Dual-winchester stalemate guard
                if (world.TimeS >= 3600.0)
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

        var scoreA = world.Units.Where(u => u.Team == TeamId.TeamB)
            .Sum(u => (u.IsSunk ? 1.0 : (u.IsMissionKilled ? mkWeight : (1.0 - u.HullHp / u.Spec.HullHp))) * u.Spec.HullHp)
            + world.ObjectiveScoreA - 0.10 * ammoBurnedA;
        var scoreB = world.Units.Where(u => u.Team == TeamId.TeamA)
            .Sum(u => (u.IsSunk ? 1.0 : (u.IsMissionKilled ? mkWeight : (1.0 - u.HullHp / u.Spec.HullHp))) * u.Spec.HullHp)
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
            Outcome = u.IsSunk ? "sunk" : (u.IsMissionKilled ? "mission_killed" : "survived"),
            HullPct = System.Math.Round(100.0 * u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0), 1),
            DamageDealt = System.Math.Round(u.DamageDealt, 1),
            Kills = u.Kills,
            MissionKillsInflicted = u.MissionKillsInflicted,
            ShotsFired = u.ShotsFired,
            InterceptsScored = u.InterceptsScored,
            AmmoCostBurned = System.Math.Round(u.AmmoCostBurned, 1),
            AmmoRemaining = u.RemainingTotalAmmo(),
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
            PostureTeamA = world.TacticalStates[0].Posture.ToString(),
            PostureTeamB = world.TacticalStates[1].Posture.ToString(),
            InitialPlaybookTeamA = world.TacticalStates[0].InitialPlaybook.ToString(),
            InitialPlaybookTeamB = world.TacticalStates[1].InitialPlaybook.ToString(),
            PlaybookTeamA = world.TacticalStates[0].ActivePlaybook.ToString(),
            PlaybookTeamB = world.TacticalStates[1].ActivePlaybook.ToString(),
            PlaybookSwitchesA = world.TacticalStates[0].SwitchCount,
            PlaybookSwitchesB = world.TacticalStates[1].SwitchCount,
            DrfmGhostShotsWasted = world.DrfmGhostShotsWasted,
            DrfmGhostDistractions = world.DrfmGhostDistractions,
            Units = unitReports,
            WeaponsTeamA = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamA|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            WeaponsTeamB = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamB|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            AiSanity = sanity,
            IncidentsTriggered = new Dictionary<string, int>(world.IncidentCounts, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static ReplaySnapshot CaptureSnapshot(BattleWorld world)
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
            Units = world.Units.Select(u => new ReplayUnitFrame
            {
                Id = u.Id,
                Callsign = u.Callsign,
                PlatformId = u.Spec.Id,
                RoleTags = u.Spec.RoleTags.ToList(),
                Team = (int)u.Team,
                Domain = u.Spec.Domain.ToString().ToLowerInvariant(),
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
                RadarRangeM = System.Math.Round(u.MaxRadarRangeM, 0),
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
