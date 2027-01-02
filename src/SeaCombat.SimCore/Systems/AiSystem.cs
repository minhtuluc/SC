using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class AiSystem
{
    private static Vec2 GetTaskGroupAnchor(BattleWorld world, TaskGroupSpec tg)
    {
        if (tg.Waypoints.Count == 0)
            return new Vec2(tg.PatrolX, tg.PatrolY);

        var wps = tg.Waypoints;
        // Fast path assumes waypoints are sorted ascending by TimeS; fall back to sorting if needed
        var sorted = true;
        for (var i = 1; i < wps.Count; i++)
        {
            if (wps[i].TimeS < wps[i - 1].TimeS) { sorted = false; break; }
        }
        var ordered = sorted ? wps : wps.OrderBy(w => w.TimeS).ToList();

        var t = world.TimeS;
        if (t <= ordered[0].TimeS)
        {
            if (ordered[0].TimeS <= 0.0) return new Vec2(ordered[0].X, ordered[0].Y);
            var f = System.Math.Clamp(t / ordered[0].TimeS, 0.0, 1.0);
            return new Vec2(
                tg.PatrolX + (ordered[0].X - tg.PatrolX) * f,
                tg.PatrolY + (ordered[0].Y - tg.PatrolY) * f);
        }
        for (var i = 0; i < ordered.Count - 1; i++)
        {
            var a = ordered[i];
            var b = ordered[i + 1];
            if (t <= b.TimeS)
            {
                var span = System.Math.Max(1.0, b.TimeS - a.TimeS);
                var f = System.Math.Clamp((t - a.TimeS) / span, 0.0, 1.0);
                return new Vec2(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f);
            }
        }
        var last = ordered[^1];
        return new Vec2(last.X, last.Y);
    }

    private static void ApplyEmconRadarTransition(BattleWorld world, DoctrineSpec doc, UnitState u, bool wantRadar, bool threatAlarm)
    {
        if (!wantRadar)
        {
            u.RadarActive = false;
            u.RadarWakeReadyAtS = -1.0;
            return;
        }
        if (u.RadarActive || world.TickCount == 0 || !world.Scenario.StrictFogOfWar || !threatAlarm)
        {
            u.RadarActive = true;
            u.RadarWakeReadyAtS = -1.0;
            return;
        }
        if (u.RadarWakeReadyAtS < 0.0)
        {
            var cicMult = world.TimeS < u.CicDisruptedUntilS ? 2.0 : 1.0;
            var spinUpS = cicMult * (4.0 + 4.0 * doc.EmconAggressiveness);
            u.RadarWakeReadyAtS = world.TimeS + spinUpS;
        }
        if (world.TimeS >= u.RadarWakeReadyAtS)
        {
            u.RadarActive = true;
            u.RadarWakeReadyAtS = -1.0;
        }
    }

    public static void Update(BattleWorld world)
    {
        UpdateTeam(world, TeamId.TeamA);
        UpdateTeam(world, TeamId.TeamB);
    }

    public static void UpdateTacticalIamdOnly(BattleWorld world)
    {
        var hasActiveMun = false;
        for (var i = 0; i < world.Munitions.Count; i++)
        {
            if (world.Munitions[i].IsActive) { hasActiveMun = true; break; }
        }
        if (!hasActiveMun) return;

        for (var t = 0; t <= 1; t++)
        {
            var team = t == 0 ? TeamId.TeamA : TeamId.TeamB;
            var enemyTeam = t == 0 ? TeamId.TeamB : TeamId.TeamA;
            var table = world.Tracks[t];
            var doc = world.GetDoctrine(team);

            List<MunitionState>? detectedNonSub = null;
            List<MunitionState>? detectedAirSams = null;
            for (var i = 0; i < world.Munitions.Count; i++)
            {
                var m = world.Munitions[i];
                if (!m.IsActive || m.Team != enemyTeam || m.IsInterceptor) continue;
                if (!table.DetectedMunitionIds.Contains(m.Id)) continue;
                if (m.IsAntiAirUnitSam)
                {
                    detectedAirSams ??= new List<MunitionState>(8);
                    detectedAirSams.Add(m);
                }
                else if (!m.Spec.IsSubsurfaceWeapon)
                {
                    detectedNonSub ??= new List<MunitionState>(16);
                    detectedNonSub.Add(m);
                }
            }

            if (detectedNonSub is null && detectedAirSams is null) continue;

            world.BuildJammerCaches();
            world.BuildRelayCachesForTeam(team);
            world.CachedReaderCommsJam = new Dictionary<int, double>();
            world.CachedRelayPair = new Dictionary<(int DetectorId, int ReaderId), bool>();
            try
            {
                if (detectedNonSub is not null)
                {
                    for (var i = 0; i < detectedNonSub.Count; i++)
                        detectedNonSub[i].PendingInterceptorIds.RemoveAll(id => world.GetMunition(id) is not { IsActive: true });

                    var mySurface = new List<UnitState>(32);
                    var queuedInterceptsByMunId = new Dictionary<int, int>();
                    for (var i = 0; i < world.Units.Count; i++)
                    {
                        var u = world.Units[i];
                        if (u.Team != team || !u.IsOperational) continue;
                        if (u.Spec.Domain == Domain.Surface && !u.IsStationarySite)
                            mySurface.Add(u);
                        for (var p = 0; p < u.PendingLaunches.Count; p++)
                        {
                            var pl = u.PendingLaunches[p];
                            if (pl.IsInterceptor)
                                queuedInterceptsByMunId[pl.InterceptTargetMunitionId] = queuedInterceptsByMunId.GetValueOrDefault(pl.InterceptTargetMunitionId) + 1;
                        }
                    }

                    var enemyHasHypersonicThreat = HasHypersonicThreat(world, enemyTeam);
                    const double IamdCheckSq = 280000.0 * 280000.0;
                    for (var i = 0; i < mySurface.Count; i++)
                    {
                        var ship = mySurface[i];
                        var near = false;
                        var regionalWakeAlarm = false;
                        for (var j = 0; j < detectedNonSub.Count; j++)
                        {
                            var dm = detectedNonSub[j];
                            var dSq = DistSq(ship.Pos, dm.Pos);
                            if (dSq <= IamdCheckSq) near = true;
                            var wakeR = (dm.Spec.IsHypersonic || dm.Spec.IsBallistic) ? 280000.0 : 150000.0;
                            if (dSq <= wakeR * wakeR) regionalWakeAlarm = true;
                        }
                        if (regionalWakeAlarm && ship.MaxRadarRangeM > 0 && ship.EmconOffUntilS <= world.TimeS
                            && ship.RadarGlitchUntilS <= world.TimeS && !ship.Spec.IsConvoy)
                        {
                            ApplyEmconRadarTransition(world, doc, ship, wantRadar: true, threatAlarm: true);
                        }
                        if (near)
                            TryDefensiveTewa(world, doc, table, ship, mySurface, detectedNonSub, enemyHasHypersonicThreat, queuedInterceptsByMunId);
                    }
                }

                if (detectedAirSams is not null)
                {
                    const double SamWarnSq = 70000.0 * 70000.0;
                    for (var i = 0; i < world.Units.Count; i++)
                    {
                        var u = world.Units[i];
                        if (u.Team != team || !u.IsOperational || u.Spec.Domain != Domain.Air || u.AirState == AirMissionState.Rearming) continue;
                        if (u.AirState is AirMissionState.Rtb or AirMissionState.Orphaned && u.FuelRemainingS <= 300.0) continue;
                        MunitionState? closestSam = null;
                        var bestSq = SamWarnSq;
                        for (var j = 0; j < detectedAirSams.Count; j++)
                        {
                            var s = detectedAirSams[j];
                            var dSq = DistSq(u.Pos, s.Pos);
                            if (dSq <= bestSq && SensorSystem.IsAirThreatClosingOnUnit(world, s, u, 65000.0))
                            {
                                bestSq = dSq;
                                closestSam = s;
                            }
                        }
                        if (closestSam is not null)
                        {
                            var dSam = System.Math.Sqrt(bestSq);
                            if (u.Spec.IsFighter && dSam > 40000.0)
                            {
                                u.EvadeSamUntilS = world.TimeS + 18.0;
                                u.EvadeSamHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos,
                                    Kinematics.NormalizeAngle((closestSam.Pos - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.50));
                            }
                            else
                            {
                                u.EvadeSamUntilS = world.TimeS + 28.0;
                                u.EvadeSamHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - closestSam.Pos).AngleRad);
                                u.RadarActive = false;
                            }
                            u.ActiveSonarOn = false;
                            u.JammingActive = u.Spec.DecoysEw.EwJamPower > 0.0 && u.JammingOffUntilS <= world.TimeS && u.SensorHealthRatio > 0.05;
                            u.TargetHeadingRad = u.EvadeSamHeadingRad;
                            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                        }
                    }
                }
            }
            finally
            {
                world.ClearPhaseCaches();
            }
        }
    }

    private static void UpdateTeam(BattleWorld world, TeamId team)
    {
        var doc = world.GetDoctrine(team);
        var table = world.Tracks[(int)team];
        var myUnits = world.Units.Where(u => u.IsOperational && u.Team == team).ToList();
        if (myUnits.Count == 0) return;

        world.BuildJammerCaches();
        world.BuildRelayCachesForTeam(team);
        world.CachedReaderCommsJam = new Dictionary<int, double>();
        world.CachedRelayPair = new Dictionary<(int DetectorId, int ReaderId), bool>();
        try
        {
            UpdateTeamCore(world, team, doc, table, myUnits);
        }
        finally
        {
            world.ClearPhaseCaches();
        }
    }

    private static void UpdateTeamCore(BattleWorld world, TeamId team, DoctrineSpec doc, FactionTrackTable table, List<UnitState> myUnits)
    {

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

        var mySurface = myUnits.Where(u => u.Spec.Domain == Domain.Surface && !u.IsStationarySite).ToList();
        var enemyHasHypersonicThreat = HasHypersonicThreat(world, enemyTeam);

        // Visible enemy surface tracks (available to at least one operational friendly surface/air unit)
        var surfaceEnemies = enemyTracks
            .Where(t => t.Domain == Domain.Surface && !t.IsMissionKilledObserved && t.Level >= TrackLevel.Coarse
                        && myUnits.Any(f => f.Spec.Domain != Domain.Subsurface && SensorSystem.GetEffectiveTrackLevel(world, f, t) >= TrackLevel.Coarse))
            .ToList();
        if (surfaceEnemies.Count > 0)
            table.LastSurfaceEnemySeenS = world.TimeS;

        var enemyDdgAlive = world.Scenario.StrictFogOfWar
            ? surfaceEnemies.Any(t => t.IsClassified && t.ObservedIsDdgOrIamd)
            : world.Units.Any(e => e.IsOperational && e.Team == enemyTeam && e.Spec.Domain == Domain.Surface
                && (e.Spec.RoleTags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || e.Spec.RoleTags.Contains("iamd", StringComparer.OrdinalIgnoreCase)));

        var ts = world.GetTacticalState(team);
        var postureProf = PostureRules.GetProfile(ts.Posture);

        // Tactical withdrawal evaluation (disproportionate fleet tonnage loss / collapse / outgunned winchester, posture-adjusted)
        if (world.Scenario.WithdrawalRules is { Enabled: true } wr && !world.TeamWithdrawing[(int)team])
        {
            var myLoss = world.ComputeCombatLossRatio(team, requireBdaConfirmed: false);
            var enemyLossEst = world.ComputeCombatLossRatio(enemyTeam, requireBdaConfirmed: true);
            var lossDelta = postureProf.WithdrawLossDelta;
            if (ts.Posture == TeamPosture.ConvoyEscort)
            {
                var allConvoys = world.Units.Where(u => u.Team == team && u.Spec.IsConvoy).ToList();
                var opConvoys = allConvoys.Count(u => u.IsOperational);
                var reqRatio = world.Scenario.MissionGoal?.RequiredSurvivalRatio ?? 0.0;
                var convoyStillViable = allConvoys.Count > 0
                    && (reqRatio > 0.0 ? (double)opConvoys / allConvoys.Count >= reqRatio : opConvoys >= 1);
                if (!convoyStillViable) lossDelta = 0.0;
            }
            var effMinLoss = System.Math.Clamp(wr.MinLossRatio + lossDelta, 0.18, 0.85);
            var effCollapse = System.Math.Clamp(wr.CollapseLossRatio + postureProf.WithdrawCollapseDelta, 0.30, 0.90);
            var effWinchesterLoss = ts.Posture == TeamPosture.RaiderStrike ? wr.WinchesterLossRatio * 0.75 : wr.WinchesterLossRatio;

            var disproportionate = myLoss >= effMinLoss && (myLoss - enemyLossEst) >= wr.MinLossGap;
            var collapse = myLoss >= effCollapse;
            var mySurfaceAshms = mySurface.Sum(s => s.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type == WeaponType.Ashm).Sum(kv => kv.Value)));
            var enemyArmedShips = world.Scenario.StrictFogOfWar
                ? surfaceEnemies.Count
                : world.Units.Count(e => e.IsOperational && e.Team == enemyTeam && e.Spec.Domain == Domain.Surface
                    && e.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Ashm)));
            var outgunnedWinchester = myLoss >= effWinchesterLoss && mySurfaceAshms == 0 && enemyArmedShips >= 2 && myLoss > enemyLossEst + 0.08;

            if (collapse || disproportionate || outgunnedWinchester)
            {
                world.TeamWithdrawing[(int)team] = true;
                world.TeamWithdrawStartedAtS[(int)team] = world.TimeS;
                table.ActiveSalvoPlan = null;
                var teamName = team == TeamId.TeamA ? world.Scenario.TeamA.Name : world.Scenario.TeamB.Name;
                world.LogEvent("fleet_withdraw", team, $"{teamName} ordered tactical withdrawal (combat loss {myLoss * 100.0:F0}% vs est. enemy {enemyLossEst * 100.0:F0}%) — abandoning sea-control axis");
            }
        }

        // Layer 3: Mid-battle FOW-safe adaptive playbook evaluation
        if (world.TickCount > 0 && !world.TeamWithdrawing[(int)team] && world.TimeS >= ts.NextEvalAtS)
            EvaluateAdaptivePlaybook(world, team, ts, doc, table, myUnits, mySurface, enemyTracks, surfaceEnemies);

        // Update Tier 1 Fleet Coordinated Time-on-Target Salvo Plan (mixed-weapon orders)
        if (world.TeamWithdrawing[(int)team])
            table.ActiveSalvoPlan = null;
        else
            UpdateFleetSalvoPlan(world, doc, table, myUnits, surfaceEnemies, enemyHasHypersonicThreat, enemyDdgAlive);

        var fleetGoal = surfaceEnemies.Count > 0
            ? RankSurfaceTargets(world, mySurface.Count > 0 ? mySurface[0].Pos : objPos, surfaceEnemies)[0].EstimatedPos
            : objPos;

        var hasActiveAirScout = myUnits.Any(u => u.Spec.Domain == Domain.Air && u.MaxRadarRangeM > 0 && u.RadarActive);
        var hasIsrUav = myUnits.Any(u => u.Spec.Domain == Domain.Air && u.Spec.IsIsr);
        var incomingSalvo = activeEnemyMunitions.Count > 0;
        var radarWakeRangeM = 180000.0 * (1.0 - 0.50 * doc.EmconAggressiveness);

        var flagshipDdg = mySurface
            .Where(s => s.Spec.IsDdgOrIamd)
            .OrderByDescending(s => s.Spec.DisplacementTons)
            .FirstOrDefault();

        var activeEnemyAirTracks = enemyTracks.Where(t => t.Domain == Domain.Air && !t.IsMissionKilledObserved).ToList();
        var freshEnemyAirTracks = activeEnemyAirTracks
            .Where(t => !t.IsDeadReckoned && (world.TimeS - t.LastUpdatedS) <= 8.0 && t.UncertaintyM <= 3200.0)
            .ToList();

        var enemyAirInSamRange = mySurface.Any(s =>
        {
            var samR = GetMaxSamRange(world, s);
            if (samR <= 0.0) return false;
            var samRSq = samR * samR;
            return activeEnemyAirTracks.Any(t => DistSq(s.Pos, t.EstimatedPos) <= samRSq
                                                 && SensorSystem.GetEffectiveTrackLevel(world, s, t) >= TrackLevel.Coarse);
        });

        var airWarnRadius = hasActiveAirScout ? 150000.0 : 210000.0;
        var airWarnRadiusSq = airWarnRadius * airWarnRadius;
        TrackEntry? nearestAirTrackToFleet = null;
        var nearestAirTrackDistSq = double.MaxValue;
        foreach (var t in activeEnemyAirTracks)
        {
            var minDSq = double.MaxValue;
            foreach (var s in mySurface)
            {
                var dSq = DistSq(s.Pos, t.EstimatedPos);
                if (dSq < minDSq) minDSq = dSq;
            }
            if (minDSq <= airWarnRadiusSq && minDSq < nearestAirTrackDistSq)
            {
                nearestAirTrackDistSq = minDSq;
                nearestAirTrackToFleet = t;
            }
        }
        if (nearestAirTrackToFleet is not null && nearestAirTrackToFleet.IsFalseGhost)
            RecordDrfmDistraction(world, mySurface.FirstOrDefault()?.Id ?? -1);
        var designatedPicketDdg = nearestAirTrackToFleet is not null
            ? mySurface
                .Where(s => s.Spec.IsDdgOrIamd && !s.Spec.IsCarrier && s.MaxRadarRangeM > 0)
                .OrderBy(s => s.Spec.IsStealth ? 1 : 0)
                .ThenBy(s => DistSq(s.Pos, nearestAirTrackToFleet.EstimatedPos))
                .FirstOrDefault()
            : null;
        var hasEscortDdgAlive = mySurface.Any(s => !s.Spec.IsCarrier && s.Spec.IsDdgOrIamd);

        var queuedInterceptsByMunId = new Dictionary<int, int>();
        foreach (var a in myUnits)
        {
            foreach (var pl in a.PendingLaunches)
            {
                if (pl.IsInterceptor)
                    queuedInterceptsByMunId[pl.InterceptTargetMunitionId] = queuedInterceptsByMunId.GetValueOrDefault(pl.InterceptTargetMunitionId) + 1;
            }
        }
        var hasFriendlyCarrier = mySurface.Any(f => f.Spec.IsCarrier);
        var fleetAnchor = mySurface.Count > 0
            ? new Vec2(mySurface.Average(f => f.Pos.X), mySurface.Average(f => f.Pos.Y))
            : objPos;
        var aewUnits = myUnits.Where(f => f.Spec.Domain == Domain.Air && f.Spec.IsAew).OrderBy(f => f.Id).ToList();
        var isrUnits = myUnits.Where(f => f.Spec.Domain == Domain.Air && f.Spec.IsIsr).ToList();

        var ctx = BuildTeamTickContext(world, team, myUnits, mySurface, flagshipDdg, enemyTracks, surfaceEnemies, activeEnemyMunitions, table, objPos, fleetAnchor);

        foreach (var u in myUnits)
        {
            if (u.IsAirbase)
                continue;
            if (u.IsCoastalTel)
            {
                UpdateCoastalTelAi(world, u, table, myUnits, surfaceEnemies);
            }
            else if (u.Spec.Domain == Domain.Surface)
            {
                UpdateSurfaceUnitAi(
                    world, doc, table, u, myUnits, mySurface, flagshipDdg, designatedPicketDdg, hasEscortDdgAlive,
                    enemyTracks, surfaceEnemies, activeEnemyMunitions, fleetGoal, objPos, hasActiveAirScout, incomingSalvo,
                    radarWakeRangeM, enemyAirInSamRange, nearestAirTrackToFleet is not null, enemyHasHypersonicThreat, enemyDdgAlive,
                    queuedInterceptsByMunId, activeEnemyAirTracks, ctx);
            }
            else if (u.Spec.Domain == Domain.Subsurface)
            {
                UpdateSubmarineAi(world, doc, table, u, myUnits, enemyTracks, activeEnemyMunitions, objPos, enemyDdgAlive, ctx);
            }
            else if (u.Spec.Domain == Domain.Air)
            {
                UpdateAirUnitAi(world, doc, table, u, myUnits, mySurface, hasFriendlyCarrier, fleetAnchor, aewUnits, isrUnits, enemyTracks, activeEnemyAirTracks, freshEnemyAirTracks, enemySamsTargetingUs, surfaceEnemies, objPos, hasIsrUav, ctx);
            }
        }
    }

    private sealed class TeamTickContext
    {
        public List<UnitState> FormShips = new();
        public Dictionary<int, int> FormShipIdx = new();
        public List<UnitState> DdgList = new();
        public Dictionary<int, int> DdgIdx = new();
        public List<UnitState> FrigateList = new();
        public Dictionary<int, int> FrigateIdx = new();
        public List<UnitState> EscortsNonCarrier = new();
        public List<UnitState> AliveConvoys = new();
        public List<UnitState> MyAliveSurfaceNonUsv = new();
        public List<UnitState> MySubs = new();
        public Dictionary<int, int> SubIdx = new();
        public List<UnitState> AirborneFighters = new();
        public Dictionary<int, int> FighterIdx = new();
        public List<UnitState> AirborneStrikers = new();
        public Dictionary<int, int> StrikerIdx = new();
        public List<UnitState> Bombers = new();
        public Dictionary<int, int> BomberIdx = new();
        public List<UnitState> Mpas = new();
        public Dictionary<int, int> MpaIdx = new();
        public Dictionary<int, int> IsrIdx = new();
        public Dictionary<int, List<UnitState>> EscortsByCarrierId = new();
        public Dictionary<string, List<UnitState>> SurfaceByTaskGroupId = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, List<UnitState>> SubsByTaskGroupId = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, int> InboundAndQueuedAshmByTarget = new();
        public int AswHeloCount;
        public double CapScreenDepth = 340000.0;
        public bool AllSurfaceWinchester;
        public bool FlagshipDdgWinchester;
        public List<TrackEntry> ActiveSubTracks = new();
        public List<TrackEntry> ClassifiedEnemyDdgs = new();
        public List<MunitionState> NonSubEnemyMunitions = new();
        public List<MunitionState> HeavyEnemyMunitions = new();
        public SubLaunchDatum? LatestFlamingDatum;
        public UnitState? CorvetteAnchorShip;
    }

    private static double DistSq(Vec2 a, Vec2 b)
    {
        var dx = a.X - b.X;
        var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    private static (TrackEntry? Track, double DistSq) FindNearestTrack(Vec2 pos, List<TrackEntry> tracks, double maxDistM = double.MaxValue)
    {
        TrackEntry? best = null;
        var bestSq = maxDistM < double.MaxValue ? maxDistM * maxDistM : double.MaxValue;
        for (var i = 0; i < tracks.Count; i++)
        {
            var t = tracks[i];
            var dSq = DistSq(pos, t.EstimatedPos);
            if (maxDistM < double.MaxValue ? dSq < bestSq : dSq < bestSq)
            {
                bestSq = dSq;
                best = t;
            }
        }
        return (best, bestSq);
    }

    private static Dictionary<int, int> BuildIndexMap(List<UnitState> list)
    {
        var map = new Dictionary<int, int>(list.Count);
        for (var i = 0; i < list.Count; i++)
            map[list[i].Id] = i;
        return map;
    }

    private static TeamTickContext BuildTeamTickContext(
        BattleWorld world,
        TeamId team,
        List<UnitState> myUnits,
        List<UnitState> mySurface,
        UnitState? flagshipDdg,
        List<TrackEntry> enemyTracks,
        List<TrackEntry> surfaceEnemies,
        List<MunitionState> activeEnemyMunitions,
        FactionTrackTable table,
        Vec2 objPos,
        Vec2 fleetAnchor)
    {
        var ctx = new TeamTickContext();
        foreach (var s in mySurface)
        {
            if (!s.Spec.IsUsv) ctx.FormShips.Add(s);
            if (s.Spec.IsDdgOrIamd)
            {
                ctx.DdgList.Add(s);
                if (!s.Spec.IsCarrier && !s.Spec.IsConvoy && !s.Spec.IsUsv)
                    ctx.EscortsNonCarrier.Add(s);
            }
            if (s.Spec.IsFrigate) ctx.FrigateList.Add(s);
            if (s.Spec.IsConvoy) ctx.AliveConvoys.Add(s);
            if (s.EscortCarrierUnitId > 0 && !s.Spec.IsCarrier && !s.Spec.IsConvoy && !s.Spec.IsUsv)
            {
                if (!ctx.EscortsByCarrierId.TryGetValue(s.EscortCarrierUnitId, out var elist))
                {
                    elist = new List<UnitState>();
                    ctx.EscortsByCarrierId[s.EscortCarrierUnitId] = elist;
                }
                elist.Add(s);
            }
            if (!string.IsNullOrEmpty(s.TaskGroupId) && !s.Spec.IsCarrier)
            {
                if (!ctx.SurfaceByTaskGroupId.TryGetValue(s.TaskGroupId, out var tlist))
                {
                    tlist = new List<UnitState>();
                    ctx.SurfaceByTaskGroupId[s.TaskGroupId] = tlist;
                }
                tlist.Add(s);
            }
        }
        foreach (var elist in ctx.EscortsByCarrierId.Values) elist.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var tlist in ctx.SurfaceByTaskGroupId.Values) tlist.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.FormShips.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.DdgList.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.FrigateList.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.EscortsNonCarrier.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.FormShipIdx = BuildIndexMap(ctx.FormShips);
        ctx.DdgIdx = BuildIndexMap(ctx.DdgList);
        ctx.FrigateIdx = BuildIndexMap(ctx.FrigateList);
        ctx.CorvetteAnchorShip = mySurface.FirstOrDefault(s => s.Spec.IsDdgOrIamd || s.Spec.IsFrigate);

        foreach (var u in world.Units)
        {
            if (u.Team == team && u.Spec.Domain == Domain.Surface && u.IsAlive && !u.IsStationarySite && !u.Spec.IsUsv)
                ctx.MyAliveSurfaceNonUsv.Add(u);
        }

        var isrList = new List<UnitState>();
        foreach (var u in myUnits)
        {
            if (u.Spec.Domain == Domain.Subsurface)
            {
                ctx.MySubs.Add(u);
                if (!string.IsNullOrEmpty(u.TaskGroupId))
                {
                    if (!ctx.SubsByTaskGroupId.TryGetValue(u.TaskGroupId, out var slist))
                    {
                        slist = new List<UnitState>();
                        ctx.SubsByTaskGroupId[u.TaskGroupId] = slist;
                    }
                    slist.Add(u);
                }
            }
            else if (u.Spec.Domain == Domain.Air)
            {
                if (u.Spec.IsBomber) ctx.Bombers.Add(u);
                if (u.Spec.IsMpa) ctx.Mpas.Add(u);
                if (u.Spec.IsIsr) isrList.Add(u);
                if (u.Spec.IsAsw) ctx.AswHeloCount++;
                if (u.AirState == AirMissionState.Airborne && u.Spec.IsFighter)
                {
                    ctx.AirborneFighters.Add(u);
                    if (u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type is WeaponType.Ashm or WeaponType.Arm)))
                        ctx.AirborneStrikers.Add(u);
                }
            }
        }
        ctx.MySubs.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var slist in ctx.SubsByTaskGroupId.Values) slist.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.AirborneFighters.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.AirborneStrikers.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.Bombers.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.Mpas.Sort((a, b) => a.Id.CompareTo(b.Id));
        isrList.Sort((a, b) => a.Id.CompareTo(b.Id));
        ctx.SubIdx = BuildIndexMap(ctx.MySubs);
        ctx.FighterIdx = BuildIndexMap(ctx.AirborneFighters);
        ctx.StrikerIdx = BuildIndexMap(ctx.AirborneStrikers);
        ctx.BomberIdx = BuildIndexMap(ctx.Bombers);
        ctx.MpaIdx = BuildIndexMap(ctx.Mpas);
        ctx.IsrIdx = BuildIndexMap(isrList);

        if (surfaceEnemies.Count == 0 && world.Scenario.WidthM >= 1000000.0 && ctx.AirborneFighters.Count > 0)
        {
            var toObj = (objPos - fleetAnchor).Normalized();
            if (toObj.LengthSquared < 0.01) toObj = new Vec2(team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
            var maxDepth = double.NegativeInfinity;
            var foundAnyCap = false;
            foreach (var f in ctx.AirborneFighters)
            {
                if (f.RemainingTotalAmmo() <= 0) continue;
                if (f.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type is WeaponType.Ashm or WeaponType.Arm))) continue;
                var d = Vec2.Dot(f.Pos - fleetAnchor, toObj);
                if (!foundAnyCap || d > maxDepth) { maxDepth = d; foundAnyCap = true; }
            }
            ctx.CapScreenDepth = foundAnyCap ? maxDepth : 340000.0;
        }

        ctx.AllSurfaceWinchester = true;
        foreach (var s in mySurface)
        {
            if (GetBestRemainingAshmRange(world, s) > 0)
            {
                ctx.AllSurfaceWinchester = false;
                break;
            }
        }
        ctx.FlagshipDdgWinchester = flagshipDdg is not null && GetBestRemainingAshmRange(world, flagshipDdg) <= 0;

        foreach (var t in enemyTracks)
        {
            if (t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved)
                ctx.ActiveSubTracks.Add(t);
        }
        foreach (var t in surfaceEnemies)
        {
            if ((!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsDdgOrIamd)
                ctx.ClassifiedEnemyDdgs.Add(t);
        }
        foreach (var m in activeEnemyMunitions)
        {
            if (!m.Spec.IsSubsurfaceWeapon)
            {
                m.PendingInterceptorIds.RemoveAll(id => world.GetMunition(id) is not { IsActive: true });
                ctx.NonSubEnemyMunitions.Add(m);
            }
            var isObsHeavy = world.Db.Constants.ObservableOnlyTewa
                ? (m.Spec.IsSubsurfaceWeapon || Atmosphere.TrueMach(m.SpeedMps, m.Z) >= 4.0 || m.Z >= 24000.0 || m.DetectedBySbirs)
                : (m.Spec.IsHypersonic || m.Spec.IsBallistic || m.Spec.IsSubsurfaceWeapon);
            if (isObsHeavy)
                ctx.HeavyEnemyMunitions.Add(m);
        }
        if (table.FlamingDatums.Count > 0)
        {
            var latest = table.FlamingDatums[0];
            for (var i = 1; i < table.FlamingDatums.Count; i++)
                if (table.FlamingDatums[i].TimeS > latest.TimeS) latest = table.FlamingDatums[i];
            ctx.LatestFlamingDatum = latest;
        }
        if (world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0)
        {
            for (var i = 0; i < world.Munitions.Count; i++)
            {
                var m = world.Munitions[i];
                if (!m.IsActive || m.Team != team || m.IsInterceptor || m.IsAntiAirUnitSam || m.TargetUnitId <= 0) continue;
                ctx.InboundAndQueuedAshmByTarget[m.TargetUnitId] = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(m.TargetUnitId) + 1;
            }
            for (var i = 0; i < myUnits.Count; i++)
            {
                var pending = myUnits[i].PendingLaunches;
                for (var p = 0; p < pending.Count; p++)
                {
                    var pl = pending[p];
                    if (pl.IsInterceptor || pl.IsAntiAirUnitSam || pl.TargetUnitId <= 0) continue;
                    ctx.InboundAndQueuedAshmByTarget[pl.TargetUnitId] = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(pl.TargetUnitId) + 1;
                }
            }
        }
        return ctx;
    }

    private static int GetCampaignTargetSalvoCap(TrackEntry tgt)
    {
        if (string.Equals(tgt.ObservedRoleClass, "carrier", StringComparison.OrdinalIgnoreCase)) return 24;
        if (tgt.ObservedIsCapitalOrDdg) return 16;
        if (tgt.ObservedIsUsv) return 4;
        return 10;
    }

    private static void EvaluateAdaptivePlaybook(
        BattleWorld world,
        TeamId team,
        TeamTacticalState ts,
        DoctrineSpec doc,
        FactionTrackTable table,
        List<UnitState> myUnits,
        List<UnitState> mySurface,
        List<TrackEntry> enemyTracks,
        List<TrackEntry> surfaceEnemies)
    {
        ts.NextEvalAtS = world.TimeS + 75.0;
        var canSwitch = world.TimeS - ts.LastSwitchAtS >= 240.0 && ts.SwitchCount < 3;
        var teamName = team == TeamId.TeamA ? world.Scenario.TeamA.Name : world.Scenario.TeamB.Name;
        var prefix = team + "|";

        var prof = PostureRules.GetProfile(ts.Posture);

        void SwitchPlaybook(OperationalPlaybook next, string reason, bool allowEmergencyOverride = false)
        {
            if (ts.ActivePlaybook == next || !canSwitch) return;
            if (!allowEmergencyOverride && !PostureRules.IsPlaybookAllowed(ts.Posture, next)) return;
            if (ts.Posture == TeamPosture.StealthBreakout && next is OperationalPlaybook.IslandShadowAmbush or OperationalPlaybook.AswHunterKiller) return;
            var prev = ts.ActivePlaybook;
            ts.ActivePlaybook = next;
            ts.LastSwitchAtS = world.TimeS;
            ts.SwitchCount++;
            canSwitch = false;
            var msg = $"{teamName} switched playbook {prev} -> {next} ({reason})";
            ts.SwitchHistory.Add($"t={world.TimeS:F0}s: {prev}->{next} ({reason})");
            world.LogEvent("playbook_switch", team, msg);
        }

        // Trigger A: AEW wiped or heavy air attrition (>= 45% fighters lost; exclude un-arrived reserve echelons!)
        var aliveAew = myUnits.Count(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase));
        var pendingAew = world.Units.Count(u => u.Team == team && !u.HasArrived && u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase));
        var aliveFighters = myUnits.Count(u => u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("fighter", StringComparer.OrdinalIgnoreCase));
        var pendingFighters = world.Units.Count(u => u.Team == team && !u.HasArrived && u.Spec.Domain == Domain.Air && u.Spec.RoleTags.Contains("fighter", StringComparer.OrdinalIgnoreCase));
        var effAew = aliveAew + pendingAew;
        var effFighters = aliveFighters + pendingFighters;
        var aliveAir = myUnits.Count(u => u.Spec.Domain == Domain.Air);
        var hasCarrier = mySurface.Any(s => s.Spec.RoleTags.Contains("carrier", StringComparer.OrdinalIgnoreCase));
        if ((ts.InitialAewCount > 0 && effAew == 0)
            || (ts.InitialAirCombatCount >= 4 && effFighters / (double)ts.InitialAirCombatCount <= 0.55))
        {
            ts.DefensiveCapMode = true;
            if (ts.ActivePlaybook is not (OperationalPlaybook.IslandShadowAmbush or OperationalPlaybook.BastionDefense or OperationalPlaybook.EmconAmbush or OperationalPlaybook.SubmarineWolfpack))
            {
                var why = ts.InitialAewCount > 0 && effAew == 0 ? "all AEW lost" : $"fighter attrition {(1.0 - effFighters / (double)System.Math.Max(ts.InitialAirCombatCount, 1)) * 100.0:F0}%";
                var nextA = world.Scenario.Islands.Count > 0 && mySurface.Count > 0
                    ? OperationalPlaybook.IslandShadowAmbush
                    : (hasCarrier && world.Rng.Chance(0.5) ? OperationalPlaybook.BastionDefense : OperationalPlaybook.EmconAmbush);
                SwitchPlaybook(nextA, why, allowEmergencyOverride: true);
            }
        }

        // Trigger B: High observed enemy SAM/IAMD intercept rate against own AShM/ARM salvos
        var ownFired = 0;
        var ownIntercepted = 0;
        foreach (var kv in world.WeaponStatsByTeamAndId)
        {
            if (!kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            if (kv.Value.Type is "ashm" or "arm")
            {
                ownFired += kv.Value.Fired;
                ownIntercepted += kv.Value.SamIntercepted;
            }
        }
        if (!ts.SurfaceHoldBackMode
            && (mySurface.Count > 0 || aliveAir > 0)
            && ts.ActivePlaybook is not (OperationalPlaybook.SeadBaitAndStrike or OperationalPlaybook.SaturationAlphaStrike or OperationalPlaybook.FlankPincer)
            && ownFired >= 10 && (double)ownIntercepted / ownFired >= 0.55)
        {
            var hasArmOrMixed = myUnits.Any(u => u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Arm)))
                                || (myUnits.Any(u => u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].IsHypersonic)))
                                    && myUnits.Any(u => u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Ashm && !world.Db.Weapons[kv.Key].IsHypersonic))));
            OperationalPlaybook nextPb;
            if (hasArmOrMixed && PostureRules.IsPlaybookAllowed(ts.Posture, OperationalPlaybook.SeadBaitAndStrike))
                nextPb = OperationalPlaybook.SeadBaitAndStrike;
            else if (mySurface.Count >= 3 && PostureRules.IsPlaybookAllowed(ts.Posture, OperationalPlaybook.SaturationAlphaStrike) && world.Rng.Chance(0.5))
                nextPb = OperationalPlaybook.SaturationAlphaStrike;
            else
                nextPb = OperationalPlaybook.FlankPincer;
            SwitchPlaybook(nextPb, $"high enemy SAM intercept {100.0 * ownIntercepted / ownFired:F0}% ({ownIntercepted}/{ownFired})");
        }

        // Trigger C: Surface ships winchester on AShMs while subs or air remain armed
        var mySurfaceAshms = mySurface.Sum(s => s.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type == WeaponType.Ashm).Sum(kv => kv.Value)));
        var aliveSubs = myUnits.Count(u => u.Spec.Domain == Domain.Subsurface);
        var subAmmo = myUnits.Where(u => u.Spec.Domain == Domain.Subsurface).Sum(u => u.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type is WeaponType.Ashm or WeaponType.Torpedo).Sum(kv => kv.Value)));
        var airAshm = myUnits.Where(u => u.Spec.Domain == Domain.Air).Sum(u => u.Mounts.Sum(m => m.Ammo.Where(kv => world.Db.Weapons[kv.Key].Type is WeaponType.Ashm or WeaponType.Arm).Sum(kv => kv.Value)));
        if (mySurface.Count > 0 && mySurfaceAshms == 0 && (subAmmo > 0 || airAshm > 0) && ts.Posture != TeamPosture.StraitBreakout)
        {
            ts.SurfaceHoldBackMode = true;
            if (subAmmo > 0 && aliveSubs >= 2)
            {
                if (ts.ActivePlaybook != OperationalPlaybook.SubmarineWolfpack)
                    SwitchPlaybook(OperationalPlaybook.SubmarineWolfpack, "surface AShM winchester, shifting strike to submarine wolfpack");
            }
            else if (ts.ActivePlaybook is not (OperationalPlaybook.EmconAmbush or OperationalPlaybook.BastionDefense or OperationalPlaybook.FlankPincer or OperationalPlaybook.IslandShadowAmbush))
            {
                SwitchPlaybook(OperationalPlaybook.EmconAmbush, "surface AShM winchester, shifting strike to sub/air");
            }
        }

        // Trigger D: Persistent enemy AEW/ISR spotted on own FOW tracks while searching & healthy (passive/standard posture only; no re-entry or C<->D bounce)
        var enemyHvaaSpotted = enemyTracks.Any(t =>
            t.Domain == Domain.Air && !t.IsMissionKilledObserved
            && (!world.Scenario.StrictFogOfWar || t.IsClassified)
            && (world.TimeS - t.FirstDetectedS) >= 180.0
            && t.ObservedIsAewOrIsr);
        if (enemyHvaaSpotted
            && !ts.DefensiveCapMode && !ts.SurfaceHoldBackMode
            && !ts.SwitchHistory.Any(h => h.Contains("->CounterIsrSweep", StringComparison.Ordinal))
            && world.TimeS >= 1050.0 && surfaceEnemies.Count == 0
            && aliveFighters >= 4
            && (ts.InitialAirCombatCount == 0 || aliveFighters / (double)ts.InitialAirCombatCount >= 0.60)
            && ts.ActivePlaybook is OperationalPlaybook.StandardDoctrine or OperationalPlaybook.BastionDefense or OperationalPlaybook.EmconAmbush)
        {
            SwitchPlaybook(OperationalPlaybook.CounterIsrSweep, "enemy AEW/ISR spotted — launching counter-ISR sweep");
        }

        // Trigger E: Subsurface threat detected on own FOW tracks or >= 2 recent FlamingDatums within 600s -> AswHunterKiller
        // (gated strictly to surface/air ASW assets so pure-sub forces do not switch into surface hunter-killer doctrine)
        var hasAswAssets = mySurface.Any(u =>
                u.Sensors.Any(s => s.Type == SensorType.TowedSonar)
                || u.Spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase))
            || myUnits.Any(u => u.Spec.Domain == Domain.Air
                && (u.Spec.RoleTags.Contains("mpa", StringComparer.OrdinalIgnoreCase)
                    || u.Spec.RoleTags.Contains("helo", StringComparer.OrdinalIgnoreCase)));
        var teamAnchor = new Vec2(
            team == TeamId.TeamA ? world.Scenario.TeamA.AnchorXM : world.Scenario.TeamB.AnchorXM,
            team == TeamId.TeamA ? world.Scenario.TeamA.AnchorYM : world.Scenario.TeamB.AnchorYM);
        var subThreatSeen = enemyTracks.Any(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved)
                            || table.FlamingDatums.Count(d => world.TimeS - d.TimeS <= 600.0 && Vec2.Distance(d.Pos, teamAnchor) <= 280000.0) >= 2;
        if (hasAswAssets && subThreatSeen
            && !ts.DefensiveCapMode && !ts.SurfaceHoldBackMode
            && ts.ActivePlaybook is not (OperationalPlaybook.AswHunterKiller or OperationalPlaybook.EmconAmbush or OperationalPlaybook.IslandShadowAmbush or OperationalPlaybook.BastionDefense or OperationalPlaybook.SubmarineWolfpack))
        {
            SwitchPlaybook(OperationalPlaybook.AswHunterKiller, "subsurface threat detected — shifting to ASW hunter-killer");
        }

        // Trigger F: Bastion hold stalemate breakout (only for non-defensive-anchor postures while fleet is combat-healthy)
        if (ts.ActivePlaybook == OperationalPlaybook.BastionDefense
            && !prof.HoldDefensiveAnchor
            && !ts.DefensiveCapMode && !ts.SurfaceHoldBackMode
            && world.TimeS >= 1200.0 && surfaceEnemies.Count == 0)
        {
            var nextF = mySurface.Count >= 4 ? OperationalPlaybook.DistributedVanguard : OperationalPlaybook.FlankPincer;
            SwitchPlaybook(nextF, "bastion hold stalemate — shifting to active advance");
        }

        // Trigger F2: Late-game clock & objective deficit breakout (avoid timing out in passive posture while trailing)
        if (world.Scenario.ObjectiveZone is not null
            && world.TimeS >= world.Scenario.MaxMatchDurationS * 0.65
            && !ts.AsymmetricAmbushMode && !ts.SurfaceHoldBackMode
            && mySurfaceAshms > 0
            && ts.ActivePlaybook is OperationalPlaybook.BastionDefense or OperationalPlaybook.EmconAmbush or OperationalPlaybook.IslandShadowAmbush)
        {
            var myObjScore = team == TeamId.TeamA ? world.ObjectiveScoreA : world.ObjectiveScoreB;
            var enemyObjScore = team == TeamId.TeamA ? world.ObjectiveScoreB : world.ObjectiveScoreA;
            if (enemyObjScore - myObjScore > 25.0)
            {
                var nextF2 = mySurface.Count >= 4 ? OperationalPlaybook.DistributedVanguard : OperationalPlaybook.FlankPincer;
                SwitchPlaybook(nextF2, $"late-game objective deficit ({myObjScore:F0} vs {enemyObjScore:F0}) — shifting to active push");
            }
        }

        // Trigger G: Strict-FOW Asymmetric Ambush Posture ("rình cắn trộm") when early withdrawal is disabled
        if (world.Scenario.WithdrawalRules is not { Enabled: true } && !ts.AsymmetricAmbushMode)
        {
            var enemyTeam = team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var myLoss = world.ComputeCombatLossRatio(team, requireBdaConfirmed: false);
            var enemyLossEst = world.ComputeCombatLossRatio(enemyTeam, requireBdaConfirmed: true);
            var aliveCarriers = mySurface.Count(s => s.Spec.IsCarrier);
            var pendingCarriers = world.Units.Count(u => u.Team == team && !u.HasArrived && u.Spec.Domain == Domain.Surface && !u.IsStationarySite && u.Spec.IsCarrier);
            var aliveDdgs = mySurface.Count(s => s.Spec.IsDdgOrIamd);
            var pendingDdgs = world.Units.Count(u => u.Team == team && !u.HasArrived && u.Spec.Domain == Domain.Surface && !u.IsStationarySite && u.Spec.IsDdgOrIamd);
            var effCarriers = aliveCarriers + pendingCarriers;
            var effDdgs = aliveDdgs + pendingDdgs;
            var lostCv = ts.InitialCarrierCount > 0 && effCarriers < ts.InitialCarrierCount && myLoss >= 0.24;
            var parityBroken = myLoss >= 0.35 && (myLoss - enemyLossEst) >= 0.14;
            var ddgDepleted = ts.InitialDdgCount >= 4 && effDdgs <= (int)System.Math.Floor(ts.InitialDdgCount * 0.35);

            if (lostCv || parityBroken || ddgDepleted)
            {
                ts.AsymmetricAmbushMode = true;
                ts.AsymmetricAmbushSinceS = world.TimeS;
                ts.DefensiveCapMode = true;
                ts.SurfaceHoldBackMode = true;
                var ambushReason = lostCv
                    ? $"carrier lost ({effCarriers}/{ts.InitialCarrierCount} left), combat loss {myLoss * 100.0:F0}% vs est. enemy {enemyLossEst * 100.0:F0}%"
                    : (parityBroken
                        ? $"frontal parity broken (loss {myLoss * 100.0:F0}% vs est. enemy {enemyLossEst * 100.0:F0}%)"
                        : $"IAMD screen depleted ({effDdgs}/{ts.InitialDdgCount} DDGs left)");
                var nextG = world.Scenario.Islands.Count > 0 && mySurface.Count > 0
                    ? OperationalPlaybook.IslandShadowAmbush
                    : OperationalPlaybook.EmconAmbush;
                var prevG = ts.ActivePlaybook;
                ts.ActivePlaybook = nextG;
                ts.LastSwitchAtS = world.TimeS;
                ts.SwitchCount++;
                ts.SwitchHistory.Add($"t={world.TimeS:F0}s: {prevG}->{nextG} (ambush_posture: {ambushReason})");
                var postureMsg = prevG == nextG
                    ? $"{teamName} activated asymmetric ambush posture ({nextG}: {ambushReason}) — deep EMCON, standoff shoot-and-scoot, sub sea-denial"
                    : $"{teamName} shifted to asymmetric ambush posture {prevG} -> {nextG} ({ambushReason}) — deep EMCON, standoff shoot-and-scoot, sub sea-denial";
                world.LogEvent("ambush_posture", team, postureMsg);
            }
        }

        _ = doc;
    }

    private static void UpdateSurfaceUnitAi(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<UnitState> myUnits,
        List<UnitState> mySurface,
        UnitState? flagshipDdg,
        UnitState? designatedPicketDdg,
        bool hasEscortDdgAlive,
        List<TrackEntry> enemyTracks,
        List<TrackEntry> surfaceEnemies,
        List<MunitionState> activeEnemyMunitions,
        Vec2 fleetGoal,
        Vec2 objPos,
        bool hasActiveAirScout,
        bool incomingSalvo,
        double radarWakeRangeM,
        bool enemyAirInSamRange,
        bool enemyAirCloseThreat,
        bool enemyHasHypersonicThreat,
        bool enemyDdgAlive,
        Dictionary<int, int> queuedInterceptsByMunId,
        List<TrackEntry> activeEnemyAirTracks,
        TeamTickContext ctx)
    {
        var isDdg = u.Spec.IsDdgOrIamd;
        var isCarrier = u.Spec.IsCarrier;
        var isConvoy = u.Spec.IsConvoy;
        var isFrigate = u.Spec.IsFrigate;
        var isCorvette = u.Spec.IsCorvette;
        var isUsv = u.Spec.IsUsv;
        var isAsw = u.Spec.IsAsw;
        var ts = world.GetTacticalState(u.Team);
        var postureProf = PostureRules.GetProfile(ts.Posture);
        var mg = world.Scenario.MissionGoal;
        var isConvoyEscortTeam = ts.Posture == TeamPosture.ConvoyEscort
                                 || (mg is not null && string.Equals(mg.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase)
                                     && (string.Equals(mg.AttackerTeam, "team_a", StringComparison.OrdinalIgnoreCase) ? TeamId.TeamA : TeamId.TeamB) == u.Team);
        var isBreakoutTeam = ts.Posture == TeamPosture.StraitBreakout
                             || (mg is not null && string.Equals(mg.Profile, "strait_breakout", StringComparison.OrdinalIgnoreCase)
                                 && (string.Equals(mg.AttackerTeam, "team_a", StringComparison.OrdinalIgnoreCase) ? TeamId.TeamA : TeamId.TeamB) == u.Team);
        var aliveConvoys = ctx.AliveConvoys;
        var escortsNonCarrier = ctx.EscortsNonCarrier;
        var isLeadPicket = escortsNonCarrier.Count > 0 && u.Id == escortsNonCarrier[0].Id;
        var isFeintPicket = ts.ActivePlaybook == OperationalPlaybook.FeintAndFlank && escortsNonCarrier.Count >= 2 && isLeadPicket;

        // 1. EMCON & Active Jamming policy (wired to doc.EmconAggressiveness + Tier 1 CEC umbrella + Playbook blink/feint)
        var wakeSq = radarWakeRangeM * radarWakeRangeM;
        var closeToEnemyEmcon = false;
        for (var i = 0; i < surfaceEnemies.Count; i++)
        {
            if (DistSq(u.Pos, surfaceEnemies[i].EstimatedPos) < wakeSq) { closeToEnemyEmcon = true; break; }
        }
        var closeThreatEmcon = false;
        var localIncomingSalvo = world.Scenario.WidthM < 1000000.0 ? incomingSalvo : false;
        var obsOnlyTewa = world.Db.Constants.ObservableOnlyTewa;
        for (var i = 0; i < activeEnemyMunitions.Count; i++)
        {
            var m = activeEnemyMunitions[i];
            var dSq = DistSq(u.Pos, m.Pos);
            if (!localIncomingSalvo)
            {
                var wakeR = (m.Spec.IsHypersonic || m.Spec.IsBallistic) ? 280000.0 : 160000.0;
                if (dSq <= wakeR * wakeR) localIncomingSalvo = true;
            }
            var tti55R = System.Math.Min(165000.0, System.Math.Max(m.SpeedMps, 200.0) * 55.0);
            var checkR = System.Math.Max(75000.0, tti55R);
            if (dSq < checkR * checkR)
            {
                if (dSq < 55000.0 * 55000.0) { closeThreatEmcon = true; break; }
                if (!obsOnlyTewa)
                {
                    if (m.TargetUnitId == u.Id) { closeThreatEmcon = true; break; }
                }
                else
                {
                    var d = System.Math.Sqrt(dSq);
                    var rel = u.Pos - m.Pos;
                    var vDir = Vec2.FromAngle(m.HeadingRad);
                    var closing = Vec2.Dot(vDir, rel) / System.Math.Max(d, 1.0);
                    var cross = System.Math.Abs(rel.X * vDir.Y - rel.Y * vDir.X);
                    if (closing >= 0.70 && cross <= (d > 75000.0 ? 25000.0 : 15000.0)) { closeThreatEmcon = true; break; }
                }
            }
        }
        if (u.EmconOffUntilS <= world.TimeS && u.RadarGlitchUntilS <= world.TimeS && u.MaxRadarRangeM > 0)
        {
            var alliedTier1DdgEmitting = !isDdg && world.EffectiveCecTier(u) == 1
                                         && flagshipDdg is not null && flagshipDdg.RadarActive && world.EffectiveCecTier(flagshipDdg) == 1
                                         && Vec2.Distance(u.Pos, flagshipDdg.Pos) < 60000.0;

            bool wantRadar;
            if (world.Scenario.StrictFogOfWar)
            {
                if (isConvoy)
                    wantRadar = closeThreatEmcon || (!hasEscortDdgAlive && mySurface.Count <= 1);
                else if (isCarrier)
                    wantRadar = closeThreatEmcon || (!hasEscortDdgAlive && (localIncomingSalvo || closeToEnemyEmcon || enemyAirCloseThreat));
                else if (ts.AsymmetricAmbushMode && !isConvoy)
                {
                    var ambushBlink = isLeadPicket && surfaceEnemies.Count == 0
                                      && ((world.TimeS + u.RadarBlinkPhaseS) % (ts.BlinkCycleS * 1.4)) < (ts.BlinkDurationS * 0.8);
                    wantRadar = localIncomingSalvo || closeThreatEmcon || ambushBlink;
                }
                else if (isFeintPicket && world.TimeS >= 45.0)
                    wantRadar = true; // Feint picket radiates openly to draw CAP/SAM attention
                else if (isDdg && ts.ActivePlaybook is OperationalPlaybook.EmconAmbush or OperationalPlaybook.IslandShadowAmbush && world.TimeS >= 45.0)
                {
                    var cycle = ts.ActivePlaybook == OperationalPlaybook.IslandShadowAmbush ? ts.BlinkCycleS * 1.25 : ts.BlinkCycleS;
                    var blinkOn = isLeadPicket && ((world.TimeS + u.RadarBlinkPhaseS) % cycle) < ts.BlinkDurationS;
                    wantRadar = localIncomingSalvo || closeThreatEmcon || (ts.ActivePlaybook == OperationalPlaybook.IslandShadowAmbush && closeToEnemyEmcon) || blinkOn;
                }
                else if (isDdg && ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard && world.TimeS >= 45.0)
                {
                    var vanguardBlink = isLeadPicket && ((world.TimeS + u.RadarBlinkPhaseS) % (ts.BlinkCycleS * 0.85)) < (ts.BlinkDurationS * 1.25);
                    wantRadar = localIncomingSalvo || closeToEnemyEmcon || closeThreatEmcon || vanguardBlink;
                }
                else if (isDdg && ts.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack && world.TimeS >= 120.0 && surfaceEnemies.Count == 0)
                {
                    // Lead DDG radiates as an anvil/lure to pull enemy escorts away from silent submarine wolfpack
                    wantRadar = isLeadPicket || localIncomingSalvo || closeThreatEmcon;
                }
                else if ((isFrigate || isCorvette)
                         && (ts.ActivePlaybook is OperationalPlaybook.IslandShadowAmbush or OperationalPlaybook.EmconAmbush
                             || ts.Posture is TeamPosture.LittoralAmbush or TeamPosture.BastionHold))
                {
                    wantRadar = localIncomingSalvo || closeThreatEmcon || closeToEnemyEmcon;
                }
                else if (isDdg)
                {
                    var picketBlink = world.TimeS >= 45.0 && doc.EmconAggressiveness >= 0.50 && isLeadPicket && surfaceEnemies.Count == 0
                                      && ((world.TimeS + u.RadarBlinkPhaseS) % (ts.BlinkCycleS * 1.15)) < ts.BlinkDurationS;
                    wantRadar = localIncomingSalvo || closeToEnemyEmcon || closeThreatEmcon || picketBlink
                                || (designatedPicketDdg is not null && u.Id == designatedPicketDdg.Id && enemyAirCloseThreat)
                                || doc.EmconAggressiveness < 0.30;
                }
                else if (alliedTier1DdgEmitting && !closeThreatEmcon)
                    wantRadar = false;
                else
                    wantRadar = localIncomingSalvo || closeToEnemyEmcon || closeThreatEmcon || (!hasActiveAirScout && doc.EmconAggressiveness < 0.35);
            }
            else if (isDdg)
                wantRadar = localIncomingSalvo || !hasActiveAirScout || closeToEnemyEmcon || enemyAirInSamRange || doc.EmconAggressiveness < 0.40;
            else if (alliedTier1DdgEmitting && !closeThreatEmcon)
                wantRadar = false;
            else
                wantRadar = localIncomingSalvo || !hasActiveAirScout || closeToEnemyEmcon || closeThreatEmcon || doc.EmconAggressiveness < 0.40;

            ApplyEmconRadarTransition(world, doc, u, wantRadar, threatAlarm: localIncomingSalvo || closeThreatEmcon);
        }

        if (u.Spec.DecoysEw.EwJamPower > 0.0 && u.SensorHealthRatio > 0.05 && u.JammingOffUntilS <= world.TimeS)
        {
            u.JammingActive = world.Scenario.StrictFogOfWar
                ? (localIncomingSalvo || closeThreatEmcon || closeToEnemyEmcon)
                : true;
        }
        else if (u.JammingOffUntilS > world.TimeS || u.SensorHealthRatio <= 0.05)
        {
            u.JammingActive = false;
        }

        // 2. Dynamic Towed Sonar toggle (wired to doc.AswCaution, 60s hysteresis)
        var hasTowed = u.Sensors.Any(s => s.Type == SensorType.TowedSonar);
        var bestAshmRange = GetBestRemainingAshmRange(world, u);
        var subTracks = ctx.ActiveSubTracks;
        var nearSubOrDatum = false;
        const double nearSubSq = 110000.0 * 110000.0;
        for (var i = 0; i < subTracks.Count; i++)
            if (DistSq(u.Pos, subTracks[i].EstimatedPos) < nearSubSq) { nearSubOrDatum = true; break; }
        if (!nearSubOrDatum)
        {
            for (var i = 0; i < table.FlamingDatums.Count; i++)
                if (DistSq(u.Pos, table.FlamingDatums[i].Pos) < nearSubSq) { nearSubOrDatum = true; break; }
        }
        var distToGoal = Vec2.Distance(u.Pos, fleetGoal);
        var needSprintToRange = surfaceEnemies.Count > 0 && bestAshmRange > 0 && distToGoal > bestAshmRange * 0.96;

        if (hasTowed && world.TimeS >= u.TowedTransitionUntilS)
        {
            var deployDist = 175000.0 * (0.65 + 0.45 * doc.AswCaution);
            if (ts.ActivePlaybook == OperationalPlaybook.AswHunterKiller) deployDist *= 1.25;
            var sprintDriftActive = ts.ActivePlaybook == OperationalPlaybook.AswHunterKiller
                                    && (isAsw || isFrigate)
                                    && (surfaceEnemies.Count == 0 || distToGoal > 100000.0);
            bool wantTowed;
            if (world.TeamWithdrawing[(int)u.Team])
            {
                wantTowed = false;
            }
            else if (sprintDriftActive && !nearSubOrDatum)
            {
                var phase = ((world.TimeS + ts.SprintDriftPhaseS) % System.Math.Max(ts.SprintDriftCycleS, 120.0)) / System.Math.Max(ts.SprintDriftCycleS, 120.0);
                wantTowed = phase >= 0.55; // ~55% sprint (stowed), ~45% quiet drift (deployed)
            }
            else
            {
                wantTowed = nearSubOrDatum || (isAsw && distToGoal < deployDist && !needSprintToRange);
                if (surfaceEnemies.Count == 0 && Vec2.Distance(u.Pos, objPos) > 80000.0 && !nearSubOrDatum)
                    wantTowed = false;
            }

            if (wantTowed != u.TowedSonarDeployed)
            {
                u.TowedSonarDeployed = wantTowed;
                u.TowedTransitionUntilS = world.TimeS + 60.0;
            }
        }

        // 3. Maneuvering & Formation (wired to doc.RiskTolerance, doc.SwarmPriority)
        MunitionState? nearHeavyThreat = null;
        var nearHeavyDistSq = 55000.0 * 55000.0;
        for (var i = 0; i < ctx.HeavyEnemyMunitions.Count; i++)
        {
            var hm = ctx.HeavyEnemyMunitions[i];
            var dSq = DistSq(u.Pos, hm.Pos);
            if (dSq < nearHeavyDistSq) { nearHeavyDistSq = dSq; nearHeavyThreat = hm; }
        }

        // UNREP seeking & station-keeping (opt-in CampaignLogistics)
        var clUnrep = world.Scenario.CampaignLogistics;
        var handledUnrep = false;
        if (clUnrep is { Enabled: true, EnableUnrep: true } && !isCarrier && !isConvoy && !isUsv && !u.IsStationarySite && !world.TeamWithdrawing[(int)u.Team])
        {
            if (u.UnrepTargetHvuId <= 0 && u.InitialTotalAmmo > 0 && (double)u.RemainingTotalAmmo() / u.InitialTotalAmmo <= clUnrep.UnrepTriggerAmmoRatio)
            {
                var bestHvu = mySurface
                    .Where(s => s.Spec.IsConvoy && s.IsOperational && s.UnrepSupplyUnits >= 20)
                    .OrderBy(s => Vec2.Distance(u.Pos, s.Pos))
                    .FirstOrDefault();
                if (bestHvu is not null)
                {
                    u.UnrepTargetHvuId = bestHvu.Id;
                    u.UnrepCompleteAtS = -1.0;
                    world.LogEvent("unrep_start", u.Team, $"{u.Callsign} detaching for UNREP at {bestHvu.Callsign} (ammo={u.RemainingTotalAmmo()}/{u.InitialTotalAmmo})");
                }
            }
            if (u.UnrepTargetHvuId > 0)
            {
                var hvu = world.GetUnit(u.UnrepTargetHvuId);
                if (hvu is null || !hvu.IsOperational || hvu.UnrepSupplyUnits <= 0)
                {
                    u.UnrepTargetHvuId = -1;
                    u.UnrepCompleteAtS = -1.0;
                }
                else
                {
                    var dHvu = Vec2.Distance(u.Pos, hvu.Pos);
                    if (dHvu <= 12000.0)
                    {
                        u.TargetHeadingRad = hvu.HeadingRad;
                        u.TargetSpeedMps = hvu.SpeedMps;
                        if (u.UnrepCompleteAtS < 0.0)
                            u.UnrepCompleteAtS = world.TimeS + clUnrep.UnrepDurationS;
                    }
                    else
                    {
                        u.TargetHeadingRad = (hvu.Pos - u.Pos).AngleRad;
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                    }
                    handledUnrep = true;
                }
            }
        }

        if (handledUnrep)
        {
            // Keep position alongside HVU while still permitting defensive TEWA below
        }
        else if (isConvoy && mg is not null)
        {
            var goalPt = new Vec2(mg.GoalX, mg.GoalY);
            u.TargetHeadingRad = (goalPt - u.Pos).AngleRad;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
        }
        else if (isConvoyEscortTeam && aliveConvoys.Count > 0 && !world.TeamWithdrawing[(int)u.Team] && !isUsv)
        {
            // Escorts stay anchored around the live convoy centroid!
            var cPos = new Vec2(aliveConvoys.Average(c => c.Pos.X), aliveConvoys.Average(c => c.Pos.Y));
            var goalPt = new Vec2(mg!.GoalX, mg.GoalY);
            var toGoal = (goalPt - cPos).Normalized();
            if (toGoal.LengthSquared < 0.01) toGoal = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
            var perp = new Vec2(-toGoal.Y, toGoal.X);
            var escorts = mySurface.Where(s => !s.Spec.RoleTags.Contains("convoy", StringComparer.OrdinalIgnoreCase) && !s.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).OrderBy(s => s.Id).ToList();
            var idx = System.Math.Max(0, escorts.FindIndex(s => s.Id == u.Id));
            var lateral = (idx - (escorts.Count - 1) * 0.5) * 14000.0;
            var forward = isFrigate ? 22000.0 : 12000.0;
            var screenPt = cPos + toGoal * forward + perp * lateral;
            var dScreen = Vec2.Distance(u.Pos, screenPt);
            u.TargetHeadingRad = dScreen > 4000.0 ? (screenPt - u.Pos).AngleRad : toGoal.AngleRad;
            u.TargetSpeedMps = dScreen > 7000.0 ? u.Spec.MaxSpeedMps : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : System.Math.Max(aliveConvoys[0].Spec.CruiseSpeedMps, 9.5));
        }
        else if (isBreakoutTeam && !world.TeamWithdrawing[(int)u.Team] && !isUsv && !isCarrier)
        {
            // Strait breakout: push through the island chain toward GoalX/GoalY (or past objective if no MissionGoal)
            var fwdSign = u.Team == TeamId.TeamA ? 1.0 : -1.0;
            var goalPt = mg is not null && string.Equals(mg.Profile, "strait_breakout", StringComparison.OrdinalIgnoreCase)
                ? new Vec2(mg.GoalX, mg.GoalY)
                : new Vec2(System.Math.Clamp(objPos.X + fwdSign * 95000.0, 30000.0, world.Scenario.WidthM - 30000.0), objPos.Y);
            var pbBiasY = ts.ActivePlaybook switch
            {
                OperationalPlaybook.FlankPincer => (u.Id % 2 == 0 ? 1.0 : -1.0) * 24000.0,
                OperationalPlaybook.FeintAndFlank => (isFeintPicket ? ts.FeintSideSign : -ts.FeintSideSign) * 22000.0,
                _ => ts.CapLateralBiasM * 0.6
            };
            var slotY = isFrigate ? ((u.Id % 2 == 0) ? 10000.0 : -10000.0) : 0.0;
            var tgtPt = new Vec2(goalPt.X, System.Math.Clamp(goalPt.Y + slotY + pbBiasY, 24000.0, world.Scenario.HeightM - 24000.0));
            u.TargetHeadingRad = (tgtPt - u.Pos).AngleRad;
            u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps;
        }
        else if (ts.SurfaceHoldBackMode && !isConvoy && !isConvoyEscortTeam && !isUsv && !isCarrier && surfaceEnemies.Count > 0 && distToGoal < (ts.AsymmetricAmbushMode ? 245000.0 : 185000.0))
        {
            // Layer 3 adaptive hold-back: winchester or ambush-posture surface ships preserve IAMD/EW umbrella while subs/air strike
            var retreatDir = (u.Pos - fleetGoal).Normalized();
            if (retreatDir.LengthSquared < 0.01) retreatDir = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
            u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, retreatDir.AngleRad, 45000.0);
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
        }
        else if (nearHeavyThreat is not null && !isUsv)
        {
            // Defensive beam maneuver at flank speed to induce plasma/track aim drift
            var perp = (nearHeavyThreat.Pos - u.Pos).AngleRad + System.Math.PI * 0.5;
            u.TargetHeadingRad = Kinematics.NormalizeAngle(perp);
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
        }
        else if (world.TeamWithdrawing[(int)u.Team])
        {
            // Fleet tactical withdrawal: retract towed sonar and steam away toward home edge
            u.TowedSonarDeployed = false;
            u.TargetHeadingRad = u.Team == TeamId.TeamA ? System.Math.PI : 0.0;
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
        }
        else if (world.TimeS < u.ShootScootUntilS && !isCarrier && !isConvoy && !isUsv && nearHeavyThreat is null && !world.TeamWithdrawing[(int)u.Team])
        {
            // IslandShadowAmbush post-salvo lateral displacement (shoot-and-scoot)
            u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, u.ShootScootHeadingRad, 35000.0);
            u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.90;
        }
        else if (isUsv)
        {
            var toGoal = (fleetGoal - u.Pos).Normalized();
            var friendlySalvoInbound = world.Munitions.Any(m => m.IsActive && m.Team == u.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam);
            var side = (u.Id % 2 == 0) ? 1.0 : -1.0;
            var usvTg = world.GetTaskGroup(u.Team, u.TaskGroupId);
            var theaterAmbushUsv = world.Scenario.WidthM >= 1000000.0 || usvTg?.Role == TaskGroupRole.IslandDefense;

            if (theaterAmbushUsv)
            {
                var ambushAnchor = usvTg is not null ? GetTaskGroupAnchor(world, usvTg) : objPos;
                var nearHostile = FindNearestTrack(u.Pos, surfaceEnemies, 280000.0).Track
                                  ?? FindNearestTrack(ambushAnchor, surfaceEnemies, 240000.0).Track;
                if (nearHostile is not null)
                {
                    var toTgt = (nearHostile.EstimatedPos - u.Pos).Normalized();
                    var perp = new Vec2(-toTgt.Y, toTgt.X) * side;
                    var flankOffset = Vec2.Distance(u.Pos, nearHostile.EstimatedPos) > 60000.0 ? 22000.0 : 0.0;
                    u.TargetHeadingRad = (nearHostile.EstimatedPos + perp * flankOffset - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                }
                else
                {
                    u.RadarActive = false;
                    var slotAng = (u.Id % 10) * (2.0 * System.Math.PI / 10.0);
                    var stagePt = ambushAnchor + new Vec2(System.Math.Cos(slotAng), System.Math.Sin(slotAng)) * 45000.0;
                    if (world.Scenario.Islands.Count > 0)
                    {
                        var nearIsl = world.Scenario.Islands
                            .OrderBy(isl => Vec2.Distance(new Vec2(isl.X, isl.Y), ambushAnchor))
                            .First();
                        if (Vec2.Distance(new Vec2(nearIsl.X, nearIsl.Y), ambushAnchor) <= 180000.0)
                        {
                            stagePt = new Vec2(nearIsl.X, nearIsl.Y)
                                      + new Vec2(System.Math.Cos(slotAng), System.Math.Sin(slotAng)) * (nearIsl.RadiusM + 20000.0);
                        }
                    }
                    stagePt = new Vec2(
                        System.Math.Clamp(stagePt.X, 45000.0, world.Scenario.WidthM - 45000.0),
                        System.Math.Clamp(stagePt.Y, 45000.0, world.Scenario.HeightM - 45000.0));
                    var dStage = Vec2.Distance(u.Pos, stagePt);
                    u.TargetHeadingRad = dStage > 6000.0 ? (stagePt - u.Pos).AngleRad : Kinematics.NormalizeAngle(u.HeadingRad + 0.25);
                    u.TargetSpeedMps = dStage > 12000.0 ? u.Spec.CruiseSpeedMps : u.Spec.CruiseSpeedMps * 0.35;
                }
            }
            else if (surfaceEnemies.Count == 0)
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
        else if (isCarrier && world.GetTaskGroup(u.Team, u.TaskGroupId) is { } carrierTg)
        {
            // Multi-TaskGroup carrier box with dynamic time-indexed waypoints & threat reactivity
            var tgCenter = GetTaskGroupAnchor(world, carrierTg);
            var threatNearCv = surfaceEnemies.Any(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 360000.0);
            var baseX = tgCenter.X;
            var baseY = tgCenter.Y;
            if (threatNearCv)
            {
                var pullDir = u.Team == TeamId.TeamA ? -1.0 : 1.0;
                baseX += pullDir * 70000.0;
            }
            var nearSubThreat = ctx.ActiveSubTracks
                .Where(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 95000.0)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .FirstOrDefault();
            var subThreatPos = nearSubThreat?.EstimatedPos;
            if (subThreatPos is null && ctx.LatestFlamingDatum is { } lfd
                && world.TimeS - lfd.TimeS <= 300.0
                && Vec2.Distance(u.Pos, lfd.Pos) < 95000.0)
            {
                subThreatPos = lfd.Pos;
            }
            if (subThreatPos is { } spt)
            {
                var awayDir = (u.Pos - spt).Normalized();
                if (awayDir.LengthSquared < 0.01) awayDir = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
                baseX += awayDir.X * 35000.0;
                baseY += awayDir.Y * 50000.0;
            }
            var oscR = System.Math.Min(carrierTg.PatrolRadiusM * 0.45, 28000.0);
            var phase = (u.Id % 7) * 1.15;
            var oscX = System.Math.Sin(world.TimeS / 2100.0 + phase) * oscR * 0.7;
            var oscY = System.Math.Cos(world.TimeS / 1700.0 + phase * 1.3) * oscR;
            var boxPt = new Vec2(
                System.Math.Clamp(baseX + oscX, 60000.0, world.Scenario.WidthM - 60000.0),
                System.Math.Clamp(baseY + oscY, 60000.0, world.Scenario.HeightM - 60000.0));
            var dBox = Vec2.Distance(u.Pos, boxPt);
            u.TargetHeadingRad = dBox > 4000.0 ? (boxPt - u.Pos).AngleRad : (u.Team == TeamId.TeamA ? 0.0 : System.Math.PI);
            u.TargetSpeedMps = (threatNearCv || subThreatPos.HasValue || dBox > 40000.0) ? u.Spec.MaxSpeedMps : u.Spec.CruiseSpeedMps * 0.68;
        }
        else if (isCarrier && world.Scenario.WidthM >= 1200000.0)
        {
            // Theater map: carriers hold randomized & sub-reactive deep rear standoff operating box
            var northCarrier = u.Pos.Y >= world.Scenario.HeightM * 0.5;
            var cvIdx = northCarrier ? 0 : 1;
            var threatNearCv = surfaceEnemies.Any(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 380000.0);
            var rawBaseX = u.Team == TeamId.TeamA
                ? (threatNearCv ? 70000.0 : 115000.0) + ts.CarrierBoxOffsetXM
                : (threatNearCv ? world.Scenario.WidthM - 70000.0 : world.Scenario.WidthM - 115000.0) - ts.CarrierBoxOffsetXM;
            var baseX = u.Team == TeamId.TeamA
                ? System.Math.Clamp(rawBaseX, 60000.0, 155000.0)
                : System.Math.Clamp(rawBaseX, world.Scenario.WidthM - 155000.0, world.Scenario.WidthM - 60000.0);
            var baseY = (northCarrier ? world.Scenario.HeightM * 0.727 : world.Scenario.HeightM * 0.273) + ts.CarrierBoxOffsetYM;

            var nearSubThreat = ctx.ActiveSubTracks
                .Where(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 90000.0)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .FirstOrDefault();
            var subThreatPos = nearSubThreat?.EstimatedPos;
            if (subThreatPos is null && ctx.LatestFlamingDatum is { } lfd
                && world.TimeS - lfd.TimeS <= 300.0
                && Vec2.Distance(u.Pos, lfd.Pos) < 90000.0)
            {
                subThreatPos = lfd.Pos;
            }
            if (subThreatPos is { } spt)
            {
                var awayDir = (u.Pos - spt).Normalized();
                if (awayDir.LengthSquared < 0.01) awayDir = new Vec2(0.0, northCarrier ? 1.0 : -1.0);
                baseY += awayDir.Y * 55000.0;
                baseX = u.Team == TeamId.TeamA
                    ? System.Math.Clamp(baseX + awayDir.X * 25000.0, 60000.0, 155000.0)
                    : System.Math.Clamp(baseX + awayDir.X * 25000.0, world.Scenario.WidthM - 155000.0, world.Scenario.WidthM - 60000.0);
            }

            var oscX = System.Math.Sin(world.TimeS / 1800.0 + cvIdx * 1.7) * 18000.0;
            var oscY = System.Math.Cos(world.TimeS / 1500.0 + cvIdx * 2.1) * 24000.0;
            var clampedX = u.Team == TeamId.TeamA
                ? System.Math.Clamp(baseX + oscX, 55000.0, 160000.0)
                : System.Math.Clamp(baseX + oscX, world.Scenario.WidthM - 160000.0, world.Scenario.WidthM - 55000.0);
            var boxPt = new Vec2(
                clampedX,
                System.Math.Clamp(baseY + oscY, 65000.0, world.Scenario.HeightM - 65000.0));
            var dBox = Vec2.Distance(u.Pos, boxPt);
            u.TargetHeadingRad = dBox > 3500.0 ? (boxPt - u.Pos).AngleRad : (u.Team == TeamId.TeamA ? 0.0 : System.Math.PI);
            u.TargetSpeedMps = (threatNearCv || subThreatPos.HasValue || dBox > 45000.0) ? u.Spec.MaxSpeedMps : u.Spec.CruiseSpeedMps * 0.65;
        }
        else if (isCarrier && flagshipDdg is not null && flagshipDdg.Id != u.Id)
        {
            // Keep carrier protected astern of the flagship DDG / IAMD screen (deeper under DistributedVanguard / BastionDefense)
            var carrierOffsetM = ts.ActivePlaybook switch
            {
                OperationalPlaybook.DistributedVanguard => 42000.0,
                OperationalPlaybook.BastionDefense => 40000.0,
                _ => 30000.0
            };
            var awayFromEnemy = (flagshipDdg.Pos - fleetGoal).Normalized();
            if (awayFromEnemy.LengthSquared < 0.01) awayFromEnemy = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
            var screenPt = flagshipDdg.Pos + awayFromEnemy * carrierOffsetM;
            screenPt = new Vec2(
                System.Math.Clamp(screenPt.X, 15000.0, world.Scenario.WidthM - 15000.0),
                System.Math.Clamp(screenPt.Y, 15000.0, world.Scenario.HeightM - 15000.0));
            var dScreen = Vec2.Distance(u.Pos, screenPt);
            u.TargetHeadingRad = dScreen > 4000.0 ? (screenPt - u.Pos).AngleRad : flagshipDdg.HeadingRad;
            u.TargetSpeedMps = dScreen > 8000.0 ? u.Spec.MaxSpeedMps : u.Spec.CruiseSpeedMps;
        }
        else if (u.EscortCarrierUnitId > 0 && !isCarrier && !isConvoy && !isUsv && !world.TeamWithdrawing[(int)u.Team])
        {
            var assignedCv = world.GetUnit(u.EscortCarrierUnitId);
            if (assignedCv is null || !assignedCv.IsOperational)
            {
                assignedCv = mySurface
                    .Where(s => s.Spec.IsCarrier
                                && s.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals or DeckType.Stobar
                                && (ctx.EscortsByCarrierId.TryGetValue(s.Id, out var existingRing) ? existingRing.Count : 0) < 8)
                    .OrderBy(s => Vec2.Distance(u.Pos, s.Pos))
                    .FirstOrDefault();
                u.EscortCarrierUnitId = assignedCv?.Id ?? -1;
            }
            if (assignedCv is not null)
            {
                var ringEscorts = ctx.EscortsByCarrierId.TryGetValue(assignedCv.Id, out var cachedRing) ? cachedRing : new List<UnitState> { u };
                var rIdx = System.Math.Max(0, ringEscorts.FindIndex(s => s.Id == u.Id));
                var rCount = System.Math.Max(1, ringEscorts.Count);
                var toObjCv = (objPos - assignedCv.Pos).Normalized();
                if (toObjCv.LengthSquared < 0.01) toObjCv = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var innerCount = rCount > 8 ? (rCount + 1) / 2 : rCount;
                var inOuterRing = rCount > 8 && rIdx >= innerCount;
                var layerIdx = inOuterRing ? rIdx - innerCount : rIdx;
                var layerCount = inOuterRing ? System.Math.Max(1, rCount - innerCount) : System.Math.Max(1, innerCount);
                var fanSpan = System.Math.PI * 0.90;
                var fanAngle = layerCount == 1 ? 0.0 : (-fanSpan * 0.5 + fanSpan * layerIdx / (layerCount - 1));
                var escortTg = world.GetTaskGroup(u.Team, assignedCv.TaskGroupId ?? u.TaskGroupId);
                var ringBaseM = escortTg?.EscortRingRadiusM ?? 36000.0;
                var ringDistM = inOuterRing
                    ? ringBaseM + 26000.0 + (layerIdx % 2) * 14000.0
                    : ringBaseM + (layerIdx % 2) * 16000.0;
                var ringDir = Vec2.FromAngle(toObjCv.AngleRad + fanAngle);
                var ringPt = new Vec2(
                    System.Math.Clamp(assignedCv.Pos.X + ringDir.X * ringDistM, 30000.0, world.Scenario.WidthM - 30000.0),
                    System.Math.Clamp(assignedCv.Pos.Y + ringDir.Y * ringDistM, 35000.0, world.Scenario.HeightM - 35000.0));
                var dRing = Vec2.Distance(u.Pos, ringPt);
                u.TargetHeadingRad = dRing > 3500.0 ? (ringPt - u.Pos).AngleRad : assignedCv.HeadingRad;
                u.TargetSpeedMps = dRing > 10000.0
                    ? (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.MaxSpeedMps)
                    : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 8.5) : u.Spec.CruiseSpeedMps * 0.75);
            }
            else if (world.GetTaskGroup(u.Team, u.TaskGroupId) is { } fallbackTg)
            {
                // Orphaned escorts reform as a dispersed SAG inside their own TaskGroup operating box
                var tgCenter = GetTaskGroupAnchor(world, fallbackTg);
                var tgShips = ctx.SurfaceByTaskGroupId.TryGetValue(fallbackTg.Id, out var flist) ? flist : new List<UnitState> { u };
                var fIdx = System.Math.Max(0, tgShips.FindIndex(s => s.Id == u.Id));
                var cols = tgShips.Count > 6 ? 2 : 1;
                var row = fIdx / cols;
                var col = fIdx % cols;
                var totalRows = (tgShips.Count + cols - 1) / cols;
                var latOff = (row - (totalRows - 1) * 0.5) * 22000.0;
                var lonOff = (col - (cols - 1) * 0.5) * 24000.0;
                var sagPt = new Vec2(
                    System.Math.Clamp(tgCenter.X + lonOff, 45000.0, world.Scenario.WidthM - 45000.0),
                    System.Math.Clamp(tgCenter.Y + latOff, 45000.0, world.Scenario.HeightM - 45000.0));
                var dSag = Vec2.Distance(u.Pos, sagPt);
                u.TargetHeadingRad = dSag > 5000.0 ? (sagPt - u.Pos).AngleRad : (u.Team == TeamId.TeamA ? 0.0 : System.Math.PI);
                u.TargetSpeedMps = dSag > 14000.0
                    ? (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps)
                    : u.Spec.CruiseSpeedMps * 0.60;
            }
            else
            {
                u.TargetHeadingRad = (objPos - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
        }
        else if (!isCarrier && u.EscortCarrierUnitId <= 0 && !world.TeamWithdrawing[(int)u.Team] && world.GetTaskGroup(u.Team, u.TaskGroupId) is { } unitTg && unitTg.Role is TaskGroupRole.VanguardSag or TaskGroupRole.AmphibiousConvoy or TaskGroupRole.UnrepLogistics or TaskGroupRole.IslandDefense)
        {
            var tgCenter = GetTaskGroupAnchor(world, unitTg);
            var tgShips = ctx.SurfaceByTaskGroupId.TryGetValue(unitTg.Id, out var tlist) ? tlist : new List<UnitState> { u };
            var tIdx = System.Math.Max(0, tgShips.FindIndex(s => s.Id == u.Id));
            var cols = tgShips.Count > 8 ? 2 : 1;
            var row = tIdx / cols;
            var col = tIdx % cols;
            var totalRows = (tgShips.Count + cols - 1) / cols;
            var latSpacing = isUsv ? 12000.0 : 18000.0;
            var latOff = (row - (totalRows - 1) * 0.5) * latSpacing;
            var lonOff = (col - (cols - 1) * 0.5) * 20000.0;
            var fwdDir = u.Team == TeamId.TeamA ? 1.0 : -1.0;

            Vec2 desiredPt;
            if (unitTg.Role == TaskGroupRole.UnrepLogistics && surfaceEnemies.Count > 0)
            {
                var nearThreat = FindNearestTrack(u.Pos, surfaceEnemies).Track;
                if (nearThreat is not null && Vec2.Distance(u.Pos, nearThreat.EstimatedPos) < 260000.0)
                    desiredPt = tgCenter + new Vec2(-fwdDir * 85000.0 + lonOff, latOff);
                else
                    desiredPt = tgCenter + new Vec2(lonOff, latOff);
            }
            else if (unitTg.Role == TaskGroupRole.IslandDefense && surfaceEnemies.Count > 0)
            {
                var nearThreat = FindNearestTrack(tgCenter, surfaceEnemies, 180000.0).Track;
                desiredPt = nearThreat is not null
                    ? nearThreat.EstimatedPos
                    : tgCenter + new Vec2(lonOff, latOff);
            }
            else if (unitTg.Role == TaskGroupRole.VanguardSag && surfaceEnemies.Count > 0)
            {
                var nearThreat = FindNearestTrack(u.Pos, surfaceEnemies).Track;
                var bestR = GetBestRemainingAshmRange(world, u);
                if (nearThreat is not null && bestR > 0.0 && Vec2.Distance(u.Pos, nearThreat.EstimatedPos) < System.Math.Max(140000.0, bestR * 0.72))
                    desiredPt = u.Pos + (u.Pos - nearThreat.EstimatedPos).Normalized() * 45000.0;
                else
                    desiredPt = tgCenter + new Vec2(lonOff, latOff);
            }
            else
            {
                desiredPt = tgCenter + new Vec2(lonOff, latOff);
            }
            desiredPt = new Vec2(
                System.Math.Clamp(desiredPt.X, 45000.0, world.Scenario.WidthM - 45000.0),
                System.Math.Clamp(desiredPt.Y, 45000.0, world.Scenario.HeightM - 45000.0));
            var dTg = Vec2.Distance(u.Pos, desiredPt);
            u.TargetHeadingRad = dTg > 4500.0 ? (desiredPt - u.Pos).AngleRad : (u.Team == TeamId.TeamA ? 0.0 : System.Math.PI);
            u.TargetSpeedMps = dTg > 15000.0
                ? (unitTg.Role is TaskGroupRole.AmphibiousConvoy or TaskGroupRole.UnrepLogistics ? u.Spec.CruiseSpeedMps : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.MaxSpeedMps * 0.85))
                : u.Spec.CruiseSpeedMps * 0.55;
        }
        else if (surfaceEnemies.Count == 0)
        {
            // No enemy surface ships left: advance to capture objective and prosecute sub datums
            var moveTarget = objPos;
            var nearDatum = ctx.LatestFlamingDatum;
            if (isAsw && nearDatum is not null && Vec2.Distance(u.Pos, nearDatum.Pos) < 90000.0)
                moveTarget = nearDatum.Pos;

            // Raiders defending a convoy_escort mission hunt forward along the approach corridor instead of parking
            var isConvoyDefender = ts.Posture == TeamPosture.RaiderStrike
                                   || (mg is not null && string.Equals(mg.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase) && !isConvoyEscortTeam);
            if (isConvoyDefender && mg is not null && string.Equals(mg.Profile, "convoy_escort", StringComparison.OrdinalIgnoreCase) && Vec2.Distance(u.Pos, moveTarget) < 35000.0)
            {
                var huntDir = u.Team == TeamId.TeamA ? 1.0 : -1.0;
                moveTarget = new Vec2(
                    System.Math.Clamp(objPos.X + huntDir * 110000.0, 50000.0, world.Scenario.WidthM - 50000.0),
                    objPos.Y);
            }

            // Lateral formation spread so ships never pile onto a single pixel (+ Layer 1 playbook flank/feint/shadow/vanguard/bastion offset)
            var formShips = ctx.FormShips;
            var sIdx = ctx.FormShipIdx.GetValueOrDefault(u.Id, 0);
            var latStepM = ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard ? 24000.0 : 14000.0;
            var latOffset = (sIdx - (formShips.Count - 1) * 0.5) * latStepM;
            var teamSpawn = u.Team == TeamId.TeamA ? world.Scenario.TeamA : world.Scenario.TeamB;
            var teamAnchor = new Vec2(teamSpawn.AnchorXM, teamSpawn.AnchorYM);
            var isLargeMap = world.Scenario.WidthM >= 1000000.0;

            var useIslandShadow = ts.ActivePlaybook == OperationalPlaybook.IslandShadowAmbush
                                  || (ts.Posture == TeamPosture.LittoralAmbush && ts.ActivePlaybook == OperationalPlaybook.EmconAmbush);
            var useBastionHold = ts.ActivePlaybook == OperationalPlaybook.BastionDefense
                                 || (ts.Posture == TeamPosture.BastionHold && !ts.AsymmetricAmbushMode && surfaceEnemies.Count == 0
                                     && ts.ActivePlaybook is OperationalPlaybook.EmconAmbush or OperationalPlaybook.CounterIsrSweep);
            if (useIslandShadow
                && ts.AmbushIslandIndex >= 0 && ts.AmbushIslandIndex < world.Scenario.Islands.Count
                && !isBreakoutTeam && !isConvoyEscortTeam && !isConvoyDefender)
            {
                var isl = world.Scenario.Islands[ts.AmbushIslandIndex];
                var islCenter = new Vec2(isl.X, isl.Y);
                var awayFromObj = (teamAnchor - objPos).Normalized();
                if (awayFromObj.LengthSquared < 0.01) awayFromObj = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
                var perpShadow = new Vec2(-awayFromObj.Y, awayFromObj.X);
                var slotShadow = (sIdx - (formShips.Count - 1) * 0.5) * 10000.0;
                moveTarget = islCenter + awayFromObj * (isl.RadiusM + 12500.0) + perpShadow * slotShadow;
                moveTarget = new Vec2(
                    System.Math.Clamp(moveTarget.X, 25000.0, world.Scenario.WidthM - 25000.0),
                    System.Math.Clamp(moveTarget.Y, 25000.0, world.Scenario.HeightM - 25000.0));
                u.TargetHeadingRad = (moveTarget - u.Pos).AngleRad;
                u.TargetSpeedMps = Vec2.Distance(u.Pos, moveTarget) > 12000.0
                    ? (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps)
                    : u.Spec.CruiseSpeedMps * 0.35;
            }
            else if (useBastionHold && !isBreakoutTeam && !isConvoyEscortTeam && !isConvoyDefender)
            {
                var holdPt = teamAnchor + (objPos - teamAnchor) * ts.BastionHoldFrac;
                moveTarget = new Vec2(
                    System.Math.Clamp(holdPt.X, 25000.0, world.Scenario.WidthM - 25000.0),
                    System.Math.Clamp(holdPt.Y + latOffset + ts.CapLateralBiasM * 0.35, 24000.0, world.Scenario.HeightM - 24000.0));
                u.TargetHeadingRad = (moveTarget - u.Pos).AngleRad;
                u.TargetSpeedMps = Vec2.Distance(u.Pos, moveTarget) > 15000.0
                    ? (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps * 0.85)
                    : u.Spec.CruiseSpeedMps * 0.45;
            }
            else
            {
                var pbLatShift = 0.0;
                if (!isConvoyDefender)
                {
                    var flankSpan = isLargeMap ? 70000.0 : 38000.0;
                    if (ts.ActivePlaybook == OperationalPlaybook.FlankPincer)
                        pbLatShift = (sIdx % 2 == 0 ? 1.0 : -1.0) * flankSpan * 0.75;
                    else if (ts.ActivePlaybook == OperationalPlaybook.FeintAndFlank)
                        pbLatShift = (isFeintPicket ? ts.FeintSideSign : -ts.FeintSideSign) * flankSpan;
                    else if (ts.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack)
                        pbLatShift = ts.FeintSideSign * (isLargeMap ? 45000.0 : 25000.0);
                    else
                        pbLatShift = ts.CapLateralBiasM * 0.55;
                }
                if (ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard && isLeadPicket)
                {
                    var fwdDir = (objPos - u.Pos).Normalized();
                    if (fwdDir.LengthSquared > 0.01) moveTarget += fwdDir * ts.VanguardPushM;
                }
                moveTarget = new Vec2(
                    System.Math.Clamp(moveTarget.X, 25000.0, world.Scenario.WidthM - 25000.0),
                    System.Math.Clamp(moveTarget.Y + latOffset + pbLatShift, 24000.0, world.Scenario.HeightM - 24000.0));

                var inAswDrift = ts.ActivePlaybook == OperationalPlaybook.AswHunterKiller && u.TowedSonarDeployed;
                u.TargetHeadingRad = (moveTarget - u.Pos).AngleRad;
                u.TargetSpeedMps = Vec2.Distance(u.Pos, moveTarget) > 12000.0
                    ? (inAswDrift ? System.Math.Min(u.Spec.CruiseSpeedMps, 7.5) : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps))
                    : u.Spec.CruiseSpeedMps * 0.5;
            }
        }
        else if (isFrigate && flagshipDdg is not null && flagshipDdg.Id != u.Id)
        {
            var ddgWinchester = ctx.FlagshipDdgWinchester;
            var isHealthy = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0) > 0.70;
            if (ddgWinchester && isHealthy && bestAshmRange > 0 && distToGoal > bestAshmRange * 0.92)
            {
                // Healthy frigate with AShMs detaches to close into firing range if flagship DDG is winchester
                u.TargetHeadingRad = (fleetGoal - u.Pos).AngleRad;
                u.TargetSpeedMps = u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.MaxSpeedMps;
            }
            else
            {
                // Escort screen: symmetrical forward-flank crescent arc when multiple frigates, original screen for single frigate
                var toEnemy = (fleetGoal - flagshipDdg.Pos).Normalized();
                var frigateList = ctx.FrigateList;
                Vec2 screenPt;
                if (frigateList.Count > 1)
                {
                    var idx = ctx.FrigateIdx.GetValueOrDefault(u.Id, 0);
                    var frigLatStep = ts.ActivePlaybook == OperationalPlaybook.BastionDefense ? 13000.0 : 16000.0;
                    var lateral = (idx - (frigateList.Count - 1) * 0.5) * frigLatStep;
                    var forward = 18000.0 - System.Math.Abs(lateral) * 0.25;
                    var perpRight = new Vec2(-toEnemy.Y, toEnemy.X);
                    screenPt = flagshipDdg.Pos + toEnemy * forward + perpRight * lateral;
                }
                else
                {
                    var side = (u.Id % 2 == 0) ? 1.0 : -1.0;
                    var perp = new Vec2(-toEnemy.Y, toEnemy.X) * side;
                    screenPt = flagshipDdg.Pos + toEnemy * 14000.0 + perp * 16000.0;

                    var enemyDistFromDdg = Vec2.Distance(flagshipDdg.Pos, fleetGoal);
                    if (bestAshmRange > 0 && enemyDistFromDdg > bestAshmRange && enemyDistFromDdg < 220000.0)
                    {
                        // Push slightly forward to bring NSM/deck AShM into range
                        screenPt = flagshipDdg.Pos + toEnemy * System.Math.Min(enemyDistFromDdg - bestAshmRange + 5000.0, 28000.0) + perp * 12000.0;
                    }
                }

                var dScreen = Vec2.Distance(u.Pos, screenPt);
                u.TargetHeadingRad = dScreen > 3500.0 ? (screenPt - u.Pos).AngleRad : flagshipDdg.HeadingRad;
                u.TargetSpeedMps = dScreen > 6000.0 ? u.Spec.MaxSpeedMps : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps);
            }
        }
        else if (isCorvette)
        {
            var anchorShip = ctx.CorvetteAnchorShip is not null && ctx.CorvetteAnchorShip.Id != u.Id
                ? ctx.CorvetteAnchorShip
                : mySurface.FirstOrDefault(s => s.Id != u.Id && (s.Spec.IsDdgOrIamd || s.Spec.IsFrigate));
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
        else if (ctx.AllSurfaceWinchester
                 && !subTracks.Any(t => DistSq(u.Pos, t.EstimatedPos) < 45000.0 * 45000.0))
        {
            // Fleet-wide winchester tactical withdrawal instead of loitering under enemy fire
            var retreatDir = (u.Pos - fleetGoal).Normalized();
            if (retreatDir.LengthSquared < 0.01) retreatDir = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
            u.TargetHeadingRad = retreatDir.AngleRad;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
        }
        else
        {
            // IAMD DDG / Flagship positioning (wired to doc.RiskTolerance & playbook)
            var refRange = bestAshmRange > 0 ? bestAshmRange : 160000.0;
            var desiredStandoff = ts.ActivePlaybook == OperationalPlaybook.BastionDefense
                ? System.Math.Min(refRange * 0.94, 195000.0)
                : System.Math.Min(refRange * (0.90 - 0.18 * doc.RiskTolerance), 175000.0);
            if (ts.ActivePlaybook == OperationalPlaybook.CounterIsrSweep && world.TimeS < 2400.0)
                desiredStandoff *= 1.10;
            if (ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard && isLeadPicket)
                desiredStandoff = System.Math.Max(60000.0, desiredStandoff - 15000.0);
            desiredStandoff = System.Math.Clamp(desiredStandoff * postureProf.SurfaceStandoffMult, 55000.0, 215000.0);
            var ddgList = ctx.DdgList;

            if (bestAshmRange <= 0 && (u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0)) < 0.55 && doc.RiskTolerance < 0.70)
            {
                // Winchester and damaged: open distance while keeping allies under SAM umbrella
                u.TargetHeadingRad = (u.Pos - fleetGoal).AngleRad;
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else if (ddgList.Count > 1 && flagshipDdg is not null && flagshipDdg.Id != u.Id)
            {
                // Dispersed IAMD battle line around flagship (14 km standard, 28 km under DistributedVanguard)
                var idx = ctx.DdgIdx.GetValueOrDefault(u.Id, 0);
                var toEnemy = (fleetGoal - flagshipDdg.Pos).Normalized();
                var perpRight = new Vec2(-toEnemy.Y, toEnemy.X);
                var lineLat = ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard ? 28000.0 : 14000.0;
                var lineFore = ts.ActivePlaybook == OperationalPlaybook.DistributedVanguard ? 12000.0 : 6000.0;
                var lateral = (idx % 2 == 1 ? -1.0 : 1.0) * ((idx + 1) / 2) * lineLat;
                var foreAft = idx % 2 == 1 ? lineFore : -lineFore;
                var slotPt = flagshipDdg.Pos + toEnemy * foreAft + perpRight * lateral;
                var dSlot = Vec2.Distance(u.Pos, slotPt);
                u.TargetHeadingRad = dSlot > 3500.0 ? (slotPt - u.Pos).AngleRad : flagshipDdg.HeadingRad;
                u.TargetSpeedMps = dSlot > 6000.0 ? u.Spec.MaxSpeedMps : (u.TowedSonarDeployed ? System.Math.Min(u.Spec.CruiseSpeedMps, 9.0) : u.Spec.CruiseSpeedMps);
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

        // 3a. Bounded anti-submarine zig-zag when transiting outside close surface combat
        if (world.TickCount > 0 && !isUsv && !isConvoy && !world.TeamWithdrawing[(int)u.Team]
            && nearHeavyThreat is null && (surfaceEnemies.Count == 0 || distToGoal > 90000.0))
        {
            var legParity = ((int)((world.TimeS + ts.ZigZagPhaseOffsetS) / System.Math.Max(ts.ZigZagLegPeriodS, 60.0)) % 2) == 0;
            var zzScale = (isConvoyEscortTeam || isBreakoutTeam) ? 0.35 : 0.75;
            if (ts.ActivePlaybook == OperationalPlaybook.AswHunterKiller) zzScale *= 1.25;
            else if (ts.ActivePlaybook == OperationalPlaybook.IslandShadowAmbush) zzScale *= 0.50;
            var zzAngle = ts.ZigZagSign * (legParity ? 1.0 : -1.0) * ts.ZigZagAmplitudeRad * zzScale;
            u.TargetHeadingRad = Kinematics.NormalizeAngle(u.TargetHeadingRad + zzAngle);
        }

        // 3b. Friendly formation separation (including mission-killed hulks; hard turn away < 3.5 km)
        if (!isUsv)
        {
            var sepRadius = nearHeavyThreat is not null ? 4500.0 : 5500.0;
            var sepRadiusSq = sepRadius * sepRadius;
            var sep = Vec2.Zero;
            UnitState? nearestTooClose = null;
            var nearestTooCloseDist = double.MaxValue;
            var allies = ctx.MyAliveSurfaceNonUsv;
            for (var i = 0; i < allies.Count; i++)
            {
                var ally = allies[i];
                if (ally.Id == u.Id) continue;
                var dAllySq = DistSq(u.Pos, ally.Pos);
                if (dAllySq > 1.0 && dAllySq < sepRadiusSq)
                {
                    var dAlly = System.Math.Sqrt(dAllySq);
                    if (dAlly < 4000.0 && dAlly < nearestTooCloseDist)
                    {
                        nearestTooCloseDist = dAlly;
                        nearestTooClose = ally;
                    }
                    sep += (u.Pos - ally.Pos).Normalized() * ((sepRadius - dAlly) / sepRadius);
                }
            }
            if (nearestTooClose is not null && nearestTooCloseDist < 3500.0)
            {
                u.TargetHeadingRad = (u.Pos - nearestTooClose.Pos).AngleRad;
            }
            else if (sep.LengthSquared > 0.001)
            {
                var sepWeight = nearestTooClose is not null ? 1.85 : (nearHeavyThreat is not null ? 0.55 : 0.85);
                var desired = Vec2.FromAngle(u.TargetHeadingRad) + sep * sepWeight;
                u.TargetHeadingRad = desired.AngleRad;
            }
        }

        // 3c. Terrain obstacle avoidance for surface ships
        if (world.Scenario.Islands.Count > 0)
        {
            u.TargetHeadingRad = TerrainMath.ComputeIslandAvoidanceHeading(
                world.Scenario.Islands, u.Pos, u.TargetHeadingRad,
                isUsv ? 14000.0 : 24000.0,
                isUsv ? 1800.0 : 3800.0);
        }

        // 4. Active sonar ping if ASW unit with un-locked sub track <28 km OR periodic LFAS screen when towing sonar
        var lfasScreenActive = isAsw && u.TowedSonarDeployed && !world.TeamWithdrawing[(int)u.Team]
            && (postureProf.EnableLfasScreen
                || ts.ActivePlaybook == OperationalPlaybook.AswHunterKiller
                || isConvoyEscortTeam
                || u.EscortCarrierUnitId > 0
                || (ctx.LatestFlamingDatum is { } lfdPing && world.TimeS - lfdPing.TimeS <= 300.0 && Vec2.Distance(u.Pos, lfdPing.Pos) <= 80000.0))
            && ((world.TimeS + (u.Id * 47.0)) % 180.0) < 28.0;
        u.ActiveSonarOn = (isAsw && subTracks.Any(t => t.Level < TrackLevel.FireControl && Vec2.Distance(u.Pos, t.EstimatedPos) < 28000.0))
                          || lfasScreenActive;

        // 5. Offensive fire (ASW + ToT Coordinated Surface Salvos; skipped while withdrawing)
        if (!world.TeamWithdrawing[(int)u.Team])
            TrySurfaceOffensiveFire(world, doc, table, u, enemyTracks, enemyHasHypersonicThreat, enemyDdgAlive, ctx);

        // 6. Layered Defensive TEWA vs incoming hostile munitions
        TryDefensiveTewa(world, doc, table, u, mySurface, ctx.NonSubEnemyMunitions, enemyHasHypersonicThreat, queuedInterceptsByMunId);

        // 7. Counter-Air Engagement vs enemy ISR UAVs / helicopters (Shoot-Look-Shoot)
        TryCounterAirEngagement(world, doc, table, u, mySurface, activeEnemyAirTracks, enemyHasHypersonicThreat);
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

            var isGhostPlan = liveTgt?.IsFalseGhost == true || world.FalseRadarContacts.Any(fc => fc.SyntheticId == plan.TargetUnitId);
            var realPlanTgt = isGhostPlan ? null : world.GetUnit(plan.TargetUnitId);
            var graceWindowS = System.Math.Max(90.0, doc.SatRevisitS + 15.0);
            var withinGrace = world.TimeS - plan.LastTargetSeenS <= graceWindowS;
            var bdaDead = !isGhostPlan && (realPlanTgt is null
                ? !world.Scenario.StrictFogOfWar
                : ((realPlanTgt.IsSunk || realPlanTgt.IsMissionKilled) && world.TimeS >= realPlanTgt.MissionKillConfirmedAtS));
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
            var anchor = myUnits.Where(u => u.Spec.Domain == Domain.Surface && !u.IsCoastalTel).Select(u => u.Pos).DefaultIfEmpty(myUnits[0].Pos).ToList();
            var center = new Vec2(anchor.Average(p => p.X), anchor.Average(p => p.Y));
            var validSalvoEnemies = (world.Scenario.StrictFogOfWar
                ? surfaceEnemies.Where(t => t.IsClassified)
                : surfaceEnemies)
                .Where(t => !(t.IsDeadReckoned && !t.ObservedIsAirbase && (world.TimeS - t.LastUpdatedS) > 90.0))
                .ToList();
            if (validSalvoEnemies.Count == 0)
            {
                table.ActiveSalvoPlan = null;
                return;
            }
            var ranked = RankSurfaceTargets(world, center, validSalvoEnemies);
            var tsSalvoPlan = world.GetTacticalState(table.Team);
            var isAlphaStrike = tsSalvoPlan.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike;
            var inboundCap = isAlphaStrike ? 15 : 12;
            var inboundCounts = ranked.ToDictionary(
                t => t.TargetUnitId,
                t => world.Munitions.Count(m => m.IsActive && m.Team == table.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam && m.TargetUnitId == t.TargetUnitId));
            bool HasReachableSurfaceShooter(TrackEntry cand)
            {
                for (var fi = 0; fi < myUnits.Count; fi++)
                {
                    var f = myUnits[fi];
                    if (f.Spec.Domain == Domain.Air || f.IsCoastalTel || f.WeaponsHealthRatio <= 0.05) continue;
                    if (SensorSystem.GetEffectiveTrackLevel(world, f, cand) < TrackLevel.Coarse) continue;
                    var dist = Vec2.Distance(f.Pos, cand.EstimatedPos);
                    for (var mi = 0; mi < f.Mounts.Count; mi++)
                    {
                        var mount = f.Mounts[mi];
                        if (f.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;
                        foreach (var (wid, count) in mount.Ammo)
                        {
                            if (count <= 0) continue;
                            var w = world.Db.Weapons[wid];
                            if (!w.TargetDomains.Contains(Domain.Surface)) continue;
                            if (w.Type is not (WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile or WeaponType.Sam)) continue;
                            if (dist >= w.MinRangeM && dist <= w.MaxRangeM)
                                return true;
                        }
                    }
                }
                return false;
            }
            var tgt = ranked.FirstOrDefault(t => inboundCounts[t.TargetUnitId] < inboundCap && HasReachableSurfaceShooter(t))
                      ?? ranked.FirstOrDefault(t => HasReachableSurfaceShooter(t))
                      ?? ranked.FirstOrDefault(t => inboundCounts[t.TargetUnitId] < inboundCap)
                      ?? ranked[0];
            if (tgt.IsFalseGhost)
                RecordDrfmDistraction(world, myUnits.FirstOrDefault()?.Id ?? -1);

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

            var disp = tgt.ObservedDisplacementTons;
            var isDdg = tgt.ObservedIsCapitalOrDdg;
            var isUsv = tgt.ObservedIsUsv;

            var distFromCenter = Vec2.Distance(center, tgt.EstimatedPos);
            if (isUsv && distFromCenter > 35000.0 && myUnits.All(u => !u.Spec.RoleTags.Contains("usv") || Vec2.Distance(u.Pos, tgt.EstimatedPos) > 25000.0))
                return;

            var mySurfaceCount = myUnits.Count(x => x.Spec.Domain == Domain.Surface && !x.IsCoastalTel);
            int salvoTarget;
            if (isDdg || disp >= 7000.0)
                salvoTarget = mySurfaceCount >= 5
                    ? System.Math.Min(doc.SalvoSizeTarget * 2, doc.SalvoSizeTarget + (mySurfaceCount - 4) * 3)
                    : doc.SalvoSizeTarget;
            else if (disp >= 3000.0) salvoTarget = System.Math.Max(4, (int)System.Math.Round(doc.SalvoSizeTarget * 0.65));
            else if (disp >= 500.0) salvoTarget = System.Math.Max(2, (int)System.Math.Round(doc.SalvoSizeTarget * 0.35));
            else salvoTarget = 2;
            if (isAlphaStrike)
                salvoTarget = (int)System.Math.Ceiling(salvoTarget * 1.35);

            // Gather all eligible (Unit, Mount, Weapon, Usable, EstTof, Priority, CapPerShip, ClimbTimeS)
            var candidates = new List<(UnitState Unit, MountRuntimeState Mount, WeaponSpec Spec, int Usable, double EstTof, int Priority, int CapPerShip, double ClimbTimeS)>();
            foreach (var f in myUnits)
            {
                if (f.Spec.Domain == Domain.Air || f.IsCoastalTel || f.WeaponsHealthRatio <= 0.05) continue;
                if (f.Spec.Domain == Domain.Subsurface
                    && (f.IsSnorkeling || world.TimeS < f.EvadeUntilS || world.TimeS < f.SubLaunchClearUntilS || world.TimeS < f.NextSubMissileCycleS))
                    continue;
                var climbTimeS = (f.Spec.Domain == Domain.Subsurface && f.Z < -55.0)
                    ? System.Math.Max(0.0, (-50.0 - f.Z) / 2.5) + 6.0
                    : 0.0;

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

                        if (isUsv && w.Type is WeaponType.Ashm or WeaponType.Sam && (dist > 35000.0 || (w.MaxRangeM >= 300000.0 && w.AmmoCost >= 18.0))) continue;
                        if (isUsv && f.Spec.Domain == Domain.Subsurface) continue;

                        var salvoProf = PostureRules.GetProfile(tsSalvoPlan.Posture);
                        var effReserveRatio = System.Math.Clamp(doc.AmmoConservationRatio * salvoProf.AmmoReserveMult, 0.05, 0.55);
                        var initCount = f.InitialWeaponCount(wid);
                        int reserve = 0;
                        if (w.Type == WeaponType.Sam)
                        {
                            if (isUsv) continue;
                            reserve = enemyHasHypersonicThreat
                                ? System.Math.Max(10, (int)System.Math.Ceiling(initCount * System.Math.Max(0.45, effReserveRatio * 2.0)))
                                : System.Math.Max(6, (int)System.Math.Ceiling(initCount * effReserveRatio));
                        }
                        else if (!isDdg && enemyDdgAlive && (w.IsHypersonic || w.MaxRangeM >= 350000.0))
                        {
                            reserve = (int)System.Math.Ceiling(initCount * effReserveRatio);
                        }

                        var usable = count - reserve;
                        if (usable <= 0) continue;

                        int prio;
                        int capPerShip;
                        if (w.IsHypersonic) { prio = 1; capPerShip = 4; }
                        else if (w.Type == WeaponType.Ashm && w.RcsM2 <= 0.05) { prio = 2; capPerShip = 4; }
                        else if (w.Type is WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile) { prio = 3; capPerShip = 4; }
                        else { prio = 4; capPerShip = 4; }
                        if (f.Spec.Domain == Domain.Subsurface
                            && tsSalvoPlan.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack
                            && tsSalvoPlan.Posture != TeamPosture.StealthBreakout)
                        {
                            capPerShip = 6;
                        }

                        var estTof = EstimateWeaponTofS(w, dist);
                        candidates.Add((f, mount, w, usable, estTof, prio, capPerShip, climbTimeS));
                    }
                }
            }

            if (candidates.Count > 0)
            {
                var remaining = salvoTarget;
                var allocatedOrders = new List<(SalvoOrder Order, WeaponSpec Spec, double EstTof, double ClimbTimeS)>();
                var allocatedByKey = new Dictionary<(int, string, string), int>();

                // Cap total hypersonics to ~60% (75% under SaturationAlphaStrike) so waves MIX hypersonic + cruise missiles
                var hypFrac = isAlphaStrike ? 0.75 : 0.60;
                var hypRemaining = System.Math.Max(4, (int)System.Math.Ceiling(salvoTarget * hypFrac));
                var ashmAllocated = 0;

                // Pass 1: surface/shallow units before deep subs needing climb delay, then priority-ordered allocation
                var pass1 = candidates
                    .OrderBy(c => c.ClimbTimeS > 0.0 ? 1 : 0)
                    .ThenBy(c => c.Priority)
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
                        var realTgt = !world.Scenario.StrictFogOfWar && !tgt.IsFalseGhost ? world.GetUnit(tgt.TargetUnitId) : null;
                        var tgtDamaged = !world.Scenario.StrictFogOfWar
                            ? (realTgt is not null && (realTgt.HullHp / System.Math.Max(realTgt.Spec.HullHp, 1.0)) < 0.70)
                            : tgt.IsMissionKilledObserved;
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
                // On TaskGroup-organized campaign theaters, keep per-ship salvo cap strict (never dump 16x from one ship!)
                var strictPerShipCap = world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0;
                if (remaining > 0 && !strictPerShipCap)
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
                        match.EstTof,
                        match.ClimbTimeS));
                }

                if (allocatedOrders.Count > 0)
                {
                    // Prevent extreme-range subsonic cruise missiles (>15 min slower) from trapping hypersonics in tubes!
                    if (allocatedOrders.Any(x => x.Spec.IsHypersonic))
                    {
                        var minHypTof = allocatedOrders.Where(x => x.Spec.IsHypersonic).Min(x => x.EstTof);
                        allocatedOrders = allocatedOrders
                            .Where(x => x.Spec.IsHypersonic || x.EstTof <= minHypTof + 900.0)
                            .ToList();
                    }

                    var maxTof = allocatedOrders.Max(x => x.EstTof);
                    var maxRequiredImpact = allocatedOrders.Max(x =>
                    {
                        var ld = x.Order.Count * x.Spec.LaunchCadenceS * 0.5;
                        return world.TimeS + x.ClimbTimeS + x.EstTof + ld;
                    });
                    var plannedImpact = System.Math.Max(world.TimeS + maxTof, maxRequiredImpact);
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

                    var tsSalvo = world.GetTacticalState(table.Team);
                    var spreadLimit = tsSalvo.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike
                        ? 2
                        : (tsSalvo.ActivePlaybook == OperationalPlaybook.DistributedVanguard && allocatedOrders.Count >= 3 ? 4 : 3);
                    var spreadTargets = (mySurfaceCount >= 5 && ranked.Count >= 2 && allocatedOrders.Count >= 2 && allocatedOrders.Sum(x => x.Order.Count) >= 12)
                        ? ranked.Where(t => inboundCounts[t.TargetUnitId] < inboundCap).Take(spreadLimit).ToList()
                        : new List<TrackEntry>();
                    if (spreadTargets.Count < 2)
                        spreadTargets = new List<TrackEntry> { tgt };

                    var hasBaitTier = allocatedOrders.Any(x => !x.Spec.IsHypersonic && x.Spec.RcsM2 > 0.05 && x.Spec.MaxPhaseSpeedMps < 700.0);
                    var hasMainPunchTier = allocatedOrders.Any(x => x.Spec.IsHypersonic || x.Spec.RcsM2 <= 0.05 || x.Spec.MaxPhaseSpeedMps >= 700.0);
                    var staggerBait = tsSalvo.ActivePlaybook == OperationalPlaybook.SeadBaitAndStrike && hasBaitTier && hasMainPunchTier;

                    for (var idx = 0; idx < allocatedOrders.Count; idx++)
                    {
                        var (order, spec, estTof, climbTimeS) = allocatedOrders[idx];
                        order.TargetUnitId = spreadTargets.Count >= 2
                            ? spreadTargets[idx % spreadTargets.Count].TargetUnitId
                            : tgt.TargetUnitId;
                        var lead = order.Count * spec.LaunchCadenceS * 0.5;
                        var isBaitMissile = !spec.IsHypersonic && spec.RcsM2 > 0.05 && spec.MaxPhaseSpeedMps < 700.0;
                        var desiredImpact = staggerBait && isBaitMissile
                            ? plannedImpact - tsSalvo.BaitLeadTimeS
                            : plannedImpact;
                        order.LaunchAtS = System.Math.Max(world.TimeS + climbTimeS, desiredImpact - estTof - lead);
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
                var distKm = System.Math.Max(Vec2.Distance(refPos, t.EstimatedPos) / 1000.0, 20.0);
                if (world.Scenario.StrictFogOfWar && !t.IsClassified)
                    return 4000.0 / System.Math.Pow(distKm, 0.72);
                var disp = t.ObservedDisplacementTons;
                var isUsv = t.ObservedIsUsv;
                var isConvoyTgt = t.ObservedRoleClass == "convoy";
                var isCarrier = t.ObservedRoleClass == "carrier";
                var isAirbase = t.ObservedIsAirbase;
                var isDdg = t.ObservedIsDdgOrIamd;
                if (isUsv && distKm > 35.0)
                    return disp / (distKm * 25.0);
                var roleMult = isConvoyTgt ? 2.0 : (isCarrier ? 1.65 : (isAirbase ? 1.55 : (isDdg ? 1.45 : 1.0)));
                var selfDefBonus = distKm < 45.0 ? 1.35 : 1.0;
                return (disp * roleMult * selfDefBonus) / System.Math.Pow(distKm, 0.72);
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

    private static int CountInboundFriendlyTorpedoes(BattleWorld world, TeamId team, int targetUnitId)
    {
        var count = 0;
        for (var i = 0; i < world.Munitions.Count; i++)
        {
            var m = world.Munitions[i];
            if (m.IsActive && m.Team == team && m.Spec.IsSubsurfaceWeapon && m.TargetUnitId == targetUnitId)
                count++;
        }
        for (var i = 0; i < world.Units.Count; i++)
        {
            var f = world.Units[i];
            if (!f.IsOperational || f.Team != team) continue;
            var pending = f.PendingLaunches;
            for (var p = 0; p < pending.Count; p++)
            {
                var pl = pending[p];
                if (pl.Weapon.IsSubsurfaceWeapon && pl.TargetUnitId == targetUnitId)
                    count++;
            }
        }
        return count;
    }

    private static string? SelectBestTorpedoWeaponId(BattleWorld world, MountRuntimeState mount, TrackEntry tgt, double dist)
    {
        string? supercavWid = null;
        string? acousticWid = null;
        foreach (var (wid, count) in mount.Ammo)
        {
            if (count <= 0) continue;
            var w = world.Db.Weapons[wid];
            if (w.Type != WeaponType.Torpedo || !w.TargetDomains.Contains(tgt.Domain)) continue;
            if (dist < w.MinRangeM || dist > w.MaxRangeM) continue;
            if (w.SeekerType == SeekerType.Supercavitating)
            {
                if (dist <= 9500.0 && tgt.Level == TrackLevel.FireControl)
                    supercavWid ??= wid;
            }
            else if (w.SeekerType == SeekerType.Acoustic)
            {
                acousticWid ??= wid;
            }
            else
            {
                acousticWid ??= wid;
            }
        }
        return supercavWid ?? acousticWid;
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
        bool enemyDdgAlive,
        TeamTickContext ctx)
    {
        // 1. Evasion if incoming torpedo is genuinely closing (avoid breaking SSK stealth for distant passing torpedoes!)
        var nearTorp = enemyMunitions
            .Where(m =>
            {
                if (!m.Spec.IsSubsurfaceWeapon) return false;
                var d = Vec2.Distance(u.Pos, m.Pos);
                if (d >= 11000.0) return false;
                var tVel = Vec2.FromAngle(m.HeadingRad);
                var closing = Vec2.Dot(tVel, (u.Pos - m.Pos).Normalized());
                return d < 3000.0 || (d < 6000.0 && closing >= 0.35) || (d < 11000.0 && closing >= 0.25);
            })
            .OrderBy(m => Vec2.Distance(u.Pos, m.Pos))
            .FirstOrDefault();

        if (nearTorp is not null)
        {
            var torpDist = Vec2.Distance(u.Pos, nearTorp.Pos);
            var isNuclearEvade = u.Spec.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear;

            // Emergency snorkel abort when threatened by an incoming torpedo (unless battery is critically empty <= 12%)
            if (u.IsSnorkeling && u.BatteryPct > 12.0)
            {
                u.IsSnorkeling = false;
                world.LogEvent("snorkel_abort", u.Team, $"{u.Callsign} aborted snorkeling ({u.BatteryPct:F0}%) to dive and evade {nearTorp.Spec.Id}");
            }

            // 1a. Snap-shot counterfire before breaking off to evade (prevents permanent passive kiting lock!)
            if (!u.IsSnorkeling)
            {
                var firedCounter = false;
                var knownCounterTargets = enemyTracks
                    .Where(t => !t.IsMissionKilledObserved && t.Domain is Domain.Subsurface or Domain.Surface
                                && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse
                                && !((!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsUsv))
                    .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                    .ToList();

                foreach (var mount in u.Mounts)
                {
                    if (firedCounter) break;
                    if (mount.CooldownS > 0) continue;
                    if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntilC) && world.TimeS < jamUntilC) continue;

                    // Try known Coarse+ target first (max 3 inbound torps)
                    foreach (var ctgt in knownCounterTargets)
                    {
                        var cd = Vec2.Distance(u.Pos, ctgt.EstimatedPos);
                        var maxIn = ctgt.Domain == Domain.Subsurface ? 3 : 4;
                        var curIn = CountInboundFriendlyTorpedoes(world, u.Team, ctgt.TargetUnitId);
                        if (curIn >= maxIn) continue;

                        var pickWid = SelectBestTorpedoWeaponId(world, mount, ctgt, cd);
                        if (pickWid is null) continue;
                        var cw = world.Db.Weapons[pickWid];
                        var available = mount.Ammo.GetValueOrDefault(pickWid);
                        var salvo = System.Math.Min(System.Math.Min(2, maxIn - curIn), available);
                        var queued = 0;
                        for (var si = 0; si < salvo; si++)
                        {
                            if (!mount.TryConsume(pickWid, false)) break;
                            u.PendingLaunches.Add(new PendingLaunch
                            {
                                ReadyTimeS = world.TimeS + si * cw.LaunchCadenceS,
                                MountId = mount.MountId,
                                Weapon = cw,
                                TargetUnitId = ctgt.TargetUnitId,
                                TargetPos = ctgt.EstimatedPos,
                                TargetVel = ctgt.EstimatedVel,
                                TargetZ = ctgt.EstimatedZ,
                                TrackAgeS = System.Math.Max(0.0, world.TimeS - ctgt.LastUpdatedS)
                            });
                            queued++;
                        }
                        if (queued > 0)
                        {
                            mount.CooldownS = 90.0;
                            firedCounter = true;
                            break;
                        }
                    }

                    // Otherwise fire 1 acoustic wire-guided snap-shot down a fresh flaming datum for the incoming torpedo
                    if (!firedCounter && nearTorp.DetectedByEnemy && torpDist < 9500.0 && nearTorp.ShooterUnitId > 0)
                    {
                        var datum = table.FlamingDatums
                            .Where(d => d.SuspectUnitId == nearTorp.ShooterUnitId
                                        && world.TimeS - d.TimeS <= 180.0
                                        && Vec2.Distance(u.Pos, d.Pos) <= 28000.0)
                            .OrderByDescending(d => d.TimeS)
                            .FirstOrDefault();
                        if (datum is not null && CountInboundFriendlyTorpedoes(world, u.Team, nearTorp.ShooterUnitId) < 2)
                        {
                            var dd = Vec2.Distance(u.Pos, datum.Pos);
                            var snapWid = mount.Ammo
                                .Where(kv => kv.Value > 0)
                                .Select(kv => (wid: kv.Key, w: world.Db.Weapons[kv.Key]))
                                .Where(x => x.w.Type == WeaponType.Torpedo && x.w.SeekerType == SeekerType.Acoustic
                                            && dd >= x.w.MinRangeM && dd <= x.w.MaxRangeM)
                                .Select(x => x.wid)
                                .FirstOrDefault();
                            if (snapWid is not null && mount.TryConsume(snapWid, false))
                            {
                                var sw = world.Db.Weapons[snapWid];
                                u.PendingLaunches.Add(new PendingLaunch
                                {
                                    ReadyTimeS = world.TimeS,
                                    MountId = mount.MountId,
                                    Weapon = sw,
                                    TargetUnitId = nearTorp.ShooterUnitId,
                                    TargetPos = datum.Pos,
                                    TargetVel = Vec2.Zero,
                                    TargetZ = -150.0,
                                    TrackAgeS = System.Math.Max(0.0, world.TimeS - datum.TimeS)
                                });
                                mount.CooldownS = 90.0;
                                firedCounter = true;
                            }
                        }
                    }
                }
            }

            // Deploy decoy only when no buff is active and an incoming acoustic torpedo has not yet passed soft-kill resolution
            var needsDecoy = u.AcousticDecoyAmmo > 0
                             && u.DecoyCooldownS <= 0
                             && u.AcousticDecoyBuffUntilS <= world.TimeS
                             && enemyMunitions.Any(m => m.Spec.IsSubsurfaceWeapon
                                                        && m.Spec.SeekerType != SeekerType.Supercavitating
                                                        && !m.SoftKillAttempted
                                                        && Vec2.Distance(u.Pos, m.Pos) <= 8500.0);
            if (needsDecoy)
            {
                u.AcousticDecoyAmmo--;
                u.DecoyCooldownS = u.Spec.DecoysEw.CooldownS;
                u.AcousticDecoyBuffUntilS = world.TimeS + 30.0;
                world.LogEvent("soft_kill", u.Team, $"{u.Callsign} deployed acoustic decoy vs {nearTorp.Spec.Id}");
            }

            var vCavMps = (u.Spec.CavitationSpeedKt + 0.03 * System.Math.Abs(u.Z)) * Kinematics.KnotToMps;
            var awayHeading = (u.Pos - nearTorp.Pos).AngleRad;
            var targetedDirectly = nearTorp.TargetUnitId == u.Id;
            if (torpDist < 2500.0 && (targetedDirectly || torpDist < 1500.0))
            {
                // Terminal dodge without suicidal +66 dB cavitation flare (cap SSK at 7.5 m/s = 14.6 kt to stay below 15 kt AI sanity cap)
                u.TargetSpeedMps = isNuclearEvade
                    ? System.Math.Min(u.Spec.MaxSpeedMps, System.Math.Min(vCavMps - 0.5, 10.0))
                    : System.Math.Min(u.Spec.MaxSpeedMps, 7.5);
                u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 25.0), -250.0);
                u.TargetHeadingRad = awayHeading;
            }
            else if (torpDist < 6000.0)
            {
                // Medium-range evasion: controlled acoustic discipline & angle off stern to clear sonar baffles
                u.TargetSpeedMps = isNuclearEvade
                    ? System.Math.Min(u.Spec.MaxSpeedMps, System.Math.Min(vCavMps - 1.0, 8.2))
                    : System.Math.Min(u.Spec.MaxSpeedMps, 7.2);
                u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 25.0), -250.0);
                u.TargetHeadingRad = Kinematics.NormalizeAngle(awayHeading + u.CrankPreferenceSign * 0.55);
            }
            else
            {
                // Distant closing torpedo (6-11 km): quiet evasive turn below cavitation
                u.TargetSpeedMps = isNuclearEvade ? 6.0 : System.Math.Min(u.Spec.CruiseSpeedMps * 1.6, 5.5);
                u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 25.0), -200.0);
                u.TargetHeadingRad = Kinematics.NormalizeAngle(awayHeading + u.CrankPreferenceSign * 0.55);
            }
            u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, u.TargetHeadingRad, 25000.0);
            u.EvadeUntilS = world.TimeS + 25.0;
            return;
        }

        var isNuclear = u.Spec.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear;
        var hasMissileAmmo = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && !world.Db.Weapons[kv.Key].IsSubsurfaceWeapon));

        // 1b. Fleet withdrawal disengage: go deep & slip toward home edge (self-defense torpedoes only)
        if (world.TeamWithdrawing[(int)u.Team])
        {
            u.TargetHeadingRad = u.Team == TeamId.TeamA ? System.Math.PI : 0.0;
            u.TargetSpeedMps = 7.0;
            u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -160.0);
            var nearSubTargets = enemyTracks
                .Where(t => !t.IsMissionKilledObserved && t.Domain is Domain.Surface or Domain.Subsurface
                            && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .ToList();
            foreach (var stgt in nearSubTargets)
            {
                var sd = Vec2.Distance(u.Pos, stgt.EstimatedPos);
                if (sd > 55000.0) continue;
                foreach (var mount in u.Mounts)
                {
                    if (mount.CooldownS > 0) continue;
                    foreach (var (wid, count) in mount.Ammo)
                    {
                        if (count <= 0) continue;
                        var w = world.Db.Weapons[wid];
                        if (w.Type != WeaponType.Torpedo || !w.TargetDomains.Contains(stgt.Domain) || sd < w.MinRangeM || sd > w.MaxRangeM) continue;
                        if (mount.TryConsume(wid, false))
                        {
                            CombatSystem.SpawnOffensiveMunition(world, u, w, stgt);
                            mount.CooldownS = 90.0;
                            return;
                        }
                    }
                }
            }
            return;
        }

        // 2. Post-launch clearing maneuver (dive deep & move perpendicular to avoid ASW counter-attack on flaming datum)
        if (!u.IsSnorkeling && world.TimeS < u.SubLaunchClearUntilS)
        {
            u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -155.0);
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
                var isUsv = (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsUsv;
                var disp = (!world.Scenario.StrictFogOfWar || t.IsClassified) ? t.ObservedDisplacementTons : 4000.0;
                var distKm = System.Math.Max(Vec2.Distance(u.Pos, t.EstimatedPos) / 1000.0, 15.0);
                if (isUsv) return disp / (distKm * 30.0);
                return (t.Domain == Domain.Subsurface ? 3500.0 : disp) / distKm;
            })
            .ToList();

        // Check if we have a missile-worthy surface track (either synced or table-level during salvo plan)
        var anyNonUsvSurfaceTrack = enemyTracks.FirstOrDefault(t =>
            t.Domain == Domain.Surface && !t.IsMissionKilledObserved && t.Level >= TrackLevel.Coarse
            && (!world.Scenario.StrictFogOfWar || t.IsClassified)
            && !t.ObservedIsUsv);

        // 3. Periodic comms peek (posture-aware VLF discipline & exclusion radius)
        var tsSubCur = world.GetTacticalState(u.Team);
        var subProf = PostureRules.GetProfile(tsSubCur.Posture);
        var wantCommsPeek = false;
        if (!u.IsSnorkeling && world.TimeS >= u.EvadeUntilS)
        {
            var vlfSafeRadius = subProf.SuppressSubVlfNearThreat ? 45000.0 : 32000.0;
            var threatNearVlf = subProf.SuppressSubVlfNearThreat && enemyTracks.Any(t =>
                (t.Domain == Domain.Subsurface || t.Domain == Domain.Air || t.Domain == Domain.Surface)
                && !t.IsMissionKilledObserved
                && Vec2.Distance(u.Pos, t.EstimatedPos) < vlfSafeRadius);
            if (hasMissileAmmo && !enemyAswNear && !threatNearVlf)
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
                        u.NextCommsPeekS = world.TimeS + (subProf.SuppressSubVlfNearThreat
                            ? 300.0
                            : (tsSubCur.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack ? 180.0 : 240.0));
                    }
                }
            }
            else if (!hasMissileAmmo && world.TimeS >= 120.0)
            {
                var threatNearTorpVlf = enemyTracks.Any(t =>
                    (t.Domain == Domain.Subsurface || t.Domain == Domain.Air || t.Domain == Domain.Surface)
                    && !t.IsMissionKilledObserved
                    && Vec2.Distance(u.Pos, t.EstimatedPos) < vlfSafeRadius);
                if (!threatNearTorpVlf)
                {
                    if (world.TimeS < u.CommsPeekUntilS)
                    {
                        wantCommsPeek = true;
                    }
                    else if (world.TimeS >= u.NextCommsPeekS)
                    {
                        wantCommsPeek = true;
                        if (u.Z >= -45.0)
                        {
                            u.CommsPeekUntilS = world.TimeS + 12.0;
                            u.NextCommsPeekS = world.TimeS + 360.0;
                        }
                    }
                }
            }
        }

        // Rise to launch depth only when: (a) an authorized salvo order fires within 75s,
        // (b) pending queued missiles are still clearing the tubes/VLS, or
        // (c) no active plan covers a visible in-range target and a missile mount is nearly ready (<=75s)
        var hasPendingMissileLaunch = u.PendingLaunches.Any(pl => !pl.IsInterceptor && !pl.Weapon.IsSubsurfaceWeapon);
        var cycleReady = world.TimeS >= u.NextSubMissileCycleS;
        var hasSoonSalvoOrder = table.ActiveSalvoPlan?.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id && o.LaunchAtS - world.TimeS <= 75.0) ?? false;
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
                : System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -150.0);

            var mgSub = world.Scenario.MissionGoal;
            var isSubBarrierRunner = mgSub is not null && string.Equals(mgSub.Profile, "asw_barrier_hunt", StringComparison.OrdinalIgnoreCase)
                                     && (string.Equals(mgSub.AttackerTeam, "team_a", StringComparison.OrdinalIgnoreCase) ? TeamId.TeamA : TeamId.TeamB) == u.Team;
            var totalSubAmmo = u.RemainingTotalAmmo();
            if (totalSubAmmo == 0 && !isSubBarrierRunner)
            {
                // Winchester submarine shifts to quiet passive shadow-recon standoff (85-110 km) or rear withdrawal
                u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -180.0);
                var nearestKnownThreat = targets.OrderBy(t => DistSq(u.Pos, t.EstimatedPos)).FirstOrDefault();
                if (nearestKnownThreat is not null)
                {
                    var dThreat = Vec2.Distance(u.Pos, nearestKnownThreat.EstimatedPos);
                    if (dThreat < 85000.0)
                    {
                        var away = (u.Pos - nearestKnownThreat.EstimatedPos).AngleRad;
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, away, 45000.0);
                        u.TargetSpeedMps = System.Math.Min(u.Spec.CruiseSpeedMps, 4.0);
                    }
                    else
                    {
                        var perpShadow = Kinematics.NormalizeAngle((nearestKnownThreat.EstimatedPos - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.50);
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, perpShadow, 45000.0);
                        u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.80;
                    }
                }
                else
                {
                    var rearX = u.Team == TeamId.TeamA ? 180000.0 : world.Scenario.WidthM - 180000.0;
                    var rearPt = new Vec2(rearX, System.Math.Clamp(u.Pos.Y, 90000.0, System.Math.Max(90000.0, world.Scenario.HeightM - 90000.0)));
                    u.TargetHeadingRad = (rearPt - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.80;
                }
                return;
            }
            if (!isNuclear && !u.IsSnorkeling && u.BatteryPct <= (u.Spec.BatteryAipSpec?.SnorkelThresholdPct ?? 25.0) + 5.0 && u.BatteryPct > 10.0)
            {
                var snorkelThreat = enemyTracks
                    .Where(t => !t.IsMissionKilledObserved
                                && !(t.Domain == Domain.Air && t.IsClassified && t.ObservedRoleClass is not ("mpa" or "helo"))
                                && DistSq(u.Pos, t.EstimatedPos) <= 65000.0 * 65000.0)
                    .OrderBy(t => DistSq(u.Pos, t.EstimatedPos))
                    .FirstOrDefault();
                if (snorkelThreat is not null)
                {
                    u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -150.0);
                    u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - snorkelThreat.EstimatedPos).AngleRad, 45000.0);
                    u.TargetSpeedMps = System.Math.Min(u.Spec.CruiseSpeedMps, 4.0);
                    return;
                }
            }
            Vec2 ambushGoal;
            var stalkingQuietContact = false;
            if (isSubBarrierRunner)
            {
                ambushGoal = new Vec2(mgSub!.GoalX + (u.Team == TeamId.TeamA ? 25000.0 : -25000.0), System.Math.Clamp(u.Pos.Y, mgSub.GoalY - 35000.0, mgSub.GoalY + 35000.0));
            }
            else if (targets.Count > 0)
            {
                var tgt0 = targets[0];
                var memTgt = targets.FirstOrDefault(t =>
                    !t.ObservedIsAirbase
                    && !((!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsUsv));
                if (memTgt is not null)
                {
                    u.SubMemoryContactPos = memTgt.EstimatedPos;
                    u.SubMemoryContactVel = memTgt.EstimatedVel;
                    u.SubMemoryContactTimeS = world.TimeS;
                }
                var bestTorpRange = u.Mounts
                    .SelectMany(m => m.Ammo.Where(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Torpedo))
                    .Select(kv => world.Db.Weapons[kv.Key].MaxRangeM)
                    .DefaultIfEmpty(0.0)
                    .Max();
                var tgtDist = Vec2.Distance(u.Pos, tgt0.EstimatedPos);
                if ((!hasMissileAmmo || tgtDist > bestTorpRange) && tgt0.EstimatedVel.Length > 3.0 && tgtDist > 12000.0)
                {
                    var tLead = System.Math.Min(tgtDist / System.Math.Max(u.Spec.CruiseSpeedMps * 1.4, 4.5), 1800.0);
                    var leadPt = tgt0.EstimatedPos + tgt0.EstimatedVel * (tLead * 0.65);
                    ambushGoal = new Vec2(
                        System.Math.Clamp(leadPt.X, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(leadPt.Y, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else
                {
                    ambushGoal = tgt0.EstimatedPos;
                }
            }
            else
            {
                // Stalk local BearingOnly contacts or investigate fresh flaming datums quietly before falling back to patrol
                var nearestBearing = enemyTracks
                    .Where(t => !t.IsMissionKilledObserved && t.Domain is Domain.Subsurface or Domain.Surface
                                && SensorSystem.GetEffectiveTrackLevel(world, u, t) == TrackLevel.BearingOnly)
                    .OrderBy(t => DistSq(u.Pos, t.EstimatedPos))
                    .FirstOrDefault();
                var nearestDatum = (nearestBearing is null && !hasMissileAmmo)
                    ? table.FlamingDatums
                        .Where(d => world.TimeS - d.TimeS <= 240.0 && Vec2.Distance(u.Pos, d.Pos) <= 45000.0)
                        .OrderBy(d => DistSq(u.Pos, d.Pos))
                        .FirstOrDefault()
                    : null;

                if (nearestBearing is not null)
                {
                    stalkingQuietContact = true;
                    ambushGoal = new Vec2(
                        System.Math.Clamp(nearestBearing.EstimatedPos.X, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(nearestBearing.EstimatedPos.Y, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else if (nearestDatum is not null)
                {
                    stalkingQuietContact = true;
                    ambushGoal = new Vec2(
                        System.Math.Clamp(nearestDatum.Pos.X, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(nearestDatum.Pos.Y, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else
                {
                // Spread patrolling subs laterally across the barrier / objective axis (playbook-aware flank/feint/wolfpack routing)
                var tsSub = world.GetTacticalState(u.Team);
                var subTg = world.GetTaskGroup(u.Team, u.TaskGroupId);
                var isLargeSubMap = world.Scenario.WidthM >= 1000000.0;
                var mySubs = ctx.MySubs;
                var subIdx = ctx.SubIdx.GetValueOrDefault(u.Id, 0);
                var subHunterMode = !hasMissileAmmo || tsSub.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack;
                if (subHunterMode && u.SubMemoryContactPos.HasValue && (world.TimeS - u.SubMemoryContactTimeS) <= 3600.0)
                {
                    var elapsedMem = System.Math.Min(world.TimeS - u.SubMemoryContactTimeS + 900.0, 2400.0);
                    var pred = u.SubMemoryContactPos.Value + u.SubMemoryContactVel * (elapsedMem * 0.50);
                    var latSpread = ((subIdx % 3) - 1) * 18000.0;
                    ambushGoal = new Vec2(
                        System.Math.Clamp(pred.X, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(pred.Y + latSpread, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else if (subTg is not null && subTg.Role == TaskGroupRole.SubBarrier && !subHunterMode)
                {
                    var tgSubs = ctx.SubsByTaskGroupId.TryGetValue(subTg.Id, out var slist) ? slist : new List<UnitState> { u };
                    var tgIdx = System.Math.Max(0, tgSubs.FindIndex(s => s.Id == u.Id));
                    var tgAnchor = GetTaskGroupAnchor(world, subTg);
                    var spreadSpan = System.Math.Max(50000.0, subTg.PatrolRadiusM * 2.0);
                    var lat = tgSubs.Count > 1 ? ((double)tgIdx / (tgSubs.Count - 1) - 0.5) * spreadSpan : 0.0;
                    var lonBase = ((tgIdx % 3) - 1) * System.Math.Min(20000.0, subTg.PatrolRadiusM * 0.65);
                    var sweepLon = System.Math.Sin(world.TimeS / 2200.0 + tgIdx * 1.15) * System.Math.Min(22000.0, subTg.PatrolRadiusM * 0.75);
                    var sweepLat = System.Math.Cos(world.TimeS / 2900.0 + tgIdx * 0.85) * System.Math.Min(12000.0, subTg.PatrolRadiusM * 0.40);
                    ambushGoal = new Vec2(
                        System.Math.Clamp(tgAnchor.X + lonBase + sweepLon, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(tgAnchor.Y + lat + sweepLat + u.PatrolPhaseJitterM * 0.35, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else if (tsSub.AsymmetricAmbushMode && world.Scenario.Islands.Count > 0)
                {
                    var isl = world.Scenario.Islands[subIdx % world.Scenario.Islands.Count];
                    var orbitR = isl.RadiusM + 22000.0 + (subIdx % 3) * 14000.0;
                    var orbitAngle = (subIdx * 1.37) + world.TimeS / 2400.0;
                    ambushGoal = new Vec2(
                        System.Math.Clamp(isl.X + System.Math.Cos(orbitAngle) * orbitR, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(isl.Y + System.Math.Sin(orbitAngle) * orbitR, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                else
                {
                    var latStep = tsSub.ActivePlaybook switch
                    {
                        OperationalPlaybook.SubmarineWolfpack => isLargeSubMap ? 72000.0 : 40000.0,
                        OperationalPlaybook.FlankPincer => isLargeSubMap ? 68000.0 : 38000.0,
                        _ => 32000.0
                    };
                    var subLat = (subIdx - (mySubs.Count - 1) * 0.5) * latStep;
                    if (tsSub.ActivePlaybook == OperationalPlaybook.FeintAndFlank)
                        subLat += -tsSub.FeintSideSign * (isLargeSubMap ? 55000.0 : 28000.0);
                    subLat += u.PatrolPhaseJitterM * 0.5;
                    var forwardDir = u.Team == TeamId.TeamA ? 1.0 : -1.0;
                    var fwdPushM = tsSub.ActivePlaybook == OperationalPlaybook.SubmarineWolfpack
                        ? (isLargeSubMap ? 45000.0 : 25000.0) + System.Math.Abs(subLat) * 0.25
                        : 15000.0;
                    var lonJitter = isLargeSubMap ? ((subIdx % 4) - 1.5) * 65000.0 : 0.0;
                    ambushGoal = new Vec2(
                        System.Math.Clamp(objPos.X + forwardDir * fwdPushM + lonJitter, 30000.0, world.Scenario.WidthM - 30000.0),
                        System.Math.Clamp(objPos.Y + subLat, 35000.0, world.Scenario.HeightM - 35000.0));
                }
                }
            }
            var distToAmbush = Vec2.Distance(u.Pos, ambushGoal);
            u.TargetHeadingRad = (ambushGoal - u.Pos).AngleRad;
            if (world.Scenario.Islands.Count > 0)
                u.TargetHeadingRad = TerrainMath.ComputeIslandAvoidanceHeading(world.Scenario.Islands, u.Pos, u.TargetHeadingRad, 22000.0, 3500.0);

            if (wantCommsPeek || wantMissileLaunchDepth)
            {
                u.TargetSpeedMps = System.Math.Min(u.Spec.CruiseSpeedMps, 2.6);
            }
            else if (stalkingQuietContact)
            {
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            else if (distToAmbush > 45000.0 && !enemyAswNear && world.TimeS >= u.EvadeUntilS && world.TimeS >= u.SubLaunchClearUntilS)
            {
                if (isNuclear)
                {
                    // Posture-tuned sprint-and-drift cycle (capped <= 6.2 m/s for ASW barrier runners)
                    var sprintMps = isSubBarrierRunner ? System.Math.Min(subProf.NuclearSubSprintMps, 6.2) : subProf.NuclearSubSprintMps;
                    var cycle = ((int)(world.TimeS / 90.0)) % 3;
                    u.TargetSpeedMps = cycle != 2 ? sprintMps : 2.8;
                }
                else
                {
                    // Posture-tuned SSK transit (well below 11 kt cavitation & 15 kt sanity cap) if battery > 45%
                    u.TargetSpeedMps = u.BatteryPct > 45.0 ? subProf.SskTransitMps : u.Spec.CruiseSpeedMps;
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
            var isUsv = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedIsUsv;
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
                        var maxInbound = tgt.Domain == Domain.Subsurface ? 3 : 4;
                        var inbound = CountInboundFriendlyTorpedoes(world, u.Team, tgt.TargetUnitId);
                        if (inbound >= maxInbound) break;

                        var pickWid = SelectBestTorpedoWeaponId(world, mount, tgt, dist);
                        if (pickWid is null) continue;
                        var pickW = world.Db.Weapons[pickWid];
                        var pickCount = mount.Ammo.GetValueOrDefault(pickWid);

                        var salvoCount = System.Math.Min(System.Math.Min(2, maxInbound - inbound), pickCount);
                        for (var i = 0; i < salvoCount; i++)
                        {
                            if (!mount.TryConsume(pickWid, false)) break;
                            u.PendingLaunches.Add(new PendingLaunch
                            {
                                ReadyTimeS = world.TimeS + i * pickW.LaunchCadenceS,
                                MountId = mount.MountId,
                                Weapon = pickW,
                                TargetUnitId = tgt.TargetUnitId,
                                TargetPos = tgt.EstimatedPos,
                                TargetVel = tgt.EstimatedVel,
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
                        var isLongRangeStrategic = w.IsHypersonic || w.IsBallistic || w.MaxRangeM >= 500000.0;
                        if (isLongRangeStrategic)
                        {
                            if (tgt.Level < TrackLevel.Coarse) continue;
                            if ((tgt.IsDeadReckoned && (world.TimeS - tgt.LastUpdatedS) > 90.0) || tgt.UncertaintyM > 3200.0) continue;
                            if (world.Scenario.StrictFogOfWar && !tgt.IsClassified)
                            {
                                // Realistic SAR-only fog-of-war risk: only aggressive doctrines shoot unclassified large radar returns
                                if (doc.RiskTolerance < 0.65 || tgt.IsDeadReckoned) continue;
                            }
                            else if (tgt.IsClassified && enemyDdgAlive
                                     && (tgt.ObservedRoleClass is "convoy" or "logistics" or "aux" or "frigate" or "corvette" or "usv"
                                         || (!string.IsNullOrEmpty(tgt.ObservedRoleClass) && tgt.ObservedRoleClass != "surface" && !tgt.ObservedIsCapitalOrDdg)))
                            {
                                continue;
                            }
                        }
                        else if (tgt.Level < TrackLevel.Coarse || (world.Scenario.StrictFogOfWar && !tgt.IsClassified)) continue;
                        if (world.TickCount > 0 && world.TimeS - tgt.FirstDetectedS < 28.0) continue;
                        if (plan is not null && plan.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id)) continue;
                        if (plan is not null && tgt.TargetUnitId == plan.TargetUnitId)
                        {
                            var inPlan = plan.Orders.Any(o => o.UnitId == u.Id);
                            var activeInboundFriendly = world.Munitions.Count(m =>
                                m.IsActive && m.Team == u.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam
                                && m.TargetUnitId == tgt.TargetUnitId);
                            if (inPlan || activeInboundFriendly >= 12) continue;
                        }

                        if (enemyDdgAlive && (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && !tgt.ObservedIsCapitalOrDdg)
                        {
                            var reserve = (int)System.Math.Ceiling(u.InitialWeaponCount(wid) * doc.AmmoConservationRatio);
                            if (count <= reserve) continue;
                        }

                        var useSubCap = world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0;
                        var salvoCount = System.Math.Min(6, count);
                        if (useSubCap)
                        {
                            var cap = GetCampaignTargetSalvoCap(tgt);
                            var curIn = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(tgt.TargetUnitId);
                            if (curIn >= cap) continue;
                            salvoCount = System.Math.Min(salvoCount, cap - curIn);
                        }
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
                                TargetVel = tgt.EstimatedVel,
                                TargetZ = tgt.EstimatedZ,
                                TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                            });
                            if (useSubCap)
                                ctx.InboundAndQueuedAshmByTarget[tgt.TargetUnitId] = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(tgt.TargetUnitId) + 1;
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
        List<UnitState> surfaceFriends,
        bool hasFriendlyCarrier,
        Vec2 anchor,
        List<UnitState> aewUnits,
        List<UnitState> isrUnits,
        List<TrackEntry> enemyTracks,
        List<TrackEntry> activeEnemyAirTracks,
        List<TrackEntry> freshEnemyAirTracks,
        List<MunitionState> enemySamsTargetingUs,
        List<TrackEntry> surfaceEnemies,
        Vec2 objPos,
        bool hasIsrUav,
        TeamTickContext ctx)
    {
        if (u.AirState == AirMissionState.Rearming) return;

        // 1. Evade incoming enemy SAM/AAM threatening this aircraft (RWR lock or kinematic CPA inside 65 km MAR; outer-MAR beam/notch for fighters)
        var fuelCriticalRecovery = u.AirState is AirMissionState.Rtb or AirMissionState.Orphaned && u.FuelRemainingS <= 300.0;
        var incomingSam = fuelCriticalRecovery
            ? null
            : enemySamsTargetingUs
                .Where(s => SensorSystem.IsAirThreatClosingOnUnit(world, s, u, 65000.0))
                .OrderBy(s => Vec2.Distance(u.Pos, s.Pos))
                .FirstOrDefault();
        if (incomingSam is not null)
        {
            var dSam = Vec2.Distance(u.Pos, incomingSam.Pos);
            if (u.Spec.IsFighter && dSam > 40000.0)
            {
                // Outer MAR (40-65 km): fighter defensive beam/notch crank with shorter re-eval timer
                u.EvadeSamUntilS = world.TimeS + 18.0;
                u.EvadeSamHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos,
                    Kinematics.NormalizeAngle((incomingSam.Pos - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.50));
            }
            else
            {
                // Inside 40 km MAR or non-fighter HVAA: full 180-deg cold drag
                u.EvadeSamUntilS = world.TimeS + 28.0;
                u.EvadeSamHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - incomingSam.Pos).AngleRad);
                u.RadarActive = false;
            }
            u.ActiveSonarOn = false;
            u.JammingActive = u.Spec.DecoysEw.EwJamPower > 0.0 && u.JammingOffUntilS <= world.TimeS && u.SensorHealthRatio > 0.05;
            u.TargetHeadingRad = u.EvadeSamHeadingRad;
            u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            return;
        }
        if (world.TimeS < u.EvadeSamUntilS && !fuelCriticalRecovery)
        {
            var stillThreatened = !u.Spec.IsFighter
                                  || (u.EvadeSamUntilS - world.TimeS) > 20.0
                                  || enemySamsTargetingUs.Any(s => SensorSystem.IsAirThreatClosingOnUnit(world, s, u, 70000.0));
            if (stillThreatened)
            {
                u.RadarActive = false;
                u.JammingActive = u.Spec.DecoysEw.EwJamPower > 0.0 && u.JammingOffUntilS <= world.TimeS && u.SensorHealthRatio > 0.05;
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, u.EvadeSamHeadingRad);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            u.EvadeSamUntilS = world.TimeS;
        }

        var isIsr = u.Spec.IsIsr;
        var isAsw = u.Spec.IsAsw;
        var isHeli = u.Spec.IsHeli;
        var isCarrierAir = u.Spec.IsCarrierAir;
        var isAew = u.Spec.IsAew;
        var isEw = u.Spec.IsEw;
        var isFighter = u.Spec.IsFighter;
        var isBomber = u.Spec.IsBomber;
        var isMpa = u.Spec.IsMpa;

        // Per-TaskGroup local anchor for multi-CSG theaters (keeps North/Center/South air umbrellas distinct!)
        if (world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0)
        {
            if (!u.IsLandBasedAir && u.HomeShipUnitId > 0)
            {
                var homeShip = world.GetUnit(u.HomeShipUnitId);
                if (homeShip is not null && homeShip.IsAlive) anchor = homeShip.Pos;
            }
            else if (world.GetTaskGroup(u.Team, u.TaskGroupId) is { } airTg)
            {
                anchor = GetTaskGroupAnchor(world, airTg);
            }
        }

        // Land-based aircraft RTB / turnaround lifecycle (never crash on fuel exhaustion or land on a carrier)
        if (u.IsLandBasedAir)
        {
            if (u.AirState == AirMissionState.Rearming)
                return;
            var distBase = Vec2.Distance(u.Pos, u.HomeAirbasePos);
            var bingoFuel = (distBase / System.Math.Max(u.Spec.CruiseSpeedMps, 10.0)) * 1.40 + 240.0;
            var winchesterAir = (isAsw || isFighter || isBomber) && u.InitialTotalAmmo > 0 && u.RemainingTotalAmmo() == 0;
            // Shuttle divert in BOTH Airborne and Rtb states if assigned land airbase runway is cratered
            if (u.AirState is AirMissionState.Airborne or AirMissionState.Rtb
                && u.HomeAirbaseUnitId > 0
                && world.GetUnit(u.HomeAirbaseUnitId) is { IsAirbase: true } curAb
                && (!curAb.IsAlive || curAb.FlightDeckHp <= 0.0))
            {
                var altAb = world.Units
                    .Where(x => x.Team == u.Team && x.IsAirbase && x.IsAlive && x.FlightDeckHp > 0.0)
                    .OrderBy(x => Vec2.Distance(u.Pos, x.Pos))
                    .FirstOrDefault();
                if (altAb is not null)
                {
                    u.HomeAirbaseId = altAb.HomeAirbaseId;
                    u.HomeAirbaseUnitId = altAb.Id;
                    u.HomeAirbasePos = altAb.Pos;
                    distBase = Vec2.Distance(u.Pos, u.HomeAirbasePos);
                    bingoFuel = (distBase / System.Math.Max(u.Spec.CruiseSpeedMps, 10.0)) * 1.40 + 240.0;
                    world.LogEvent("air_divert", u.Team, $"{u.Callsign} diverting RTB from cratered {curAb.Callsign} to {altAb.Callsign}");
                }
            }
            if (u.AirState == AirMissionState.Airborne && (u.FuelRemainingS <= bingoFuel || winchesterAir || world.TeamWithdrawing[(int)u.Team]))
            {
                u.AirState = AirMissionState.Rtb;
                var rtbReason = world.TeamWithdrawing[(int)u.Team] ? "fleet withdrawal" : (winchesterAir ? "winchester" : "bingo fuel");
                world.LogEvent("air_rtb", u.Team, $"{u.Callsign} RTB to land airbase ({rtbReason})");
            }
            if (u.AirState == AirMissionState.Rtb)
            {
                u.RadarActive = false;
                u.ActiveSonarOn = false;
                u.JammingActive = false;
                u.TargetZ = u.Spec.DefaultAltitudeM;
                var homeAbCheck = u.HomeAirbaseUnitId > 0 ? world.GetUnit(u.HomeAirbaseUnitId) : null;
                var runwayOpen = homeAbCheck is null || (homeAbCheck.IsAlive && homeAbCheck.FlightDeckHp > 0.0);
                if (distBase <= 18000.0 && runwayOpen)
                {
                    u.AirState = AirMissionState.Rearming;
                    world.CachedUnjammedAirRelays = null;
                    world.CachedRelayPair = null;
                    u.RearmReadyAtS = world.TimeS + 1800.0;
                    u.SpeedMps = 0.0;
                    u.Pos = u.HomeAirbasePos;
                    world.LogEvent("air_rtb_complete", u.Team, $"{u.Callsign} recovered safely at land airbase");
                }
                else if (distBase <= 18000.0 && !runwayOpen)
                {
                    // Runway still cratered with no alternate open airbase — hold pattern awaiting repair (may ditch if fuel runs dry)
                    u.TargetHeadingRad = Kinematics.NormalizeAngle((u.HomeAirbasePos - u.Pos).AngleRad + System.Math.PI * 0.55);
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.75;
                }
                else
                {
                    u.TargetHeadingRad = (u.HomeAirbasePos - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.FuelRemainingS < bingoFuel * 0.75 ? u.Spec.MaxSpeedMps * 0.85 : u.Spec.CruiseSpeedMps;
                }
                return;
            }
        }

        // Helicopter & carrier-air RTB / Rearm-Refuel / Divert lifecycle
        if (!u.IsLandBasedAir && (isHeli || (isCarrierAir && (hasFriendlyCarrier || u.HomeShipUnitId > 0 || u.AirState == AirMissionState.Orphaned))))
        {
            if (u.AirState == AirMissionState.Rearming)
                return;

            var isFixedWingAew = isAew && u.Spec.MaxSpeedMps > 120.0;
            bool IsDeckCompatible(UnitState cv) =>
                isHeli || (cv.FlightDeckHp > 0.0 && (!isFixedWingAew || cv.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals));

            var home = world.GetUnit(u.HomeShipUnitId);
            var homeDeckUsable = home is not null && home.IsOperational && IsDeckCompatible(home);
            if (!homeDeckUsable)
            {
                var pool = isCarrierAir
                    ? surfaceFriends.Where(s => s.Spec.RoleTags.Contains("carrier", StringComparer.OrdinalIgnoreCase) && IsDeckCompatible(s))
                    : surfaceFriends.Where(s => !s.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase));
                var fallback = pool.OrderBy(s => Vec2.Distance(s.Pos, u.Pos)).FirstOrDefault();
                if (fallback is not null)
                {
                    u.HomeShipUnitId = fallback.Id;
                    home = fallback;
                    homeDeckUsable = true;
                }
                else
                {
                    u.AirState = AirMissionState.Orphaned;
                }
            }

            var winchesterAir = (isAsw || isFighter || isBomber) && u.InitialTotalAmmo > 0 && u.RemainingTotalAmmo() == 0;
            if (home is not null && homeDeckUsable)
            {
                var distHome = Vec2.Distance(u.Pos, home.Pos);
                var closingSpd = System.Math.Max(u.Spec.CruiseSpeedMps - home.SpeedMps, 40.0);
                var bingoFuel = (distHome / closingSpd) * 1.35 + 180.0;
                if (u.AirState == AirMissionState.Airborne && (u.FuelRemainingS <= bingoFuel || winchesterAir || world.TeamWithdrawing[(int)u.Team]))
                {
                    u.AirState = AirMissionState.Rtb;
                    var rtbReason = world.TeamWithdrawing[(int)u.Team] ? "fleet withdrawal" : (winchesterAir ? "winchester" : "bingo fuel");
                    world.LogEvent(isHeli ? "helo_rtb" : "air_rtb", u.Team, $"{u.Callsign} RTB to {home.Callsign} ({rtbReason})");
                }
                if (u.AirState == AirMissionState.Rtb)
                {
                    u.RadarActive = false;
                    u.ActiveSonarOn = false;
                    u.TargetZ = isHeli ? 180.0 : u.Spec.DefaultAltitudeM;
                    var recovRadius = isHeli ? 1800.0 : 3500.0;
                    if (distHome <= recovRadius)
                    {
                        u.AirState = AirMissionState.Rearming;
                        world.CachedUnjammedAirRelays = null;
                        world.CachedRelayPair = null;
                        var nightTurnMult = world.Scenario.DiurnalCycle is { Enabled: true } && home.Spec.IsCarrier
                            ? 1.0 + 0.20 * world.EffectiveNightFactor()
                            : 1.0;
                        u.RearmReadyAtS = world.TimeS + (home.Spec.HangarSpec?.RearmRefuelTimeS ?? 300.0) * nightTurnMult;
                        u.SpeedMps = 0.0;
                        u.Pos = home.Pos;
                    }
                    else
                    {
                        u.TargetHeadingRad = (home.Pos - u.Pos).AngleRad;
                        u.TargetSpeedMps = (u.FuelRemainingS < bingoFuel * 0.85 || distHome > 50000.0)
                            ? u.Spec.MaxSpeedMps * 0.90
                            : u.Spec.CruiseSpeedMps;
                    }
                    return;
                }
            }
            else if (u.AirState == AirMissionState.Orphaned && !isHeli)
            {
                var teamSpawnOrphan = u.Team == TeamId.TeamA ? world.Scenario.TeamA : world.Scenario.TeamB;
                var divertAb = world.Units
                    .Where(x => x.Team == u.Team && x.IsAirbase && x.IsAlive && x.FlightDeckHp > 0.0)
                    .OrderBy(x => Vec2.Distance(u.Pos, x.Pos))
                    .FirstOrDefault();
                var anyTeamAb = divertAb ?? world.Units
                    .Where(x => x.Team == u.Team && x.IsAirbase)
                    .OrderBy(x => Vec2.Distance(u.Pos, x.Pos))
                    .FirstOrDefault();
                var hasConfiguredAirbases = teamSpawnOrphan.Airbases.Count > 0;
                var divertBase = anyTeamAb is not null
                    ? anyTeamAb.Pos
                    : new Vec2(
                        u.Team == TeamId.TeamA ? 25000.0 : world.Scenario.WidthM - 25000.0,
                        System.Math.Clamp(u.Pos.Y, 60000.0, world.Scenario.HeightM - 60000.0));
                var distDivert = Vec2.Distance(u.Pos, divertBase);
                var divertBingo = (distDivert / System.Math.Max(u.Spec.CruiseSpeedMps, 10.0)) * 1.40 + 240.0;
                if (u.FuelRemainingS <= divertBingo || winchesterAir || world.TeamWithdrawing[(int)u.Team])
                {
                    u.RadarActive = false;
                    u.ActiveSonarOn = false;
                    u.JammingActive = false;
                    u.TargetZ = u.Spec.DefaultAltitudeM;
                    if (distDivert <= 18000.0)
                    {
                        if (divertAb is not null)
                        {
                            u.IsLandBasedAir = true;
                            u.HomeAirbaseUnitId = divertAb.Id;
                            u.HomeAirbaseId = divertAb.HomeAirbaseId;
                            u.HomeAirbasePos = divertAb.Pos;
                            u.AirState = AirMissionState.Rearming;
                            world.CachedUnjammedAirRelays = null;
                            world.CachedRelayPair = null;
                            u.RearmReadyAtS = world.TimeS + 1800.0;
                            u.SpeedMps = 0.0;
                            u.Pos = divertAb.Pos;
                            world.LogEvent("air_divert_complete", u.Team, $"{u.Callsign} diverted safely to {divertAb.Callsign}");
                        }
                        else if (hasConfiguredAirbases)
                        {
                            // All friendly airbases are cratered — hold pattern waiting for runway repair (never land on water)
                            u.TargetHeadingRad = Kinematics.NormalizeAngle((divertBase - u.Pos).AngleRad + System.Math.PI * 0.55);
                            u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.75;
                        }
                        else
                        {
                            // Blue-water theater with zero land airbases: withdraw off-station permanently (never relaunch from open ocean)
                            u.IsLandBasedAir = true;
                            u.HomeAirbasePos = divertBase;
                            u.AirState = AirMissionState.Rearming;
                            world.CachedUnjammedAirRelays = null;
                            world.CachedRelayPair = null;
                            u.RearmReadyAtS = double.MaxValue;
                            u.SpeedMps = 0.0;
                            u.Pos = divertBase;
                            world.LogEvent("air_divert_complete", u.Team, $"{u.Callsign} withdrew off-station safely after carrier loss (no land airbase in blue-water theater)");
                        }
                    }
                    else
                    {
                        u.TargetHeadingRad = (divertBase - u.Pos).AngleRad;
                        u.TargetSpeedMps = u.FuelRemainingS < divertBingo * 0.80
                            ? u.Spec.MaxSpeedMps * 0.88
                            : u.Spec.CruiseSpeedMps;
                    }
                    return;
                }
            }
        }

        // AEW&C high-altitude standoff orbit
        if (isAew)
        {
            if (u.MaxRadarRangeM > 0) u.RadarActive = true;
            u.TargetZ = u.Spec.DefaultAltitudeM;
            var enemyDdgs = ctx.ClassifiedEnemyDdgs;
            TrackEntry? nearestEnemyDdg = FindNearestTrack(u.Pos, enemyDdgs).Track;
            if (world.TeamWithdrawing[(int)u.Team])
            {
                var dir = u.Team == TeamId.TeamA ? -1.0 : 1.0;
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (new Vec2(System.Math.Clamp(anchor.X + dir * 100000.0, 55000.0, world.Scenario.WidthM - 55000.0), System.Math.Clamp(anchor.Y, 55000.0, world.Scenario.HeightM - 55000.0)) - u.Pos).AngleRad);
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }
            var aewEvadeDist = world.Scenario.WidthM >= 1200000.0 ? 350000.0 : 230000.0;
            var nearEnemyAirForAew = FindThreateningAirTrack(world, u, activeEnemyAirTracks, aewEvadeDist);
            if (nearEnemyAirForAew is not null)
            {
                if (nearEnemyAirForAew.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - nearEnemyAirForAew.EstimatedPos).AngleRad, 90000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            var aewPool = (world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0) && !string.IsNullOrEmpty(u.TaskGroupId)
                ? aewUnits.Where(f => f.AirState == AirMissionState.Airborne && string.Equals(f.TaskGroupId, u.TaskGroupId, StringComparison.OrdinalIgnoreCase)).ToList()
                : aewUnits.Where(f => f.AirState == AirMissionState.Airborne).ToList();
            var aewList = aewPool.Count > 0 ? aewPool : aewUnits.Where(f => f.AirState == AirMissionState.Airborne).ToList();
            var aewIdx = System.Math.Max(0, aewList.FindIndex(f => f.Id == u.Id));
            var aewLat = aewList.Count > 1 ? (aewIdx - (aewList.Count - 1) * 0.5) * 140000.0 : 0.0;
            var toObj = (objPos - anchor).Normalized();
            if (toObj.LengthSquared < 0.01) toObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
            var aewDist = world.Scenario.WidthM >= 1800000.0
                ? (world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0 ? 220000.0 : 185000.0)
                : (world.Scenario.WidthM >= 1000000.0
                    ? (world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0 ? 220000.0 : 165000.0)
                    : 80000.0);
            var esmBiasY = 0.0;
            if (world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0)
            {
                var esmLead = enemyTracks.Where(t => t.Level == TrackLevel.BearingOnly).OrderBy(t => DistSq(u.Pos, t.EstimatedPos)).FirstOrDefault();
                if (esmLead is not null)
                    esmBiasY = System.Math.Clamp(esmLead.EstimatedPos.Y - anchor.Y, -90000.0, 90000.0) * 0.5;
            }
            var tsAew = world.GetTacticalState(u.Team);
            if (tsAew.ActivePlaybook == OperationalPlaybook.BastionDefense)
                aewDist = System.Math.Max(55000.0, aewDist - 15000.0);
            // Always anchor AEW orbit behind own fleet/CAP; never chase enemy DDGs across the map
            var aewXMargin = System.Math.Min(70000.0, world.Scenario.WidthM * 0.15);
            var aewYMargin = System.Math.Min(110000.0, world.Scenario.HeightM * 0.25);
            var baseOrbitPt = new Vec2(
                System.Math.Clamp(anchor.X + toObj.X * aewDist + u.PatrolPhaseJitterM * 0.5, aewXMargin, world.Scenario.WidthM - aewXMargin),
                System.Math.Clamp(anchor.Y + toObj.Y * aewDist + esmBiasY + aewLat + tsAew.AewLateralBiasM, aewYMargin, world.Scenario.HeightM - aewYMargin));
            var orbitPt = baseOrbitPt;
            if (nearestEnemyDdg is not null)
            {
                var dToDdg = Vec2.Distance(baseOrbitPt, nearestEnemyDdg.EstimatedPos);
                if (dToDdg < 340000.0)
                {
                    var pullDir = (anchor - nearestEnemyDdg.EstimatedPos).Normalized();
                    if (pullDir.LengthSquared < 0.01) pullDir = new Vec2(u.Team == TeamId.TeamA ? -1.0 : 1.0, 0.0);
                    orbitPt = nearestEnemyDdg.EstimatedPos + pullDir * 340000.0;
                    orbitPt = new Vec2(
                        System.Math.Clamp(orbitPt.X, aewXMargin, world.Scenario.WidthM - aewXMargin),
                        System.Math.Clamp(orbitPt.Y, aewYMargin, world.Scenario.HeightM - aewYMargin));
                }
            }
            u.TargetHeadingRad = Vec2.Distance(u.Pos, orbitPt) < 18000.0
                ? Kinematics.NormalizeAngle((orbitPt - u.Pos).AngleRad + System.Math.PI * 0.55)
                : (orbitPt - u.Pos).AngleRad;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            return;
        }

        // Electronic Warfare / SEAD standoff jammer & ARM shooter
        if (isEw)
        {
            u.TargetZ = u.Spec.DefaultAltitudeM;
            if (u.MaxRadarRangeM > 0) u.RadarActive = true;
            var enemyAirNear = enemyTracks.Any(t => t.Domain == Domain.Air && Vec2.Distance(u.Pos, t.EstimatedPos) < 260000.0);
            var enemySurfNear = surfaceEnemies.Any(t => Vec2.Distance(u.Pos, t.EstimatedPos) < 320000.0);
            var nearCenter = Vec2.Distance(u.Pos, objPos) < 320000.0;
            if (u.Spec.DecoysEw.EwJamPower > 0.0 && u.JammingOffUntilS <= world.TimeS && u.SensorHealthRatio > 0.05 && !world.TeamWithdrawing[(int)u.Team])
                u.JammingActive = !world.Scenario.StrictFogOfWar || enemyAirNear || enemySurfNear || nearCenter;
            else
                u.JammingActive = false;
            if (!world.TeamWithdrawing[(int)u.Team])
            {
                TryAirToAirEngagement(world, table, u, freshEnemyAirTracks);
                TryAirToSurfaceStrike(world, doc, table, u, surfaceEnemies, preferArm: true, ctx: ctx);
            }
            var nearEnemyAirForEw = FindThreateningAirTrack(world, u, activeEnemyAirTracks, 125000.0);
            if (nearEnemyAirForEw is not null)
            {
                if (nearEnemyAirForEw.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - nearEnemyAirForEw.EstimatedPos).AngleRad, 70000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            var enemyDdgs = surfaceEnemies
                .Where(t => (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsDdgOrIamd)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .ToList();
            var tsEw = world.GetTacticalState(u.Team);
            if (enemyDdgs.Count > 0)
            {
                var nearest = enemyDdgs[0].EstimatedPos;
                var dir = u.Pos.X < nearest.X ? -1.0 : 1.0;
                var ewStandoff = tsEw.ActivePlaybook == OperationalPlaybook.SeadBaitAndStrike
                    ? 168000.0
                    : (tsEw.ActivePlaybook == OperationalPlaybook.CounterIsrSweep ? 175000.0 : 190000.0);
                var jamPt = new Vec2(System.Math.Clamp(nearest.X + dir * ewStandoff, 45000.0, world.Scenario.WidthM - 45000.0), System.Math.Clamp(nearest.Y, 45000.0, world.Scenario.HeightM - 45000.0));
                if (Vec2.Distance(u.Pos, jamPt) < 20000.0)
                {
                    u.TargetHeadingRad = (nearest - u.Pos).AngleRad; // face enemy radar to keep directional EW beam on target
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps * 0.85;
                }
                else
                {
                    u.TargetHeadingRad = (jamPt - u.Pos).AngleRad;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                }
            }
            else
            {
                var toObj = (objPos - anchor).Normalized();
                if (toObj.LengthSquared < 0.01) toObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var ewPush = world.Scenario.WidthM >= 1800000.0
                    ? System.Math.Clamp(ctx.CapScreenDepth + 20000.0, 520000.0, world.Scenario.WidthM * 0.42)
                    : (world.Scenario.StrictFogOfWar && world.Scenario.WidthM >= 1000000.0 ? 440000.0 : 110000.0);
                if (tsEw.ActivePlaybook == OperationalPlaybook.CounterIsrSweep) ewPush += 40000.0;
                else if (tsEw.ActivePlaybook == OperationalPlaybook.SeadBaitAndStrike) ewPush += 35000.0;
                ewPush += tsEw.CapDepthOffsetM * 0.8 + u.PatrolPhaseJitterM;
                var ewPt = new Vec2(
                    System.Math.Clamp(anchor.X + toObj.X * ewPush, 55000.0, world.Scenario.WidthM - 55000.0),
                    System.Math.Clamp(anchor.Y + toObj.Y * ewPush + u.MultiAxisApproachSign * 75000.0, 55000.0, world.Scenario.HeightM - 55000.0));
                u.TargetHeadingRad = Vec2.Distance(u.Pos, ewPt) < 25000.0
                    ? Kinematics.NormalizeAngle((ewPt - u.Pos).AngleRad + System.Math.PI * 0.55)
                    : (ewPt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            return;
        }

        // Multirole / Carrier Fighters (BVR CAP + standoff AShM/ARM strike + FOW forward recon sweep)
        if (isFighter)
        {
            u.TargetZ = u.Spec.DefaultAltitudeM;
            var hasAirToSurface = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type is WeaponType.Ashm or WeaponType.Arm));
            var hasAshm = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Ashm));
            var hasArm = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Arm));
            var isStealthFighter = u.Spec.IsStealth;
            var hasFriendlyAew = aewUnits.Any(f => f.AirState == AirMissionState.Airborne);
            var (nearestAir, nearestAirDistSq) = FindNearestTrack(u.Pos, activeEnemyAirTracks);
            var nearAirThreat = nearestAir is not null && nearestAirDistSq < 180000.0 * 180000.0;
            var forwardReconSweep = world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0 && world.Scenario.WidthM >= 1000000.0
                                    && hasAirToSurface && Vec2.Distance(u.Pos, anchor) > 350000.0;

            if (u.MaxRadarRangeM > 0)
            {
                if (world.Scenario.StrictFogOfWar && isStealthFighter)
                    u.RadarActive = !hasFriendlyAew || nearAirThreat || forwardReconSweep;
                else
                    u.RadarActive = true;
            }
            if (u.Spec.DecoysEw.EwJamPower > 0.0 && u.JammingOffUntilS <= world.TimeS && u.SensorHealthRatio > 0.05)
            {
                var closeAir = nearestAir is not null && nearestAirDistSq < 90000.0 * 90000.0;
                u.JammingActive = !world.Scenario.StrictFogOfWar || closeAir;
            }
            else
            {
                u.JammingActive = false;
            }
            if (!world.TeamWithdrawing[(int)u.Team])
            {
                if (hasAirToSurface && surfaceEnemies.Count > 0)
                {
                    var preferArm = (u.Spec.IsSead && hasArm) || !hasAshm;
                    TryAirToSurfaceStrike(world, doc, table, u, surfaceEnemies, preferArm: preferArm, ctx: ctx);
                    if (nearestAir is not null && nearestAirDistSq < 120000.0 * 120000.0)
                        TryAirToAirEngagement(world, table, u, freshEnemyAirTracks);
                }
                else
                {
                    TryAirToAirEngagement(world, table, u, freshEnemyAirTracks);
                }
            }
            if (world.TeamWithdrawing[(int)u.Team])
            {
                var dir = u.Team == TeamId.TeamA ? -1.0 : 1.0;
                u.TargetHeadingRad = (new Vec2(System.Math.Clamp(anchor.X + dir * 70000.0, 45000.0, world.Scenario.WidthM - 45000.0), System.Math.Clamp(anchor.Y, 45000.0, world.Scenario.HeightM - 45000.0)) - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }
            if (u.RemainingTotalAmmo() <= 0)
            {
                // Winchester / orphaned fighter: orbit safely over friendly fleet instead of chasing enemy air
                var toObjSafe = (objPos - anchor).Normalized();
                if (toObjSafe.LengthSquared < 0.01) toObjSafe = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var safePt = new Vec2(
                    System.Math.Clamp(anchor.X + toObjSafe.X * 30000.0, 50000.0, world.Scenario.WidthM - 50000.0),
                    System.Math.Clamp(anchor.Y + toObjSafe.Y * 30000.0, 50000.0, world.Scenario.HeightM - 50000.0));
                u.TargetHeadingRad = Vec2.Distance(u.Pos, safePt) < 20000.0
                    ? Kinematics.NormalizeAngle((safePt - u.Pos).AngleRad + System.Math.PI * 0.55)
                    : (safePt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }
            var tsAir = world.GetTacticalState(u.Team);
            var hasAirborneIsr = isrUnits.Any(f => f.AirState == AirMissionState.Airborne);
            var needReconStrikerList = world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0
                                       && hasAirToSurface && world.Scenario.WidthM >= 1000000.0
                                       && !hasAirborneIsr && world.TimeS >= 1200.0;
            var myStrikerIdx = needReconStrikerList ? ctx.StrikerIdx.GetValueOrDefault(u.Id, 99) : 99;
            var isDesignatedReconStriker = needReconStrikerList && myStrikerIdx < 2
                                           && !(nearestAir is not null && nearestAirDistSq < 85000.0 * 85000.0);
            // Outer Air Battle: allow long-range CAP fighters (1/3 of pool) to intercept detected enemy bomber/AEW tracks
            TrackEntry? outerBattleTarget = null;
            if (!hasAirToSurface && !u.Spec.IsSead && u.Id % 3 == 0 && u.FuelRemainingS > u.Spec.EnduranceS * 0.45)
            {
                var bestCapAam = u.Mounts
                    .SelectMany(m => m.Ammo.Where(kv => kv.Value > 0).Select(kv => world.Db.Weapons[kv.Key]))
                    .Where(w => w.Type == WeaponType.Aam)
                    .Select(w => w.MaxRangeM)
                    .DefaultIfEmpty(0.0)
                    .Max();
                if (bestCapAam >= 200000.0)
                {
                    outerBattleTarget = activeEnemyAirTracks
                        .Where(t => (!world.Scenario.StrictFogOfWar || t.IsClassified)
                                    && t.ObservedRoleClass is "bomber" or "aew"
                                    && DistSq(u.Pos, t.EstimatedPos) <= 360000.0 * 360000.0
                                    && !ctx.ClassifiedEnemyDdgs.Any(ddg => DistSq(t.EstimatedPos, ddg.EstimatedPos) < 180000.0 * 180000.0))
                        .OrderBy(t => t.ObservedRoleClass == "bomber" ? 0 : 1)
                        .ThenBy(t => DistSq(u.Pos, t.EstimatedPos))
                        .FirstOrDefault();
                }
            }
            if (isDesignatedReconStriker)
            {
                // QC-7 fixed: actively push designated 2-ship armed recon pair forward to acquire enemy CSG
                u.RadarActive = true;
                var toObj = (objPos - anchor).Normalized();
                if (toObj.LengthSquared < 0.01) toObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var perp = new Vec2(-toObj.Y, toObj.X);
                var capScreenDepth = ctx.CapScreenDepth;
                var reconDist = System.Math.Clamp(System.Math.Max(capScreenDepth + 90000.0, 520000.0), 420000.0, world.Scenario.WidthM * 0.44);
                var lat = (myStrikerIdx == 0 ? -1.0 : 1.0) * 65000.0;
                var rawRecon = anchor + toObj * reconDist + perp * System.Math.Clamp(lat + u.PatrolPhaseJitterM, -180000.0, 180000.0);
                var reconPt = new Vec2(
                    System.Math.Clamp(rawRecon.X, 75000.0, world.Scenario.WidthM - 75000.0),
                    System.Math.Clamp(rawRecon.Y, 95000.0, world.Scenario.HeightM - 95000.0));
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos,
                    Vec2.Distance(u.Pos, reconPt) < 35000.0
                        ? Kinematics.NormalizeAngle((reconPt - u.Pos).AngleRad + System.Math.PI * 0.55)
                        : (reconPt - u.Pos).AngleRad,
                    70000.0);
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            else if (hasAirToSurface && surfaceEnemies.Count > 0)
            {
                var ranked = RankSurfaceTargets(world, u.Pos, surfaceEnemies);
                var topTgt = ranked[0];
                var tgtPos = topTgt.EstimatedPos;
                var d = Vec2.Distance(u.Pos, tgtPos);
                var bestAshmR = GetBestRemainingAshmRange(world, u);
                var extLowAlt = tsAir.ActivePlaybook is OperationalPlaybook.SeadBaitAndStrike or OperationalPlaybook.EmconAmbush;
                var canLowAltPen = hasAshm && !u.Spec.IsEw && bestAshmR > 0.0 && bestAshmR < (extLowAlt ? 420000.0 : 350000.0)
                                   && topTgt.IsClassified && u.AirState == AirMissionState.Airborne
                                   && u.FuelRemainingS > u.Spec.EnduranceS * 0.35 && u.FuelRemainingS > 1200.0
                                   && !activeEnemyAirTracks.Any(t => (!world.Scenario.StrictFogOfWar || t.IsClassified)
                                                                     && t.ObservedRoleClass == "aew"
                                                                     && DistSq(u.Pos, t.EstimatedPos) < 260000.0 * 260000.0);
                var samFloor = topTgt.IsClassified
                    ? (canLowAltPen && u.Z <= 400.0 ? System.Math.Min(170000.0, bestAshmR * 0.85) : 195000.0)
                    : 170000.0;

                if (canLowAltPen && world.TimeS >= u.NextSalvoReadyS && d > samFloor)
                {
                    if (d <= (extLowAlt ? 380000.0 : 340000.0) && d > bestAshmR * 1.05)
                    {
                        u.TargetZ = 150.0;
                        if (SensorSystem.GetEffectiveTrackLevel(world, u, topTgt) >= TrackLevel.Coarse)
                            u.RadarActive = false;
                    }
                    else if (d <= bestAshmR * 1.05)
                    {
                        u.TargetZ = System.Math.Min(u.Spec.DefaultAltitudeM, 2500.0);
                    }
                }

                if (!topTgt.IsClassified && d >= samFloor)
                {
                    // Maintain radar dwell at safe standoff (~205-230 km) until target is classified!
                    u.RadarActive = true;
                    if (d > 235000.0)
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (tgtPos - u.Pos).AngleRad, 60000.0);
                    else
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle((tgtPos - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.5), 60000.0);
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                }
                else if (topTgt.IsClassified && world.TimeS >= u.NextSalvoReadyS && d > samFloor && d > bestAshmR * 0.90)
                {
                    // Multi-axis strike turn-in (playbook-biased flanks when closing to launch range)
                    var approachSign = tsAir.ActivePlaybook == OperationalPlaybook.FeintAndFlank
                        ? -tsAir.FeintSideSign
                        : (tsAir.ActivePlaybook == OperationalPlaybook.FlankPincer ? (u.Id % 2 == 0 ? 1 : -1) : u.MultiAxisApproachSign);
                    var offsetRad = d > bestAshmR * 1.15 ? approachSign * u.MultiAxisOffsetRad : 0.0;
                    u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle((tgtPos - u.Pos).AngleRad + offsetRad), 65000.0);
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                }
                else if (topTgt.IsClassified && world.TimeS >= u.NextSalvoReadyS && d > samFloor)
                {
                    // Hold steady inside weapon launch range while awaiting salvo dispatch
                    u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle((tgtPos - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.45), 65000.0);
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                }
                else
                {
                    u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - tgtPos).AngleRad, 65000.0);
                    u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.85;
                }
            }
            else if (outerBattleTarget is not null || (nearestAir is not null && (!hasAirToSurface || nearestAirDistSq < 185000.0 * 185000.0)))
            {
                var at = outerBattleTarget ?? nearestAir!;
                var d = outerBattleTarget is not null ? Vec2.Distance(u.Pos, at.EstimatedPos) : System.Math.Sqrt(nearestAirDistSq);
                var hasAamAmmo = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Aam));
                var bestAamRange = u.Mounts
                    .SelectMany(m => m.Ammo.Where(kv => kv.Value > 0).Select(kv => world.Db.Weapons[kv.Key]))
                    .Where(w => w.Type == WeaponType.Aam)
                    .Select(w => w.MaxRangeM)
                    .DefaultIfEmpty(120000.0)
                    .Max();
                var commitDist = bestAamRange > 220000.0
                    ? 185000.0
                    : System.Math.Clamp(bestAamRange * 0.34, 48000.0, 68000.0);
                var outnumberedVsStealth = false;
                if (!isStealthFighter && outerBattleTarget is null)
                {
                    var enemyStealthCount = activeEnemyAirTracks.Count(t =>
                        (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsStealth
                        && DistSq(u.Pos, t.EstimatedPos) <= 140000.0 * 140000.0);
                    if (enemyStealthCount >= 2)
                    {
                        var friendlyStealthNear = friendlyUnits.Any(f =>
                            f.Id != u.Id && f.Spec.Domain == Domain.Air && f.AirState == AirMissionState.Airborne
                            && f.Spec.IsStealth && DistSq(u.Pos, f.Pos) <= 100000.0 * 100000.0);
                        outnumberedVsStealth = !friendlyStealthNear;
                    }
                }
                if (outnumberedVsStealth)
                    commitDist *= 1.30;
                if (tsAir.ActivePlaybook == OperationalPlaybook.CounterIsrSweep && (!world.Scenario.StrictFogOfWar || at.IsClassified))
                    commitDist *= 1.08;
                var toTgt = (at.EstimatedPos - u.Pos).AngleRad;
                if (world.TickCount > 0 && world.TimeS >= u.NextCrankFlipS)
                {
                    if (world.Rng.Chance(0.45)) u.CrankPreferenceSign = -u.CrankPreferenceSign;
                    u.CrankJitterRad = world.Rng.NextRange(-0.12, 0.12);
                    u.NextCrankFlipS = world.TimeS + world.Rng.NextRange(65.0, 115.0);
                }
                var crankSign = (double)u.CrankPreferenceSign;
                double rawH;
                var samTrapHandled = false;
                if (!hasAirToSurface && !u.Spec.IsSead && ctx.ClassifiedEnemyDdgs.Count > 0)
                {
                    var (nearDdg, nearDdgDistSq) = FindNearestTrack(u.Pos, ctx.ClassifiedEnemyDdgs);
                    if (nearDdg is not null)
                    {
                        var dDdg = System.Math.Sqrt(nearDdgDistSq);
                        var samTrapRadius = isStealthFighter ? 135000.0 : 175000.0;
                        if (dDdg < samTrapRadius * 0.88)
                        {
                            rawH = (u.Pos - nearDdg.EstimatedPos).AngleRad;
                            u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.92;
                            samTrapHandled = true;
                        }
                        else if (dDdg < samTrapRadius * 1.15
                                 && Vec2.Distance(at.EstimatedPos, nearDdg.EstimatedPos) < samTrapRadius)
                        {
                            rawH = Kinematics.NormalizeAngle((nearDdg.EstimatedPos - u.Pos).AngleRad + crankSign * System.Math.PI * 0.52);
                            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                            samTrapHandled = true;
                        }
                        else
                        {
                            rawH = toTgt;
                        }
                    }
                    else
                    {
                        rawH = toTgt;
                    }
                }
                else
                {
                    rawH = toTgt;
                }
                if (!samTrapHandled)
                {
                    if (!hasAamAmmo)
                    {
                        // Fighter with 0 AAMs must never close toward hostile aircraft
                        rawH = Kinematics.NormalizeAngle(toTgt + crankSign * System.Math.PI * 0.72 + u.CrankJitterRad);
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.92;
                    }
                    else if (hasAirToSurface && d <= 95000.0)
                    {
                        // Strike fighters pump away only when inside real hostile engagement envelope
                        rawH = Kinematics.NormalizeAngle(toTgt + crankSign * System.Math.PI * 0.72 + u.CrankJitterRad);
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.92;
                    }
                    else if (d > commitDist)
                    {
                        rawH = toTgt;
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.90;
                    }
                    else if (d > (outnumberedVsStealth ? 75000.0 : 48000.0))
                    {
                        // 45-degree BVR crank with bounded jitter: maintain radar/datalink while slowing closure
                        rawH = Kinematics.NormalizeAngle(toTgt + crankSign * System.Math.PI * 0.25 + u.CrankJitterRad);
                        u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    }
                    else
                    {
                        // Beam/pump away inside merge threat envelope
                        rawH = Kinematics.NormalizeAngle(toTgt + crankSign * System.Math.PI * 0.60 + u.CrankJitterRad);
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.90;
                    }
                }
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, rawH, 60000.0);
            }
            else if (world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0 && hasAirToSurface && world.Scenario.WidthM >= 1000000.0)
            {
                // Hold behind/offset from friendly CAP screen while ISR pushes forward (never rush unescorted 250 km ahead of CAP!)
                var toObj = (objPos - anchor).Normalized();
                if (toObj.LengthSquared < 0.01) toObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var perp = new Vec2(-toObj.Y, toObj.X);
                var strikers = ctx.AirborneStrikers;
                var sIdx = ctx.StrikerIdx.GetValueOrDefault(u.Id, 0);
                var sCount = System.Math.Max(1, strikers.Count);
                var esmBearing = enemyTracks.Where(t => t.Domain == Domain.Surface && t.Level == TrackLevel.BearingOnly)
                    .OrderBy(t => DistSq(u.Pos, t.EstimatedPos)).FirstOrDefault();
                var capScreenDepth = ctx.CapScreenDepth;
                var hasAirborneIsrForSweep = hasAirborneIsr;
                var sweepDist = (!hasAirborneIsrForSweep && world.TimeS >= 1200.0 && sIdx < 2)
                    ? System.Math.Clamp(System.Math.Max(capScreenDepth + 80000.0, 500000.0), 420000.0, world.Scenario.WidthM * 0.44)
                    : (esmBearing is not null
                        ? System.Math.Clamp(capScreenDepth + 20000.0, 340000.0, world.Scenario.WidthM * 0.40)
                        : System.Math.Clamp(capScreenDepth - 45000.0 + (sIdx % 2) * 35000.0, 260000.0, world.Scenario.WidthM * 0.36));
                if (tsAir.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike)
                    sweepDist = System.Math.Min(sweepDist + 25000.0, world.Scenario.WidthM * 0.42);
                var lateral = sCount > 1 ? (sIdx - (sCount - 1) * 0.5) * 55000.0 : 0.0;
                if (tsAir.ActivePlaybook == OperationalPlaybook.FlankPincer)
                    lateral += (sIdx % 2 == 0 ? 1.0 : -1.0) * 65000.0;
                else if (tsAir.ActivePlaybook == OperationalPlaybook.FeintAndFlank)
                    lateral += -tsAir.FeintSideSign * 85000.0;
                var targetDir = esmBearing is not null ? (esmBearing.EstimatedPos - anchor).Normalized() : toObj;
                if (targetDir.LengthSquared < 0.01) targetDir = toObj;
                var rawSweep = anchor + targetDir * sweepDist + perp * System.Math.Clamp(lateral + u.PatrolPhaseJitterM, -190000.0, 190000.0);
                var sweepPt = new Vec2(
                    System.Math.Clamp(rawSweep.X, 75000.0, world.Scenario.WidthM - 75000.0),
                    System.Math.Clamp(rawSweep.Y, 95000.0, world.Scenario.HeightM - 95000.0));
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos,
                    Vec2.Distance(u.Pos, sweepPt) < 35000.0
                        ? Kinematics.NormalizeAngle((sweepPt - u.Pos).AngleRad + System.Math.PI * 0.55)
                        : (sweepPt - u.Pos).AngleRad,
                    70000.0);
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            else
            {
                var toObj = (objPos - anchor).Normalized();
                if (toObj.LengthSquared < 0.01) toObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var perp = new Vec2(-toObj.Y, toObj.X);
                var fighters = ctx.AirborneFighters;
                var fIdx = ctx.FighterIdx.GetValueOrDefault(u.Id, 0);
                var fCount = System.Math.Max(1, fighters.Count);
                var airProf = PostureRules.GetProfile(tsAir.Posture);
                var capDist = world.Scenario.WidthM >= 1800000.0
                    ? (world.Scenario.StrictFogOfWar ? System.Math.Min(Vec2.Distance(anchor, objPos) * 0.62, 560000.0) : 320000.0)
                    : (world.Scenario.WidthM >= 1000000.0
                        ? (world.Scenario.StrictFogOfWar ? System.Math.Min(440000.0, world.Scenario.WidthM * 0.32) : 240000.0)
                        : 165000.0);
                capDist *= airProf.CapDepthMult;
                if (tsAir.ActivePlaybook == OperationalPlaybook.CounterIsrSweep)
                {
                    capDist += world.Scenario.WidthM >= 1000000.0 ? 40000.0 : 20000.0;
                    if (isStealthFighter && tsAir.Posture != TeamPosture.BastionHold)
                        capDist += 25000.0;
                    else if (tsAir.Posture == TeamPosture.BastionHold)
                        capDist = System.Math.Min(capDist, world.Scenario.WidthM * 0.30);
                }
                else if (tsAir.ActivePlaybook == OperationalPlaybook.BastionDefense)
                    capDist *= 0.88;
                if (tsAir.DefensiveCapMode)
                    capDist *= 0.65;
                capDist = System.Math.Clamp(capDist + tsAir.CapDepthOffsetM, 75000.0, world.Scenario.WidthM * 0.44);
                var lateral = fCount > 1 ? (fIdx - (fCount - 1) * 0.5) * 32000.0 : 0.0;
                if (tsAir.ActivePlaybook == OperationalPlaybook.FeintAndFlank && !hasAirToSurface)
                {
                    var isFeintCap = fIdx < System.Math.Max(1, fCount / 2);
                    u.IsFeintElement = isFeintCap;
                    if (isFeintCap)
                    {
                        u.RadarActive = u.MaxRadarRangeM > 0;
                        lateral += tsAir.FeintSideSign * 75000.0;
                        capDist += 35000.0;
                    }
                    else
                    {
                        lateral += -tsAir.FeintSideSign * 75000.0;
                    }
                }
                else if (tsAir.ActivePlaybook == OperationalPlaybook.FlankPincer)
                {
                    lateral += (fIdx % 2 == 0 ? 1.0 : -1.0) * 55000.0;
                }
                var rawCap = anchor + toObj * capDist + perp * (lateral + tsAir.CapLateralBiasM + u.PatrolPhaseJitterM);
                var capPt = new Vec2(
                    System.Math.Clamp(rawCap.X, 45000.0, world.Scenario.WidthM - 45000.0),
                    System.Math.Clamp(rawCap.Y, 45000.0, world.Scenario.HeightM - 45000.0));
                u.TargetHeadingRad = Vec2.Distance(u.Pos, capPt) < 25000.0
                    ? Kinematics.NormalizeAngle((capPt - u.Pos).AngleRad + System.Math.PI * 0.55)
                    : (capPt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            }
            return;
        }

        // Maritime Strike Bombers (high-alt standoff cruise/hypersonic salvo carrier)
        if (isBomber)
        {
            u.TargetZ = u.Spec.DefaultAltitudeM;
            if (u.MaxRadarRangeM > 0) u.RadarActive = true;
            if (!world.TeamWithdrawing[(int)u.Team])
                TryAirToSurfaceStrike(world, doc, table, u, surfaceEnemies, preferArm: false, ctx: ctx);

            var hasStrikeAmmo = GetBestRemainingAshmRange(world, u) > 0;
            if (!hasStrikeAmmo || world.TeamWithdrawing[(int)u.Team])
            {
                var dir = u.Team == TeamId.TeamA ? -1.0 : 1.0;
                var homeOrbit = new Vec2(
                    System.Math.Clamp(anchor.X + dir * 120000.0, 45000.0, world.Scenario.WidthM - 45000.0),
                    System.Math.Clamp(anchor.Y, 45000.0, world.Scenario.HeightM - 45000.0));
                u.TargetHeadingRad = Vec2.Distance(u.Pos, homeOrbit) < 25000.0
                    ? Kinematics.NormalizeAngle((homeOrbit - u.Pos).AngleRad + System.Math.PI * 0.5)
                    : (homeOrbit - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }
            var nearEnemyAirForBomber = FindThreateningAirTrack(world, u, activeEnemyAirTracks, 210000.0);
            if (nearEnemyAirForBomber is not null)
            {
                if (nearEnemyAirForBomber.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - nearEnemyAirForBomber.EstimatedPos).AngleRad, 70000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            if (surfaceEnemies.Count == 0)
            {
                // Armed bomber with no surface picture flies a forward standoff search racetrack
                var teamSign = u.Team == TeamId.TeamA ? 1.0 : -1.0;
                var fwdDir = (Vec2.Distance(objPos, anchor) > 90000.0 && (objPos.X - anchor.X) * teamSign > 0.0)
                    ? (objPos - anchor).Normalized()
                    : new Vec2(teamSign, 0.0);
                var perp = new Vec2(-fwdDir.Y, fwdDir.X);
                var bombers = ctx.Bombers;
                var bIdx = ctx.BomberIdx.GetValueOrDefault(u.Id, 0);
                var bLat = (bIdx - (bombers.Count - 1) * 0.5) * 45000.0;
                var bomberPush = world.Scenario.WidthM >= 1000000.0 ? 110000.0 : 90000.0;
                var searchPt = anchor + fwdDir * bomberPush + perp * bLat;
                searchPt = new Vec2(
                    System.Math.Clamp(searchPt.X, 50000.0, world.Scenario.WidthM - 50000.0),
                    System.Math.Clamp(searchPt.Y, 50000.0, world.Scenario.HeightM - 50000.0));
                u.TargetHeadingRad = Vec2.Distance(u.Pos, searchPt) < 28000.0
                    ? Kinematics.NormalizeAngle((searchPt - u.Pos).AngleRad + System.Math.PI * 0.5)
                    : (searchPt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }
            var tsBmb = world.GetTacticalState(u.Team);
            var tgtPos = RankSurfaceTargets(world, u.Pos, surfaceEnemies)[0].EstimatedPos;
            var standoff = System.Math.Max(240000.0, GetBestRemainingAshmRange(world, u) * 0.88);
            var dist = Vec2.Distance(u.Pos, tgtPos);
            if (dist > standoff)
            {
                var bmbSign = tsBmb.ActivePlaybook == OperationalPlaybook.FeintAndFlank
                    ? -tsBmb.FeintSideSign
                    : (tsBmb.ActivePlaybook == OperationalPlaybook.FlankPincer ? (u.Id % 2 == 0 ? 1 : -1) : u.MultiAxisApproachSign);
                var bmbOffset = dist > standoff * 1.20 ? bmbSign * u.MultiAxisOffsetRad : 0.0;
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle((tgtPos - u.Pos).AngleRad + bmbOffset), 65000.0);
            }
            else
            {
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - tgtPos).AngleRad, 65000.0);
            }
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            return;
        }

        // Fixed-wing Maritime Patrol Aircraft (P-8A / Y-8Q: high-alt sonobuoy, torpedo, standoff AShM)
        if (isMpa)
        {
            u.TargetZ = u.Spec.DefaultAltitudeM;
            if (u.MaxRadarRangeM > 0) u.RadarActive = true;
            if (!world.TeamWithdrawing[(int)u.Team])
                TryAirToSurfaceStrike(world, doc, table, u, surfaceEnemies, preferArm: false, ctx: ctx);

            var subTgt = FindNearestTrack(u.Pos, ctx.ActiveSubTracks).Track;
            if (subTgt is not null && !world.TeamWithdrawing[(int)u.Team])
            {
                var sd = Vec2.Distance(u.Pos, subTgt.EstimatedPos);
                var effSubLvl = SensorSystem.GetEffectiveTrackLevel(world, u, subTgt);
                var activeTorpsOnTgt = world.Munitions.Count(m => m.IsActive && m.Team == u.Team && m.Spec.IsSubsurfaceWeapon && m.TargetUnitId == subTgt.TargetUnitId);
                if (activeTorpsOnTgt < 2 && (effSubLvl >= TrackLevel.Coarse || subTgt.UncertaintyM <= 2500.0))
                {
                    foreach (var mount in u.Mounts)
                    {
                        if (mount.CooldownS > 0) continue;
                        foreach (var (wid, count) in mount.Ammo)
                        {
                            if (count <= 0) continue;
                            var w = world.Db.Weapons[wid];
                            if (w.Type != WeaponType.Torpedo || sd < w.MinRangeM || sd > System.Math.Min(w.MaxRangeM, 3500.0)) continue;
                            if (mount.TryConsume(wid, false))
                            {
                                CombatSystem.SpawnOffensiveMunition(world, u, w, subTgt);
                                mount.CooldownS = 45.0;
                                break;
                            }
                        }
                    }
                }
            }
            var tsMpa = world.GetTacticalState(u.Team);
            var teamSignMpa = u.Team == TeamId.TeamA ? 1.0 : -1.0;
            var fwdDirMpa = (Vec2.Distance(objPos, anchor) > 90000.0 && (objPos.X - anchor.X) * teamSignMpa > 0.0)
                ? (objPos - anchor).Normalized()
                : new Vec2(teamSignMpa, 0.0);
            var perpMpa = new Vec2(-fwdDirMpa.Y, fwdDirMpa.X);
            var mpaList = ctx.Mpas;
            var mIdx = ctx.MpaIdx.GetValueOrDefault(u.Id, 0);
            var mLat = (mIdx - (mpaList.Count - 1) * 0.5) * 45000.0 + u.PatrolPhaseJitterM * 0.7;
            var mpaDepthM = tsMpa.ActivePlaybook == OperationalPlaybook.AswHunterKiller ? 150000.0 : 120000.0;
            var defaultPatrol = anchor + fwdDirMpa * mpaDepthM + perpMpa * mLat;
            var mpaDatumAngle = (mIdx * 1.57) + world.TimeS / 240.0;
            var mpaDatumRadius = 10000.0 + (mIdx % 2) * 4000.0;
            var patrolGoal = subTgt?.EstimatedPos
                ?? ((ctx.LatestFlamingDatum is { } lfd && world.TimeS - lfd.TimeS <= 300.0 && Vec2.Distance(u.Pos, lfd.Pos) <= 220000.0)
                    ? lfd.Pos + new Vec2(System.Math.Cos(mpaDatumAngle), System.Math.Sin(mpaDatumAngle)) * mpaDatumRadius
                    : defaultPatrol);
            patrolGoal = new Vec2(
                System.Math.Clamp(patrolGoal.X, 60000.0, world.Scenario.WidthM - 60000.0),
                System.Math.Clamp(patrolGoal.Y, 60000.0, world.Scenario.HeightM - 60000.0));
            var inSonobuoyZone = (subTgt is not null && Vec2.Distance(u.Pos, subTgt.EstimatedPos) <= 85000.0)
                                 || Vec2.Distance(u.Pos, patrolGoal) <= 95000.0
                                 || Vec2.Distance(u.Pos, anchor) <= 90000.0;
            var buoyMinSpacing = (subTgt is not null && SensorSystem.GetEffectiveTrackLevel(world, u, subTgt) < TrackLevel.Coarse) ? 3500.0 : 12000.0;
            if (inSonobuoyZone && u.SonobuoysRemaining > 0 && world.TimeS >= u.NextSonobuoyDropS && !world.Sonobuoys.Any(b => b.Team == u.Team && Vec2.Distance(b.Pos, u.Pos) < buoyMinSpacing))
            {
                var buoyId = world.AllocateSonobuoyId();
                world.Sonobuoys.Add(new SonobuoyState
                {
                    Id = buoyId, Team = u.Team, Pos = u.Pos, DepthM = -120.0,
                    DeployedAtS = world.TimeS, ExpiresAtS = world.TimeS + 2400.0,
                    MaxRangeM = 18000.0, Sensitivity = 1.45
                });
                u.SonobuoysRemaining--;
                u.NextSonobuoyDropS = world.TimeS + (tsMpa.ActivePlaybook == OperationalPlaybook.AswHunterKiller
                    ? (subTgt is not null ? 18.0 : 42.0)
                    : (subTgt is not null ? 25.0 : 60.0));
                world.LogEvent("sonobuoy_drop", u.Team, $"{u.Callsign} dropped sonobuoy #{buoyId} ({u.SonobuoysRemaining} left)");
            }
            var nearEnemyAirForMpa = FindThreateningAirTrack(world, u, activeEnemyAirTracks, 210000.0);
            if (nearEnemyAirForMpa is not null)
            {
                if (nearEnemyAirForMpa.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - nearEnemyAirForMpa.EstimatedPos).AngleRad, 70000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            var enemyDdgs = surfaceEnemies
                .Where(t => (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsDdgOrIamd)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos)).ToList();
            if (enemyDdgs.Count > 0 && Vec2.Distance(u.Pos, enemyDdgs[0].EstimatedPos) < 235000.0)
            {
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - enemyDdgs[0].EstimatedPos).AngleRad, 65000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                return;
            }
            u.TargetHeadingRad = Vec2.Distance(u.Pos, patrolGoal) < 25000.0
                ? Kinematics.NormalizeAngle((patrolGoal - u.Pos).AngleRad + System.Math.PI * 0.55)
                : (patrolGoal - u.Pos).AngleRad;
            u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
            return;
        }

        if (isIsr)
        {
            var hasOffensiveAshm = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Ashm));
            var hasOffensiveArm = u.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Arm));
            var hasOffensiveStrike = hasOffensiveAshm || hasOffensiveArm;
            if (hasOffensiveStrike && !world.TeamWithdrawing[(int)u.Team] && surfaceEnemies.Count > 0)
            {
                TryAirToSurfaceStrike(world, doc, table, u, surfaceEnemies, preferArm: u.Spec.IsSead || !hasOffensiveAshm, ctx: ctx);
                var strikeAirEvade = FindThreateningAirTrack(world, u, activeEnemyAirTracks, 130000.0);
                if (strikeAirEvade is not null)
                {
                    if (strikeAirEvade.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                    var evadeDir = (u.Pos - strikeAirEvade.EstimatedPos).AngleRad + u.CrankPreferenceSign * 0.55;
                    u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle(evadeDir), 110000.0);
                    u.TargetSpeedMps = u.Spec.MaxSpeedMps;
                    return;
                }
                {
                    var rankedIsrTgts = RankSurfaceTargets(world, u.Pos, surfaceEnemies);
                    var topIsrTgt = rankedIsrTgts[0];
                    var tgtPosIsr = topIsrTgt.EstimatedPos;
                    var distIsrTgt = Vec2.Distance(u.Pos, tgtPosIsr);
                    var bestOffR = GetBestRemainingAshmRange(world, u);
                    if (bestOffR <= 0.0)
                    {
                        bestOffR = u.Mounts
                            .SelectMany(m => m.Ammo.Where(kv => kv.Value > 0).Select(kv => world.Db.Weapons[kv.Key]))
                            .Where(w => w.Type == WeaponType.Arm)
                            .Select(w => w.MaxRangeM)
                            .DefaultIfEmpty(120000.0)
                            .Max();
                    }
                    var ucavFloor = System.Math.Min(175000.0, bestOffR * 0.80);
                    if (u.MaxRadarRangeM > 0) u.RadarActive = true;
                    if (topIsrTgt.IsClassified && world.TimeS >= u.NextSalvoReadyS && distIsrTgt > bestOffR * 0.90 && distIsrTgt > ucavFloor)
                    {
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (tgtPosIsr - u.Pos).AngleRad, 110000.0);
                        u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    }
                    else if (distIsrTgt < ucavFloor || world.TimeS < u.NextSalvoReadyS)
                    {
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, (u.Pos - tgtPosIsr).AngleRad, 110000.0);
                        u.TargetSpeedMps = u.Spec.MaxSpeedMps * 0.90;
                    }
                    else
                    {
                        u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle((tgtPosIsr - u.Pos).AngleRad + u.CrankPreferenceSign * System.Math.PI * 0.48), 110000.0);
                        u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    }
                    return;
                }
            }

            var tsIsr = world.GetTacticalState(u.Team);
            var uavIdx = ctx.IsrIdx.GetValueOrDefault(u.Id, 0);
            var uavCount = System.Math.Max(1, ctx.IsrIdx.Count);
            // Layer 1/2: Blink radar on EmconAmbush / stealth wing of FeintAndFlank while searching
            if (u.MaxRadarRangeM > 0)
            {
                if (world.Scenario.StrictFogOfWar && surfaceEnemies.Count == 0 && world.TimeS >= 45.0
                    && (tsIsr.ActivePlaybook == OperationalPlaybook.EmconAmbush
                        || (tsIsr.ActivePlaybook == OperationalPlaybook.FeintAndFlank && uavCount > 1 && uavIdx > 0)))
                {
                    u.RadarActive = ((world.TimeS + u.RadarBlinkPhaseS) % 105.0) < 40.0;
                }
                else
                {
                    u.RadarActive = true;
                }
            }

            if (world.TeamWithdrawing[(int)u.Team])
            {
                var pullBackX = u.Team == TeamId.TeamA ? -80000.0 : 80000.0;
                var pullBackY = (uavIdx - (uavCount - 1) * 0.5) * 80000.0;
                var retreatPt = new Vec2(
                    System.Math.Clamp(anchor.X + pullBackX, 30000.0, world.Scenario.WidthM - 30000.0),
                    System.Math.Clamp(anchor.Y + pullBackY, 40000.0, world.Scenario.HeightM - 40000.0));
                u.TargetHeadingRad = (retreatPt - u.Pos).AngleRad;
                u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                return;
            }

            var nearestDdgTrack = FindNearestTrack(u.Pos, ctx.ClassifiedEnemyDdgs).Track;

            var isrAirEvadeDist = world.Scenario.WidthM >= 1200000.0
                ? 280000.0
                : (surfaceEnemies.Count == 0 ? 165000.0 : 185000.0);
            var nearAirForIsr = FindThreateningAirTrack(world, u, activeEnemyAirTracks, isrAirEvadeDist);

            var safeRadius = System.Math.Clamp(235000.0 - 45000.0 * doc.RiskTolerance, 185000.0, 235000.0);
            if (nearAirForIsr is not null)
            {
                if (nearAirForIsr.IsFalseGhost) RecordDrfmDistraction(world, u.Id);
                var evadeRaw = (u.Pos - nearAirForIsr.EstimatedPos).AngleRad + (uavIdx % 2 == 0 ? 0.65 : -0.65);
                u.TargetHeadingRad = ClampHeadingAwayFromMapEdge(world, u.Pos, Kinematics.NormalizeAngle(evadeRaw), 70000.0);
                u.TargetSpeedMps = u.Spec.MaxSpeedMps;
            }
            else if (nearestDdgTrack is not null)
            {
                var nearestDdg = nearestDdgTrack.EstimatedPos;
                var dirFromDdg = u.Pos.X < nearestDdg.X ? -1.0 : 1.0;
                var capX = System.Math.Clamp(nearestDdg.X + dirFromDdg * safeRadius, 35000.0, world.Scenario.WidthM - 35000.0);
                var yLow = 42000.0;
                var yHigh = System.Math.Max(yLow + 20000.0, world.Scenario.HeightM - 42000.0);

                if (u.PatrolLegIndex == 0 && uavCount > 1 && (uavIdx % 2 == 1) && u.Pos.Y > (yLow + yHigh) * 0.5 && world.TimeS < 2400.0)
                    u.PatrolLegIndex = 1;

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
                // Advance toward objective until spotting the enemy fleet (fan out wide N/S with bounded seed randomization)
                var baseToObj = (objPos - anchor).Normalized();
                if (baseToObj.LengthSquared < 0.01) baseToObj = new Vec2(u.Team == TeamId.TeamA ? 1.0 : -1.0, 0.0);
                var toObj = Vec2.FromAngle(Kinematics.NormalizeAngle(baseToObj.AngleRad + tsIsr.IsrSweepAngleOffsetRad));
                var perp = new Vec2(-baseToObj.Y, baseToObj.X);
                var scoutDist = (world.Scenario.WidthM >= 1800000.0 && world.Scenario.StrictFogOfWar
                    ? System.Math.Min(Vec2.Distance(anchor, objPos) * 0.95, world.Scenario.WidthM * 0.48)
                    : (world.Scenario.StrictFogOfWar && world.Scenario.WidthM >= 1000000.0
                        ? System.Math.Min(world.Scenario.WidthM * 0.45, 580000.0)
                        : (world.Scenario.WidthM >= 600000.0 ? 220000.0 : 120000.0))) * tsIsr.IsrDepthMult;
                var lateralSpread = uavCount > 1 ? (uavIdx - (uavCount - 1) * 0.5) * 140000.0 : 0.0;
                if (tsIsr.ActivePlaybook == OperationalPlaybook.FeintAndFlank)
                    lateralSpread += (uavIdx == 0 ? tsIsr.FeintSideSign : -tsIsr.FeintSideSign) * 45000.0;
                var rawScout = anchor + toObj * scoutDist + perp * (lateralSpread + u.PatrolPhaseJitterM);
                var scoutPt = new Vec2(
                    System.Math.Clamp(rawScout.X, 35000.0, world.Scenario.WidthM - 35000.0),
                    System.Math.Clamp(rawScout.Y, 42000.0, world.Scenario.HeightM - 42000.0));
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
                var isDesignatedScout = ctx.AswHeloCount == 1 || u.Id % 2 == 0;
                var wantHeloRadar = !hasIsrUav && (world.TimeS - table.LastSurfaceEnemySeenS > 120.0) && isDesignatedScout;
                if (wantHeloRadar != u.RadarActive)
                {
                    u.RadarActive = wantHeloRadar;
                    u.RadarToggleReadyAtS = world.TimeS + 150.0;
                }
            }

            // Priority 1: Confirmed sub track
            var subTarget = FindNearestTrack(u.Pos, ctx.ActiveSubTracks).Track;

            // Priority 2: Flaming datum within 160 km
            var datum = table.FlamingDatums
                .Where(fd => Vec2.Distance(u.Pos, fd.Pos) <= 160000.0)
                .OrderByDescending(fd => fd.TimeS)
                .FirstOrDefault();

            // Deploy passive sonobuoys along ASW barrier / flaming datum / outer SAM exclusion edge
            if (u.SonobuoysRemaining > 0 && world.TimeS >= u.NextSonobuoyDropS)
            {
                var nearEnemyDdgForBuoy = surfaceEnemies
                    .Where(t => (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsDdgOrIamd)
                    .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                    .FirstOrDefault();
                var dToEnemyDdg = nearEnemyDdgForBuoy is not null ? Vec2.Distance(u.Pos, nearEnemyDdgForBuoy.EstimatedPos) : double.MaxValue;
                var inBuoyZone = datum is not null || subTarget is not null
                                 || (dToEnemyDdg >= 50000.0 && dToEnemyDdg <= 85000.0)
                                 || (u.HasSearchWaypoint && Vec2.Distance(u.Pos, u.SearchWaypoint) <= 15000.0);
                var spaced = !world.Sonobuoys.Any(b => b.Team == u.Team && Vec2.Distance(b.Pos, u.Pos) < 12000.0);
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
                .Where(t => (!world.Scenario.StrictFogOfWar || t.IsClassified) && t.ObservedIsDdgOrIamd)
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
                if (d <= 12000.0 && subTarget.Level < TrackLevel.Coarse)
                {
                    u.TargetZ = 35.0;
                    u.TargetSpeedMps = 2.0;
                    u.ActiveSonarOn = true;
                    u.DippingHoverUntilS = System.Math.Max(u.DippingHoverUntilS, world.TimeS + 8.0);
                }
                else
                {
                    u.TargetZ = 180.0;
                    u.TargetSpeedMps = u.Spec.CruiseSpeedMps;
                    u.ActiveSonarOn = false;
                }

                var activeTorpsOnTgt = world.Munitions.Count(m => m.IsActive && m.Team == u.Team && m.Spec.IsSubsurfaceWeapon && m.TargetUnitId == subTarget.TargetUnitId);
                if (d <= 3500.0 && subTarget.Level >= TrackLevel.Coarse && activeTorpsOnTgt < 2)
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
                var datumAgeS = world.TimeS - datum.TimeS;
                var datumSearchPt = datum.Pos;
                if (datumAgeS > 25.0)
                {
                    var radius = System.Math.Clamp(datumAgeS * 4.5, 4000.0, 16000.0);
                    var arcAngle = (u.Id * 1.13) + (u.PatrolLegIndex * 0.95);
                    datumSearchPt = new Vec2(
                        System.Math.Clamp(datum.Pos.X + System.Math.Cos(arcAngle) * radius, 10000.0, world.Scenario.WidthM - 10000.0),
                        System.Math.Clamp(datum.Pos.Y + System.Math.Sin(arcAngle) * radius, 10000.0, world.Scenario.HeightM - 10000.0));
                }
                var d = Vec2.Distance(u.Pos, datumSearchPt);
                if (d <= 2500.0)
                {
                    if (datumAgeS > 25.0 && u.ActiveSonarOn && world.TimeS >= u.DippingHoverUntilS)
                    {
                        u.ActiveSonarOn = false;
                        u.TargetZ = 180.0;
                        u.PatrolLegIndex++;
                    }
                    else
                    {
                        if (!u.ActiveSonarOn || world.TimeS >= u.DippingHoverUntilS)
                            u.DippingHoverUntilS = world.TimeS + 25.0;
                        u.TargetZ = 35.0;
                        u.TargetSpeedMps = 2.0;
                        u.ActiveSonarOn = true;
                    }
                }
                else
                {
                    u.TargetHeadingRad = (datumSearchPt - u.Pos).AngleRad;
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
                var tsHelo = world.GetTacticalState(u.Team);
                var barrierDepth = 25000.0 + 50000.0 * doc.AswCaution;
                if (tsHelo.ActivePlaybook == OperationalPlaybook.AswHunterKiller) barrierDepth *= 1.25;
                else if (tsHelo.ActivePlaybook == OperationalPlaybook.BastionDefense) barrierDepth *= 0.85;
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

    private static void TryAirToAirEngagement(BattleWorld world, FactionTrackTable table, UnitState u, List<TrackEntry> freshEnemyAirTracks)
    {
        if (u.WeaponsHealthRatio <= 0.05 || freshEnemyAirTracks.Count == 0) return;
        var maxReadyAamRangeM = 0.0;
        foreach (var mt in u.Mounts)
        {
            if (mt.CooldownS > 0) continue;
            foreach (var (wid, cnt) in mt.Ammo)
            {
                if (cnt <= 0) continue;
                var ww = world.Db.Weapons[wid];
                if (ww.Type == WeaponType.Aam && ww.TargetDomains.Contains(Domain.Air) && ww.MaxRangeM > maxReadyAamRangeM)
                    maxReadyAamRangeM = ww.MaxRangeM;
            }
        }
        if (maxReadyAamRangeM <= 0.0) return;

        var maxCheckSq = (maxReadyAamRangeM * 0.82) * (maxReadyAamRangeM * 0.82);
        var airTargets = new List<TrackEntry>();
        foreach (var t in freshEnemyAirTracks)
        {
            if (DistSq(u.Pos, t.EstimatedPos) > maxCheckSq) continue;
            if (SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
                airTargets.Add(t);
        }
        if (airTargets.Count == 0) return;

        var tsA2a = world.GetTacticalState(u.Team);
        var a2aProf = PostureRules.GetProfile(tsA2a.Posture);
        var isCounterIsr = tsA2a.ActivePlaybook == OperationalPlaybook.CounterIsrSweep;
        int AirTargetPriority(TrackEntry t)
        {
            if (world.Scenario.StrictFogOfWar && !t.IsClassified) return 60;
            if (isCounterIsr)
            {
                return t.ObservedRoleClass switch
                {
                    "aew" => 145,
                    "isr" => 120,
                    "ew" => 115,
                    "bomber" => 100,
                    "mpa" => 95,
                    "fighter" => 70,
                    _ => 40
                };
            }
            if (a2aProf.PrioritizeHvuAirDefense)
            {
                return t.ObservedRoleClass switch
                {
                    "bomber" => 125,
                    "aew" => 110,
                    "mpa" => 105,
                    "ew" => 85,
                    "fighter" => 75,
                    "isr" => 55,
                    _ => 40
                };
            }
            return t.ObservedRoleClass switch
            {
                "aew" => 100,
                "bomber" => 90,
                "ew" => 85,
                "fighter" => 75,
                "mpa" => 65,
                "isr" => 55,
                _ => 40
            };
        }
        airTargets.Sort((a, b) =>
        {
            var cmp = AirTargetPriority(b).CompareTo(AirTargetPriority(a));
            return cmp != 0 ? cmp : DistSq(u.Pos, a.EstimatedPos).CompareTo(DistSq(u.Pos, b.EstimatedPos));
        });

        var hasNonStealth = -1;

        foreach (var tgt in airTargets)
        {
            if (tgt.IsMissionKilledObserved) continue;
            var activePending = 0;
            if (table.PendingAntiAirUnitSams.TryGetValue(tgt.TargetUnitId, out var ids))
            {
                ids.RemoveAll(id => world.GetMunition(id) is not { IsActive: true });
                activePending = ids.Count;
            }
            var isAewTgt = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedRoleClass == "aew";
            if (isAewTgt && table.CounterAirCooldownByTarget.TryGetValue(tgt.TargetUnitId, out var aewCdUntil) && world.TimeS < aewCdUntil)
                continue;
            var teamQueued = 0;
            for (var fi = 0; fi < world.Units.Count; fi++)
            {
                var fu = world.Units[fi];
                if (!fu.IsOperational || fu.Team != u.Team || fu.PendingLaunches.Count == 0) continue;
                for (var qi = 0; qi < fu.PendingLaunches.Count; qi++)
                {
                    var pl = fu.PendingLaunches[qi];
                    if (pl.IsAntiAirUnitSam && pl.TargetUnitId == tgt.TargetUnitId) teamQueued++;
                }
            }
            if (isAewTgt ? (activePending + teamQueued >= 1) : (activePending >= 2 || teamQueued >= 2))
                continue;

            var d = Vec2.Distance(u.Pos, tgt.EstimatedPos);
            var isStealthTgt = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedIsStealth;
            var isTrueSlowHvt = (!world.Scenario.StrictFogOfWar || tgt.IsClassified)
                                && (tgt.ObservedRoleClass is "aew" or "bomber" or "mpa" or "isr");
            var isSlowHvt = (!world.Scenario.StrictFogOfWar || tgt.IsClassified)
                            && (tgt.ObservedIsSlowHvt || (isCounterIsr && tgt.ObservedRoleClass == "isr"));
            var closing = tgt.EstimatedVel.Length > 20.0
                ? Vec2.Dot(tgt.EstimatedVel.Normalized(), (u.Pos - tgt.EstimatedPos).Normalized())
                : 1.0;

            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                WeaponSpec? bestAam = null;
                foreach (var (wid, cnt) in mount.Ammo)
                {
                    if (cnt <= 0) continue;
                    var w = world.Db.Weapons[wid];
                    if (w.Type != WeaponType.Aam || !w.TargetDomains.Contains(Domain.Air) || d < w.MinRangeM || d > w.MaxRangeM)
                        continue;
                    if (bestAam is not null && w.MaxRangeM <= bestAam.MaxRangeM)
                        continue;
                    var isVlraam = w.MaxRangeM > 220000.0;
                    if (isVlraam && isStealthTgt && d > w.MaxRangeM * 0.55)
                    {
                        if (hasNonStealth < 0)
                        {
                            hasNonStealth = freshEnemyAirTracks.Any(t =>
                                (!world.Scenario.StrictFogOfWar || t.IsClassified) && !t.ObservedIsStealth
                                && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse) ? 1 : 0;
                        }
                        if (hasNonStealth == 1) continue;
                    }
                    var effAamSpd = isVlraam
                        ? (w.DragCoeff > 0.0 ? w.AverageSpeedMps * 0.66 : w.AverageSpeedMps * 0.80)
                        : w.AverageSpeedMps * 0.82;
                    var rangeFrac = isVlraam
                        ? (isTrueSlowHvt ? 0.78 : (closing >= 0.35 ? 0.52 : 0.36))
                        : (isSlowHvt
                            ? 0.66
                            : (closing >= 0.40
                                ? (w.MaxRangeM >= 185000.0 ? 0.54 : 0.45)
                                : (w.MaxRangeM >= 185000.0 ? 0.42 : 0.36)));
                    if (isCounterIsr && isTrueSlowHvt)
                        rangeFrac = System.Math.Min(0.82, rangeFrac + 0.04);
                    if (d > w.MaxRangeM * rangeFrac) continue;
                    var kinFrac = isVlraam
                        ? (isTrueSlowHvt ? 0.80 : (closing >= 0.35 ? 0.58 : 0.42))
                        : (isSlowHvt
                            ? 0.72
                            : (closing >= 0.40
                                ? (w.MaxRangeM >= 185000.0 ? 0.62 : 0.54)
                                : (w.MaxRangeM >= 185000.0 ? 0.48 : 0.42)));
                    var tInt = Kinematics.SolveLeadIntercept(tgt.EstimatedPos - u.Pos, tgt.EstimatedVel, effAamSpd);
                    if (tInt.HasValue && tInt.Value * effAamSpd <= w.MaxRangeM * kinFrac)
                        bestAam = w;
                }
                if (bestAam is null) continue;
                if (mount.TryConsume(bestAam.Id, false))
                {
                    if (tgt.IsFalseGhost)
                        RecordDrfmDistraction(world, u.Id);
                    if (isAewTgt)
                        table.CounterAirCooldownByTarget[tgt.TargetUnitId] = world.TimeS + 35.0;
                    CombatSystem.SpawnAntiAirUnitSam(world, u, bestAam, tgt);
                    mount.CooldownS = bestAam.LaunchCadenceS + 2.0;
                    return;
                }
            }
        }
    }

    private static void TryAirToSurfaceStrike(BattleWorld world, DoctrineSpec doc, FactionTrackTable table, UnitState u, List<TrackEntry> surfaceEnemies, bool preferArm, TeamTickContext? ctx = null)
    {
        if (u.WeaponsHealthRatio <= 0.05 || surfaceEnemies.Count == 0) return;
        if (world.TimeS < u.NextSalvoReadyS) return;
        var hasReadyStrike = false;
        foreach (var mt in u.Mounts)
        {
            if (mt.CooldownS > 0) continue;
            foreach (var (wid, cnt) in mt.Ammo)
            {
                if (cnt <= 0) continue;
                var ww = world.Db.Weapons[wid];
                if (ww.TargetDomains.Contains(Domain.Surface) && ww.Type is WeaponType.Ashm or WeaponType.Arm)
                {
                    hasReadyStrike = true;
                    break;
                }
            }
            if (hasReadyStrike) break;
        }
        if (!hasReadyStrike) return;

        var validTracks = surfaceEnemies
            .Where(t => !t.IsMissionKilledObserved
                        && (!world.Scenario.StrictFogOfWar || t.IsClassified)
                        && !(t.IsDeadReckoned && !t.ObservedIsAirbase && (world.TimeS - t.LastUpdatedS) > 90.0)
                        && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .ToList();
        if (validTracks.Count == 0) return;

        var ordered = preferArm
            ? validTracks.OrderByDescending(t => t.HasActiveEmitter).ThenBy(t => Vec2.Distance(u.Pos, t.EstimatedPos)).ToList()
            : RankSurfaceTargets(world, u.Pos, validTracks);
        var activePlan = table.ActiveSalvoPlan;
        if (activePlan is not null)
        {
            var planTargetIds = new HashSet<int> { activePlan.TargetUnitId };
            foreach (var o in activePlan.Orders)
                if (o.TargetUnitId > 0) planTargetIds.Add(o.TargetUnitId);

            var bumpIdx = ordered.FindIndex(t =>
                planTargetIds.Contains(t.TargetUnitId)
                && (!preferArm || t.HasActiveEmitter || !ordered.Any(o => o.HasActiveEmitter))
                && u.Mounts.Any(m => m.CooldownS <= 0 && m.Ammo.Any(kv =>
                {
                    if (kv.Value <= 0) return false;
                    var ws = world.Db.Weapons[kv.Key];
                    var dd = Vec2.Distance(u.Pos, t.EstimatedPos);
                    return ws.TargetDomains.Contains(Domain.Surface)
                           && ws.Type is WeaponType.Ashm or WeaponType.Arm
                           && dd >= ws.MinRangeM && dd <= EffectiveStrikeReleaseRangeM(ws);
                })));
            if (bumpIdx > 0)
            {
                var bumped = ordered[bumpIdx];
                ordered.RemoveAt(bumpIdx);
                ordered.Insert(0, bumped);
            }
        }
        var tsStrike = world.GetTacticalState(u.Team);
        var hasActiveSead = tsStrike.ActivePlaybook == OperationalPlaybook.SeadBaitAndStrike && world.TickCount > 0
            && world.Units.Any(f =>
                f.IsOperational && f.Team == u.Team && f.Spec.Domain == Domain.Air && f.AirState == AirMissionState.Airborne
                && f.Mounts.Any(m => m.Ammo.Any(kv => kv.Value > 0 && world.Db.Weapons[kv.Key].Type == WeaponType.Arm)));
        var maxSalvo = u.Spec.RoleTags.Contains("bomber", StringComparer.OrdinalIgnoreCase)
            ? (tsStrike.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike ? 8 : 6)
            : (tsStrike.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike ? 3 : 2);

        var useAirCap = ctx is not null && (world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0);
        foreach (var tgt in ordered)
        {
            // Layer 1: SeadBaitAndStrike holds heavy AShM release until SEAD/ARM bait leads ahead
            if (!preferArm && hasActiveSead && (world.TimeS - tgt.FirstDetectedS) < tsStrike.BaitLeadTimeS)
                continue;
            var airCapRem = int.MaxValue;
            if (useAirCap)
            {
                var cap = GetCampaignTargetSalvoCap(tgt) + 4;
                var curIn = ctx!.InboundAndQueuedAshmByTarget.GetValueOrDefault(tgt.TargetUnitId);
                if (curIn >= cap) continue;
                airCapRem = cap - curIn;
            }
            var d = Vec2.Distance(u.Pos, tgt.EstimatedPos);

            foreach (var mount in u.Mounts)
            {
                if (mount.CooldownS > 0) continue;
                var cand = mount.Ammo
                    .Where(kv => kv.Value > 0)
                    .Select(kv => (Spec: world.Db.Weapons[kv.Key], Count: kv.Value))
                    .Where(x => x.Spec.TargetDomains.Contains(Domain.Surface)
                                && x.Spec.Type is WeaponType.Ashm or WeaponType.Arm
                                && d >= x.Spec.MinRangeM
                                && d <= EffectiveStrikeReleaseRangeM(x.Spec))
                    .OrderByDescending(x => preferArm ? x.Spec.Type == WeaponType.Arm : x.Spec.Type == WeaponType.Ashm)
                    .ThenByDescending(x => x.Spec.MaxRangeM)
                    .FirstOrDefault();
                if (cand.Spec is null) continue;

                var toFire = System.Math.Min(System.Math.Min(maxSalvo, cand.Count), airCapRem);

                // Combined-arms ToT sync: hold air strike release inside bounded window so air AShMs/ARMs arrive with FleetSalvoPlan
                if (world.TickCount > 0 && activePlan is not null
                    && (tgt.TargetUnitId == activePlan.TargetUnitId || activePlan.Orders.Any(o => o.TargetUnitId == tgt.TargetUnitId))
                    && u.FuelRemainingS > 900.0 && d >= 195000.0)
                {
                    var nearEnemyAir = table.UnitTracks.Values.Any(t =>
                        t.Domain == Domain.Air && !t.IsMissionKilledObserved && DistSq(u.Pos, t.EstimatedPos) < 120000.0 * 120000.0);
                    if (!nearEnemyAir)
                    {
                        var estTof = EstimateWeaponTofS(cand.Spec, d);
                        var lead = toFire * cand.Spec.LaunchCadenceS * 0.5;
                        var desiredImpact = cand.Spec.Type == WeaponType.Arm
                            ? activePlan.PlannedImpactTimeS - 50.0
                            : activePlan.PlannedImpactTimeS;
                        var waitS = (desiredImpact - estTof - lead) - world.TimeS;
                        if (waitS > 0.5 && waitS <= 90.0)
                            return;
                    }
                }

                if (tgt.IsFalseGhost)
                    RecordDrfmDistraction(world, u.Id);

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
                        TargetVel = tgt.EstimatedVel,
                        TargetZ = tgt.EstimatedZ,
                        TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                    });
                    if (useAirCap)
                        ctx!.InboundAndQueuedAshmByTarget[tgt.TargetUnitId] = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(tgt.TargetUnitId) + 1;
                }
                mount.CooldownS = cand.Spec.LaunchCadenceS * toFire + 15.0;
                u.NextSalvoReadyS = world.TimeS + 30.0;
                return;
            }
        }
        _ = doc;
        _ = table;
    }

    private static void TrySurfaceOffensiveFire(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<TrackEntry> enemyTracks,
        bool enemyHasHypersonicThreat,
        bool enemyDdgAlive,
        TeamTickContext ctx)
    {
        if (u.WeaponsHealthRatio <= 0.05) return;

        // 1. ASW engagement (ASROC / deck torp)
        var hasReadyAsw = false;
        foreach (var mt in u.Mounts)
        {
            if (mt.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mt.MountId, out var ju) && world.TimeS < ju) continue;
            foreach (var (wid, cnt) in mt.Ammo)
            {
                if (cnt <= 0) continue;
                if (world.Db.Weapons[wid].Type is WeaponType.Asroc or WeaponType.Torpedo)
                {
                    hasReadyAsw = true;
                    break;
                }
            }
            if (hasReadyAsw) break;
        }
        var subTarget = hasReadyAsw
            ? enemyTracks
                .Where(t => t.Domain == Domain.Subsurface && !t.IsMissionKilledObserved
                            && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
                .OrderBy(t => Vec2.Distance(u.Pos, t.EstimatedPos))
                .FirstOrDefault()
            : null;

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
        var hasPendingOrder = plan is not null && plan.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id);
        if (hasPendingOrder) return;

        if (world.TimeS < u.NextSalvoReadyS) return;

        var surfaceTargets = enemyTracks
            .Where(t => t.Domain == Domain.Surface && !t.IsMissionKilledObserved
                        && (!world.Scenario.StrictFogOfWar || t.IsClassified)
                        && SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
            .ToList();
        if (surfaceTargets.Count == 0) return;

        if (plan is not null && surfaceTargets.Any(t => t.TargetUnitId == plan.TargetUnitId))
            return;

        var useCampaignSalvoCap = world.Scenario.TeamA.TaskGroups.Count > 0 || world.Scenario.TeamB.TaskGroups.Count > 0;
        var unitMaxSurfRangeM = 0.0;
        for (var mi = 0; mi < u.Mounts.Count; mi++)
        {
            var m = u.Mounts[mi];
            if (m.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(m.MountId, out var jamUntilM) && world.TimeS < jamUntilM) continue;
            foreach (var (wid, cnt) in m.Ammo)
            {
                if (cnt <= 0) continue;
                var ww = world.Db.Weapons[wid];
                if (!ww.TargetDomains.Contains(Domain.Surface)) continue;
                if (ww.Type is not (WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile or WeaponType.Sam)) continue;
                if (ww.MaxRangeM > unitMaxSurfRangeM) unitMaxSurfRangeM = ww.MaxRangeM;
            }
        }
        if (unitMaxSurfRangeM <= 0.0) return;

        var rankedSurfaceTargets = RankSurfaceTargets(world, u.Pos, surfaceTargets)
            .Where(t => !(t.IsDeadReckoned && !t.ObservedIsAirbase && (world.TimeS - t.LastUpdatedS) > 90.0))
            .ToList();
        if (rankedSurfaceTargets.Count == 0) return;
        TrackEntry? tgt = null;
        var remainingBudget = System.Math.Max(2, doc.SalvoSizeTarget / 2);
        if (useCampaignSalvoCap)
        {
            foreach (var candTgt in rankedSurfaceTargets)
            {
                if (Vec2.Distance(u.Pos, candTgt.EstimatedPos) > unitMaxSurfRangeM) continue;
                var cap = GetCampaignTargetSalvoCap(candTgt);
                var curIn = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(candTgt.TargetUnitId);
                if (curIn < cap)
                {
                    tgt = candTgt;
                    remainingBudget = System.Math.Min(remainingBudget, cap - curIn);
                    break;
                }
            }
            if (tgt is null) return;
        }
        else
        {
            tgt = rankedSurfaceTargets.FirstOrDefault(t => Vec2.Distance(u.Pos, t.EstimatedPos) <= unitMaxSurfRangeM);
            if (tgt is null) return;
        }
        if (tgt.IsFalseGhost)
            RecordDrfmDistraction(world, u.Id);
        // Live battle OODA / target-classification delay applies to fallback firing too (never bypass FleetSalvoPlan!)
        if (world.TickCount > 0)
        {
            var oodaDelayS = world.EffectiveCecTier(u) == 1 ? 18.0 : (world.EffectiveCecTier(u) == 2 ? 28.0 : 40.0);
            if (world.TimeS - tgt.FirstDetectedS < oodaDelayS) return;
        }
        var dToTgt = Vec2.Distance(u.Pos, tgt.EstimatedPos);
        var effLvl = SensorSystem.GetEffectiveTrackLevel(world, u, tgt);
        var isTargetDdg = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedIsCapitalOrDdg;
        var isTargetUsv = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedIsUsv;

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
                if (isTargetUsv && cand.Spec.Type is WeaponType.Ashm or WeaponType.Sam && (dToTgt > 35000.0 || (cand.Spec.MaxRangeM >= 300000.0 && cand.Spec.AmmoCost >= 18.0))) continue;

                var initialCount = u.InitialWeaponCount(cand.Spec.Id);
                int reserve = 0;
                if (cand.Spec.Type == WeaponType.Sam)
                {
                    if (isTargetUsv) continue;
                    var realTgtFallback = world.GetUnit(tgt.TargetUnitId);
                    var tgtDamaged = !world.Scenario.StrictFogOfWar
                        ? (realTgtFallback is not null && (realTgtFallback.HullHp / System.Math.Max(realTgtFallback.Spec.HullHp, 1.0)) < 0.70)
                        : tgt.IsMissionKilledObserved;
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
                if (cand.Spec.Type is WeaponType.Sam or WeaponType.Ashm || cand.Spec.IsHypersonic) toFire = System.Math.Min(4, toFire);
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
                        TargetVel = tgt.EstimatedVel,
                        TargetZ = tgt.EstimatedZ,
                        TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                    });
                    remainingBudget--;
                    firedAny = true;
                    if (useCampaignSalvoCap)
                        ctx.InboundAndQueuedAshmByTarget[tgt.TargetUnitId] = ctx.InboundAndQueuedAshmByTarget.GetValueOrDefault(tgt.TargetUnitId) + 1;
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
        var isGhostPlan = liveTgt?.IsFalseGhost == true || world.FalseRadarContacts.Any(fc => fc.SyntheticId == plan.TargetUnitId);
        var realPlanTgt = isGhostPlan ? null : world.GetUnit(plan.TargetUnitId);
        var planTargetDead = !isGhostPlan && (realPlanTgt is null
            ? !world.Scenario.StrictFogOfWar
            : ((realPlanTgt.IsSunk || realPlanTgt.IsMissionKilled) && world.TimeS >= realPlanTgt.MissionKillConfirmedAtS));
        var hasPerOrderTargets = plan.Orders.Any(o => !o.Dispatched && o.UnitId == u.Id && o.TargetUnitId > 0 && o.TargetUnitId != plan.TargetUnitId);
        if (planTargetDead && !hasPerOrderTargets)
            return;

        TrackEntry? fallbackTgt = null;
        if (!planTargetDead)
        {
            if (liveTgt is not null)
            {
                if (SensorSystem.GetEffectiveTrackLevel(world, u, liveTgt) >= TrackLevel.Coarse)
                    fallbackTgt = liveTgt;
            }
            else
            {
                var graceWindowS = System.Math.Max(90.0, world.GetDoctrine(u.Team).SatRevisitS + 15.0);
                var elapsed = System.Math.Max(0.0, world.TimeS - plan.LastTargetSeenS);
                if (elapsed <= graceWindowS)
                {
                    fallbackTgt = new TrackEntry
                    {
                        TargetUnitId = plan.TargetUnitId,
                        Level = TrackLevel.Coarse,
                        EstimatedPos = plan.LastKnownTargetPos + plan.LastKnownTargetVel * elapsed,
                        EstimatedVel = plan.LastKnownTargetVel,
                        EstimatedZ = plan.LastKnownTargetZ,
                        Domain = Domain.Surface,
                        LastUpdatedS = plan.LastTargetSeenS,
                        IsFalseGhost = isGhostPlan
                    };
                }
            }
        }

        foreach (var order in plan.Orders)
        {
            if (order.Dispatched || order.UnitId != u.Id) continue;
            if (world.TimeS < order.LaunchAtS) continue;

            var orderTgtId = order.TargetUnitId > 0 ? order.TargetUnitId : plan.TargetUnitId;
            var isGhostOrder = world.FalseRadarContacts.Any(fc => fc.SyntheticId == orderTgtId)
                               || (world.Tracks[(int)u.Team].UnitTracks.TryGetValue(orderTgtId, out var ghostOt) && ghostOt.IsFalseGhost);
            var realOrderTgt = isGhostOrder ? null : world.GetUnit(orderTgtId);
            if (!isGhostOrder && (realOrderTgt is null
                ? !world.Scenario.StrictFogOfWar
                : ((realOrderTgt.IsSunk || realOrderTgt.IsMissionKilled) && world.TimeS >= realOrderTgt.MissionKillConfirmedAtS)))
            {
                order.Dispatched = true;
                continue;
            }

            TrackEntry? tgt = null;
            var isLiveOrderTrack = false;
            if (world.Tracks[(int)u.Team].UnitTracks.TryGetValue(orderTgtId, out var ot) && !ot.IsMissionKilledObserved
                && SensorSystem.GetEffectiveTrackLevel(world, u, ot) >= TrackLevel.Coarse)
            {
                tgt = ot;
                isLiveOrderTrack = true;
            }
            else if (orderTgtId == plan.TargetUnitId)
            {
                tgt = fallbackTgt;
                isLiveOrderTrack = liveTgt is not null;
            }
            if (tgt is null) continue;

            var mount = u.Mounts.FirstOrDefault(m => string.Equals(m.MountId, order.MountId, StringComparison.OrdinalIgnoreCase));
            if (mount is null)
            {
                order.Dispatched = true;
                continue;
            }
            if (mount.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;

            var w = world.Db.Weapons[order.WeaponId];
            if (!isLiveOrderTrack)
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
                    TargetVel = tgt.EstimatedVel,
                    TargetZ = tgt.EstimatedZ,
                    TrackAgeS = System.Math.Max(0.0, world.TimeS - tgt.LastUpdatedS)
                });
            }
            order.Dispatched = true;
            mount.CooldownS = w.LaunchCadenceS * toFire + 1.0;
            plan.ContributedUnits.Add(u.Id);
            var tsShoot = world.GetTacticalState(u.Team);
            if (u.Spec.Domain == Domain.Surface && w.Type == WeaponType.Ashm
                && (tsShoot.ActivePlaybook == OperationalPlaybook.IslandShadowAmbush || tsShoot.AsymmetricAmbushMode))
            {
                u.ShootScootUntilS = world.TimeS + (tsShoot.AsymmetricAmbushMode ? 120.0 : 90.0);
                u.ShootScootHeadingRad = Kinematics.NormalizeAngle((tgt.EstimatedPos - u.Pos).AngleRad + (u.Id % 2 == 0 ? 1.0 : -1.0) * System.Math.PI * 0.42);
                if (tsShoot.AsymmetricAmbushMode && !world.Munitions.Any(m => m.IsActive && m.Team != u.Team && !m.IsInterceptor && Vec2.Distance(u.Pos, m.Pos) < 120000.0))
                    u.EmconOffUntilS = System.Math.Max(u.EmconOffUntilS, world.TimeS + 45.0);
            }
        }
    }

    private static void TryDefensiveTewa(
        BattleWorld world,
        DoctrineSpec doc,
        FactionTrackTable table,
        UnitState u,
        List<UnitState> mySurface,
        List<MunitionState> incoming,
        bool enemyHasHypersonicThreat,
        Dictionary<int, int> queuedInterceptsByMunId)
    {
        if (incoming.Count == 0 || u.WeaponsHealthRatio <= 0.05 || u.AvailableChannels() <= 0) return;

        var hasReadySam = false;
        foreach (var mt in u.Mounts)
        {
            if (mt.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mt.MountId, out var ju) && world.TimeS < ju) continue;
            foreach (var (wid, cnt) in mt.Ammo)
            {
                if (cnt <= 0) continue;
                var ww = world.Db.Weapons[wid];
                if (ww.Type == WeaponType.Sam && ww.TargetDomains.Contains(Domain.Air))
                {
                    hasReadySam = true;
                    break;
                }
            }
            if (hasReadySam) break;
        }
        if (!hasReadySam) return;

        var isAreaDefender = u.Spec.IsDdgOrIamd;
        var effCec = world.EffectiveCecTier(u);
        var obsOnlyTewa = world.Db.Constants.ObservableOnlyTewa;
        var threats = new List<(MunitionState Mun, ObservedMunitionAssessment Obs, double Dist, double Tti, double Score)>();
        foreach (var m in incoming)
        {
            var distSq = DistSq(u.Pos, m.Pos);
            if (distSq > 360000.0 * 360000.0) continue;
            var dist = System.Math.Sqrt(distSq);

            var obs = SensorSystem.AssessMunition(world, m, mySurface);
            var targetUnit = obs.PredictedTargetShip;
            var targetingSelf = obsOnlyTewa
                ? (targetUnit?.Id == u.Id || SensorSystem.IsShipInThreatCorridor(m, u))
                : (m.TargetUnitId == u.Id);
            var targetingAlly = targetUnit is not null && targetUnit.IsAlive && targetUnit.Team == u.Team && targetUnit.Spec.Domain == Domain.Surface;
            var toUs = u.Pos - m.Pos;
            var closing = Vec2.Dot(Vec2.FromAngle(m.HeadingRad), toUs.Normalized());

            if (!targetingSelf)
            {
                if (isAreaDefender && targetingAlly)
                {
                    if (DistSq(u.Pos, targetUnit!.Pos) > 100000.0 * 100000.0 && closing < 0.15) continue;
                }
                else if (obsOnlyTewa)
                {
                    // Never defend against clearly off-axis decoys outside close passing envelope
                    if (closing < 0.35 || dist > 90000.0 || !targetingAlly)
                        continue;
                }
                else if (closing < 0.35 || dist > 90000.0)
                {
                    continue;
                }
            }

            var tti = dist / System.Math.Max(m.SpeedMps, 1.0);
            m.TimeToImpactEstimateS = System.Math.Min(m.TimeToImpactEstimateS, tti);

            var threatMult = obs.IsHypersonic ? 3.0 : (m.SpeedMps > 600.0 ? 2.0 : (obs.IsCheapSlowDrone ? 0.5 : 1.0));
            var selfBonus = targetingSelf ? 1.25 : 1.0;
            var score = threatMult * selfBonus * 100.0 / System.Math.Max(tti, 1.0);
            threats.Add((m, obs, dist, tti, score));
        }

        if (threats.Count == 0) return;
        threats.Sort((a, b) => b.Score.CompareTo(a.Score));

        var shAltS = System.Math.Max(u.Spec.DefaultAltitudeM, 15.0);
        foreach (var (m, obs, dist, tti, _) in threats)
        {
            if (u.AvailableChannels() <= 0) break;
            var firstSeen = table.MunitionFirstSeenS.GetValueOrDefault(m.Id, world.TimeS);

            var activePendingCount = effCec <= 2
                ? m.PendingInterceptorIds.Count
                : m.PendingInterceptorIds.Count(id => world.GetMunition(id)?.ShooterUnitId == u.Id);
            var queuedForThis = effCec <= 2
                ? queuedInterceptsByMunId.GetValueOrDefault(m.Id)
                : u.PendingLaunches.Count(pl => pl.InterceptTargetMunitionId == m.Id);

            // Observable assessment drives AI firing decisions; true spec used ONLY for post-battle KPI telemetry
            var isCheapDrone = obs.IsCheapSlowDrone;
            var actualCheapDroneForKpi = m.Spec.Type == WeaponType.OwaUav && m.Spec.AmmoCost <= 5.0;
            int desiredSalvo;
            if (obs.IsHypersonic)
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

            var targetUnit = obs.PredictedTargetShip;
            var distToThreatTarget = targetUnit is not null ? Vec2.Distance(u.Pos, targetUnit.Pos) : 0.0;
            var isNonHypersonic = !obs.IsHypersonic && !obs.IsBallistic;
            var targetingSelf = obsOnlyTewa
                ? (targetUnit?.Id == u.Id || SensorSystem.IsShipInThreatCorridor(m, u))
                : (m.TargetUnitId == u.Id);

            var hasCheaperLayerCoveringTarget = false;
            if (isNonHypersonic && enemyHasHypersonicThreat)
            {
                hasCheaperLayerCoveringTarget = u.Mounts.Any(mt => mt.Ammo.Any(kv =>
                {
                    if (kv.Value <= 0) return false;
                    var ow = world.Db.Weapons[kv.Key];
                    if (ow.Type != WeaponType.Sam || ow.CanInterceptHypersonic) return false;
                    return targetingSelf || distToThreatTarget <= ow.MaxRangeM * 0.85;
                }));
            }

            var islandBlocked = -1;
            var sarhCanIllum = -1;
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
                    if (obs.IsBallistic && !w.CanInterceptBallistic) continue;
                    if (obs.IsHypersonic && !w.CanInterceptHypersonic) continue;
                    // Dedicated exo-tier BMD (SM-3 Blk IIA) never engages non-ballistic/non-hypersonic air-breathing targets
                    if (w.MinAltitudeM >= 20000.0 && isNonHypersonic) continue;

                    var effSamSpeed = w.DragCoeff > 0.0 ? w.AverageSpeedMps * 0.88 : w.AverageSpeedMps;
                    var maxEffRange = w.DragCoeff > 0.0 ? w.MaxRangeM * 0.92 : w.MaxRangeM;
                    if (w.AgileEnvelopeRangeM is { } agileMunR)
                    {
                        if (!obs.IsLowManeuver)
                            maxEffRange = System.Math.Min(maxEffRange, agileMunR);
                    }
                    var tInt = Kinematics.SolveLeadIntercept(m.Pos - u.Pos, Vec2.FromAngle(m.HeadingRad, m.SpeedMps), effSamSpeed);
                    if (!tInt.HasValue) continue;
                    var dInt = tInt.Value * effSamSpeed;
                    if (dInt < w.MinRangeM || dInt > maxEffRange) continue;

                    var zCheck = m.Z;
                    if (obs.IsBallistic || obs.IsHypersonic)
                    {
                        var predTgtDist = obs.PredictedTargetDistM < double.MaxValue ? obs.PredictedTargetDistM : dist;
                        var diveTrig = obs.EstDiveTriggerRangeM;
                        var isFlatCruise = obsOnlyTewa
                            ? (m.VzMps >= -10.0)
                            : (m.PhaseIndex == 0 && m.VzMps >= -10.0);
                        if (m.Z > w.MaxAltitudeM && isFlatCruise)
                        {
                            var readyForTerminalWindow = diveTrig > 1.0
                                && predTgtDist <= diveTrig * 1.95
                                && dist <= maxEffRange * 0.92;
                            if (!readyForTerminalWindow) continue;
                        }
                        if (m.VzMps < -10.0)
                        {
                            zCheck = System.Math.Max(10.0, m.Z + m.VzMps * tInt.Value);
                        }
                        else if (diveTrig > 1.0)
                        {
                            var remDistAtInt = System.Math.Max(0.0, predTgtDist - m.SpeedMps * tInt.Value);
                            if (remDistAtInt <= diveTrig)
                                zCheck = System.Math.Max(10.0, m.Z * (remDistAtInt / diveTrig));
                        }
                    }
                    if (zCheck < w.MinAltitudeM || zCheck > w.MaxAltitudeM) continue;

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

                    if (islandBlocked < 0)
                    {
                        islandBlocked = (world.Scenario.Islands.Count > 0
                            && TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, u.Pos, shAltS, m.Pos, System.Math.Max(m.Z, 5.0))) ? 1 : 0;
                    }
                    if (islandBlocked == 1) continue;

                    // Semi-active (SARH) interceptor requires live illumination (own radar or Tier-1 CEC ally)
                    if (w.SeekerType == SeekerType.Sarh)
                    {
                        if (sarhCanIllum < 0)
                        {
                            var enemyTeamS = u.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
                            var canIllum = u.RadarActive && u.SensorHealthRatio > 0.1
                                           && dist <= Kinematics.RadarHorizonMeters(shAltS, System.Math.Max(m.Z, 5.0)) * 0.92
                                           && (SensorSystem.ComputeJamOnObserver(world, u, enemyTeamS) < 3.0 || dist <= 25000.0);
                            if (!canIllum && effCec == 1)
                            {
                                canIllum = mySurface.Any(a =>
                                {
                                    if (a.Id == u.Id || !a.RadarActive || a.SensorHealthRatio <= 0.1 || a.MaxFireControlChannels <= 0)
                                        return false;
                                    var dAlly = Vec2.Distance(a.Pos, m.Pos);
                                    var allyAlt = System.Math.Max(a.Spec.DefaultAltitudeM, 15.0);
                                    return dAlly <= Kinematics.RadarHorizonMeters(allyAlt, System.Math.Max(m.Z, 5.0)) * 0.92
                                           && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, a.Pos, allyAlt, m.Pos, System.Math.Max(m.Z, 5.0))
                                           && (SensorSystem.ComputeJamOnObserver(world, a, enemyTeamS) < 3.0 || dAlly <= 25000.0);
                                });
                            }
                            sarhCanIllum = canIllum ? 1 : 0;
                        }
                        if (sarhCanIllum == 0) continue;
                    }

                    available.Add((mount, w, count));
                }
            }

            if (available.Count == 0) continue;

            List<(MountRuntimeState Mount, WeaponSpec Spec, int Count)> ordered;
            if (isCheapDrone || (isNonHypersonic && dist < 40000.0))
            {
                ordered = available.OrderBy(a => a.Spec.AmmoCost).ToList();
            }
            else if (obs.IsBallistic || obs.IsHypersonic)
            {
                if (m.Z >= 28000.0 && dist >= 75000.0)
                {
                    // Exo / upper-tier window: SM-3 Blk IIA first
                    ordered = available
                        .OrderByDescending(a => a.Spec.MinAltitudeM >= 20000.0)
                        .ThenByDescending(a => a.Spec.MaxRangeM >= 150000.0)
                        .ThenBy(a => a.Spec.AmmoCost)
                        .ToList();
                }
                else if (dist <= 68000.0)
                {
                    // Terminal high-G HTK window: PAC-3 MSE / HHQ-9C first
                    ordered = available
                        .OrderByDescending(a => a.Spec.MaxGLoad >= 45.0)
                        .ThenBy(a => a.Spec.AmmoCost)
                        .ToList();
                }
                else
                {
                    // Mid-tier endo BMD window: RIM-174 / HHQ-9C / HHQ-9B first
                    ordered = available
                        .OrderByDescending(a => a.Spec.MaxRangeM >= 150000.0)
                        .ThenByDescending(a => a.Spec.MaxGLoad >= 45.0)
                        .ThenBy(a => a.Spec.AmmoCost)
                        .ToList();
                }
            }
            else
            {
                ordered = available.OrderBy(a => a.Spec.AmmoCost).ToList();
            }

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
                        CombatSystem.SpawnInterceptorMunition(world, u, choice.Spec, m, actualCheapDroneForKpi && choice.Spec.AmmoCost >= 15.0 && hasCheaperAlternative);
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
                            WastedVsCheapDrone = actualCheapDroneForKpi && choice.Spec.AmmoCost >= 15.0 && hasCheaperAlternative
                        });
                        queuedInterceptsByMunId[m.Id] = queuedInterceptsByMunId.GetValueOrDefault(m.Id) + 1;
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
        List<UnitState> mySurface,
        List<TrackEntry> activeEnemyAirTracks,
        bool enemyHasHypersonicThreat)
    {
        if (u.WeaponsHealthRatio <= 0.05 || u.AvailableChannels() <= 0 || activeEnemyAirTracks.Count == 0) return;
        var maxReadySamReachM = 0.0;
        foreach (var mt in u.Mounts)
        {
            if (mt.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mt.MountId, out var ju) && world.TimeS < ju) continue;
            foreach (var (wid, cnt) in mt.Ammo)
            {
                if (cnt <= 0) continue;
                var ww = world.Db.Weapons[wid];
                if (ww.Type == WeaponType.Sam && ww.TargetDomains.Contains(Domain.Air))
                {
                    var reach = ww.MaxRangeM * 0.85 * (1.0 + 900.0 / System.Math.Max(ww.AverageSpeedMps, 200.0));
                    if (reach > maxReadySamReachM) maxReadySamReachM = reach;
                }
            }
        }
        if (maxReadySamReachM <= 0.0) return;

        var maxReadySamReachSq = maxReadySamReachM * maxReadySamReachM;
        var airTargets = new List<TrackEntry>();
        foreach (var t in activeEnemyAirTracks)
        {
            if (DistSq(u.Pos, t.EstimatedPos) > maxReadySamReachSq) continue;
            if (SensorSystem.GetEffectiveTrackLevel(world, u, t) >= TrackLevel.Coarse)
                airTargets.Add(t);
        }
        if (airTargets.Count == 0) return;
        airTargets.Sort((a, b) =>
        {
            var pa = (!world.Scenario.StrictFogOfWar || a.IsClassified) && a.ObservedIsIsrOrUav ? 2 : 1;
            var pb = (!world.Scenario.StrictFogOfWar || b.IsClassified) && b.ObservedIsIsrOrUav ? 2 : 1;
            var cmp = pb.CompareTo(pa);
            return cmp != 0 ? cmp : DistSq(u.Pos, a.EstimatedPos).CompareTo(DistSq(u.Pos, b.EstimatedPos));
        });

        var shAlt = System.Math.Max(u.Spec.DefaultAltitudeM, 15.0);
        var effCec = world.EffectiveCecTier(u);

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

            var isIsrUav = (!world.Scenario.StrictFogOfWar || tgt.IsClassified) && tgt.ObservedIsIsrOrUav;
            var tgtAltS = System.Math.Max(tgt.EstimatedZ, 10.0);
            var sarhCanIllum = -1;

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
                    // Exo-tier BMD interceptors (SM-3 Blk IIA) cannot engage atmospheric aircraft/UAVs
                    if (w.MinAltitudeM >= 20000.0) continue;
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
                    var isLowManeuverAir = (!world.Scenario.StrictFogOfWar || tgt.IsClassified)
                                           && (tgt.ObservedIsSlowHvt || tgt.ObservedIsIsrOrUav || tgt.ObservedRoleClass == "heli");
                    double maxRangeFrac;
                    if (w.AgileEnvelopeRangeM is { } agileAirR)
                    {
                        maxRangeFrac = isLowManeuverAir
                            ? 0.96
                            : System.Math.Min(agileAirR * 0.95 / System.Math.Max(w.MaxRangeM, 1.0), 0.60);
                    }
                    else
                    {
                        maxRangeFrac = (!isIsrUav && (w.MaxRangeM >= 100000.0 || w.AmmoCost >= 12.0)) ? 0.55 : 0.85;
                    }
                    if (dInt < w.MinRangeM || dInt > w.MaxRangeM * maxRangeFrac) continue;

                    if (w.SeekerType == SeekerType.Sarh)
                    {
                        if (sarhCanIllum < 0)
                        {
                            var ownHor = Kinematics.RadarHorizonMeters(shAlt, tgtAltS);
                            var canIllum = u.RadarActive && DistSq(u.Pos, tgt.EstimatedPos) <= ownHor * ownHor
                                           && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, u.Pos, shAlt, tgt.EstimatedPos, tgtAltS);
                            if (!canIllum && effCec == 1)
                            {
                                canIllum = mySurface.Any(a =>
                                    a.Id != u.Id && a.RadarActive && a.AvailableChannels() > 0
                                    && DistSq(a.Pos, tgt.EstimatedPos) <= System.Math.Pow(Kinematics.RadarHorizonMeters(System.Math.Max(a.Spec.DefaultAltitudeM, 15.0), tgtAltS), 2.0)
                                    && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, a.Pos, System.Math.Max(a.Spec.DefaultAltitudeM, 15.0), tgt.EstimatedPos, tgtAltS));
                            }
                            sarhCanIllum = canIllum ? 1 : 0;
                        }
                        if (sarhCanIllum == 0) continue;
                    }

                    choices.Add((mount, w, count));
                }
            }

            if (choices.Count == 0) continue;
            var best = choices.OrderBy(c => c.Spec.AmmoCost).First();
            if (best.Mount.TryConsume(best.Spec.Id, false))
            {
                if (tgt.IsFalseGhost)
                    RecordDrfmDistraction(world, u.Id);
                CombatSystem.SpawnAntiAirUnitSam(world, u, best.Spec, tgt);
                best.Mount.CooldownS = best.Spec.LaunchCadenceS;
                table.CounterAirCooldownByTarget[tgt.TargetUnitId] = world.TimeS + (isIsrUav ? 45.0 : 120.0);
                break; // One counter-air shot per unit per tick
            }
        }
    }

    private static TrackEntry? FindThreateningAirTrack(
        BattleWorld world,
        UnitState u,
        List<TrackEntry> activeEnemyAirTracks,
        double threatDistM)
    {
        TrackEntry? best = null;
        var bestDistSq = double.MaxValue;
        var threatSq = threatDistM * threatDistM;
        const double slowDangerSq = 70000.0 * 70000.0;
        var coldCheckDistSq = (threatDistM * 0.78) * (threatDistM * 0.78);

        for (var i = 0; i < activeEnemyAirTracks.Count; i++)
        {
            var t = activeEnemyAirTracks[i];
            var dSq = DistSq(u.Pos, t.EstimatedPos);
            var isSlowSupport = (!world.Scenario.StrictFogOfWar || t.IsClassified)
                                && t.ObservedRoleClass is "heli" or "isr" or "uav" or "aew" or "mpa";
            if (isSlowSupport)
            {
                if (dSq >= slowDangerSq) continue;
            }
            else
            {
                if (dSq >= threatSq) continue;
                if (dSq > coldCheckDistSq && t.EstimatedVel.Length >= 40.0)
                {
                    var closing = Vec2.Dot(t.EstimatedVel.Normalized(), (u.Pos - t.EstimatedPos).Normalized());
                    if (closing < -0.25) continue; // Clearly cold / retreating — don't kite HVAA off station
                }
            }

            if (dSq < bestDistSq)
            {
                bestDistSq = dSq;
                best = t;
            }
        }
        return best;
    }

    private static double ClampHeadingAwayFromMapEdge(BattleWorld world, Vec2 pos, double headingRad, double marginM = 55000.0)
    {
        var pushX = 0.0;
        var pushY = 0.0;
        if (pos.X < marginM) pushX = (marginM - pos.X) / marginM;
        else if (pos.X > world.Scenario.WidthM - marginM) pushX = -(pos.X - (world.Scenario.WidthM - marginM)) / marginM;
        if (pos.Y < marginM) pushY = (marginM - pos.Y) / marginM;
        else if (pos.Y > world.Scenario.HeightM - marginM) pushY = -(pos.Y - (world.Scenario.HeightM - marginM)) / marginM;

        if (pushX == 0.0 && pushY == 0.0) return headingRad;
        var v = Vec2.FromAngle(headingRad) + new Vec2(pushX * 2.5, pushY * 2.5);
        return v.LengthSquared > 1e-6 ? v.AngleRad : headingRad;
    }

    private static bool HasHypersonicThreat(BattleWorld world, TeamId enemyTeam)
    {
        if (world.Scenario.StrictFogOfWar)
        {
            var ownTeam = enemyTeam == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var ownTable = world.Tracks[(int)ownTeam];
            return ownTable.HasObservedHypersonicThreat || ownTable.LastSurfaceEnemySeenS < -500.0;
        }
        return world.Units.Any(e => e.IsAlive && e.Team == enemyTeam && e.Mounts.Any(mt =>
            mt.Ammo.Any(kv => kv.Value > 0 && (world.Db.Weapons[kv.Key].IsHypersonic || world.Db.Weapons[kv.Key].IsBallistic))));
    }

    private static double EffectiveStrikeReleaseRangeM(WeaponSpec w) =>
        (w.EffectiveMidcourseGuidance() == MidcourseGuidance.InsOnly && w.AverageSpeedMps < 400.0)
            ? w.MaxRangeM * 0.82
            : w.MaxRangeM;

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
                if (w.Type is WeaponType.Ashm or WeaponType.OwaUav or WeaponType.LightMissile or WeaponType.Arm)
                    best = System.Math.Max(best, EffectiveStrikeReleaseRangeM(w));
            }
        }
        return best;
    }

    private static void UpdateCoastalTelAi(
        BattleWorld world,
        UnitState u,
        FactionTrackTable table,
        List<UnitState> myUnits,
        List<TrackEntry> surfaceEnemies)
    {
        u.RadarActive = false;
        u.JammingActive = false;
        u.SpeedMps = 0.0;
        u.TargetSpeedMps = 0.0;

        if (world.TeamWithdrawing[(int)u.Team] || u.WeaponsHealthRatio <= 0.05) return;
        if (world.TimeS < u.NextSalvoReadyS || u.PendingLaunches.Count > 0) return;

        // Gate 1: Organic ISR / fleet kill-chain must remain alive (TEL has zero organic sensors)
        var hasKillChainSensor = myUnits.Any(f =>
            !f.IsCoastalTel && f.SensorHealthRatio > 0.10
            && ((f.Spec.Domain == Domain.Air && f.AirState != AirMissionState.Rearming && f.MaxRadarRangeM > 0)
                || (f.Spec.Domain == Domain.Surface && f.MaxRadarRangeM > 0)));
        if (!hasKillChainSensor) return;

        // Gates 2, 3, 5: Classified, non-DR, fresh <= 15s, tight uncertainty <= 2500m, OODA >= 90s
        // Gate 4: Strategic HVT targets only (carrier/cruiser/ddg >= 7000t)
        var tsTel = world.GetTacticalState(u.Team);
        var isAlphaTel = tsTel.ActivePlaybook == OperationalPlaybook.SaturationAlphaStrike;
        var telPlan = table.ActiveSalvoPlan;
        var inboundCapTel = isAlphaTel ? 10 : 6;
        var maxPerLauncherTel = isAlphaTel ? 3 : 2;
        int CountInboundBalHyp(int targetUnitId) =>
            world.Munitions.Count(m =>
                m.IsActive && m.Team == u.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam
                && (m.Spec.IsBallistic || m.Spec.IsHypersonic) && m.TargetUnitId == targetUnitId)
            + myUnits.Sum(f => f.PendingLaunches.Count(pl =>
                !pl.IsInterceptor && !pl.IsAntiAirUnitSam
                && (pl.Weapon.IsBallistic || pl.Weapon.IsHypersonic) && pl.TargetUnitId == targetUnitId));

        var eligible = surfaceEnemies
            .Where(t => !t.IsMissionKilledObserved
                        && t.IsClassified
                        && (t.ObservedIsAirbase
                            ? (world.TimeS - t.LastUpdatedS) <= 600.0
                            : (!t.IsDeadReckoned && (world.TimeS - t.LastUpdatedS) <= 15.0))
                        && t.UncertaintyM <= 2500.0
                        && (world.TimeS - t.FirstDetectedS) >= 90.0
                        && t.ObservedIsCapitalOrDdg)
            .OrderBy(t => CountInboundBalHyp(t.TargetUnitId) > 0 ? 1 : 0)
            .ThenBy(t => CountInboundBalHyp(t.TargetUnitId))
            .ThenByDescending(t => telPlan is not null && (t.TargetUnitId == telPlan.TargetUnitId || telPlan.Orders.Any(o => o.TargetUnitId == t.TargetUnitId)) ? 1 : 0)
            .ThenByDescending(t => t.ObservedRoleClass == "carrier" ? 1 : (t.ObservedIsAirbase ? 1 : 0))
            .ThenByDescending(t => t.ObservedDisplacementTons)
            .ThenBy(t => t.UncertaintyM)
            .ToList();
        if (eligible.Count == 0) return;

        foreach (var mount in u.Mounts)
        {
            if (mount.CooldownS > 0) continue;
            if (u.MountJamUntilS.TryGetValue(mount.MountId, out var jamUntil) && world.TimeS < jamUntil) continue;

            var weapons = mount.Ammo
                .Where(kv => kv.Value > 0)
                .Select(kv => (Spec: world.Db.Weapons[kv.Key], Count: kv.Value))
                .OrderByDescending(x => x.Spec.MaxRangeM)
                .ToList();
            if (weapons.Count == 0) continue;

            foreach (var (w, count) in weapons)
            {
                var isStrategicCarrierKiller = w.Id is "DF-26D" or "DF-27";
                TrackEntry? chosen = null;
                var inboundToChosen = 0;
                foreach (var t in eligible)
                {
                    if (isStrategicCarrierKiller && world.TimeS < 1800.0 && t.ObservedRoleClass is not ("carrier" or "airbase"))
                        continue;

                    var d = Vec2.Distance(u.Pos, t.EstimatedPos);
                    if (d < w.MinRangeM || d > w.MaxRangeM) continue;

                    // Gate 6: Inbound saturation cap per target (6 standard, 10 under SaturationAlphaStrike)
                    var inbound = world.Munitions.Count(m =>
                        m.IsActive && m.Team == u.Team && !m.IsInterceptor && !m.IsAntiAirUnitSam && m.TargetUnitId == t.TargetUnitId)
                        + myUnits.Sum(f => f.PendingLaunches.Count(pl =>
                            !pl.IsInterceptor && !pl.IsAntiAirUnitSam && pl.TargetUnitId == t.TargetUnitId));
                    if (inbound >= inboundCapTel) continue;

                    chosen = t;
                    inboundToChosen = inbound;
                    break;
                }
                if (chosen is null) continue;

                if (chosen.IsFalseGhost)
                    RecordDrfmDistraction(world, u.Id);

                var toFire = System.Math.Min(System.Math.Min(maxPerLauncherTel, count), inboundCapTel - inboundToChosen);
                for (var i = 0; i < toFire; i++)
                {
                    if (!mount.TryConsume(w.Id, false)) break;
                    u.PendingLaunches.Add(new PendingLaunch
                    {
                        ReadyTimeS = world.TimeS + i * w.LaunchCadenceS,
                        MountId = mount.MountId,
                        Weapon = w,
                        TargetUnitId = chosen.TargetUnitId,
                        TargetPos = chosen.EstimatedPos,
                        TargetVel = chosen.EstimatedVel,
                        TargetZ = chosen.EstimatedZ,
                        TrackAgeS = System.Math.Max(0.0, world.TimeS - chosen.LastUpdatedS)
                    });
                }

                mount.CooldownS = w.LaunchCadenceS * toFire + 2.0;
                u.NextSalvoReadyS = world.TimeS + 480.0; // 8-min reload / shoot-and-scoot cooldown
                var distKm = Vec2.Distance(u.Pos, chosen.EstimatedPos) / 1000.0;
                world.LogEvent("plarf_launch", u.Team, $"{u.Callsign} queued {toFire}x {w.Id} -> {chosen.ObservedRoleClass} target #{chosen.TargetUnitId} ({distKm:F0} km, unc={chosen.UncertaintyM:F0}m)");
                return;
            }
        }
    }

    private static void RecordDrfmDistraction(BattleWorld world, int unitId)
    {
        if (unitId < 0) return;
        if (world.LastDrfmDistractLogByUnit.TryGetValue(unitId, out var lastS) && world.TimeS - lastS < 30.0)
            return;
        world.LastDrfmDistractLogByUnit[unitId] = world.TimeS;
        world.DrfmGhostDistractions++;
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
