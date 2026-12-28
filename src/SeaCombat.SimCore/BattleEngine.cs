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
                DurationS = System.Math.Round(world.TimeS, 1),
                ObjectiveX = scenario.ObjectiveZone?.X ?? scenario.WidthM * 0.5,
                ObjectiveY = scenario.ObjectiveZone?.Y ?? scenario.HeightM * 0.5,
                ObjectiveRadiusM = scenario.ObjectiveZone?.RadiusM ?? 25000.0,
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
            var aIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamA && u.Spec.Domain != Domain.Air && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            var bIn = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamB && u.Spec.Domain != Domain.Air && Vec2.Distance(u.Pos, center) <= oz.RadiusM);
            if (aIn && !bIn) world.ObjectiveScoreA += oz.PointsPerS * world.Dt;
            else if (bIn && !aIn) world.ObjectiveScoreB += oz.PointsPerS * world.Dt;
        }

        // Prune dead munitions periodically to keep lists lean during Monte Carlo
        if (world.TickCount % 20 == 0)
            world.Munitions.RemoveAll(m => !m.IsActive);
    }

    private static bool CheckVictory(BattleWorld world)
    {
        // Only require neutralizing combatant Surface/Subsurface units (don't drag out chasing a lone ISR UAV!)
        var aAlive = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamA && u.Spec.Domain is Domain.Surface or Domain.Subsurface);
        var bAlive = world.Units.Any(u => u.IsOperational && u.Team == TeamId.TeamB && u.Spec.Domain is Domain.Surface or Domain.Subsurface);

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

        var sanity = new AiSanityReport
        {
            WastedExpensiveSamVsDronePct = world.TotalSamShots > 0 ? System.Math.Round(100.0 * world.TotalExpensiveSamVsCheapDrone / world.TotalSamShots, 2) : 0.0,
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
            Units = unitReports,
            WeaponsTeamA = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamA|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            WeaponsTeamB = world.WeaponStatsByTeamAndId.Where(kv => kv.Key.StartsWith("TeamB|")).Select(kv => kv.Value).OrderBy(w => w.Type).ThenBy(w => w.WeaponId).ToList(),
            AiSanity = sanity,
            IncidentsTriggered = new Dictionary<string, int>(world.IncidentCounts, StringComparer.OrdinalIgnoreCase)
        };
    }

    private static ReplaySnapshot CaptureSnapshot(BattleWorld world) => new()
    {
        TimeS = System.Math.Round(world.TimeS, 1),
        DuctingActive = world.TimeS < world.ActiveDuctingUntilS,
        SquallActive = world.TimeS < world.ActiveSquallUntilS,
        CecBlackoutA = world.IsCecBlackout(TeamId.TeamA),
        CecBlackoutB = world.IsCecBlackout(TeamId.TeamB),
        Units = world.Units.Select(u => new ReplayUnitFrame
        {
            Id = u.Id,
            Callsign = u.Callsign,
            Team = (int)u.Team,
            Domain = u.Spec.Domain.ToString().ToLowerInvariant(),
            X = System.Math.Round(u.Pos.X, 0),
            Y = System.Math.Round(u.Pos.Y, 0),
            Z = System.Math.Round(u.Z, 0),
            Heading = System.Math.Round(u.HeadingRad, 3),
            HullPct = System.Math.Round(100.0 * u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0), 1),
            MissionKilled = u.IsMissionKilled,
            Sunk = u.IsSunk,
            RadarOn = u.RadarActive,
            RadarRangeM = System.Math.Round(u.MaxRadarRangeM, 0),
            Snorkel = u.IsSnorkeling,
            BatteryPct = System.Math.Round(u.BatteryPct, 0),
            AmmoLeft = u.RemainingTotalAmmo()
        }).ToList(),
        Munitions = world.Munitions.Where(m => m.IsActive).Select(m => new ReplayMunitionFrame
        {
            Id = m.Id,
            WeaponId = m.Spec.Id,
            Type = m.Spec.Type.ToString().ToLowerInvariant(),
            Team = (int)m.Team,
            X = System.Math.Round(m.Pos.X, 0),
            Y = System.Math.Round(m.Pos.Y, 0),
            Z = System.Math.Round(m.Z, 0)
        }).ToList(),
        TracksA = world.Tracks[0].UnitTracks.Values.Select(t => new ReplayTrackFrame
        {
            TargetId = t.TargetUnitId,
            Level = (int)t.Level,
            X = System.Math.Round(t.EstimatedPos.X, 0),
            Y = System.Math.Round(t.EstimatedPos.Y, 0),
            Domain = t.Domain.ToString().ToLowerInvariant(),
            UncertaintyM = System.Math.Round(t.UncertaintyM, 0)
        }).ToList(),
        TracksB = world.Tracks[1].UnitTracks.Values.Select(t => new ReplayTrackFrame
        {
            TargetId = t.TargetUnitId,
            Level = (int)t.Level,
            X = System.Math.Round(t.EstimatedPos.X, 0),
            Y = System.Math.Round(t.EstimatedPos.Y, 0),
            Domain = t.Domain.ToString().ToLowerInvariant(),
            UncertaintyM = System.Math.Round(t.UncertaintyM, 0)
        }).ToList()
    };
}
