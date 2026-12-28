using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class AiSystem
{
    public static void Update(BattleWorld world)
    {
        UpdateTeam(world, TeamId.TeamA);
        UpdateTeam(world, TeamId.TeamB);
    }

    private static void UpdateTeam(BattleWorld world, TeamId team)
    {
        var doc = world.GetDoctrine(team);
        var table = world.Tracks[(int)team];
        var myUnits = world.Units.Where(u => u.IsOperational && u.Team == team).ToList();
        if (myUnits.Count == 0) return;

        var enemyTeam = team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
        var enemyTracks = table.UnitTracks.Values.ToList();
        var activeEnemyMunitions = world.Munitions
            .Where(m => m.IsActive && m.Team == enemyTeam && !m.IsInterceptor && !m.IsAntiAirUnitSam && table.DetectedMunitionIds.Contains(m.Id))
            .ToList();
        var enemySamsTargetingUs = world.Munitions
            .Where(m => m.IsActive && m.Team == enemyTeam && m.IsAntiAirUnitSam && table.DetectedMunitionIds.Contains(m.Id))
            .ToList();

        var objPos = world.Scenario.ObjectiveZone is { } oz
            ? new Vec2(oz.X, oz.Y)
            : new Vec2(world.Scenario.WidthM * 0.5, world.Scenario.HeightM * 0.5);

        var mySurface = myUnits.Where(u => u.Spec.Domain == Domain.Surface).ToList();
        var enemyHasHypersonicThreat = HasHypersonicThreat(world, enemyTeam);

        // Visible enemy surface tracks (available to at least one operational friendly surface/air unit)
        var surfaceEnemies = enemyTracks
            .Where(t => t.Domain == Domain.Surface && !t.IsMissionKilledObserved && t.Level >= TrackLevel.Coarse
                        && myUnits.Any(f => f.Spec.Domain != Domain.Subsurface && SensorSystem.GetEffectiveTrackLevel(world, f, t) >= TrackLevel.Coarse))
            .ToList();
        if (surfaceEnemies.Count > 0)
            table.LastSurfaceEnemySeenS = world.TimeS;

        var enemyDdgAlive = world.Units.Any(e => e.IsOperational && e.Team == enemyTeam && e.Spec.Domain == Domain.Surface
            && (e.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || e.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase)));

        // Update Tier 1 Fleet Coordinated Time-on-Target Salvo Plan (mixed-weapon orders)
        UpdateFleetSalvoPlan(world, doc, table, myUnits, surfaceEnemies, enemyHasHypersonicThreat, enemyDdgAlive);

        var fleetGoal = surfaceEnemies.Count > 0
            ? RankSurfaceTargets(world, mySurface.Count > 0 ? mySurface[0].Pos : objPos, surfaceEnemies)[0].EstimatedPos
            : objPos;

        var hasActiveAirScout = myUnits.Any(u => u.Spec.Domain == Domain.Air && u.MaxRadarRangeM > 0 && u.RadarActive);
        var hasIsrUav = myUnits.Any(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("isr", StringComparer.OrdinalIgnoreCase));
        var incomingSalvo = activeEnemyMunitions.Count > 0;
        var radarWakeRangeM = 180000.0 * (1.0 - 0.50 * doc.EmconAggressiveness);

        var flagshipDdg = mySurface
            .Where(s => s.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || s.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase))
            .OrderByDescending(s => s.Spec.DisplacementTons)
            .FirstOrDefault();

        var enemyAirInSamRange = mySurface.Any(s =>
            enemyTracks.Any(t => t.Domain == Domain.Air && SensorSystem.GetEffectiveTrackLevel(world, s, t) >= TrackLevel.Coarse
                                 && Vec2.Distance(s.Pos, t.EstimatedPos) <= GetMaxSamRange(world, s)));

        foreach (var u in myUnits)
        {
            if (u.Spec.Domain == Domain.Surface)
            {
                UpdateSurfaceUnitAi(
                    world, doc, table, u, myUnits, mySurface, flagshipDdg, enemyTracks, surfaceEnemies,
                    activeEnemyMunitions, fleetGoal, objPos, hasActiveAirScout, incomingSalvo,
                    radarWakeRangeM, enemyAirInSamRange, enemyHasHypersonicThreat, enemyDdgAlive);
            }
            else if (u.Spec.Domain == Domain.Subsurface)
            {
                UpdateSubmarineAi(world, doc, table, u, myUnits, enemyTracks, activeEnemyMunitions, objPos, enemyDdgAlive);
            }
            else if (u.Spec.Domain == Domain.Air)
            {
                UpdateAirUnitAi(world, doc, table, u, myUnits, enemyTracks, enemySamsTargetingUs, surfaceEnemies, objPos, hasIsrUav);
            }
        }
    }

    private static void UpdateSurfaceUnitAi(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<UnitState> myUnits,
        List<UnitState> mySurface,
        UnitState? flagshipDdg,
        List<TrackEntry> enemyTracks,
        List<TrackEntry> surfaceEnemies,
        List<MunitionState> activeEnemyMunitions,
        Vec2 fleetGoal,
        Vec2 objPos,
        bool hasActiveAirScout,
        bool incomingSalvo,
        double radarWakeRangeM,
        bool enemyAirInSamRange,
        bool enemyHasHypersonicThreat,
        bool enemyDdgAlive)
    {
        var isDdg = u.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || u.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase);
        var isFrigate = u.Spec.RoleTags.Contains("frigate", StringComparer.OrdinalIgnoreCase);
        var isCorvette = u.Spec.RoleTags.Contains("corvette", StringComparer.OrdinalIgnoreCase);
        var isUsv = u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase);
        var isAsw = u.Spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase);

        // 1. EMCON policy (wired to doc.EmconAggressiveness + Tier 1 CEC umbrella)
        if (u.EmconOffUntilS <= world.TimeS && u.RadarGlitchUntilS <= world.TimeS && u.MaxRadarRangeM > 0)
        {
            var closeToEnemy = surfaceEnemies.Any(t => Vec2.Distance(u.Pos, t.EstimatedPos) < radarWakeRangeM);
            var closeThreat = activeEnemyMunitions.Any(m => Vec2.Distance(u.Pos, m.Pos) < 75000.0 && (m.TargetUnitId == u.Id || Vec2.Distance(m.Pos, u.Pos) < 55000.0));
            var alliedTier1DdgEmitting = !isDdg && world.EffectiveCecTier(u) == 1
                                         && flagshipDdg is not null && flagshipDdg.RadarActive && world.EffectiveCecTier(flagshipDdg) == 1
                                         && Vec2.Distance(u.Pos, flagshipDdg.Pos) < 60000.0;

            bool wantRadar;
            if (isDdg)
                wantRadar = incomingSalvo || !hasActiveAirScout || closeToEnemy || enemyAirInSamRange || doc.EmconAggressiveness < 0.40;
            else if (alliedTier1DdgEmitting && !closeThreat)
                wantRadar = false;
            else
                wantRadar = incomingSalvo || !hasActiveAirScout || closeToEnemy || closeThreat || doc.EmconAggressiveness < 0.40;

            u.RadarActive = wantRadar;
        }

        // 2. Dynamic Towed Sonar toggle (wired to doc.AswCaution, 60s hysteresis)
        var hasTowed = u.Sensors.Any(s => s.Type == SensorType.TowedSonar);
        var bestAshmRange = GetBestRemainingAshmRange(world, u);
        var subTracks = enemyTracks.Where(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved).ToList();
        var nearSubOrDatum = subTracks.Any(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 110000.0)
                             || table.FlamingDatums.Any(d => Vec2.Distance(u.Pos, d.Pos) < 110000.0);
        var distToGoal = Vec2.Distance(u.Pos, fleetGoal);
        var needSprintToRange = surfaceEnemies.Count > 0 && bestAshmRange > 0 && distToGoal > bestAshmRange * 0.96;

        if (hasTowed && world.TimeS >= u.TowedTransitionUntilS)
        {
            var deployDist = 175000.0 * (0.65 + 0.45 * doc.AswCaution);
            var wantTowed = nearSubOrDatum || (isAsw && distToGoal < deployDist && !needSprintToRange);
            if (surfaceEnemies.Count == 0 && Vec2.Distance(u.Pos, objPos) > 80000.0 && !nearSubOrDatum)
                wantTowed = false;

            if (wantTowed != u.TowedSonarDeployed)
            {
                u.TowedSonarDeployed = wantTowed;
                u.TowedTransitionUntilS = world.TimeS + 60.0;
            }
        }

        // 3. Maneuvering & Formation (wired to doc.RiskTolerance, doc.SwarmPriority)
        var nearHeavyThreat = activeEnemyMunitions
            .Where(m => (m.Spec.IsHypersonic || m.Spec.IsBallistic || m.Spec.IsSubsurfaceWeapon)
                        && Vec2.Distance(u.Pos, m.Pos) < 55000.0)
            .OrderBy(m => Vec2.Distance(u.Pos, m.Pos))
            .FirstOrDefault();

        if (nearHeavyThreat is not null && !isUsv)
        {
            // Defensive beam maneuver at flank speed to induce plasma/track aim drift
            var perp = (nearHeavyThreat.Pos - u.Pos).AngleRad + System.Math.PI * 0.5;
            u.TargetHeadingRad = Kinematics.NormalizeAngle(perp);
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
        }
        else if (isUsv)
        {
            var toGoal = (fleetGoal - u.Pos).Normalized();
            var friendlySalvoInbound = world.Munitions.Any(m => m.IsActive && m.Team == u.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam);
            var side = (u.Id % 2 == 0) ? 1.0 : -1.0;

            if (surfaceEnemies.Count == 0)
            {
                u.TargetHeadingRad = (objPos - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else if (doc.SwarmPriority >= 0.6)
            {
                // High swarm_priority doctrine: surge immediately from t=0 along a slight flanking arc!
                var perp = new Vec2(-toGoal.Y, toGoal.X) * side;
                var flankOffset = distToGoal > 60000.0 ? 22000.0 : 0.0;
                var surgePt = fleetGoal + perp * flankOffset;
                u.TargetHeadingRad = (surgePt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else if (friendlySalvoInbound)
            {
                u.TargetHeadingRad = (fleetGoal - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else
            {
                var perp = new Vec2(-toGoal.Y, toGoal.X) * side;
                var stagePt = fleetGoal - toGoal * 145000.0 + perp * 55000.0;
                u.TargetHeadingRad = (stagePt - u.Pos).AngleRad;
                u.TargetSpeedMps = Vec2.Distance(u.Pos, stagePt) > 15000.0 ? u.Spec.CruiseSpeedMps : u.Spec.CruiseSpeedMps * 0.5;
            }
        }
        else if (surfaceEnemies.Count == 0)
        {
            // No enemy surface ships left: advance to capture objective and prosecute sub datums
            var moveTarget = objPos;
            var nearDatum = table.FlamingDatums.OrderByDescending(d => d.TimeS).FirstOrDefault();
            if (isAsw && nearDatum is not null && Vec2.Distance(u.Pos, nearDatum.Pos) < 90000.0)
                moveTarget = nearDatum.Pos;

            u.TargetHeadingRad = (moveTarget - u.Pos).AngleRad;
            u.TargetSpeedMps = Vec2.Distance(u.Pos, moveTarget) > 12000.0
                ? (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps)
                : u.Spec.CruiseSpeedMps * 0.5;
        }
        else if (isFrigate && flagshipDdg is not null && flagshipDdg.Id != u.Id)
        {
            var ddgWinchester = GetBestRemainingAshmRange(world, flagshipDdg) <= 0;
            var isHealthy = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0) > 0.70;
            if (ddgWinchester && isHealthy && bestAshmRange > 0 && distToGoal > bestAshmRange * 0.92)
            {
                // Healthy frigate with AShMs detaches to close into firing range if flagship DDG is winchester
                u.TargetHeadingRad = (fleetGoal - u.Pos).AngleRad;
                u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.MaxSpeedMps;
            }
            else
            {
                // Escort screen 14-22 km forward-flank inside DDG Area Air Defense umbrella
                var toEnemy = (fleetGoal - flagshipDdg.Pos).Normalized();
                var side = (u.Id % 2 == 0) ? 1.0 : -1.0;
                var perp = new Vec2(-toEnemy.Y, toEnemy.X) * side;
                var screenPt = flagshipDdg.Pos + toEnemy * 14000.0 + perp * 16000.0;

                var enemyDistFromDdg = Vec2.Distance(flagshipDdg.Pos, fleetGoal);
                if (bestAshmRange > 0 && enemyDistFromDdg > bestAshmRange && enemyDistFromDdg < 220000.0)
                {
                    // Push slightly forward to bring NSM/deck AShM into range
                    screenPt = flagshipDdg.Pos + toEnemy * System.Math.Min(enemyDistFromDdg - bestAshmRange + 5000.0, 28000.0) + perp * 12000.0;
                }

                var dScreen = Vec2.Distance(u.Pos, screenPt);
                u.TargetHeadingRad = dScreen > 3500.0 ? (screenPt - u.Pos).AngleRad : flagshipDdg.HeadingRad;
                u.TargetSpeedMps = dScreen > 6000.0 ? u.Spec.MaxSpeedMps : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps);
            }
        }
        else if (isCorvette)
        {
            var anchorShip = mySurface.Where(s => s.Id != u.Id && (s.Spec.RoleTags.Contains("ddg") || s.Spec.RoleTags.Contains("frigate"))).FirstOrDefault();
            if (bestAshmRange <= 0)
            {
                // Winchester: withdraw behind escort umbrella
                var retreatDir = (u.Pos - fleetGoal).Normalized();
                u.TargetHeadingRad = (u.Pos + retreatDir * 50000.0 - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            else if (anchorShip is not null)
            {
                var toEnemy = (fleetGoal - anchorShip.Pos).Normalized();
                var side = (u.Id % 2 == 0) ? 1.0 : -1.0;
                var perp = new Vec2(-toEnemy.Y, toEnemy.X) * side;
                var screenPt = anchorShip.Pos + toEnemy * 10000.0 + perp * 26000.0;
                var dScreen = Vec2.Distance(u.Pos, screenPt);
                u.TargetHeadingRad = dScreen > 4000.0 ? (screenPt - u.Pos).AngleRad : anchorShip.HeadingRad;
                u.TargetSpeedMps = dScreen > 8000.0 ? u.Spec.MaxSpeedMps : u.Spec.CruiseSpeedMps;
            }
            else
            {
                u.TargetHeadingRad = (fleetGoal - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
        }
        else if (mySurface.All(s => GetBestRemainingAshmRange(world, s) <= 0)
                 && !enemyTracks.Any(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved && Vec2.Distance(u.Pos, t.EstimatedPos) < 45000.0))
        {
            // Fleet-wide winchester tactical withdrawal instead of loitering under enemy fire
            var retreatDir = (u.Pos - fleetGoal).Normalized();
            if (retreatDir.LengthSquared < 0.01) retreatDir = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
            u.TargetHeadingRad = retreatDir.AngleRad;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
        }
        else
        {
            // IAMD DDG / Flagship positioning (wired to doc.RiskTolerance)
            var refRange = bestAshmRange > 0 ? bestAshmRange : 160000.0;
            var desiredStandoff = System.Math.Min(refRange * (0.90 - 0.18 * doc.RiskTolerance), 175000.0);

            if (bestAshmRange <= 0 && (u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0)) < 0.55 && doc.RiskTolerance < 0.70)
            {
                // Winchester and damaged: open distance while keeping allies under SAM umbrella
                u.TargetHeadingRad = (u.Pos - fleetGoal).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else if (distToGoal > desiredStandoff)
            {
                u.TargetHeadingRad = (fleetGoal - u.Pos).AngleRad;
                u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.MaxSpeedMps;
            }
            else if (distToGoal < desiredStandoff * 0.78)
            {
                u.TargetHeadingRad = Kinematics.NormalizeAngle((fleetGoal - u.Pos).AngleRad + System.Math.PI * 0.48);
                u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps;
            }
            else
            {
                u.TargetHeadingRad = Kinematics.NormalizeAngle((fleetGoal - u.Pos).AngleRad + System.Math.PI * 0.42);
                u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps;
            }
        }

        // 3b. Gentle friendly formation separation (avoid ships stacking within 3.5 km)
        if (!isUsv && nearHeavyThreat is null)
        {
            var sep = Vec2.Zero;
            foreach (var ally in mySurface)
            {
                if (ally.Id == u.Id || ally.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)) continue;
                var dAlly = Vec2.Distance(u.Pos, ally.Pos);
                if (dAlly > 1.0 && dAlly < 3500.0)
                    sep += (u.Pos - ally.Pos).Normalized() * ((3500.0 - dAlly) / 3500.0);
            }
            if (sep.LengthSquared > 0.001)
            {
                var desired = Vec2.FromAngle(u.TargetHeadingRad) + sep * 0.85;
                u.TargetHeadingRad = desired.AngleRad;
            }
        }

        // 4. Active sonar ping only if ASW unit and enemy sub bearing/track exists without FC lock
        u.ActiveSonarOn = isAsw && subTracks.Any(t => t.Level < TrackLevel.FireControl && Vec2.Distance(u.Pos, t.EstimatedPos) < 28000.0);

        // 5. Offensive fire (ASW + ToT Coordinated Surface Salvos)
        TrySurfaceOffensiveFire(world, doc, table, u, enemyTracks, enemyHasHypersonicThreat, enemyDdgAlive);

        // 6. Layered Defensive TEWA vs incoming hostile munitions
        TryDefensiveTewa(world, doc, table, u, activeEnemyMunitions, enemyHasHypersonicThreat);

        // 7. Counter-Air Engagement vs enemy ISR UAVs / helicopters (Shoot-Look-Shoot)
        TryCounterAirEngagement(world, doc, table, u, enemyTracks, enemyHasHypersonicThreat);
    }

    private static void UpdateFleetSalvoPlan(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        List<UnitState> myUnits,
        List<TrackEntry> surfaceEnemies,
        bool enemyHasHypersonicThreat,
        bool enemyDdgAlive)
    {
        var plan = table.ActiveSalvoPlan;
        if (plan is not null)
        {
            var liveTgt = surfaceEnemies.FirstOrDefault(t => t.TargetUnitId == plan.TargetUnitId);
            if (liveTgt is not null)
            {
                plan.LastKnownTargetPos = liveTgt.EstimatedPos;
                plan.LastKnownTargetVel = liveTgt.EstimatedVel;
                plan.LastKnownTargetZ = liveTgt.EstimatedZ;
                plan.LastTargetSeenS = world.TimeS;
            }

            var realPlanTgt = world.GetUnit(plan.TargetUnitId);
            var graceWindowS = System.Math.Max(90.0, doc.SatRevisitS + 15.0);
            var withinGrace = world.TimeS - plan.LastTargetSeenS <= graceWindowS;
            var bdaDead = realPlanTgt is null || ((realPlanTgt.IsSunk || realPlanTgt.IsMissionKilled) && world.TimeS >= realPlanTgt.MissionKillConfirmedAtS);
            var stillValid = !bdaDead
                             && (liveTgt is null || !liveTgt.IsMissionKilledObserved)
                             && (liveTgt is not null || withinGrace);
            var allDispatched = plan.Orders.Count == 0 || plan.Orders.All(o => o.Dispatched);
            var lastLaunchAt = plan.Orders.Count > 0 ? plan.Orders.Max(o => o.LaunchAtS) : plan.CreatedAtS;
            var expired = (allDispatched && (world.TimeS > plan.PlannedImpactTimeS + 15.0 || world.TimeS > lastLaunchAt + 60.0))
                          || world.TimeS > plan.PlannedImpactTimeS + 45.0;
            if (!stillValid || expired || plan.Orders.Count == 0)
                plan = null;
        }

        if (plan is null && surfaceEnemies.Count > 0)
        {
            var anchor = myUnits.Where(u => u.Spec.Domain == Domain.Surface).Select(u => u.Pos).DefaultIfEmpty(myUnits[0].Pos).ToList();
            var center = new Vec2(anchor.Average(p => p.X), anchor.Average(p => p.Y));
            var ranked = RankSurfaceTargets(world, center, surfaceEnemies);
            var tgt = ranked[0];

            // Command OODA / target-classification delay in live battles (skipped at TickCount==0 for direct unit tests)
            if (world.TickCount > 0)
            {
                var bestCec = myUnits.Where(u => u.Spec.Domain == Domain.Surface)
                    .Select(world.EffectiveCecTier)
                    .DefaultIfEmpty(2)
                    .Min();
                var oodaDelayS = bestCec == 1 ? 18.0 : (bestCec == 2 ? 28.0 : 40.0);
                if (world.TimeS - tgt.FirstDetectedS < oodaDelayS)
                {
                    table.ActiveSalvoPlan = null;
                    return;
                }
            }

            var realTgt = world.GetUnit(tgt.TargetUnitId);
            var disp = realTgt?.Spec.DisplacementTons ?? 1000.0;
            var isDdg = realTgt is not null && (realTgt.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || realTgt.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase));
            var isUsv = realTgt is not null && realTgt.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase);

            var distFromCenter = Vec2.Distance(center, tgt.EstimatedPos);
            if (isUsv && distFromCenter > 35000.0 && myUnits.All(u => !u.Spec.RoleTags.Contains("usv") || Vec2.Distance(u.Pos, tgt.EstimatedPos) > 25000.0))
                return;

            int salvoTarget;
            if (isDdg || disp >= 7000.0) salvoTarget = doc.SalvoSizeTarget;
            else if (disp >= 3000.0) salvoTarget = System.Math.Max(4, (int)System.Math.Round(doc.SalvoSizeTarget * 0.65));
            else if (disp >= 500.0) salvoTarget = System.Math.Max(2, (int)System.Math.Round(doc.SalvoSizeTarget * 0.35));
            else salvoTarget = 2;

            // Gather all eligible (Unit, Mount, Weapon, Usable, EstTof, Priority, CapPerShip)
            var candidates = new List<(UnitState Unit, MountRuntimeState Mount, WeaponSpec Spec, int Usable, double EstTof, int Priority, int CapPerShip)>();
            foreach (var f in myUnits)
            {
                if (f.Spec.Domain == Domain.Air || f.WeaponsHealthRatio <= 0.05) continue;
                if (f.Spec.Domain == Domain.Subsurface && f.Z < -55.0) continue;

                var effLvl = SensorSystem.GetEffectiveTrackLevel(world, f, tgt);
                if (effLvl < TrackLevel.Coarse) continue;

                var dist = Vec2.Distance(f.Pos, tgt.EstimatedPos);
                var fCec = world.EffectiveCecTier(f);

                foreach (var mount in f.Mounts)
                {
                    if (f.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;
                    foreach (var (wid, count) in mount.Ammo)
                    {
                        if (count <= 0) continue;
                        var w = world.Db.Weapons[wid];
                        if (!w.TargetDomains.Contains(Domain.Surface)) continue;
                        if (w.Type is not (WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile or WeaponType.Sam)) continue;
                        if (dist < w.MinRangeM || dist > w.MaxRangeM) continue;

                        // Tier 3 ships may fire self-homing AShMs (ARH/IIR/Dual) on Coarse external tracks!
                        var isSelfHoming = w.SeekerType is SeekerType.Arh or SeekerType.Iir or SeekerType.Dual;
                        if (fCec == 3 && !isSelfHoming && effLvl < TrackLevel.FireControl && dist > 90000.0)
                            continue;

                        if (isUsv && w.Type is WeaponType.Ashm or WeaponType.Sam && dist > 35000.0) continue;
                        if (isUsv && f.Spec.Domain == Domain.Subsurface) continue;

                        var initCount = f.InitialWeaponCount(wid);
                        int reserve = 0;
                        if (w.Type == WeaponType.Sam)
                        {
                            if (isUsv) continue;
                            reserve = enemyHasHypersonicThreat
                                ? System.Math.Max(10, (int)System.Math.Ceiling(initCount * System.Math.Max(0.45, doc.AmmoConservationRatio * 2.0)))
                                : System.Math.Max(6, (int)System.Math.Ceiling(initCount * doc.AmmoConservationRatio));
                        }
                        else if (!isDdg && enemyDdgAlive && (w.IsHypersonic || w.MaxRangeM >= 350000.0))
                        {
                            reserve = (int)System.Math.Ceiling(initCount * doc.AmmoConservationRatio);
                        }

                        var usable = count - reserve;
                        if (usable <= 0) continue;

                        int prio;
                        int capPerShip;
                        if (w.IsHypersonic) { prio = 1; capPerShip = 4; }
                        else if (w.Type == WeaponType.Ashm && w.RcsM2 <= 0.05) { prio = 2; capPerShip = 4; }
                        else if (w.Type is WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile) { prio = 3; capPerShip = 4; }
                        else { prio = 4; capPerShip = 4; }

                        var estTof = EstimateWeaponTofS(w, dist);
                        candidates.Add((f, mount, w, usable, estTof, prio, capPerShip));
                    }
                }
            }

            if (candidates.Count > 0)
            {
                var remaining = salvoTarget;
                var allocatedOrders = new List<(SalvoOrder Order, WeaponSpec Spec, double EstTof)>();
                var allocatedByKey = new Dictionary<(int, string, string), int>();

                // Cap total hypersonics to ~60% of salvo so waves MIX hypersonic + cruise missiles for true saturation!
                var hypRemaining = System.Math.Max(4, (int)System.Math.Ceiling(salvoTarget * 0.60));
                var ashmAllocated = 0;

                // Pass 1: priority-ordered capped allocation across distinct weapon types & ships
                var pass1 = candidates
                    .OrderBy(c => c.Priority)
                    .ThenByDescending(c => c.Spec.MaxPhaseSpeedMps)
                    .ThenBy(c => c.EstTof)
                    .ToList();

                foreach (var c in pass1)
                {
                    if (remaining <= 0) break;
                    if (c.Priority == 1 && hypRemaining <= 0) continue;

                    // Dual-role SAM (e.g. RIM-174) anti-surface discipline:
                    // don't trickle solo SAMs at a fresh DDG while enemy hypersonics live!
                    if (c.Priority == 4 && enemyHasHypersonicThreat)
                    {
                        var tgtDamaged = realTgt is not null && (realTgt.HullHp / System.Math.Max(realTgt.Spec.HullHp, 1.0)) < 0.70;
                        if (!tgtDamaged && ashmAllocated < 4) continue;
                    }

                    var take = System.Math.Min(remaining, System.Math.Min(c.Usable, c.CapPerShip));
                    if (c.Priority == 1) take = System.Math.Min(take, hypRemaining);
                    if (take <= 0) continue;

                    allocatedByKey[(c.Unit.Id, c.Mount.MountId, c.Spec.Id)] = take;
                    remaining -= take;
                    if (c.Priority == 1) hypRemaining -= take;
                    if (c.Priority <= 3) ashmAllocated += take;
                }

                // Pass 2: top up remaining budget from non-hypersonic / leftover AShM capacity
                if (remaining > 0)
                {
                    foreach (var c in pass1.Where(x => x.Priority <= 3))
                    {
                        if (remaining <= 0) break;
                        var key = (c.Unit.Id, c.Mount.MountId, c.Spec.Id);
                        var already = allocatedByKey.GetValueOrDefault(key);
                        var extraAvail = c.Usable - already;
                        if (extraAvail <= 0) continue;
                        var take = System.Math.Min(remaining, extraAvail);
                        allocatedByKey[key] = already + take;
                        remaining -= take;
                    }
                }

                foreach (var kv in allocatedByKey)
                {
                    var match = candidates.First(c => c.Unit.Id == kv.Key.Item1 && c.Mount.MountId == kv.Key.Item2 && c.Spec.Id == kv.Key.Item3);
                    allocatedOrders.Add((
                        new SalvoOrder
                        {
                            UnitId = kv.Key.Item1,
                            MountId = kv.Key.Item2,
                            WeaponId = kv.Key.Item3,
                            Count = kv.Value
                        },
                        match.Spec,
                        match.EstTof));
                }

                if (allocatedOrders.Count > 0)
                {
                    var maxTof = allocatedOrders.Max(x => x.EstTof);
                    var plannedImpact = world.TimeS + maxTof;
                    plan = new FleetSalvoPlan
                    {
                        TargetUnitId = tgt.TargetUnitId,
                        PlannedImpactTimeS = plannedImpact,
                        CreatedAtS = world.TimeS,
                        RemainingBudget = remaining,
                        LastKnownTargetPos = tgt.EstimatedPos,
                        LastKnownTargetVel = tgt.EstimatedVel,
                        LastKnownTargetZ = tgt.EstimatedZ,
                        LastTargetSeenS = world.TimeS
                    };

                    foreach (var (order, spec, estTof) in allocatedOrders)
                    {
                        var lead = order.Count * spec.LaunchCadenceS * 0.5;
                        order.LaunchAtS = System.Math.Max(world.TimeS, plannedImpact - estTof - lead);
                        plan.Orders.Add(order);
                    }
                }
            }
        }

        table.ActiveSalvoPlan = plan;
    }

    private static List<TrackEntry> RankSurfaceTargets(BattleWorld world, Vec2 refPos, List<TrackEntry> surfaceEnemies) =>
        surfaceEnemies
            .OrderByDescending(t =>
            {
                var real = world.GetUnit(t.TargetUnitId);
                var disp = real?.Spec.DisplacementTons ?? 1000.0;
                var isUsv = real?.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ?? false;
                var isDdg = real is not null && (real.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || real.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase));
                var distKm = System.Math.Max(Vec2.Distance(refPos, t.EstimatedPos) / 1000.0, 20.0);
                if (isUsv && distKm > 35.0)
                    return disp / (distKm * 25.0);
                var roleMult = isDdg ? 1.5 : 1.0;
                return (disp * roleMult) / distKm;
            })
            .ToList();

    private static double EstimateWeaponTofS(WeaponSpec w, double distM)
    {
        if (w.Phases.Count >= 2)
        {
            var cruise = w.Phases[0];
            var term = w.Phases[1];
            var termRange = System.Math.Min(distM, term.TriggerRangeM);
            var cruiseRange = System.Math.Max(0.0, distM - termRange);
            return cruiseRange / System.Math.Max(cruise.SpeedMps, 20.0)
                   + termRange / System.Math.Max(term.SpeedMps, 20.0);
        }
        return distM / System.Math.Max(w.AverageSpeedMps, 20.0);
    }

    private static void UpdateSubmarineAi(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<UnitState> myUnits,
        List<TrackEntry> enemyTracks,
        List<MunitionState> enemyMunitions,
        Vec2 objPos,
        bool enemyDdgAlive)
    {
        // 1. Evasion if incoming torpedo detected
        var nearTorp = enemyMunitions
            .Where(m => m.Spec.IsSubsurfaceWeapon && Vec2.Distance(u.Pos, m.Pos) < 12000.0)
            .OrderBy(m => Vec2.Distance(u.Pos, m.Pos))
            .FirstOrDefault();

        if (nearTorp is not null)
        {
            if (u.AcousticDecoyAmmo > 0 && u.DecoyCooldownS <= 0)
            {
                u.AcousticDecoyAmmo--;
                u.DecoyCooldownS = u.Spec.DecoysEw.CooldownS;
                u.AcousticDecoyBuffUntilS = world.TimeS + 30.0;
                world.LogEvent("soft_kill", u.Team, $"{u.Callsign} deployed acoustic decoy vs {nearTorp.Spec.Id}");
            }
            u.TargetHeadingRad = (u.Pos - nearTorp.Pos).AngleRad;
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            u.TargetZ = System.Math.Max(-(world.Scenario.WaterDepthM - 25.0), -250.0);
            u.EvadeUntilS = world.TimeS + 25.0;
            return;
        }

        var isNuclear = u.Spec.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear;
        var hasMissileAmmo = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && !world.Db.Weapons[kv.Key].IsSubsurfaceWeapon));

        // 2. Post-launch clearing maneuver (dive deep & move perpendicular to avoid ASW counter-attack on flaming datum)
        if (!u.IsSnorkeling && world.TimeS < u.SubLaunchClearUntilS)
        {
            u.TargetZ = System.Math.Max(-(world.Scenario.WaterDepthM - 30.0), -155.0);
            u.TargetHeadingRad = u.SubLaunchClearHeadingRad;
            u.TargetSpeedMps = isNuclear ? 5.5 : 3.2;
            return;
        }

        // Check nearby enemy ASW/sub threat (real proximity via known tracks)
        var enemyAswNear = enemyTracks.Any(t =>
            (t.Domain == Domain.Subsurface || t.Domain == Domain.Air || t.Domain == Domain.Surface)
            && !t.IsMissionKilledObserved
            && Vec2.Distance(u.Pos, t.EstimatedPos) < 25000.0);

        // Visible targets via submarine's own sensor or synced comms
        var targets = enemyTracks
            .Where(t => !t.IsMissionKilledObserved && t.Domain is Domain.Surface or Domain.Subsurface)
            .Where(t => SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .OrderByDescending(t =>
            {
                var real = world.GetUnit(t.TargetUnitId);
                var isUsv = real?.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ?? false;
                var disp = real?.Spec.DisplacementTons ?? 1000.0;
                var distKm = System.Math.Max(Vec2.Distance(u.Pos, t.EstimatedPos) / 1000.0, 15.0);
                if (isUsv) return disp / (distKm * 30.0);
                return (t.Domain == Domain.Subsurface ? 3500.0 : disp) / distKm;
            })
            .ToList();

        // Check if we have a missile-worthy surface track (either synced or table-level during salvo plan)
        var anyNonUsvSurfaceTrack = enemyTracks.FirstOrDefault(t =>
            t.Domain == Domain.Surface && !t.IsMissionKilledObserved && t.Level >= TrackLevel.Coarse
            && !(world.GetUnit(t.TargetUnitId)?.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ?? false));

        // 3. Periodic comms peek (ONLY for missile-armed subs when safe)
        var wantCommsPeek = false;
        if (!u.IsSnorkeling && world.TimeS >= u.EvadeUntilS && hasMissileAmmo && !enemyAswNear)
        {
            if (world.TimeS < u.CommsPeekUntilS)
            {
                wantCommsPeek = true;
            }
            else if (world.TimeS >= u.NextCommsPeekS || (table.ActiveSalvoPlan is not null && world.TimeS - u.LastCommsSyncS > 90.0))
            {
                wantCommsPeek = true;
                if (u.Z >= -45.0)
                {
                    u.CommsPeekUntilS = world.TimeS + 12.0;
                    u.NextCommsPeekS = world.TimeS + 240.0;
                }
            }
        }

        // Rise to launch depth only when: (a) an authorized salvo order fires within 45s,
        // (b) pending queued missiles are still clearing the tubes/VLS, or
        // (c) no active plan covers a visible in-range target and a missile mount is nearly ready (<=45s)
        var hasPendingMissileLaunch = u.PendingLaunches.Any(pl => !pl.IsInterceptor && !pl.Weapon.IsSubsurfaceWeapon);
        var cycleReady = world.TimeS >= u.NextSubMissileCycleS;
        var hasSoonSalvoOrder = table.ActiveSalvoPlan?.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id && o.LaunchAtS - world.TimeS <= 45.0) ?? false;
        var wantMissileLaunchDepth = (hasPendingMissileLaunch || (cycleReady && hasSoonSalvoOrder && !enemyAswNear)) && !u.IsSnorkeling && world.TimeS >= u.EvadeUntilS;
        if (!wantMissileLaunchDepth && cycleReady && !u.IsSnorkeling && world.TimeS >= u.EvadeUntilS && hasMissileAmmo && anyNonUsvSurfaceTrack is not null)
        {
            var hasLaterSalvoOrder = table.ActiveSalvoPlan?.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id) ?? false;
            if (!hasLaterSalvoOrder)
            {
                var d = Vec2.Distance(u.Pos, anyNonUsvSurfaceTrack.EstimatedPos);
                var inRangeAndReady = u.Mounts.Any(m => m.CooldownS <= 0 && m.Ammo.Any(kv =>
                    kv.Value > 0 && !world.Db.Weapons[kv.Key].IsSubsurfaceWeapon
                    && d >= world.Db.Weapons[kv.Key].MinRangeM && d <= world.Db.Weapons[kv.Key].MaxRangeM));
                if (inRangeAndReady && SensorSystem.GetEffectiveTrackLevel(world, u, anyNonUsvSurfaceTrack) >= TrackLevel.Coarse && !enemyAswNear)
                    wantMissileLaunchDepth = true;
            }
        }

        // 4. Depth & Tactical Transit / Ambush Speed (keeps UndetectedSubHighSpeedPct == 0.0%!)
        if (!u.IsSnorkeling && world.TimeS >= u.EvadeUntilS)
        {
            u.TargetZ = (wantCommsPeek || wantMissileLaunchDepth)
                ? -35.0
                : System.Math.Max(-(world.Scenario.WaterDepthM - 30.0), -150.0);

            var ambushGoal = targets.Count > 0
                ? targets[0].EstimatedPos
                : objPos + (objPos - u.Pos).Normalized() * 25000.0;
            var distToAmbush = Vec2.Distance(u.Pos, ambushGoal);
            u.TargetHeadingRad = (ambushGoal - u.Pos).AngleRad;

            if (wantCommsPeek || wantMissileLaunchDepth)
            {
                u.TargetSpeedMps = System.Math.Min(u.Spec.CruiseSpeedMps, 2.6);
            }
            else if (distToAmbush > 45000.0 && !u.EverDetected && !enemyAswNear)
            {
                if (isNuclear)
                {
                    // Sprint-and-drift cycle (6.2 m/s ≈ 12 kt < deep cavitation, then drift at 2.8 m/s)
                    var cycle = ((int)(world.TimeS / 90.0)) % 3;
                    u.TargetSpeedMps = cycle != 2 ? 6.2 : 2.8;
                }
                else
                {
                    // SSK transit 3.85 m/s (~7.5 kt, well below 11 kt cavitation & 15 kt sanity cap) if battery > 45%
                    u.TargetSpeedMps = u.BatteryPct > 45.0 ? 3.85 : u.Spec.CruiseSpeedMps;
                }
            }
            else
            {
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps; // Quiet ambush speed (~5-6 kt)
            }
        }

        if (targets.Count == 0) return;

        // 5. Firing: dispatch ready FleetSalvoPlan orders first (subs must be z >= -55m; allow dead-reckoning within grace!)
        var plan = table.ActiveSalvoPlan;
        if (plan is not null && u.Z >= -55.0)
        {
            var planTgt = enemyTracks.FirstOrDefault(t => t.TargetUnitId == plan.TargetUnitId && !t.IsMissionKilledObserved);
            DispatchReadySalvoOrders(world, plan, u, planTgt);
        }

        // Torpedoes from ANY depth; fallback opportunistic AShMs if not covered by active plan
        foreach (var tgt in targets)
        {
            var realTgt = world.GetUnit(tgt.TargetUnitId);
            var isUsv = realTgt?.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ?? false;
            var dist = Vec2.Distance(u.Pos, tgt.EstimatedPos);

            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;

                foreach (var (wid, count) in mount.Ammo)
                {
                    if (count <= 0) continue;
                    var w = world.Db.Weapons[wid];
                    if (!w.TargetDomains.Contains(tgt.Domain)) continue;
                    if (dist < w.MinRangeM || dist > w.MaxRangeM) continue;

                    if (w.Type == WeaponType.Torpedo)
                    {
                        if (tgt.Level < TrackLevel.Coarse || isUsv) continue;
                        if (w.SeekerType == SeekerType.Supercavitating && dist > 12000.0) continue;

                        var salvoCount = System.Math.Min(2, count);
                        for (var i = 0; i < salvoCount; i++)
                        {
                            if (!mount.TryConsume(wid, false)) break;
                            u.PendingLaunches.Add(new PendingLaunch
                            {
                                ReadyTimeS = world.TimeS + i * w.LaunchCadenceS,
                                MountId = mount.MountId,
                                Weapon = w,
                                TargetUnitId = tgt.TargetUnitId,
                                TargetPos = tgt.EstimatedPos,
                                TargetZ = tgt.EstimatedZ,
                                TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                            });
                        }
                        mount.CooldownS = 90.0;
                        return;
                    }
                    else if (w.Type == WeaponType.Ashm)
                    {
                        if (isUsv || u.Z < -55.0) continue;
                        if (tgt.Level < TrackLevel.Coarse) continue;
                        if (world.TickCount > 0 && world.TimeS - tgt.FirstDetectedS < 28.0) continue;
                        if (plan is not null && plan.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id)) continue;
                        if (plan is not null && tgt.TargetUnitId == plan.TargetUnitId) continue;

                        if (enemyDdgAlive && realTgt is not null && !realTgt.Spec.RoleTags.Contains("ddg"))
                        {
                            var reserve = (int)System.Math.Ceiling(u.InitialWeaponCount(wid) * doc.AmmoConservationRatio);
                            if (count <= reserve) continue;
                        }

                        var salvoCount = System.Math.Min(6, count);
                        for (var i = 0; i < salvoCount; i++)
                        {
                            if (!mount.TryConsume(wid, false)) break;
                            u.PendingLaunches.Add(new PendingLaunch
                            {
                                ReadyTimeS = world.TimeS + i * w.LaunchCadenceS,
                                MountId = mount.MountId,
                                Weapon = w,
                                TargetUnitId = tgt.TargetUnitId,
                                TargetPos = tgt.EstimatedPos,
                                TargetZ = tgt.EstimatedZ,
                                TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                            });
                        }
                        mount.CooldownS = 45.0;
                        return;
                    }
                }
            }
        }
    }

    private static void UpdateAirUnitAi(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<UnitState> friendlyUnits,
        List<TrackEntry> enemyTracks,
        List<MunitionState> enemySamsTargetingUs,
        List<TrackEntry> surfaceEnemies,
        Vec2 objPos,
        bool hasIsrUav)
    {
        // 1. Evade incoming enemy SAM targeting this aircraft!
        var incomingSam = enemySamsTargetingUs
            .Where(s => s.TargetUnitId == u.Id)
            .OrderBy(s => Vec2.Distance(u.Pos, s.Pos))
            .FirstOrDefault();
        if (incomingSam is not null)
        {
            u.EvadeSamUntilS = world.TimeS + 30.0;
            u.EvadeSamHeadingRad = (u.Pos - incomingSam.Pos).AngleRad;
            u.RadarActive = false;
            u.ActiveSonarOn = false;
            u.TargetHeadingRad = u.EvadeSamHeadingRad;
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            return;
        }
        if (world.TimeS < u.EvadeSamUntilS)
        {
            u.RadarActive = false;
            u.TargetHeadingRad = u.EvadeSamHeadingRad;
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            return;
        }

        var isIsr = u.Spec.RoleTags.Contains("isr", StringComparer.OrdinalIgnoreCase);
        var isAsw = u.Spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase);
        var isHeli = u.Spec.RoleTags.Contains("heli", StringComparer.OrdinalIgnoreCase);
        var surfaceFriends = friendlyUnits.Where(f => f.Spec.Domain == Domain.Surface).ToList();
        var anchor = surfaceFriends.Count > 0
            ? new Vec2(surfaceFriends.Average(f => f.Pos.X), surfaceFriends.Average(f => f.Pos.Y))
            : objPos;

        // Helicopter RTB / Rearm-Refuel lifecycle
        if (isHeli)
        {
            if (u.AirState == AirMissionState.Rearming)
                return;

            var home = world.GetUnit(u.HomeShipUnitId);
            if (home is null || !home.IsOperational)
            {
                var fallback = surfaceFriends
                    .Where(s => !s.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase))
                    .OrderBy(s => Vec2.Distance(s.Pos, u.Pos))
                    .FirstOrDefault();
                if (fallback is not null)
                {
                    u.HomeShipUnitId = fallback.Id;
                    home = fallback;
                }
                else
                {
                    u.AirState = AirMissionState.Orphaned;
                }
            }

            if (home is not null && home.IsOperational)
            {
                var distHome = Vec2.Distance(u.Pos, home.Pos);
                var bingoFuel = (distHome / System.Math.Max(u.Spec.CruiseSpeedMps, 10.0)) * 1.25 + 120.0;
                var winchesterHeli = isAsw && u.RemainingTotalAmmo() == 0;
                if (u.AirState == AirMissionState.Airborne && (u.FuelRemainingS <= bingoFuel || winchesterHeli))
                {
                    u.AirState = AirMissionState.Rtb;
                    world.LogEvent("helo_rtb", u.Team, $"{u.Callsign} RTB to {home.Callsign} ({(winchesterHeli ? "winchester" : "bingo fuel")})");
                }
                if (u.AirState == AirMissionState.Rtb)
                {
                    u.RadarActive = false;
                    u.ActiveSonarOn = false;
                    u.TargetZ = 180.0;
                    if (distHome <= 1500.0)
                    {
                        u.AirState = AirMissionState.Rearming;
                        u.RearmReadyAtS = world.TimeS + 300.0;
                        u.SpeedMps = 0.0;
                        u.Pos = home.Pos;
                    }
                    else
                    {
                        u.TargetHeadingRad = (home.Pos - u.Pos).AngleRad;
                        u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    }
                    return;
                }
            }
        }

        if (isIsr)
        {
            // Keep radar active when not evading
            if (u.MaxRadarRangeM > 0) u.RadarActive = true;

            var enemyDdgs = surfaceEnemies
                .Where(t =>
                {
                    var r = world.GetUnit(t.TargetUnitId);
                    return r is not null && (r.Spec.RoleTags.Contains("ddg") || r.Spec.RoleTags.Contains("iamd"));
                })
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .ToList();

            var safeRadius = System.Math.Clamp(235000.0 - 45000.0 * doc.RiskTolerance, 185000.0, 235000.0);
            if (enemyDdgs.Count > 0)
            {
                var nearestDdg = enemyDdgs[0].EstimatedPos;
                var dirFromDdg = u.Pos.X < nearestDdg.X ? -1.0 : 1.0;
                var capX = System.Math.Clamp(nearestDdg.X + dirFromDdg * safeRadius, 35000.0, world.Scenario.WidthM - 35000.0);
                var yLow = 42000.0;
                var yHigh = System.Math.Max(yLow + 20000.0, world.Scenario.HeightM - 42000.0);

                if (u.Pos.Y <= yLow + 5000.0 && u.PatrolLegIndex % 2 == 0)
                    u.PatrolLegIndex = 1;
                else if (u.Pos.Y >= yHigh - 5000.0 && u.PatrolLegIndex % 2 == 1)
                    u.PatrolLegIndex = 0;

                var capY = (u.PatrolLegIndex % 2 == 0) ? yLow : yHigh;
                var capPt = new Vec2(capX, capY);
                var dToDdg = Vec2.Distance(u.Pos, nearestDdg);

                if (dToDdg < safeRadius - 18000.0)
                {
                    // Pull straight back to safe standoff while steering toward CAP band
                    var retreat = new Vec2(capX, System.Math.Clamp(u.Pos.Y, yLow, yHigh));
                    u.TargetHeadingRad = (retreat - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                }
                else
                {
                    u.TargetHeadingRad = (capPt - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.90;
                }
            }
            else
            {
                // Advance toward objective until spotting the enemy fleet
                var toObj = (objPos - anchor).Normalized();
                var scoutPt = anchor + toObj * 120000.0;
                if (Vec2.Distance(u.Pos, scoutPt) < 22000.0)
                {
                    u.TargetHeadingRad = Kinematics.NormalizeAngle((scoutPt - u.Pos).AngleRad + System.Math.PI * 0.55);
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.85;
                }
                else
                {
                    u.TargetHeadingRad = (scoutPt - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                }
            }
            return;
        }

        if (isAsw)
        {
            // Radar & altitude discipline: fly low (180m) below radar horizon; anti-flapping radar when no ISR UAV
            if (u.MaxRadarRangeM > 0 && world.TimeS >= u.RadarToggleReadyAtS)
            {
                var aswHelos = friendlyUnits.Where(f => f.Spec.Domain == Domain.Air && f.Spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase)).ToList();
                var isDesignatedScout = aswHelos.Count == 1 || u.Id % 2 == 0;
                var wantHeloRadar = !hasIsrUav && (world.TimeS - table.LastSurfaceEnemySeenS > 120.0) && isDesignatedScout;
                if (wantHeloRadar != u.RadarActive)
                {
                    u.RadarActive = wantHeloRadar;
                    u.RadarToggleReadyAtS = world.TimeS + 150.0;
                }
            }

            // Priority 1: Confirmed sub track
            var subTarget = enemyTracks
                .Where(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .FirstOrDefault();

            // Priority 2: Flaming datum within 160 km
            var datum = table.FlamingDatums
                .Where(fd => Vec2.Distance(u.Pos, fd.Pos) <= 160000.0)
                .OrderByDescending(fd => fd.TimeS)
                .FirstOrDefault();

            // Deploy passive sonobuoys along ASW barrier / flaming datum / outer SAM exclusion edge
            if (u.SonobuoysRemaining > 0 && world.TimeS >= u.NextSonobuoyDropS)
            {
                var nearEnemyDdgForBuoy = surfaceEnemies
                    .Where(t =>
                    {
                        var r = world.GetUnit(t.TargetUnitId);
                        return r is not null && (r.Spec.RoleTags.Contains("ddg") || r.Spec.RoleTags.Contains("iamd"));
                    })
                    .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                    .FirstOrDefault();
                var dToEnemyDdg = nearEnemyDdgForBuoy is not null ? Vec2.Distance(u.Pos, nearEnemyDdgForBuoy.EstimatedPos) : double.MaxValue;
                var inBuoyZone = datum is not null || subTarget is not null
                                 || (dToEnemyDdg >= 50000.0 && dToEnemyDdg <= 85000.0)
                                 || (u.HasSearchWaypoint && Vec2.Distance(u.Pos, u.SearchWaypoint) <= 15000.0);
                var spaced = !world.Sonobuoys.Any(b => b.Team == u.Team && Vec2.Distance(b.Pos, u.Pos) < 16000.0);
                if (inBuoyZone && spaced)
                {
                    var buoyId = world.AllocateSonobuoyId();
                    world.Sonobuoys.Add(new SonobuoyState
                    {
                        Id = buoyId,
                        Team = u.Team,
                        Pos = u.Pos,
                        DepthM = -120.0,
                        DeployedAtS = world.TimeS,
                        ExpiresAtS = world.TimeS + 2400.0,
                        MaxRangeM = 18000.0,
                        Sensitivity = 1.45
                    });
                    u.SonobuoysRemaining--;
                    u.NextSonobuoyDropS = world.TimeS + 90.0;
                    world.LogEvent("sonobuoy_drop", u.Team, $"{u.Callsign} dropped sonobuoy #{buoyId} ({u.SonobuoysRemaining} left)");
                }
            }

            // Low-alt enemy DDG avoidance (52 km when prosecuting sub/datum using radar-horizon masking, else 68 km)
            var ddgAvoidRadius = (subTarget is not null || datum is not null) ? 52000.0 : 68000.0;
            var nearEnemyDdg = surfaceEnemies
                .Where(t =>
                {
                    var r = world.GetUnit(t.TargetUnitId);
                    return r is not null && (r.Spec.RoleTags.Contains("ddg") || r.Spec.RoleTags.Contains("iamd"));
                })
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .FirstOrDefault();
            if (nearEnemyDdg is not null && Vec2.Distance(u.Pos, nearEnemyDdg.EstimatedPos) < ddgAvoidRadius)
            {
                u.ActiveSonarOn = false;
                u.TargetZ = 180.0;
                u.TargetHeadingRad = (u.Pos - nearEnemyDdg.EstimatedPos).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }

            if (subTarget is not null)
            {
                var d = Vec2.Distance(u.Pos, subTarget.EstimatedPos);
                u.TargetHeadingRad = (subTarget.EstimatedPos - u.Pos).AngleRad;
                if (d <= 12000.0 && subTarget.Level < TrackLevel.FireControl)
                {
                    u.TargetZ = 35.0;
                    u.TargetSpeedMps = 2.0;
                    u.ActiveSonarOn = true;
                    u.DippingHoverUntilS = System.Math.Max(u.DippingHoverUntilS, world.TimeS + 8.0);
                }
                else if (d <= 12000.0)
                {
                    u.TargetZ = 35.0;
                    u.TargetSpeedMps = 2.0;
                    u.ActiveSonarOn = true;
                    u.DippingHoverUntilS = System.Math.Max(u.DippingHoverUntilS, world.TimeS + 5.0);
                }
                else
                {
                    u.TargetZ = 180.0;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    u.ActiveSonarOn = false;
                }

                if (d <= 8000.0 && subTarget.Level >= TrackLevel.Coarse)
                {
                    foreach (var mount in u.Mounts)
                    {
                        if (mount.CooldownS > 0) continue;
                        foreach (var (wid, count) in mount.Ammo)
                        {
                            if (count <= 0) continue;
                            var w = world.Db.Weapons[wid];
                            if (!w.TargetDomains.Contains(Domain.Subsurface)) continue;
                            if (mount.TryConsume(wid, false))
                            {
                                CombatSystem.SpawnOffensiveMunition(world, u, w, subTarget);
                                mount.CooldownS = 60.0;
                                break;
                            }
                        }
                    }
                }
                return;
            }

            if (datum is not null)
            {
                var d = Vec2.Distance(u.Pos, datum.Pos);
                if (d <= 2500.0)
                {
                    if (world.TimeS >= u.DippingHoverUntilS)
                        u.DippingHoverUntilS = world.TimeS + 25.0;
                    u.TargetZ = 35.0;
                    u.TargetSpeedMps = 2.0;
                    u.ActiveSonarOn = true;
                }
                else
                {
                    u.TargetHeadingRad = (datum.Pos - u.Pos).AngleRad;
                    u.TargetZ = 180.0;
                    u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                    u.ActiveSonarOn = false;
                }
                return;
            }

            // Priority 3: Leapfrog Dipping-Sonar Barrier Search (wired to doc.AswCaution)
            if (u.HasSearchWaypoint && Vec2.Distance(u.Pos, u.SearchWaypoint) <= 2500.0)
            {
                if (u.ActiveSonarOn && world.TimeS >= u.DippingHoverUntilS)
                {
                    // Finished 25s dipping ping -> advance to next barrier leg!
                    u.ActiveSonarOn = false;
                    u.TargetZ = 180.0;
                    u.PatrolLegIndex++;
                    u.HasSearchWaypoint = false;
                }
                else
                {
                    if (!u.ActiveSonarOn)
                        u.DippingHoverUntilS = world.TimeS + 25.0;
                    u.TargetZ = 35.0;
                    u.TargetSpeedMps = 2.0;
                    u.ActiveSonarOn = true;
                    return;
                }
            }

            if (!u.HasSearchWaypoint)
            {
                var dir = surfaceEnemies.Count > 0 ? (surfaceEnemies[0].EstimatedPos - anchor).Normalized() : (objPos - anchor).Normalized();
                if (dir.LengthSquared < 0.01)
                    dir = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var perp = new Vec2(-dir.Y, dir.X);
                var barrierDepth = 25000.0 + 50000.0 * doc.AswCaution;
                var latSpan = 18000.0 + 25000.0 * doc.AswCaution;
                var stagger = (u.Id % 2 == 0) ? 1.0 : -1.0;
                var legSign = ((u.PatrolLegIndex % 2 == 0) ? 1.0 : -1.0) * stagger;
                var forwardStep = (u.PatrolLegIndex % 3) * 12000.0;

                var wp = anchor + dir * (barrierDepth + forwardStep) + perp * (latSpan * legSign);
                wp = new Vec2(
                    System.Math.Clamp(wp.X, 10000.0, world.Scenario.WidthM - 10000.0),
                    System.Math.Clamp(wp.Y, 10000.0, world.Scenario.HeightM - 10000.0));
                u.SearchWaypoint = wp;
                u.HasSearchWaypoint = true;
            }

            u.TargetHeadingRad = (u.SearchWaypoint - u.Pos).AngleRad;
            u.TargetZ = 180.0;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            u.ActiveSonarOn = false;
            return;
        }

        // Generic air fallback
        var toObjDef = (objPos - anchor).Normalized();
        var scPt = anchor + toObjDef * 55000.0;
        u.TargetHeadingRad = Vec2.Distance(u.Pos, scPt) < 22000.0
            ? Kinematics.NormalizeAngle((scPt - u.Pos).AngleRad + System.Math.PI * 0.55)
            : (scPt - u.Pos).AngleRad;
        u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
    }

    private static void TrySurfaceOffensiveFire(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<TrackEntry> enemyTracks,
        bool enemyHasHypersonicThreat,
        bool enemyDdgAlive)
    {
        if (u.WeaponsHealthRatio <= 0.05) return;

        // 1. ASW engagement (ASROC / deck torp)
        var subTarget = enemyTracks
            .Where(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved
                        && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
            .FirstOrDefault();

        if (subTarget is not null)
        {
            var dist = Vec2.Distance(u.Pos, subTarget.EstimatedPos);
            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;
                foreach (var (wid, count) in mount.Ammo)
                {
                    if (count <= 0) continue;
                    var w = world.Db.Weapons[wid];
                    if (w.Type is not (WeaponType.Asroc or WeaponType.Torpedo)) continue;
                    if (dist < w.MinRangeM || dist > w.MaxRangeM) continue;
                    if (mount.TryConsume(wid, false))
                    {
                        CombatSystem.SpawnOffensiveMunition(world, u, w, subTarget);
                        mount.CooldownS = 45.0;
                        break;
                    }
                }
            }
        }

        // 2. Surface strike salvos: dispatch ready mixed-weapon FleetSalvoPlan orders (supports 90s dead-reckoning grace!)
        var plan = table.ActiveSalvoPlan;
        if (plan is not null)
        {
            var planTgt = enemyTracks.FirstOrDefault(t => t.TargetUnitId == plan.TargetUnitId && !t.IsMissionKilledObserved);
            DispatchReadySalvoOrders(world, plan, u, planTgt);
        }

        // Fallback opportunistic surface strike (e.g. close-in USV < 35 km or unit not in active plan)
        var surfaceTargets = enemyTracks
            .Where(t => t.Domain == Domain.Surface && !t.IsMissionKilledObserved
                        && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .ToList();
        if (surfaceTargets.Count == 0) return;

        var hasPendingOrder = plan is not null && plan.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id);
        if (hasPendingOrder) return;

        if (plan is not null && surfaceTargets.Any(t => t.TargetUnitId == plan.TargetUnitId))
            return;

        if (world.TimeS < u.NextSalvoReadyS) return;

        var tgt = RankSurfaceTargets(world, u.Pos, surfaceTargets)[0];
        // Live battle OODA / target-classification delay applies to fallback firing too (never bypass FleetSalvoPlan!)
        if (world.TickCount > 0)
        {
            var oodaDelayS = world.EffectiveCecTier(u) == 1 ? 18.0 : (world.EffectiveCecTier(u) == 2 ? 28.0 : 40.0);
            if (world.TimeS - tgt.FirstDetectedS < oodaDelayS) return;
        }
        var dToTgt = Vec2.Distance(u.Pos, tgt.EstimatedPos);
        var effLvl = SensorSystem.GetEffectiveTrackLevel(world, u, tgt);
        var realTgt = world.GetUnit(tgt.TargetUnitId);
        var isTargetDdg = realTgt is not null && (realTgt.Spec.RoleTags.Contains("ddg") || realTgt.Spec.RoleTags.Contains("iamd"));
        var isTargetUsv = realTgt is not null && realTgt.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase);

        var remainingBudget = System.Math.Max(2, doc.SalvoSizeTarget / 2);
        var firedAny = false;
        foreach (var mount in u.Mounts)
        {
            if (mount.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;

            var candidates = mount.Ammo
                .Where(kv => kv.Value > 0)
                .Select(kv => (Spec: world.Db.Weapons[kv.Key], Count: kv.Value))
                .Where(x => x.Spec.TargetDomains.Contains(Domain.Surface)
                            && x.Spec.Type is WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile or WeaponType.Sam
                            && dToTgt >= x.Spec.MinRangeM && dToTgt <= x.Spec.MaxRangeM)
                .OrderByDescending(x => x.Spec.Type == WeaponType.Ashm)
                .ThenByDescending(x => x.Spec.IsHypersonic)
                .ThenByDescending(x => x.Spec.MaxPhaseSpeedMps)
                .ToList();

            foreach (var cand in candidates)
            {
                if (remainingBudget <= 0) break;
                var isSelfHoming = cand.Spec.SeekerType is SeekerType.Arh or SeekerType.Iir or SeekerType.Dual;
                if (world.EffectiveCecTier(u) == 3 && !isSelfHoming && effLvl < TrackLevel.FireControl && dToTgt > 90000.0)
                    continue;
                if (isTargetUsv && cand.Spec.Type is WeaponType.Ashm or WeaponType.Sam && dToTgt > 35000.0) continue;

                var initialCount = u.InitialWeaponCount(cand.Spec.Id);
                int reserve = 0;
                if (cand.Spec.Type == WeaponType.Sam)
                {
                    if (isTargetUsv) continue;
                    var tgtDamaged = realTgt is not null && (realTgt.HullHp / System.Math.Max(realTgt.Spec.HullHp, 1.0)) < 0.70;
                    if (enemyHasHypersonicThreat && !tgtDamaged) continue;
                    reserve = enemyHasHypersonicThreat
                        ? System.Math.Max(10, (int)System.Math.Ceiling(initialCount * System.Math.Max(0.45, doc.AmmoConservationRatio * 2.0)))
                        : System.Math.Max(6, (int)System.Math.Ceiling(initialCount * doc.AmmoConservationRatio));
                    if (cand.Count <= reserve) continue;
                }
                else if (!isTargetDdg && enemyDdgAlive && (cand.Spec.IsHypersonic || cand.Spec.MaxRangeM >= 350000.0))
                {
                    reserve = (int)System.Math.Ceiling(initialCount * doc.AmmoConservationRatio);
                    if (cand.Count <= reserve) continue;
                }

                var toFire = System.Math.Min(remainingBudget, cand.Count - reserve);
                if (cand.Spec.Type == WeaponType.Sam || cand.Spec.IsHypersonic) toFire = System.Math.Min(4, toFire);
                if (toFire <= 0) continue;

                var inc = world.Db.Incidents;
                if (inc.Enabled && world.Rng.Chance(inc.VlsJamProbPerSalvo))
                {
                    u.MountJamUntilS[mount.MountId] = world.TimeS + inc.VlsJamDurationS;
                    world.RecordIncident("vls_jam", u.Team, $"{u.Callsign} mount '{mount.MountId}' jammed ({inc.VlsJamDurationS:F0}s)");
                    break;
                }

                for (var i = 0; i < toFire; i++)
                {
                    if (!mount.TryConsume(cand.Spec.Id, false)) break;
                    u.PendingLaunches.Add(new PendingLaunch
                    {
                        ReadyTimeS = world.TimeS + i * cand.Spec.LaunchCadenceS,
                        MountId = mount.MountId,
                        Weapon = cand.Spec,
                        TargetUnitId = tgt.TargetUnitId,
                        TargetPos = tgt.EstimatedPos,
                        TargetZ = tgt.EstimatedZ,
                        TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                    });
                    remainingBudget--;
                    firedAny = true;
                }

                if (firedAny)
                {
                    mount.CooldownS = cand.Spec.LaunchCadenceS * toFire + 1.0;
                    break;
                }
            }
        }

        if (firedAny)
            u.NextSalvoReadyS = world.TimeS + 35.0;
    }

    private static void DispatchReadySalvoOrders(BattleWorld world, FleetSalvoPlan plan, UnitState u, TrackEntry? liveTgt)
    {
        var realPlanTgt = world.GetUnit(plan.TargetUnitId);
        if (realPlanTgt is null || ((realPlanTgt.IsSunk || realPlanTgt.IsMissionKilled) && world.TimeS >= realPlanTgt.MissionKillConfirmedAtS))
            return;

        TrackEntry tgt;
        if (liveTgt is not null)
        {
            if (SensorSystem.GetEffectiveTrackLevel(world, u, liveTgt) < TrackLevel.Coarse) return;
            tgt = liveTgt;
        }
        else
        {
            var graceWindowS = System.Math.Max(90.0, world.GetDoctrine(u.Team).SatRevisitS + 15.0);
            var elapsed = System.Math.Max(0.0, world.TimeS - plan.LastTargetSeenS);
            if (elapsed > graceWindowS) return;
            tgt = new TrackEntry
            {
                TargetUnitId = plan.TargetUnitId,
                Level = TrackLevel.Coarse,
                EstimatedPos = plan.LastKnownTargetPos + plan.LastKnownTargetVel * elapsed,
                EstimatedVel = plan.LastKnownTargetVel,
                EstimatedZ = plan.LastKnownTargetZ,
                Domain = Domain.Surface,
                LastUpdatedS = plan.LastTargetSeenS
            };
        }

        foreach (var order in plan.Orders)
        {
            if (order.Dispatched || order.UnitId != u.Id) continue;
            if (world.TimeS < order.LaunchAtS) continue;

            var mount = u.Mounts.FirstOrDefault(m => string.Equals(m.MountId, order.MountId, StringComparison.OrdinalIgnoreCase));
            if (mount is null)
            {
                order.Dispatched = true;
                continue;
            }
            if (mount.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;

            var w = world.Db.Weapons[order.WeaponId];
            if (liveTgt is null)
            {
                var isSelfHoming = w.SeekerType is SeekerType.Arh or SeekerType.Iir or SeekerType.Dual;
                if (!isSelfHoming) continue;
            }
            var dist = Vec2.Distance(u.Pos, tgt.EstimatedPos);
            if (dist < w.MinRangeM || dist > w.MaxRangeM)
            {
                order.Dispatched = true;
                continue;
            }

            var avail = mount.Remaining(order.WeaponId);
            var toFire = System.Math.Min(order.Count, avail);
            if (toFire <= 0)
            {
                order.Dispatched = true;
                continue;
            }

            var inc = world.Db.Incidents;
            if (inc.Enabled && world.Rng.Chance(inc.VlsJamProbPerSalvo))
            {
                u.MountJamUntilS[mount.MountId] = world.TimeS + inc.VlsJamDurationS;
                world.RecordIncident("vls_jam", u.Team, $"{u.Callsign} mount '{mount.MountId}' jammed ({inc.VlsJamDurationS:F0}s)");
                continue;
            }

            for (var i = 0; i < toFire; i++)
            {
                if (!mount.TryConsume(order.WeaponId, false)) break;
                u.PendingLaunches.Add(new PendingLaunch
                {
                    ReadyTimeS = world.TimeS + i * w.LaunchCadenceS,
                    MountId = mount.MountId,
                    Weapon = w,
                    TargetUnitId = tgt.TargetUnitId,
                    TargetPos = tgt.EstimatedPos,
                    TargetZ = tgt.EstimatedZ,
                    TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                });
            }
            order.Dispatched = true;
            mount.CooldownS = w.LaunchCadenceS * toFire + 1.0;
            plan.ContributedUnits.Add(u.Id);
        }
    }

    private static void TryDefensiveTewa(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<MunitionState> incoming,
        bool enemyHasHypersonicThreat)
    {
        if (incoming.Count == 0 || u.WeaponsHealthRatio <= 0.05) return;

        var isAreaDefender = u.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase)
                             || u.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase);
        var effCec = world.EffectiveCecTier(u);
        var threats = new List<(MunitionState Mun, double Dist, double Tti, double Score)>();
        foreach (var m in incoming)
        {
            if (m.Spec.IsSubsurfaceWeapon) continue;
            var dist = Vec2.Distance(u.Pos, m.Pos);
            if (dist > 360000.0) continue;

            var targetUnit = world.GetUnit(m.TargetUnitId);
            var targetingAlly = targetUnit is not null && targetUnit.IsAlive && targetUnit.Team == u.Team && targetUnit.Spec.Domain == Domain.Surface;
            var toUs = u.Pos - m.Pos;
            var closing = Vec2.Dot(Vec2.FromAngle(m.HeadingRad), toUs.Normalized());

            if (m.TargetUnitId != u.Id)
            {
                if (isAreaDefender && targetingAlly)
                {
                    if (Vec2.Distance(u.Pos, targetUnit!.Pos) > 100000.0 && closing < 0.15) continue;
                }
                else if (closing < 0.35 || dist > 90000.0)
                {
                    continue;
                }
            }

            var tti = dist / System.Math.Max(m.SpeedMps, 1.0);
            m.TimeToImpactEstimateS = System.Math.Min(m.TimeToImpactEstimateS, tti);

            var threatMult = m.Spec.IsHypersonic ? 3.0 : (m.SpeedMps > 600.0 ? 2.0 : (m.Spec.Type == WeaponType.OwaUav ? 0.5 : 1.0));
            var selfBonus = m.TargetUnitId == u.Id ? 1.25 : 1.0;
            var score = threatMult * selfBonus * 100.0 / System.Math.Max(tti, 1.0);
            threats.Add((m, dist, tti, score));
        }

        threats.Sort((a, b) => b.Score.CompareTo(a.Score));

        foreach (var (m, dist, tti, _) in threats)
        {
            var firstSeen = table.MunitionFirstSeenS.GetValueOrDefault(m.Id, world.TimeS);

            m.PendingInterceptorIds.RemoveAll(id => world.GetMunition(id) is not { IsActive: true });
            var activePendingCount = effCec <= 2
                ? m.PendingInterceptorIds.Count
                : m.PendingInterceptorIds.Count(id => world.GetMunition(id)?.ShooterUnitId == u.Id);
            var queuedForThis = u.PendingLaunches.Count(pl => pl.InterceptTargetMunitionId == m.Id);

            var isCheapDrone = m.Spec.Type == WeaponType.OwaUav && m.Spec.AmmoCost <= 5.0;
            int desiredSalvo;
            if (m.Spec.IsHypersonic)
                desiredSalvo = tti < doc.UseShootShootLookBelowS * 1.6 ? 3 : 2;
            else
                desiredSalvo = (m.SpeedMps > 600.0 || tti < doc.UseShootShootLookBelowS) && !isCheapDrone ? 2 : 1;

            var needed = desiredSalvo - activePendingCount - queuedForThis;
            if (needed <= 0) continue;

            var inc = world.Db.Incidents;
            var cicMult = world.TimeS < u.CicDisruptedUntilS ? 2.0 : 1.0;
            var satJitter = inc.Enabled
                ? System.Math.Min(inc.CrewReactionJitterMaxS, incoming.Count * 0.18)
                : 0.0;

            var targetUnit = world.GetUnit(m.TargetUnitId);
            var distToThreatTarget = targetUnit is not null ? Vec2.Distance(u.Pos, targetUnit.Pos) : 0.0;
            var isNonHypersonic = !m.Spec.IsHypersonic && !m.Spec.IsBallistic;

            var hasCheaperLayerCoveringTarget = false;
            if (isNonHypersonic && enemyHasHypersonicThreat)
            {
                hasCheaperLayerCoveringTarget = u.Mounts.Any(mt => mt.Ammo.Any(kv =>
                {
                    if (kv.Value <= 0) return false;
                    var ow = world.Db.Weapons[kv.Key];
                    if (ow.Type != WeaponType.Sam || ow.CanInterceptHypersonic) return false;
                    return m.TargetUnitId == u.Id || distToThreatTarget <= ow.MaxRangeM * 0.85;
                }));
            }

            var available = new List<(MountRuntimeState Mount, WeaponSpec Spec, int Count)>();
            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;
                foreach (var (wid, count) in mount.Ammo)
                {
                    if (count <= 0) continue;
                    var w = world.Db.Weapons[wid];
                    if (w.Type != WeaponType.Sam) continue;
                    if (!w.TargetDomains.Contains(Domain.Air)) continue;

                    // Horizon / CEC gate
                    if (!m.DetectedBySurfaceRadar && !(effCec == 1 && w.SeekerType == SeekerType.DatalinkCec))
                        continue;

                    var reqDelay = w.ReactionDelayS * cicMult + satJitter;
                    if (world.TimeS - firstSeen < reqDelay) continue;
                    if (m.Z < w.MinAltitudeM || m.Z > w.MaxAltitudeM) continue;
                    if (m.Spec.IsBallistic && !w.CanInterceptBallistic) continue;
                    if (m.Spec.IsHypersonic && !w.CanInterceptHypersonic) continue;

                    // BMD / Anti-Hypersonic SAM Reservation against subsonic/non-hypersonic missiles
                    if (w.CanInterceptHypersonic && isNonHypersonic && enemyHasHypersonicThreat)
                    {
                        var bmdReserve = System.Math.Max(6, (int)System.Math.Ceiling(u.InitialWeaponCount(w.Id) * System.Math.Max(doc.AmmoConservationRatio, 0.25)));
                        var isEmergencyLeaker = dist < 12000.0 && count > 2;
                        if (hasCheaperLayerCoveringTarget && !isEmergencyLeaker)
                            continue;
                        if (count <= bmdReserve && !isEmergencyLeaker)
                            continue;
                    }

                    var effSamSpeed = w.DragCoeff > 0.0 ? w.AverageSpeedMps * 0.88 : w.AverageSpeedMps;
                    var maxEffRange = w.DragCoeff > 0.0 ? w.MaxRangeM * 0.92 : w.MaxRangeM;
                    var tInt = Kinematics.SolveLeadIntercept(m.Pos - u.Pos, Vec2.FromAngle(m.HeadingRad, m.SpeedMps), effSamSpeed);
                    if (!tInt.HasValue) continue;
                    var dInt = tInt.Value * effSamSpeed;
                    if (dInt < w.MinRangeM || dInt > maxEffRange) continue;

                    available.Add((mount, w, count));
                }
            }

            if (available.Count == 0) continue;

            var ordered = isCheapDrone || dist < 40000.0
                ? available.OrderBy(a => a.Spec.AmmoCost).ToList()
                : available.OrderByDescending(a => a.Spec.MaxRangeM > 100000.0 && m.Spec.IsHypersonic)
                           .ThenBy(a => a.Spec.AmmoCost)
                           .ToList();

            foreach (var choice in ordered)
            {
                if (u.AvailableChannels() <= 0) break;
                var fireCount = System.Math.Min(needed, choice.Count);
                fireCount = System.Math.Min(fireCount, u.AvailableChannels());
                if (fireCount <= 0) continue;

                var hasCheaperAlternative = u.Mounts.Any(mt =>
                    mt.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].IsPointDefense));

                for (var i = 0; i < fireCount; i++)
                {
                    if (!choice.Mount.TryConsume(choice.Spec.Id, false)) break;
                    if (i == 0)
                    {
                        CombatSystem.SpawnInterceptorMunition(world, u, choice.Spec, m, isCheapDrone && choice.Spec.AmmoCost >= 15.0 && hasCheaperAlternative);
                    }
                    else
                    {
                        u.PendingLaunches.Add(new PendingLaunch
                        {
                            ReadyTimeS = world.TimeS + i * choice.Spec.LaunchCadenceS,
                            MountId = choice.Mount.MountId,
                            Weapon = choice.Spec,
                            InterceptTargetMunitionId = m.Id,
                            TargetPos = m.Pos,
                            TargetZ = m.Z,
                            WastedVsCheapDrone = isCheapDrone && choice.Spec.AmmoCost >= 15.0 && hasCheaperAlternative
                        });
                    }
                    needed--;
                }
                choice.Mount.CooldownS = choice.Spec.LaunchCadenceS * fireCount;
                if (needed <= 0) break;
            }
        }
    }

    private static void TryCounterAirEngagement(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<TrackEntry> enemyTracks,
        bool enemyHasHypersonicThreat)
    {
        if (u.WeaponsHealthRatio <= 0.05 || u.AvailableChannels() <= 0) return;

        var airTargets = enemyTracks
            .Where(t => t.Domain == Domain.Air && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .OrderByDescending(t =>
            {
                var r = world.GetUnit(t.TargetUnitId);
                return r is not null && (r.Spec.RoleTags.Contains("isr") || r.Spec.RoleTags.Contains("uav")) ? 2 : 1;
            })
            .ThenBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
            .ToList();

        foreach (var tgt in airTargets)
        {
            if (u.AvailableChannels() <= 0) break;
            if (table.CounterAirCooldownByTarget.TryGetValue(tgt.TargetUnitId, out var cdUntil) && world.TimeS < cdUntil)
                continue;

            if (table.PendingAntiAirUnitSams.TryGetValue(tgt.TargetUnitId, out var pendingIds))
            {
                pendingIds.RemoveAll(id => world.GetMunition(id) is not { IsActive: true });
                if (pendingIds.Count >= 1) continue; // Shoot-Look-Shoot
            }
            if (u.PendingLaunches.Any(pl => pl.IsAntiAirUnitSam && pl.TargetUnitId == tgt.TargetUnitId))
                continue;

            var realAir = world.GetUnit(tgt.TargetUnitId);
            var isIsrUav = realAir is not null && (realAir.Spec.RoleTags.Contains("isr", StringComparer.OrdinalIgnoreCase) || realAir.Spec.RoleTags.Contains("uav", StringComparer.OrdinalIgnoreCase));

            var choices = new List<(MountRuntimeState Mount, WeaponSpec Spec, int Count)>();
            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;
                foreach (var (wid, count) in mount.Ammo)
                {
                    if (count <= 0) continue;
                    var w = world.Db.Weapons[wid];
                    if (w.Type != WeaponType.Sam || !w.TargetDomains.Contains(Domain.Air)) continue;
                    if (tgt.EstimatedZ < w.MinAltitudeM || tgt.EstimatedZ > w.MaxAltitudeM) continue;
                    if (w.CanInterceptHypersonic && enemyHasHypersonicThreat)
                    {
                        // Never burn BMD/anti-hypersonic SAMs on low-value helicopters while hypersonic threats live
                        if (!isIsrUav) continue;
                        var bmdReserve = System.Math.Max(8, (int)System.Math.Ceiling(u.InitialWeaponCount(w.Id) * System.Math.Max(doc.AmmoConservationRatio, 0.30)));
                        if (count <= bmdReserve) continue;
                    }

                    var tInt = Kinematics.SolveLeadIntercept(tgt.EstimatedPos - u.Pos, tgt.EstimatedVel, w.AverageSpeedMps);
                    if (!tInt.HasValue) continue;
                    var dInt = tInt.Value * w.AverageSpeedMps;
                    var maxRangeFrac = (!isIsrUav && (w.MaxRangeM >= 100000.0 || w.AmmoCost >= 12.0)) ? 0.55 : 0.85;
                    if (dInt < w.MinRangeM || dInt > w.MaxRangeM * maxRangeFrac) continue;

                    choices.Add((mount, w, count));
                }
            }

            if (choices.Count == 0) continue;
            var best = choices.OrderBy(c => c.Spec.AmmoCost).First();
            if (best.Mount.TryConsume(best.Spec.Id, false))
            {
                CombatSystem.SpawnAntiAirUnitSam(world, u, best.Spec, tgt);
                best.Mount.CooldownS = best.Spec.LaunchCadenceS;
                table.CounterAirCooldownByTarget[tgt.TargetUnitId] = world.TimeS + (isIsrUav ? 45.0 : 120.0);
                break; // One counter-air shot per unit per tick
            }
        }
    }

    private static bool HasHypersonicThreat(BattleWorld world, TeamId enemyTeam) =>
        world.Units.Any(e => e.IsAlive && e.Team == enemyTeam && e.Mounts.Any(mt =>
            mt.Ammo.Any(kv => kv.Value > 0 && (world.Db.Weapons[kv.Key].IsHypersonic || world.Db.Weapons[kv.Key].IsBallistic))));

    private static double GetBestRemainingAshmRange(BattleWorld world, UnitState u)
    {
        var best = 0.0;
        foreach (var mount in u.Mounts)
        {
            foreach (var (wid, count) in mount.Ammo)
            {
                if (count <= 0) continue;
                var w = world.Db.Weapons[wid];
                if (!w.TargetDomains.Contains(Domain.Surface)) continue;
                if (w.Type is WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile)
                    best = System.Math.Max(best, w.MaxRangeM);
            }
        }
        return best;
    }

    private static double GetMaxSamRange(BattleWorld world, UnitState u)
    {
        var best = 0.0;
        foreach (var mount in u.Mounts)
        {
            foreach (var (wid, count) in mount.Ammo)
            {
                if (count <= 0) continue;
                var w = world.Db.Weapons[wid];
                if (w.Type == WeaponType.Sam)
                    best = System.Math.Max(best, w.MaxRangeM);
            }
        }
        return best;
    }
}
