using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class CombatSystem
{
    public static void ExecuteQueuedOffensive(BattleWorld world, UnitState shooter, PendingLaunch pl)
    {
        var isGhost = world.FalseRadarContacts.Any(fc => fc.SyntheticId == pl.TargetUnitId)
                      || (world.Tracks[(int)shooter.Team].UnitTracks.TryGetValue(pl.TargetUnitId, out var gtr) && gtr.IsFalseGhost);
        var track = new TrackEntry
        {
            TargetUnitId = pl.TargetUnitId,
            EstimatedPos = pl.TargetPos,
            EstimatedVel = pl.TargetVel,
            EstimatedZ = pl.TargetZ,
            LastUpdatedS = world.TimeS - pl.TrackAgeS,
            IsFalseGhost = isGhost
        };
        SpawnOffensiveMunition(world, shooter, pl.Weapon, track);
    }

    public static void ExecuteQueuedInterceptor(BattleWorld world, UnitState shooter, PendingLaunch pl, MunitionState threat)
    {
        SpawnInterceptorMunition(world, shooter, pl.Weapon, threat, pl.WastedVsCheapDrone);
    }

    public static void ExecuteQueuedAntiAirUnitSam(BattleWorld world, UnitState shooter, PendingLaunch pl)
    {
        var isGhost = world.FalseRadarContacts.Any(fc => fc.SyntheticId == pl.TargetUnitId)
                      || (world.Tracks[(int)shooter.Team].UnitTracks.TryGetValue(pl.TargetUnitId, out var gtr) && gtr.IsFalseGhost);
        var track = new TrackEntry
        {
            TargetUnitId = pl.TargetUnitId,
            EstimatedPos = pl.TargetPos,
            EstimatedVel = pl.TargetVel,
            EstimatedZ = pl.TargetZ,
            LastUpdatedS = world.TimeS - pl.TrackAgeS,
            IsFalseGhost = isGhost
        };
        SpawnAntiAirUnitSam(world, shooter, pl.Weapon, track);
    }

    public static void SpawnAntiAirUnitSam(BattleWorld world, UnitState shooter, WeaponSpec w, TrackEntry targetTrack)
    {
        var st = world.GetOrCreateWeaponStats(shooter.Team, w);
        var inc = world.Db.Incidents;
        if (inc.Enabled && !world.Rng.Chance(w.Reliability))
        {
            shooter.ShotsFired++;
            shooter.AmmoCostBurned += w.AmmoCost;
            st.Fired++;
            st.Misfired++;
            st.AmmoCostBurned += w.AmmoCost;
            world.RecordIncident("sam_misfire", shooter.Team, $"{shooter.Callsign} {w.Id} failed launch vs air target #{targetTrack.TargetUnitId}");
            return;
        }

        var startPhase = w.Phases.Count > 0 ? w.Phases[0] : new WeaponPhaseSpec { SpeedMps = 900.0, AltitudeM = 50.0 };
        var usesChannel = w.SeekerType is SeekerType.DatalinkCec or SeekerType.Sarh or SeekerType.Beam;
        if (usesChannel) shooter.ActiveFireControlChannelsUsed++;

        var initZ = System.Math.Max(shooter.Z, 20.0);
        var initSpeed = shooter.Spec.Domain == Domain.Air
            ? System.Math.Max(shooter.SpeedMps, System.Math.Min(startPhase.SpeedMps, 120.0))
            : System.Math.Min(startPhase.SpeedMps, 80.0);
        var mun = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = w,
            Team = shooter.Team,
            ShooterUnitId = shooter.Id,
            ShooterCallsign = shooter.Callsign,
            TargetUnitId = targetTrack.TargetUnitId,
            InterceptTargetMunitionId = -1,
            IsAntiAirUnitSam = true,
            TargetPos = targetTrack.EstimatedPos,
            TargetVel = targetTrack.EstimatedVel,
            TargetZ = targetTrack.EstimatedZ,
            LaunchPos = shooter.Pos,
            Pos = shooter.Pos,
            PrevPos = shooter.Pos,
            Z = initZ,
            PrevZ = initZ,
            HeadingRad = (targetTrack.EstimatedPos - shooter.Pos).AngleRad,
            SpeedMps = initSpeed,
            PeakBoostSpeedMps = startPhase.SpeedMps,
            LaunchedAtS = world.TimeS,
            UsesFireControlChannel = usesChannel
        };

        var pendingMap = world.Tracks[(int)shooter.Team].PendingAntiAirUnitSams;
        if (!pendingMap.TryGetValue(targetTrack.TargetUnitId, out var list))
        {
            list = new List<int>();
            pendingMap[targetTrack.TargetUnitId] = list;
        }
        list.Add(mun.Id);

        world.Munitions.Add(mun);
        shooter.ShotsFired++;

        if (targetTrack.IsFalseGhost)
        {
            world.DrfmGhostShotsWasted++;
            world.LogEvent("drfm_fooled", shooter.Team, $"{shooter.Callsign} wasted {w.Id} on DRFM ghost #{targetTrack.TargetUnitId}");
        }
        shooter.AmmoCostBurned += w.AmmoCost;
        st.Fired++;
        st.AmmoCostBurned += w.AmmoCost;
        world.TotalSamShots++;

        world.LogEvent("sam_launch", shooter.Team, $"{shooter.Callsign} fired {w.Id} vs air target #{targetTrack.TargetUnitId}");
    }

    public static void SpawnOffensiveMunition(BattleWorld world, UnitState shooter, WeaponSpec w, TrackEntry targetTrack)
    {
        var st = world.GetOrCreateWeaponStats(shooter.Team, w);
        var inc = world.Db.Incidents;

        // Reliability check (misfire / booster fail when incidents enabled)
        if (inc.Enabled && !world.Rng.Chance(w.Reliability))
        {
            shooter.ShotsFired++;
            shooter.AmmoCostBurned += w.AmmoCost;
            st.Fired++;
            st.Misfired++;
            st.AmmoCostBurned += w.AmmoCost;
            world.RecordIncident("weapon_misfire", shooter.Team, $"{shooter.Callsign} {w.Id} misfired / failed boost");
            return;
        }

        var startPhase = w.Phases.Count > 0 ? w.Phases[0] : new WeaponPhaseSpec { SpeedMps = 300.0, AltitudeM = 15.0 };
        var heading = (targetTrack.EstimatedPos - shooter.Pos).AngleRad;
        var targetPos = targetTrack.EstimatedPos;
        if (w.SeekerType == SeekerType.Supercavitating)
        {
            var tLead = Kinematics.SolveLeadIntercept(targetTrack.EstimatedPos - shooter.Pos, targetTrack.EstimatedVel, startPhase.SpeedMps);
            var aimPos = tLead.HasValue
                ? targetTrack.EstimatedPos + targetTrack.EstimatedVel * tLead.Value
                : targetTrack.EstimatedPos;
            heading = (aimPos - shooter.Pos).AngleRad;
            targetPos = shooter.Pos + Vec2.FromAngle(heading, w.MaxRangeM * 1.15);
        }
        else if (!w.IsSubsurfaceWeapon && w.Type == WeaponType.Ashm && targetTrack.EstimatedVel.LengthSquared > 0.25)
        {
            var estCruiseSpd = startPhase.SpeedMps > 50.0 ? startPhase.SpeedMps : System.Math.Max(w.AverageSpeedMps, 200.0);
            var tLead = Kinematics.SolveLeadIntercept(targetTrack.EstimatedPos - shooter.Pos, targetTrack.EstimatedVel, estCruiseSpd);
            if (tLead.HasValue && tLead.Value > 0.0)
            {
                var midG = w.EffectiveMidcourseGuidance();
                var effLeadS = midG == MidcourseGuidance.InsOnly
                    ? System.Math.Min(tLead.Value, w.MaxFlightTimeS * 0.60) * 0.80
                    : System.Math.Min(tLead.Value, 600.0) * 0.70;
                var leadPos = targetTrack.EstimatedPos + targetTrack.EstimatedVel * effLeadS;
                leadPos = new Vec2(
                    System.Math.Clamp(leadPos.X, 2000.0, world.Scenario.WidthM - 2000.0),
                    System.Math.Clamp(leadPos.Y, 2000.0, world.Scenario.HeightM - 2000.0));
                if (world.Scenario.Islands.Count > 0)
                    leadPos = TerrainMath.PushOutOfIslands(world.Scenario.Islands, leadPos, 1500.0);
                targetPos = leadPos;
                heading = (targetPos - shooter.Pos).AngleRad;
            }
        }

        var initZ = w.IsSubsurfaceWeapon
            ? System.Math.Min(shooter.Z, -30.0)
            : (shooter.Spec.Domain == Domain.Air
                ? System.Math.Max(shooter.Z, 20.0)
                : (w.IsBallistic ? System.Math.Max(shooter.Z, 15.0) : startPhase.AltitudeM));
        var initSpeed = w.IsSubsurfaceWeapon
            ? startPhase.SpeedMps
            : (shooter.Spec.Domain == Domain.Air
                ? System.Math.Max(shooter.SpeedMps, System.Math.Min(startPhase.SpeedMps, 120.0))
                : ((w.IsBallistic || w.IsHypersonic || w.Type is WeaponType.Sam or WeaponType.Asroc)
                    ? System.Math.Min(startPhase.SpeedMps, 80.0)
                    : System.Math.Min(startPhase.SpeedMps, 120.0)));

        var isDud = inc.Enabled && !w.IsEnergyWeapon && world.Rng.Chance(inc.WarheadDudProb);
        var mun = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = w,
            Team = shooter.Team,
            ShooterUnitId = shooter.Id,
            ShooterCallsign = shooter.Callsign,
            TargetUnitId = targetTrack.TargetUnitId,
            TargetPos = targetPos,
            TargetVel = targetTrack.EstimatedVel,
            TargetZ = targetTrack.EstimatedZ,
            LaunchPos = shooter.Pos,
            Pos = shooter.Pos,
            PrevPos = shooter.Pos,
            Z = initZ,
            PrevZ = initZ,
            HeadingRad = heading,
            SpeedMps = initSpeed,
            PeakBoostSpeedMps = startPhase.SpeedMps,
            PhaseIndex = 0,
            WeavePhaseRad = world.Rng.NextRange(0, 2.0 * System.Math.PI),
            TrackAgeAtLaunchS = System.Math.Max(0.0, world.TimeS - targetTrack.LastUpdatedS),
            LaunchedAtS = world.TimeS,
            IsDud = isDud
        };

        world.Munitions.Add(mun);
        shooter.ShotsFired++;

        if (targetTrack.IsFalseGhost)
        {
            world.DrfmGhostShotsWasted++;
            world.LogEvent("drfm_fooled", shooter.Team, $"{shooter.Callsign} wasted {w.Id} on DRFM ghost #{targetTrack.TargetUnitId}");
        }
        shooter.AmmoCostBurned += w.AmmoCost;

        st.Fired++;
        st.AmmoCostBurned += w.AmmoCost;

        if (w.Type == WeaponType.OwaUav && w.AmmoCost <= 5.0)
            world.CheapDroneThreatsSpawned++;

        // Track overkill sanity KPI (counts shots fired AFTER target was neutralized + 25s BDA window or BDA confirmed!)
        var realTgt = world.GetUnit(targetTrack.TargetUnitId);
        if (realTgt is not null && w.Type is WeaponType.Ashm or WeaponType.Arm or WeaponType.Torpedo or WeaponType.Asroc or WeaponType.OwaUav)
        {
            world.TotalSalvoShotsVsValidTarget++;
            if ((realTgt.IsSunk || realTgt.IsMissionKilled)
                && (world.TimeS >= realTgt.MissionKillConfirmedAtS || world.TimeS >= realTgt.NeutralizedAtS + 25.0))
            {
                world.TotalOverkillShots++;
                st.OverkillVsMissionKill++;
            }
        }

        world.LogEvent("launch", shooter.Team, $"{shooter.Callsign} launched {w.Id} -> target #{targetTrack.TargetUnitId} ({Vec2.Distance(shooter.Pos, targetTrack.EstimatedPos) / 1000.0:F1} km)");

        // Submarine missile launch generates a flaming datum for nearby enemy surface/air units;
        // hold launch depth until the LAST queued missile clears before initiating deep clearing maneuver!
        if (shooter.Spec.Domain == Domain.Subsurface && !w.IsSubsurfaceWeapon)
        {
            var enemyTeam = shooter.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            if (TryObserveSubMissileLaunch(world, enemyTeam, shooter.Pos, out var jitterM))
                world.RegisterSubFlamingDatum(enemyTeam, shooter.Pos, shooter.Id, jitterM);

            if (!shooter.PendingLaunches.Any(pl => !pl.IsInterceptor && !pl.Weapon.IsSubsurfaceWeapon))
            {
                shooter.SubLaunchClearUntilS = world.TimeS + 180.0;
                shooter.SubLaunchClearHeadingRad = Kinematics.NormalizeAngle(heading + System.Math.PI * 0.55);
                shooter.NextSubMissileCycleS = world.TimeS + 360.0; // 6-min stealth deep cooldown before next missile pop-up
            }
        }
    }

    public static void SpawnInterceptorMunition(BattleWorld world, UnitState shooter, WeaponSpec w, MunitionState threat, bool wastedVsCheapDrone)
    {
        var st = world.GetOrCreateWeaponStats(shooter.Team, w);
        var inc = world.Db.Incidents;
        if (inc.Enabled && !world.Rng.Chance(w.Reliability))
        {
            shooter.ShotsFired++;
            shooter.AmmoCostBurned += w.AmmoCost;
            st.Fired++;
            st.Misfired++;
            st.AmmoCostBurned += w.AmmoCost;
            world.RecordIncident("sam_misfire", shooter.Team, $"{shooter.Callsign} {w.Id} failed launch vs {threat.Spec.Id}");
            return;
        }

        var startPhase = w.Phases.Count > 0 ? w.Phases[0] : new WeaponPhaseSpec { SpeedMps = 900.0, AltitudeM = 50.0 };
        var usesChannel = w.SeekerType is SeekerType.DatalinkCec or SeekerType.Sarh or SeekerType.Beam;
        if (usesChannel) shooter.ActiveFireControlChannelsUsed++;

        var initZ = System.Math.Max(shooter.Z, 20.0);
        var mun = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = w,
            Team = shooter.Team,
            ShooterUnitId = shooter.Id,
            ShooterCallsign = shooter.Callsign,
            InterceptTargetMunitionId = threat.Id,
            TargetPos = threat.Pos,
            TargetZ = threat.Z,
            LaunchPos = shooter.Pos,
            Pos = shooter.Pos,
            PrevPos = shooter.Pos,
            Z = initZ,
            PrevZ = initZ,
            HeadingRad = (threat.Pos - shooter.Pos).AngleRad,
            SpeedMps = System.Math.Min(startPhase.SpeedMps, 80.0),
            PeakBoostSpeedMps = startPhase.SpeedMps,
            LaunchedAtS = world.TimeS,
            UsesFireControlChannel = usesChannel
        };

        threat.PendingInterceptorIds.Add(mun.Id);
        world.Munitions.Add(mun);
        shooter.ShotsFired++;
        shooter.AmmoCostBurned += w.AmmoCost;

        st.Fired++;
        st.AmmoCostBurned += w.AmmoCost;

        world.TotalSamShots++;
        if (wastedVsCheapDrone)
        {
            world.TotalExpensiveSamVsCheapDrone++;
            st.WastedVsCheapDrone++;
        }

        world.LogEvent("sam_launch", shooter.Team, $"{shooter.Callsign} fired {w.Id} vs {threat.Spec.Id}");
    }

    public static void UpdateMunitionsAndIamd(BattleWorld world)
    {
        world.BuildJammerCaches();
        world.BuildRelayCachesForTeam(TeamId.TeamA);
        world.BuildRelayCachesForTeam(TeamId.TeamB);
        try
        {
            UpdateMunitionsAndIamdCore(world);
        }
        finally
        {
            world.ClearPhaseCaches();
        }
    }

    private static void UpdateMunitionsAndIamdCore(BattleWorld world)
    {
        var dt = world.Dt;
        var c = world.Db.Constants;
        var newSpawns = new List<MunitionState>();

        // Pass 1: Order-independent kinematics & lead-intercept guidance for ALL active munitions
        foreach (var m in world.Munitions)
        {
            if (!m.IsActive) continue;

            m.PrevPos = m.Pos;
            m.PrevZ = m.Z;
            m.FlightTimeS += dt;
            if (m.FlightTimeS > m.Spec.MaxFlightTimeS)
            {
                Deactivate(world, m, "expired");
                var st = world.GetOrCreateWeaponStats(m.Team, m.Spec);
                st.Missed++;
                continue;
            }

            // Fuel / maximum range cutoff (prevents un-dragged munitions from overshooting nominal range by 50%+)
            var maxAllowedRange = (m.Spec.DragCoeff <= 0.0 || m.Spec.IsSubsurfaceWeapon)
                ? m.Spec.MaxRangeM * 1.08
                : m.Spec.MaxRangeM * 1.25;
            if (m.Spec.MaxRangeM > 0.0 && m.TraveledM > maxAllowedRange)
            {
                Deactivate(world, m, "out_of_fuel");
                world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                continue;
            }

            // Update target position/velocity from Track/Guidance & physical seeker lock
            var targetVz = 0.0;
            var midGuidance = m.Spec.EffectiveMidcourseGuidance();
            if (m.IsInterceptor)
            {
                var threat = world.GetMunition(m.InterceptTargetMunitionId);
                if (threat is null || !threat.IsActive)
                {
                    Deactivate(world, m, "target_lost");
                    continue;
                }
                var dThreat = Vec2.Distance(m.Pos, threat.Pos);
                if (midGuidance is MidcourseGuidance.SarhIllumination or MidcourseGuidance.CommandBeam)
                {
                    if (!HasLiveIllumination(world, m, threat.Pos, threat.Z))
                    {
                        m.IlluminationLostS += dt;
                        if (m.IlluminationLostS > 3.0)
                        {
                            world.LogEvent("guidance_lost", m.Team, $"{m.Spec.Id} lost illumination vs {threat.Spec.Id}");
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "illumination_lost");
                            continue;
                        }
                    }
                    else
                    {
                        m.IlluminationLostS = 0.0;
                        m.TargetPos = threat.Pos;
                        m.TargetZ = threat.Z;
                        m.TargetVel = Vec2.FromAngle(threat.HeadingRad, threat.SpeedMps);
                        targetVz = threat.VzMps;
                    }
                }
                else
                {
                    // Active / Datalink interceptor: autonomous terminal pitbull <= 18 km, else needs datalink & live track
                    if (dThreat <= 18000.0 && !m.JammedInsFallback)
                    {
                        if (!m.SeekerLocked)
                        {
                            m.SeekerLocked = true;
                            ReleaseChannel(world, m);
                        }
                        m.IlluminationLostS = 0.0;
                        m.TargetPos = threat.Pos;
                        m.TargetZ = threat.Z;
                        m.TargetVel = Vec2.FromAngle(threat.HeadingRad, threat.SpeedMps);
                        targetVz = threat.VzMps;
                    }
                    else if (threat.DetectedByEnemy && CanReceiveMidcourseDatalink(world, m, midGuidance))
                    {
                        m.IlluminationLostS = 0.0;
                        m.TargetPos = threat.Pos;
                        m.TargetZ = threat.Z;
                        m.TargetVel = Vec2.FromAngle(threat.HeadingRad, threat.SpeedMps);
                        targetVz = threat.VzMps;
                    }
                    else
                    {
                        m.IlluminationLostS += dt;
                        if (m.IlluminationLostS > 8.0 && !m.SeekerLocked)
                        {
                            world.LogEvent("guidance_lost", m.Team, $"{m.Spec.Id} lost midcourse datalink vs {threat.Spec.Id}");
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "datalink_lost");
                            continue;
                        }
                    }
                }
            }
            else if (m.IsAntiAirUnitSam)
            {
                var realTgt = world.GetUnit(m.TargetUnitId);
                if (realTgt is null || !realTgt.IsAlive)
                {
                    if (realTgt is null && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var gtr) && gtr.IsFalseGhost)
                    {
                        m.TargetPos = gtr.EstimatedPos;
                        m.TargetVel = gtr.EstimatedVel;
                        m.TargetZ = gtr.EstimatedZ;
                        if (Vec2.Distance(m.Pos, m.TargetPos) < 1500.0)
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "drfm_ghost_miss");
                        }
                        continue;
                    }
                    Deactivate(world, m, "target_lost");
                    continue;
                }
                var dReal = Vec2.Distance(m.Pos, realTgt.Pos);
                var relBearingRad = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                var samFovRad = (m.SeekerLocked ? 70.0 : 55.0) * System.Math.PI / 180.0;

                if (midGuidance is MidcourseGuidance.SarhIllumination or MidcourseGuidance.CommandBeam)
                {
                    if (!HasLiveIllumination(world, m, realTgt.Pos, realTgt.Z))
                    {
                        m.IlluminationLostS += dt;
                        if (m.IlluminationLostS > 3.0)
                        {
                            world.LogEvent("guidance_lost", m.Team, $"{m.Spec.Id} lost SARH illumination vs {realTgt.Callsign}");
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "illumination_lost");
                            continue;
                        }
                    }
                    else
                    {
                        m.IlluminationLostS = 0.0;
                        m.SeekerLocked = dReal <= 75000.0;
                        m.TargetPos = realTgt.Pos;
                        m.TargetVel = realTgt.Velocity;
                        m.TargetZ = realTgt.Z;
                    }
                }
                else
                {
                    var tgtHoj = m.Spec.HomeOnJamCapable && realTgt.JammingActive && realTgt.Spec.DecoysEw.EwJamPower >= 0.8;
                    var termRange = tgtHoj ? 45000.0 : 25000.0;
                    if (m.Spec.SeekerType == SeekerType.Iir)
                    {
                        var irWeatherMult = world.EffectiveIrWeatherMultAt(m.Pos, realTgt.Pos);
                        termRange = 20000.0 * irWeatherMult;
                    }

                    if (dReal <= termRange && !m.JammedInsFallback && (m.SeekerLocked || relBearingRad <= samFovRad))
                    {
                        if (!m.SeekerLocked)
                        {
                            m.SeekerLocked = true;
                            ReleaseChannel(world, m);
                        }
                        if (tgtHoj && !m.HomeOnJamLocked)
                        {
                            m.HomeOnJamLocked = true;
                            world.LogEvent("hoj_lock", m.Team, $"{m.Spec.Id} acquired Home-on-Jam lock on {realTgt.Callsign}");
                        }
                        m.TargetPos = realTgt.Pos;
                        m.TargetVel = realTgt.Velocity;
                        m.TargetZ = realTgt.Z;
                    }
                    else if (!m.SeekerLocked && midGuidance == MidcourseGuidance.Datalink
                             && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var tr)
                             && tr.Level >= TrackLevel.Coarse && !tr.IsDeadReckoned
                             && CanReceiveMidcourseDatalink(world, m, midGuidance))
                    {
                        m.IlluminationLostS = 0.0;
                        m.TargetPos = tr.EstimatedPos;
                        m.TargetVel = tr.EstimatedVel;
                        m.TargetZ = tr.EstimatedZ;
                    }
                    else if (!m.SeekerLocked)
                    {
                        m.IlluminationLostS += dt;
                        m.TargetPos = new Vec2(
                            System.Math.Clamp(m.TargetPos.X + m.TargetVel.X * dt, 1000.0, world.Scenario.WidthM - 1000.0),
                            System.Math.Clamp(m.TargetPos.Y + m.TargetVel.Y * dt, 1000.0, world.Scenario.HeightM - 1000.0));
                        var distCoasted = Vec2.Distance(m.Pos, m.TargetPos);
                        var dotAhead = Vec2.Dot(m.TargetPos - m.Pos, Vec2.FromAngle(m.HeadingRad));
                        if ((distCoasted < 2500.0 && dReal > 3000.0)
                            || m.IlluminationLostS > 65.0
                            || (dotAhead < 0.0 && m.FlightTimeS > 45.0 && distCoasted > 15000.0))
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, m.IlluminationLostS > 65.0 ? "datalink_lost" : "seeker_miss");
                            continue;
                        }
                    }
                }
            }
            else if (m.TargetUnitId >= 0)
            {
                var realTgt = world.GetUnit(m.TargetUnitId);
                // In-flight AShM/ARM terminal seeker retargeting if primary target is sunk/mission-killed OR drifted out of terminal search basket
                var isBalHyp = m.Spec.IsBallistic || m.Spec.IsHypersonic;
                var dToAim = Vec2.Distance(m.Pos, m.TargetPos);
                var needAutonomousSearch = !isBalHyp && realTgt is not null && realTgt.IsOperational && !m.SeekerLocked
                                           && m.Spec.Type == WeaponType.Ashm && dToAim <= 22000.0
                                           && Vec2.Distance(m.Pos, realTgt.Pos) > 26000.0;
                var canBalHypRetarget = !isBalHyp || (!m.HasRetargeted && dToAim <= 25000.0);
                // Midcourse datalink re-tasking for ballistic/hypersonic munitions when primary target is sunk/neutralized en route
                if (isBalHyp && !m.HasRetargeted && midGuidance == MidcourseGuidance.Datalink
                    && (realTgt is null || !realTgt.IsOperational)
                    && dToAim > 60000.0
                    && CanReceiveMidcourseDatalink(world, m, midGuidance))
                {
                    var trackTbl = world.Tracks[(int)m.Team].UnitTracks;
                    TrackEntry? midAltTrack = null;
                    UnitState? midAltUnit = null;
                    var bestScore = (int.MaxValue, int.MaxValue, double.MaxValue);
                    foreach (var tr in trackTbl.Values)
                    {
                        if (tr.TargetUnitId == m.TargetUnitId || tr.IsMissionKilledObserved || !tr.IsClassified) continue;
                        if (!(tr.ObservedIsCapitalOrDdg || tr.ObservedIsAirbase)) continue;
                        if (tr.IsDeadReckoned && !tr.ObservedIsAirbase) continue;
                        var cand = world.GetUnit(tr.TargetUnitId);
                        if (cand is null || !cand.IsOperational || cand.Team == m.Team) continue;
                        var dFromAim = Vec2.Distance(tr.EstimatedPos, m.TargetPos);
                        if (dFromAim > 150000.0) continue;
                        if (System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, tr.EstimatedPos)) > 25.0 * System.Math.PI / 180.0) continue;
                        if (m.Spec.MaxRangeM > 0.0 && m.TraveledM + Vec2.Distance(m.Pos, tr.EstimatedPos) > m.Spec.MaxRangeM * 1.05) continue;
                        var inboundBalHyp = world.Munitions.Count(x =>
                            x.IsActive && x.Team == m.Team && x.Id != m.Id && x.TargetUnitId == cand.Id
                            && (x.Spec.IsBallistic || x.Spec.IsHypersonic));
                        var prio = tr.ObservedRoleClass == "carrier" ? 0 : (tr.ObservedIsAirbase ? 1 : 2);
                        var score = (inboundBalHyp, prio, dFromAim);
                        if (score.CompareTo(bestScore) < 0)
                        {
                            bestScore = score;
                            midAltTrack = tr;
                            midAltUnit = cand;
                        }
                    }
                    if (midAltTrack is not null && midAltUnit is not null)
                    {
                        m.TargetUnitId = midAltUnit.Id;
                        m.TargetPos = midAltTrack.EstimatedPos;
                        m.TargetZ = midAltTrack.EstimatedZ;
                        m.HasRetargeted = true;
                        realTgt = midAltUnit;
                        world.LogEvent("retarget", m.Team, $"{m.Spec.Id} midcourse datalink retargeted onto {midAltUnit.Callsign} ({Vec2.Distance(m.Pos, midAltTrack.EstimatedPos) / 1000.0:F1} km)");
                    }
                }
                if (canBalHypRetarget
                    && (realTgt is null || !realTgt.IsOperational || needAutonomousSearch)
                    && m.Spec.Type is WeaponType.Ashm or WeaponType.Arm
                    && m.Spec.SeekerType is SeekerType.Arh or SeekerType.Iir or SeekerType.Dual or SeekerType.Arm
                    && dToAim > 2000.0)
                {
                    var isArmRetarget = m.Spec.SeekerType == SeekerType.Arm;
                    var isStrategicAshm = m.Spec.MaxRangeM >= 300000.0 && m.Spec.AmmoCost >= 18.0;
                    var isStrategicBallistic = m.Spec.IsBallistic && m.Spec.MaxRangeM >= 1000000.0;
                    var maxConeRad = (isBalHyp ? 22.0 : (isArmRetarget || dToAim <= 25000.0 ? 65.0 : 55.0)) * System.Math.PI / 180.0;
                    var retargetMaxRange = isBalHyp ? 12000.0 : (isArmRetarget ? 70000.0 : 45000.0);
                    var altTgt = world.Units
                        .Where(cand => cand.IsOperational && cand.Team != m.Team && cand.Spec.Domain == Domain.Surface
                                       && cand.Id != m.TargetUnitId
                                       && (!isArmRetarget || cand.HasActiveEmitter)
                                       && (!isStrategicAshm || !cand.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase))
                                       && (!isStrategicBallistic || (!cand.Spec.RoleTags.Contains("frigate", StringComparer.OrdinalIgnoreCase) && !cand.Spec.RoleTags.Contains("corvette", StringComparer.OrdinalIgnoreCase)))
                                       && Vec2.Distance(m.Pos, cand.Pos) <= retargetMaxRange
                                       && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, m.Pos, System.Math.Max(m.Z, 10.0), cand.Pos, System.Math.Max(cand.Spec.DefaultAltitudeM, 10.0))
                                       && System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, cand.Pos)) <= maxConeRad)
                        .OrderBy(cand => cand.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ? 1 : 0)
                        .ThenBy(cand => world.Munitions.Count(x => x.IsActive && x.Team == m.Team && x.Id != m.Id && x.TargetUnitId == cand.Id))
                        .ThenBy(cand => Vec2.Distance(m.Pos, cand.Pos))
                        .FirstOrDefault();
                    if (altTgt is not null)
                    {
                        m.TargetUnitId = altTgt.Id;
                        m.TargetPos = altTgt.Pos;
                        m.TargetZ = altTgt.Z;
                        m.HasRetargeted = true;
                        realTgt = altTgt;
                        world.LogEvent("retarget", m.Team, $"{m.Spec.Id} retargeted onto {altTgt.Callsign} ({Vec2.Distance(m.Pos, altTgt.Pos) / 1000.0:F1} km)");
                    }
                }
                if (realTgt is null || !realTgt.IsAlive)
                {
                    if (m.Spec.Type == WeaponType.Torpedo && m.Spec.SeekerType == SeekerType.Acoustic)
                    {
                        UnitState? altSubTgt = null;
                        // 1. Acoustic homing cone retarget (6.5 km, +-75 deg)
                        altSubTgt = world.Units
                            .Where(cand => cand.IsOperational && cand.Team != m.Team && cand.Id != m.TargetUnitId
                                           && m.Spec.TargetDomains.Contains(cand.Spec.Domain)
                                           && Vec2.Distance(m.Pos, cand.Pos) <= 6500.0
                                           && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, m.Pos, 0.0, cand.Pos, 0.0, acousticOnly: true)
                                           && System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, cand.Pos)) <= 75.0 * System.Math.PI / 180.0)
                            .OrderBy(cand => world.Munitions.Count(x => x.IsActive && x.Team == m.Team && x.Id != m.Id && x.Spec.IsSubsurfaceWeapon && x.TargetUnitId == cand.Id))
                            .ThenBy(cand => Vec2.Distance(m.Pos, cand.Pos))
                            .FirstOrDefault();

                        // 2. Heavy wire-guided midcourse retarget (<= 20 km, +-45 deg) via operational shooter's Coarse+ tracks
                        if (altSubTgt is null && m.Spec.MaxRangeM >= 25000.0 && m.TraveledM <= m.Spec.MaxRangeM * 0.85)
                        {
                            var shooter = world.GetUnit(m.ShooterUnitId);
                            if (shooter is not null && shooter.IsOperational)
                            {
                                var trackTbl = world.Tracks[(int)m.Team].UnitTracks;
                                var altTrack = trackTbl.Values
                                    .Where(tr => tr.TargetUnitId != m.TargetUnitId && !tr.IsMissionKilledObserved
                                                 && tr.Level >= TrackLevel.Coarse
                                                 && m.Spec.TargetDomains.Contains(tr.Domain)
                                                 && Vec2.Distance(m.Pos, tr.EstimatedPos) <= 20000.0
                                                 && System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, tr.EstimatedPos)) <= 45.0 * System.Math.PI / 180.0)
                                    .OrderBy(tr => world.Munitions.Count(x => x.IsActive && x.Team == m.Team && x.Id != m.Id && x.Spec.IsSubsurfaceWeapon && x.TargetUnitId == tr.TargetUnitId))
                                    .ThenBy(tr => Vec2.Distance(m.Pos, tr.EstimatedPos))
                                    .FirstOrDefault();
                                if (altTrack is not null)
                                    altSubTgt = world.GetUnit(altTrack.TargetUnitId);
                            }
                        }

                        if (altSubTgt is not null)
                        {
                            m.TargetUnitId = altSubTgt.Id;
                            m.TargetPos = altSubTgt.Pos;
                            m.TargetZ = altSubTgt.Z;
                            m.HasRetargeted = true;
                            realTgt = altSubTgt;
                            world.LogEvent("retarget", m.Team, $"{m.Spec.Id} retargeted onto {altSubTgt.Callsign} ({Vec2.Distance(m.Pos, altSubTgt.Pos) / 1000.0:F1} km)");
                        }
                        else if (Vec2.Distance(m.Pos, m.TargetPos) <= 600.0)
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "target_destroyed");
                            continue;
                        }
                    }
                }
                if (realTgt is not null && realTgt.IsAlive)
                {
                    var dReal = Vec2.Distance(m.Pos, realTgt.Pos);
                    if (m.Spec.SeekerType == SeekerType.Supercavitating)
                    {
                        // Unguided supercavitating rocket torpedo runs straight along its launch lead vector
                    }
                    else if (m.Spec.IsSubsurfaceWeapon)
                    {
                        // Heavy wire-guided torpedoes receive midcourse updates from shooter while wire is intact
                        if (!m.SeekerLocked && m.Spec.MaxRangeM >= 25000.0 && m.TraveledM <= m.Spec.MaxRangeM * 0.85)
                        {
                            var shooter = world.GetUnit(m.ShooterUnitId);
                            if (shooter is not null && shooter.IsOperational
                                && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var tr)
                                && tr.Level >= TrackLevel.Coarse)
                            {
                                m.TargetPos = tr.EstimatedPos;
                                m.TargetZ = tr.EstimatedZ;
                            }
                        }

                        var baseTorpSeeker = m.Spec.MaxRangeM >= 25000.0 ? 5500.0 : 3200.0;
                        var depth = world.EffectiveWaterDepthAt(realTgt.Pos);
                        var thermo = world.EffectiveThermoclineAt(realTgt.Pos);
                        var crossThermo = depth > System.Math.Abs(thermo) + 30.0 && (m.Z < thermo) != (realTgt.Z < thermo);
                        var effTorpSeeker = crossThermo ? baseTorpSeeker * 0.55 : baseTorpSeeker;
                        var relBearing = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                        var torpFovRad = (m.SeekerLocked ? 75.0 : 55.0) * System.Math.PI / 180.0;
                        if (dReal <= effTorpSeeker && !m.JammedInsFallback && (m.SeekerLocked || relBearing <= torpFovRad)
                            && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, m.Pos, 0.0, realTgt.Pos, 0.0, acousticOnly: true))
                        {
                            m.SeekerLocked = true;
                            m.TargetPos = realTgt.Pos;
                            m.TargetZ = realTgt.Z;
                        }
                    }
                    else
                    {
                        var tgtAlt = System.Math.Max(realTgt.Spec.DefaultAltitudeM, 4.0);
                        var horizon = Kinematics.RadarHorizonMeters(System.Math.Max(m.Z, 5.0), tgtAlt);
                        if (world.TimeS < world.ActiveDuctingUntilS && m.Z <= 80.0 && tgtAlt <= 60.0)
                            horizon *= world.Db.Incidents.EvaporationDuctHorizonMult;

                        var irWeatherMult = world.EffectiveIrWeatherMultAt(m.Pos, realTgt.Pos);

                        var rcsFactor = System.Math.Clamp(System.Math.Pow(System.Math.Max(realTgt.Spec.RcsM2, 1.0) / 100.0, 0.20), 0.55, 1.25);
                        var arhRange = System.Math.Min(horizon, System.Math.Min(38000.0, 32000.0 * rcsFactor));
                        var iirRange = System.Math.Min(horizon, 28000.0 * irWeatherMult);
                        var relBearing = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                        var blockedByTerrain = TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, m.Pos, System.Math.Max(m.Z, 10.0), realTgt.Pos, tgtAlt);

                        if (m.Spec.SeekerType == SeekerType.Arm)
                        {
                            var armRange = System.Math.Min(horizon, 140000.0);
                            if (realTgt.HasActiveEmitter && !blockedByTerrain && dReal <= armRange && relBearing <= 60.0 * System.Math.PI / 180.0)
                            {
                                m.SeekerLocked = true;
                                m.JammedInsFallback = false;
                                m.TargetPos = realTgt.Pos;
                                m.TargetZ = realTgt.Z;
                            }
                            else if (!realTgt.HasActiveEmitter)
                            {
                                m.JammedInsFallback = true;
                                if (m.Spec.HasMmwTerminalBackup && !blockedByTerrain && dReal <= System.Math.Min(horizon, 15000.0) && relBearing <= 45.0 * System.Math.PI / 180.0)
                                {
                                    m.SeekerLocked = true;
                                    m.TargetPos = realTgt.Pos;
                                    m.TargetZ = realTgt.Z;
                                }
                            }
                        }
                        else
                        {
                            var hojActive = m.Spec.HomeOnJamCapable && realTgt.JammingActive && realTgt.Spec.DecoysEw.EwJamPower >= 0.8;
                            var effSeekerRange = m.Spec.SeekerType switch
                            {
                                SeekerType.Iir => iirRange,
                                SeekerType.Dual => System.Math.Max(arhRange, iirRange),
                                SeekerType.Ballistic => System.Math.Min(horizon, 30000.0),
                                _ => arhRange
                            };
                            if (hojActive)
                                effSeekerRange = System.Math.Max(effSeekerRange, System.Math.Min(horizon, 55000.0));

                            var fovRad = (m.SeekerLocked ? 65.0 : (m.Spec.SeekerType == SeekerType.Iir ? 35.0 : 45.0)) * System.Math.PI / 180.0;
                            if (dReal <= effSeekerRange && !m.JammedInsFallback && !blockedByTerrain && relBearing <= fovRad)
                            {
                                m.SeekerLocked = true;
                                if (hojActive && !m.HomeOnJamLocked)
                                {
                                    m.HomeOnJamLocked = true;
                                    world.LogEvent("hoj_lock", m.Team, $"{m.Spec.Id} acquired Home-on-Jam lock on {realTgt.Callsign}");
                                }
                                m.TargetPos = realTgt.Pos;
                                m.TargetZ = realTgt.Z;
                            }
                            else if (!m.SeekerLocked)
                            {
                                // Midcourse guidance separation: INS-only vs Passive ESM cueing vs Datalink
                                if (midGuidance == MidcourseGuidance.Datalink
                                    && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var tr)
                                    && tr.Level >= TrackLevel.Coarse && !tr.IsDeadReckoned
                                    && (world.TimeS - tr.LastUpdatedS) <= 20.0
                                    && CanReceiveMidcourseDatalink(world, m, midGuidance))
                                {
                                    m.TargetPos = tr.EstimatedPos;
                                    m.TargetZ = tr.EstimatedZ;
                                }
                                else if (m.Spec.HasPassiveEsmCueing)
                                {
                                    if (realTgt.HasActiveEmitter && dReal <= 120000.0 && relBearing <= 60.0 * System.Math.PI / 180.0)
                                    {
                                        var bearing = (realTgt.Pos - m.Pos).AngleRad + world.Rng.NextGaussian(0.0, 0.012);
                                        m.TargetPos = m.Pos + Vec2.FromAngle(bearing, dReal);
                                        m.TargetZ = realTgt.Z;
                                    }
                                    else
                                    {
                                        var isStrategicEsm = m.Spec.MaxRangeM >= 300000.0 && m.Spec.AmmoCost >= 18.0;
                                        var esmAlt = world.Units
                                            .Where(cand => cand.IsOperational && cand.Team != m.Team && cand.Spec.Domain == Domain.Surface
                                                           && cand.HasActiveEmitter
                                                           && (!isStrategicEsm || !cand.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase))
                                                           && Vec2.Distance(m.Pos, cand.Pos) <= 110000.0
                                                           && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, m.Pos, System.Math.Max(m.Z, 10.0), cand.Pos, System.Math.Max(cand.Spec.DefaultAltitudeM, 10.0))
                                                           && System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, cand.Pos)) <= 55.0 * System.Math.PI / 180.0)
                                            .OrderBy(cand => Vec2.Distance(m.Pos, cand.Pos))
                                            .FirstOrDefault();
                                        if (esmAlt is not null)
                                        {
                                            var dAlt = Vec2.Distance(m.Pos, esmAlt.Pos);
                                            var bearing = (esmAlt.Pos - m.Pos).AngleRad + world.Rng.NextGaussian(0.0, 0.012);
                                            m.TargetUnitId = esmAlt.Id;
                                            m.TargetPos = m.Pos + Vec2.FromAngle(bearing, dAlt);
                                            m.TargetZ = esmAlt.Z;
                                        }
                                    }
                                }
                            }
                        }

                        if (!m.SeekerLocked && Vec2.Distance(m.Pos, m.TargetPos) < 1200.0 && dReal > 1500.0)
                        {
                            Deactivate(world, m, "seeker_miss");
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            continue;
                        }
                    }
                }
            }

            var distToTarget = Vec2.Distance(m.Pos, m.TargetPos);

            // Multi-phase transitions (smooth acceleration & altitude change!)
            var targetSpeed = m.SpeedMps;
            var targetAlt = m.Z;
            if (m.Spec.Phases.Count > 0)
            {
                if (m.Spec.Phases.Count > m.PhaseIndex + 1)
                {
                    var nextPhase = m.Spec.Phases[m.PhaseIndex + 1];
                    if (distToTarget <= nextPhase.TriggerRangeM)
                        m.PhaseIndex++;
                }
                var curPhase = m.Spec.Phases[m.PhaseIndex];
                targetSpeed = curPhase.SpeedMps;
                targetAlt = curPhase.AltitudeM;
            }

            // Track target submarine depth instead of surfacing to -40m across thermocline
            if (m.Spec.IsSubsurfaceWeapon && m.TargetZ < -25.0)
            {
                if (m.Spec.SeekerType == SeekerType.Supercavitating)
                {
                    targetAlt = System.Math.Clamp(m.TargetZ, -300.0, -25.0);
                }
                else
                {
                    var minTorpZ = m.Spec.MinAltitudeM < -30.0 ? m.Spec.MinAltitudeM : -500.0;
                    targetAlt = System.Math.Clamp(m.TargetZ, minTorpZ, -20.0);
                }
            }

            // Propulsion regimes: Subsurface / Dual-thrust boost-coast (SAMs, ballistic) / Sustained thrust (cruise, scramjet)
            var peakSpeed = m.PeakBoostSpeedMps > 0.0 ? m.PeakBoostSpeedMps : targetSpeed;
            if (m.Spec.IsSubsurfaceWeapon)
            {
                m.SpeedMps = targetSpeed;
            }
            else if (m.Spec.DragCoeff > 0.0)
            {
                var boostRampS = m.Spec.IsBallistic
                    ? System.Math.Min(m.Spec.BoostTimeS, 18.0)
                    : System.Math.Clamp(m.Spec.BoostTimeS * 0.40, 1.8, 4.5);

                if (m.FlightTimeS <= boostRampS)
                {
                    var accel = System.Math.Max(150.0, (peakSpeed - 60.0) / System.Math.Max(boostRampS, 0.5));
                    var dv = peakSpeed - m.SpeedMps;
                    var maxDv = accel * dt;
                    m.SpeedMps += System.Math.Abs(dv) <= maxDv ? dv : System.Math.Sign(dv) * maxDv;
                }
                else if (m.FlightTimeS <= m.Spec.BoostTimeS)
                {
                    var dv = peakSpeed - m.SpeedMps;
                    var maxDv = c.MaxMissileAccelMps2 * dt;
                    m.SpeedMps += System.Math.Abs(dv) <= maxDv ? dv : System.Math.Sign(dv) * maxDv;
                }
                else
                {
                    var rhoRatio = Atmosphere.AirDensityRatio(m.Z);
                    var dragDecel = m.Spec.DragCoeff * rhoRatio * m.SpeedMps * m.SpeedMps;
                    var estSinPitch = m.SpeedMps > 1.0 ? System.Math.Clamp(m.VzMps / m.SpeedMps, -1.0, 1.0) : 0.0;
                    var gravAccel = -Atmosphere.GravityMps2 * estSinPitch;
                    m.SpeedMps = System.Math.Max(100.0, m.SpeedMps + (gravAccel - dragDecel) * dt);

                    if ((m.IsInterceptor || m.IsAntiAirUnitSam) && m.SpeedMps < c.SamStallSpeedMps)
                    {
                        world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                        Deactivate(world, m, "kinematic_stall");
                        continue;
                    }
                }
            }
            else
            {
                var initBoostWindow = System.Math.Min(m.Spec.BoostTimeS, 4.0);
                var maxAccel = m.FlightTimeS <= initBoostWindow
                    ? System.Math.Max(c.MaxMissileAccelMps2, (peakSpeed - 80.0) / System.Math.Max(initBoostWindow, 1.5))
                    : c.MaxMissileAccelMps2;
                var dv = targetSpeed - m.SpeedMps;
                var maxDv = maxAccel * dt;
                m.SpeedMps += System.Math.Abs(dv) <= maxDv ? dv : System.Math.Sign(dv) * maxDv;
            }

            // Terminal pop-up dive maneuver profile
            if (m.Spec.TerminalManeuver == "popup_dive" && distToTarget < 12000.0 && distToTarget > 3000.0)
                targetAlt = 140.0;
            else if (m.Spec.TerminalManeuver == "popup_dive" && distToTarget <= 3000.0)
                targetAlt = 8.0;

            // True 3D Lead-intercept steering for SAMs (preserving lofted high-alt flight); G-limited + weave for offensive munitions
            var isSam = m.IsInterceptor || m.IsAntiAirUnitSam;
            var interceptThreat = m.IsInterceptor ? world.GetMunition(m.InterceptTargetMunitionId) : null;
            var aimPos = m.TargetPos;
            var aimZ = m.TargetZ;
            if (isSam)
            {
                if (m.IsAntiAirUnitSam && !m.SeekerLocked && m.IlluminationLostS > 1.0)
                {
                    // Coast directly to INS-projected basket instead of double-leading on stale velocity
                    aimPos = m.TargetPos;
                    aimZ = m.TargetZ;
                }
                else if (interceptThreat is not null && interceptThreat.Z > m.Spec.MaxAltitudeM)
                {
                    var useLegacyBal = !world.Db.Constants.ObservableOnlyTewa;
                    var obsBal = false;
                    var estRemDist = double.MaxValue;
                    var estDiveTrig = 0.0;
                    if (useLegacyBal)
                    {
                        obsBal = interceptThreat.Spec.IsBallistic
                                 && interceptThreat.PhaseIndex == 0
                                 && interceptThreat.Spec.Phases.Count > 1;
                        if (obsBal)
                        {
                            estRemDist = Vec2.Distance(interceptThreat.Pos, interceptThreat.TargetPos);
                            estDiveTrig = interceptThreat.Spec.Phases[^1].TriggerRangeM;
                        }
                    }
                    else
                    {
                        var friendlySurf = world.Units
                            .Where(u => u.IsOperational && u.Team == m.Team && u.Spec.Domain == Domain.Surface && !u.IsCoastalTel)
                            .ToList();
                        var obs = SensorSystem.AssessMunition(world, interceptThreat, friendlySurf);
                        obsBal = obs.IsBallistic && interceptThreat.VzMps >= -10.0;
                        if (obsBal)
                        {
                            estRemDist = obs.PredictedTargetDistM < double.MaxValue
                                ? obs.PredictedTargetDistM
                                : Vec2.Distance(interceptThreat.Pos, m.Pos);
                            estDiveTrig = obs.EstDiveTriggerRangeM;
                        }
                    }

                    if (obsBal)
                    {
                        var tHoriz = Kinematics.SolveLeadIntercept(m.TargetPos - m.Pos, m.TargetVel, m.SpeedMps);
                        if (tHoriz.HasValue)
                        {
                            aimPos = m.TargetPos + m.TargetVel * tHoriz.Value;
                            var remAtLead = System.Math.Max(0.0, estRemDist - interceptThreat.SpeedMps * tHoriz.Value);
                            aimZ = (estDiveTrig > 1.0 && remAtLead <= estDiveTrig)
                                ? System.Math.Clamp(interceptThreat.Z * (remAtLead / estDiveTrig), 800.0, m.Spec.MaxAltitudeM * 0.90)
                                : m.Spec.MaxAltitudeM * 0.85;
                        }
                    }
                    else
                    {
                        var relPos = m.TargetPos - m.Pos;
                        var relZ = m.TargetZ - m.Z;
                        var tLead = Kinematics.SolveLeadIntercept3D(relPos, relZ, m.TargetVel, targetVz, m.SpeedMps);
                        if (tLead.HasValue)
                        {
                            aimPos = m.TargetPos + m.TargetVel * tLead.Value;
                            aimZ = System.Math.Max(5.0, m.TargetZ + targetVz * tLead.Value);
                        }
                    }
                }
                else
                {
                    var relPos = m.TargetPos - m.Pos;
                    var relZ = m.TargetZ - m.Z;
                    var tLead = Kinematics.SolveLeadIntercept3D(relPos, relZ, m.TargetVel, targetVz, m.SpeedMps);
                    if (tLead.HasValue)
                    {
                        aimPos = m.TargetPos + m.TargetVel * tLead.Value;
                        aimZ = System.Math.Max(5.0, m.TargetZ + targetVz * tLead.Value);
                    }
                    else if (m.IsInterceptor)
                    {
                        var threatSpeed = System.Math.Sqrt(m.TargetVel.LengthSquared + targetVz * targetVz);
                        var dotAhead = Vec2.Dot(relPos, Vec2.FromAngle(m.HeadingRad));
                        if (dotAhead < 0.0 && threatSpeed > m.SpeedMps && distToTarget > 4000.0)
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "kinematic_miss");
                            continue;
                        }
                    }

                    if (m.IsAntiAirUnitSam && !m.SeekerLocked && m.FlightTimeS > 90.0 && m.Spec.DragCoeff > 0.0)
                    {
                        var closingLost = false;
                        if (!tLead.HasValue)
                        {
                            closingLost = true;
                        }
                        else if (m.SpeedMps < 600.0 && distToTarget > 40000.0 && Vec2.Dot(relPos, Vec2.FromAngle(m.HeadingRad)) > 0.0)
                        {
                            var closure = m.SpeedMps - Vec2.Dot(m.TargetVel, relPos.Normalized());
                            if (closure < 100.0) closingLost = true;
                        }
                        if (closingLost)
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "kinematic_miss");
                            continue;
                        }
                    }
                }
            }
            else if (m.Spec.PlasmaAttenuation && m.TargetUnitId >= 0)
            {
                var rt = world.GetUnit(m.TargetUnitId);
                if (rt is not null && rt.SpeedMps > 12.0 && distToTarget < 18000.0)
                {
                    // Plasma sheath limits seeker refresh against high-speed beam-maneuvering targets
                    var drift = c.PlasmaDriftMaxM * (rt.SpeedMps / 16.0);
                    aimPos += Vec2.FromAngle(m.WeavePhaseRad, drift * 0.5);
                }
            }

            var desiredHeading = (aimPos - m.Pos).AngleRad;
            if (!isSam && !m.Spec.IsBallistic && !m.Spec.IsSubsurfaceWeapon && targetAlt < 300.0 && world.Scenario.Islands.Count > 0
                && distToTarget > 55000.0 && !m.SeekerLocked
                && !TerrainMath.IsPointInIsland(world.Scenario.Islands, m.Pos, 4000.0, out _))
            {
                desiredHeading = TerrainMath.ComputeIslandAvoidanceHeading(world.Scenario.Islands, m.Pos, desiredHeading, 28000.0, 3500.0);
            }
            var weaveStopDist = System.Math.Max(1200.0, m.SpeedMps * 7.0);
            var weaveStartDist = System.Math.Max(25000.0, weaveStopDist + 12000.0);
            if (!isSam && m.Spec.TerminalManeuver is "sea_skim_weave" or "high_g_jink" && distToTarget < weaveStartDist && distToTarget > weaveStopDist)
            {
                var amp = m.Spec.TerminalManeuver == "high_g_jink" ? 0.38 : 0.24;
                desiredHeading = Kinematics.NormalizeAngle(desiredHeading + System.Math.Sin(m.FlightTimeS * 1.4 + m.WeavePhaseRad) * amp);
            }

            var maxTurnRate = m.Spec.IsSubsurfaceWeapon
                ? 0.35
                : System.Math.Clamp((m.Spec.MaxGLoad * Atmosphere.GravityMps2) / System.Math.Max(m.SpeedMps, 20.0), 0.15, 2.5);
            m.HeadingRad = Kinematics.TurnToward(m.HeadingRad, desiredHeading, maxTurnRate * dt);

            if (isSam)
            {
                var threatSpd = interceptThreat is not null ? interceptThreat.SpeedMps : m.TargetVel.Length;
                var altDelta = System.Math.Max(0.0, m.Z - aimZ);
                var descRate = System.Math.Max(m.SpeedMps * 0.65, 120.0);
                var closingSpd = System.Math.Max(m.SpeedMps + threatSpd, 300.0);
                var minDiveForAlt = (altDelta / descRate) * closingSpd * 1.35;
                var terminalDiveRange = System.Math.Clamp(minDiveForAlt, 15000.0, System.Math.Max(18000.0, m.Spec.MaxRangeM * 0.55));
                var loftCap = System.Math.Min(targetAlt, System.Math.Max(aimZ, distToTarget * 0.22));
                var samAltGoal = (interceptThreat is { Spec.IsBallistic: true } || distToTarget <= terminalDiveRange)
                    ? aimZ
                    : System.Math.Max(aimZ, loftCap);
                if (m.IsInterceptor && m.Spec.MaxAltitudeM > 0.0)
                    samAltGoal = System.Math.Min(samAltGoal, m.Spec.MaxAltitudeM);
                var horizToAim = System.Math.Max(Vec2.Distance(m.Pos, aimPos), 50.0);
                var pitchRad = System.Math.Clamp(System.Math.Atan2(samAltGoal - m.Z, horizToAim), -1.15, 1.15);
                var vHoriz = m.SpeedMps * System.Math.Cos(pitchRad);
                var vVert = m.SpeedMps * System.Math.Sin(pitchRad);
                m.Pos += Vec2.FromAngle(m.HeadingRad, vHoriz * dt);
                m.Z = System.Math.Max(5.0, m.Z + vVert * dt);
                m.VzMps = vVert;
                m.TraveledM += m.SpeedMps * dt;
            }
            else if (m.Spec.IsBallistic)
            {
                if (m.PhaseIndex == 0)
                {
                    var dz = targetAlt - m.Z;
                    var maxDz = System.Math.Min(1800.0, m.SpeedMps * 0.70) * dt;
                    var stepZ = System.Math.Abs(dz) <= maxDz ? dz : System.Math.Sign(dz) * maxDz;
                    var vVert = stepZ / dt;
                    var vHoriz = System.Math.Sqrt(System.Math.Max(0.0, m.SpeedMps * m.SpeedMps - vVert * vVert));
                    m.Pos += Vec2.FromAngle(m.HeadingRad, vHoriz * dt);
                    m.Z += stepZ;
                    m.VzMps = vVert;
                    m.TraveledM += m.SpeedMps * dt;
                }
                else
                {
                    var pitchRad = System.Math.Clamp(System.Math.Atan2(System.Math.Max(m.TargetZ, 10.0) - m.Z, System.Math.Max(distToTarget, 50.0)), -1.10, 0.25);
                    var vHoriz = m.SpeedMps * System.Math.Cos(pitchRad);
                    var vVert = m.SpeedMps * System.Math.Sin(pitchRad);
                    m.Pos += Vec2.FromAngle(m.HeadingRad, vHoriz * dt);
                    m.Z = System.Math.Max(5.0, m.Z + vVert * dt);
                    m.VzMps = vVert;
                    m.TraveledM += m.SpeedMps * dt;
                }
            }
            else
            {
                var step = m.SpeedMps * dt;
                var nextPos = m.Pos + Vec2.FromAngle(m.HeadingRad, step);
                if (m.Spec.IsSubsurfaceWeapon)
                {
                    if (TerrainMath.IsPointInIsland(world.Scenario.Islands, nextPos, 0.0, out _))
                    {
                        world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                        Deactivate(world, m, "terrain_impact");
                        continue;
                    }
                }
                else if (world.Scenario.Islands.Count > 0)
                {
                    var lookaheadPos = m.Pos + Vec2.FromAngle(m.HeadingRad, System.Math.Max(step, m.SpeedMps * 4.5));
                    var reqAlt = TerrainMath.RequiredFlightAltitudeOverIslands(
                        world.Scenario.Islands, m.Pos, lookaheadPos, 50.0, System.Math.Max(1500.0, m.SpeedMps * 2.0));
                    if (reqAlt > targetAlt)
                        targetAlt = reqAlt;
                }

                m.Pos = nextPos;
                m.TraveledM += step;

                var dz = targetAlt - m.Z;
                var maxDz = (m.Spec.IsSubsurfaceWeapon ? 8.0 : System.Math.Max(150.0, System.Math.Min(c.MaxMissileClimbMps, m.SpeedMps * 0.65))) * dt;
                m.Z += System.Math.Abs(dz) <= maxDz ? dz : System.Math.Sign(dz) * maxDz;
                m.VzMps = (m.Z - m.PrevZ) / dt;

                if (!m.Spec.IsSubsurfaceWeapon && world.Scenario.Islands.Count > 0
                    && TerrainMath.IsPointInIsland(world.Scenario.Islands, m.Pos, -200.0, out var hitIsl)
                    && hitIsl is not null && m.Z < hitIsl.ElevationM)
                {
                    var exemptAirbase = m.TargetUnitId > 0
                                        && world.GetUnit(m.TargetUnitId) is { IsAirbase: true } abTgt
                                        && Vec2.Distance(m.Pos, abTgt.Pos) <= 4000.0;
                    if (!exemptAirbase)
                    {
                        world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                        Deactivate(world, m, "terrain_impact");
                        continue;
                    }
                }
            }
        }

        // Pass 2: Payloads, SAM intercepts (true relative CPA), counter-air impacts, soft-kill, PD, offensive impacts
        // Order offensive munitions closest-to-target first so PD mounts prioritize the closest threat
        var offensiveOrder = world.Munitions
            .Where(m => m.IsActive && !m.IsInterceptor && !m.IsAntiAirUnitSam)
            .OrderBy(m => Vec2.Distance(m.Pos, m.TargetPos))
            .ToList();

        foreach (var m in world.Munitions)
        {
            if (!m.IsActive || (!m.IsInterceptor && !m.IsAntiAirUnitSam)) continue;

            if (m.IsInterceptor)
            {
                var threat = world.GetMunition(m.InterceptTargetMunitionId);
                if (threat is not null && threat.IsActive)
                {
                    var cpa3D = Kinematics.SegmentPointDistance3D(
                        m.PrevPos.X - threat.PrevPos.X,
                        m.PrevPos.Y - threat.PrevPos.Y,
                        m.PrevZ - threat.PrevZ,
                        m.Pos.X - threat.Pos.X,
                        m.Pos.Y - threat.Pos.Y,
                        m.Z - threat.Z);
                    var hitThresh = System.Math.Max(300.0, (m.SpeedMps + threat.SpeedMps) * dt * 0.16);
                    if (cpa3D <= hitThresh)
                    {
                        ResolveSamIntercept(world, m, threat);
                    }
                }
            }
            else if (m.IsAntiAirUnitSam)
            {
                var targetUnit = world.GetUnit(m.TargetUnitId);
                if (targetUnit is null || !targetUnit.IsAlive)
                {
                    if (targetUnit is null && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var gtr) && gtr.IsFalseGhost)
                    {
                        if (Vec2.Distance(m.Pos, gtr.EstimatedPos) < 1500.0)
                        {
                            world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                            Deactivate(world, m, "drfm_ghost_miss");
                        }
                        continue;
                    }
                    Deactivate(world, m, "target_lost");
                    continue;
                }
                var prevTgtPos = targetUnit.Pos - targetUnit.Velocity * dt;
                var cpa3D = Kinematics.SegmentPointDistance3D(
                    m.PrevPos.X - prevTgtPos.X,
                    m.PrevPos.Y - prevTgtPos.Y,
                    m.PrevZ - targetUnit.Z,
                    m.Pos.X - targetUnit.Pos.X,
                    m.Pos.Y - targetUnit.Pos.Y,
                    m.Z - targetUnit.Z);
                var hitRadius = System.Math.Max(c.AirHitRadiusM, 220.0);
                if (cpa3D <= hitRadius)
                {
                    ResolveAntiAirUnitSamIntercept(world, m, targetUnit);
                }
            }
        }

        foreach (var m in offensiveOrder)
        {
            if (!m.IsActive) continue;
            var distToTarget = Vec2.Distance(m.Pos, m.TargetPos);

            // ASROC payload release (drops torpedo into water near target track!)
            if (m.Spec.Type == WeaponType.Asroc && m.Spec.PayloadWeaponId is not null && distToTarget <= m.Spec.PayloadReleaseRangeM)
            {
                var torpSpec = world.Db.Weapons[m.Spec.PayloadWeaponId];
                var torpStart = torpSpec.Phases.Count > 0 ? torpSpec.Phases[0] : new WeaponPhaseSpec { SpeedMps = 23.0, AltitudeM = -50.0 };
                newSpawns.Add(new MunitionState
                {
                    Id = world.AllocateMunitionId(),
                    Spec = torpSpec,
                    Team = m.Team,
                    ShooterUnitId = m.ShooterUnitId,
                    ShooterCallsign = m.ShooterCallsign,
                    TargetUnitId = m.TargetUnitId,
                    TargetPos = m.TargetPos,
                    TargetZ = m.TargetZ,
                    Pos = m.Pos,
                    PrevPos = m.Pos,
                    Z = torpStart.AltitudeM,
                    HeadingRad = (m.TargetPos - m.Pos).AngleRad,
                    SpeedMps = torpStart.SpeedMps,
                    LaunchedAtS = world.TimeS
                });
                var asrocStats = world.GetOrCreateWeaponStats(m.Team, m.Spec);
                asrocStats.PayloadDropped++;
                world.LogEvent("asroc_drop", m.Team, $"{m.Spec.Id} dropped {torpSpec.Id} at {distToTarget / 1000.0:F1} km");
                Deactivate(world, m, "payload_released");
                continue;
            }

            // Offensive munitions: check target defense layers (Soft-Kill -> Point Defense -> Impact)
            var targetUnit = world.GetUnit(m.TargetUnitId);
            if (targetUnit is null || !targetUnit.IsAlive)
            {
                if (distToTarget < 1500.0)
                {
                    Deactivate(world, m, "target_gone");
                    world.GetOrCreateWeaponStats(m.Team, m.Spec).Missed++;
                }
                continue;
            }

            var relPrev = m.PrevPos - (targetUnit.Pos - targetUnit.Velocity * dt);
            var relCurr = m.Pos - targetUnit.Pos;
            var dToUnit = Vec2.SegmentPointDistance(relPrev, relCurr, Vec2.Zero);

            // Layer 3: Soft-kill EW × Seeker matrix (~12 km for missiles, ~8 km for torps)
            var softKillRange = m.Spec.IsSubsurfaceWeapon ? 8000.0 : 12000.0;
            if (!m.SoftKillAttempted && dToUnit <= softKillRange && m.DetectedByEnemy)
            {
                m.SoftKillAttempted = true;
                ResolveSoftKill(world, m, targetUnit);
            }

            // Layer 4: Point Defense (CIWS / Guided 76mm / Laser HEL / HPM)
            if (!m.Spec.IsSubsurfaceWeapon && m.IsActive && m.DetectedByEnemy)
            {
                ResolvePointDefense(world, m, targetUnit, dToUnit, dt);
                if (!m.IsActive) continue;
            }

            // Impact check
            var hitRadius = targetUnit.Spec.Domain switch
            {
                Domain.Air => c.AirHitRadiusM,
                Domain.Subsurface => c.SubHitRadiusM,
                _ => c.ShipHitRadiusM
            };

            if (dToUnit <= hitRadius)
            {
                ResolveImpact(world, m, targetUnit);
            }
        }

        if (newSpawns.Count > 0)
            world.Munitions.AddRange(newSpawns);

        // Apply ongoing fire/flooding & damage control
        ApplyDamageControlAndCheckMissionKill(world, dt);
    }

    private static void ResolveSamIntercept(BattleWorld world, MunitionState sam, MunitionState threat)
    {
        var c = world.Db.Constants;
        var speedMach = Atmosphere.TrueMach(threat.SpeedMps, threat.Z);
        var fSpeed = speedMach >= 5.0 ? 0.50 : (speedMach >= 2.5 ? 0.72 : 1.0);

        // Weave / jink maneuver bonus against SAM
        var weaveBonus = threat.Spec.TerminalManeuver is "sea_skim_weave" or "high_g_jink" ? 0.85 : 1.0;
        var fEvasion = System.Math.Max(0.42, (1.0 - 0.08 * threat.Spec.EvasionRating) * weaveBonus);

        // Dedicated exo/upper-tier KKV (SM-3 Blk IIA) and high-G HTK ACM interceptors (PAC-3 MSE / HHQ-9C)
        if (sam.Spec.CanInterceptBallistic && sam.Spec.MinAltitudeM >= 20000.0 && threat.Spec.IsBallistic)
        {
            fSpeed = System.Math.Max(fSpeed, 0.85);
        }
        else if (sam.Spec.CanInterceptHypersonic && sam.Spec.MinAltitudeM >= 20000.0 && threat.Spec.IsHypersonic)
        {
            fSpeed = System.Math.Max(fSpeed, 0.62);
        }
        else if (sam.Spec.CanInterceptHypersonic && sam.Spec.MaxGLoad >= 45.0 && (threat.Spec.IsBallistic || threat.Spec.IsHypersonic))
        {
            fSpeed = System.Math.Max(fSpeed, 0.72);
            fEvasion = System.Math.Max(fEvasion, 0.70);
        }
        var fSeaSkim = threat.Z <= 30.0 && !sam.Spec.SeaSkimCapable ? 0.62 : (threat.Z <= 30.0 ? 0.84 : 1.0);

        // Stealth seeker lock degradation on ultra-low RCS missiles
        var fStealth = threat.Spec.RcsM2 <= c.StealthLockRcsThresholdM2 ? c.StealthLockPkMult : 1.0;

        // Outer-range kinematic energy falloff (> 70% max range)
        var rangeFrac = System.Math.Clamp(sam.TraveledM / System.Math.Max(sam.Spec.MaxRangeM, 1000.0), 0.0, 1.0);
        var fRange = rangeFrac <= 0.70
            ? 1.0
            : System.Math.Max(c.OuterRangePkFloor, 1.0 - ((rangeFrac - 0.70) / 0.30) * (1.0 - c.OuterRangePkFloor));
        if (sam.Spec.AgileEnvelopeRangeM is { } agileR && sam.TraveledM > agileR)
        {
            var over = System.Math.Clamp((sam.TraveledM - agileR) / System.Math.Max(sam.Spec.MaxRangeM - agileR, 1.0), 0.0, 1.0);
            var lowManeuverThreat = threat.Spec.EvasionRating <= 1 && threat.Spec.TerminalManeuver == "none"
                                    && !threat.Spec.IsHypersonic && !threat.Spec.IsBallistic;
            fRange *= lowManeuverThreat
                ? System.Math.Max(0.40, 1.0 - 0.60 * over)
                : System.Math.Max(0.05, System.Math.Pow(1.0 - over, 2.5));
        }

        // Crossing-aspect penalty (Area Air Defense lateral shots are harder than head-on)
        var shooter = world.GetUnit(sam.ShooterUnitId);
        var fAspect = 1.0;
        if (shooter is not null)
        {
            var relAngle = System.Math.Abs(Kinematics.NormalizeAngle(threat.HeadingRad - (shooter.Pos - threat.Pos).AngleRad));
            var crossingFactor = System.Math.Sin(relAngle); // 0 = head-on, 1 = 90° lateral
            fAspect = 1.0 - c.CrossingAspectPkPenalty * crossingFactor;
        }

        // Saturation penalty (count only airborne offensive threats within shooter's tracking radius)
        var fSaturation = 1.0;
        if (shooter is not null)
        {
            var enemyTeam = shooter.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var trackRadius = System.Math.Max(shooter.MaxRadarRangeM, 150000.0);
            var activeInbound = world.Munitions.Count(x =>
                x.IsActive && !x.IsInterceptor && !x.IsAntiAirUnitSam && !x.Spec.IsSubsurfaceWeapon
                && x.Team == enemyTeam && x.DetectedByEnemy
                && Vec2.Distance(shooter.Pos, x.Pos) <= trackRadius);
            var ratio = activeInbound / System.Math.Max((double)shooter.MaxFireControlChannels, 1.0);
            if (ratio > 0.5)
                fSaturation = System.Math.Max(0.55, 1.0 - c.SaturationPkPenaltyPerRatio * (ratio - 0.5));
        }

        // EW jammer penalty against SAM guidance (mitigated by ECCM / negated by HOJ)
        var fJamSam = 1.0;
        if (shooter is not null)
        {
            var jam = SensorSystem.ComputeJamOnObserver(world, shooter, threat.Team);
            if (jam > 0.0)
            {
                var eccmScale = 1.0 - 0.45 * sam.Spec.EccmResistance;
                fJamSam = System.Math.Max(1.0 - c.MaxJamSamPkPenalty, 1.0 - 0.08 * System.Math.Sqrt(jam) * eccmScale);
            }
        }

        // Per-battle epistemic Pk uncertainty shift
        var basePk = System.Math.Clamp(sam.Spec.BasePk + world.GetBattlePkShift(sam.Spec.Id), 0.10, 0.96);
        var pk = System.Math.Clamp(basePk * fSpeed * fRange * fEvasion * fSeaSkim * fStealth * fAspect * fSaturation * fJamSam, 0.03, 0.95);

        var hit = world.Rng.Chance(pk);
        var samStats = world.GetOrCreateWeaponStats(sam.Team, sam.Spec);
        if (hit)
        {
            samStats.Hits++;
            samStats.Kills++;
            var threatStats = world.GetOrCreateWeaponStats(threat.Team, threat.Spec);
            threatStats.SamIntercepted++;
            if (shooter is not null) shooter.InterceptsScored++;
            world.LogEvent("intercept", sam.Team, $"{sam.Spec.Id} intercepted {threat.Spec.Id} (Pk={pk:F2})");
            Deactivate(world, threat, "sam_intercepted");
        }
        else
        {
            samStats.Missed++;
        }

        Deactivate(world, sam, hit ? "intercept_hit" : "intercept_miss");
    }

    private static void ResolveAntiAirUnitSamIntercept(BattleWorld world, MunitionState sam, UnitState targetUnit)
    {
        var c = world.Db.Constants;
        var rangeFrac = System.Math.Clamp(sam.TraveledM / System.Math.Max(sam.Spec.MaxRangeM, 1000.0), 0.0, 1.0);
        var fRange = rangeFrac <= 0.70
            ? 1.0
            : System.Math.Max(c.OuterRangePkFloor, 1.0 - ((rangeFrac - 0.70) / 0.30) * (1.0 - c.OuterRangePkFloor));
        if (sam.Spec.AgileEnvelopeRangeM is { } agileRAir && sam.TraveledM > agileRAir)
        {
            var over = System.Math.Clamp((sam.TraveledM - agileRAir) / System.Math.Max(sam.Spec.MaxRangeM - agileRAir, 1.0), 0.0, 1.0);
            var lowManeuverAir = targetUnit.Spec.IsAew || targetUnit.Spec.IsBomber || targetUnit.Spec.IsMpa
                                 || targetUnit.Spec.IsIsr || targetUnit.Spec.IsHeli || targetUnit.Spec.TurnRateRadS <= 0.12;
            fRange *= lowManeuverAir
                ? System.Math.Max(0.40, 1.0 - 0.60 * over)
                : System.Math.Max(0.05, System.Math.Pow(1.0 - over, 2.5));
        }

        var fStealth = targetUnit.Spec.RcsM2 <= c.StealthLockRcsThresholdM2 ? c.StealthLockPkMult : 1.0;
        var fEvade = targetUnit.EvadeSamUntilS > world.TimeS ? 0.78 : 1.0;

        var shooter = world.GetUnit(sam.ShooterUnitId);
        var fAspect = 1.0;
        var fSaturation = 1.0;
        var fJamSam = 1.0;
        if (shooter is not null)
        {
            var relAngle = System.Math.Abs(Kinematics.NormalizeAngle(targetUnit.HeadingRad - (shooter.Pos - targetUnit.Pos).AngleRad));
            var crossingFactor = System.Math.Sin(relAngle);
            fAspect = 1.0 - c.CrossingAspectPkPenalty * crossingFactor;

            var enemyTeam = shooter.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var trackRadius = System.Math.Max(shooter.MaxRadarRangeM, 150000.0);
            var activeInbound = world.Munitions.Count(x =>
                x.IsActive && !x.IsInterceptor && !x.IsAntiAirUnitSam && !x.Spec.IsSubsurfaceWeapon
                && x.Team == enemyTeam && x.DetectedByEnemy
                && Vec2.Distance(shooter.Pos, x.Pos) <= trackRadius);
            var ratio = activeInbound / System.Math.Max((double)shooter.MaxFireControlChannels, 1.0);
            if (ratio > 0.5)
                fSaturation = System.Math.Max(0.55, 1.0 - c.SaturationPkPenaltyPerRatio * (ratio - 0.5));

            var jam = SensorSystem.ComputeJamOnObserver(world, shooter, targetUnit.Team);
            if (jam > 0.0 && !sam.HomeOnJamLocked)
            {
                var eccmScale = 1.0 - 0.45 * sam.Spec.EccmResistance;
                fJamSam = System.Math.Max(1.0 - c.MaxJamSamPkPenalty, 1.0 - 0.08 * System.Math.Sqrt(jam) * eccmScale);
            }
        }

        // Aircraft self-protection EW (chaff/IR flares, active RF decoy, onboard jammer, HOJ!)
        var fAirSoftKill = 1.0;
        if (targetUnit.Spec.Domain == Domain.Air && !sam.SoftKillAttempted)
        {
            sam.SoftKillAttempted = true;
            var airEccmScale = 1.0 - 0.45 * sam.Spec.EccmResistance;
            if (targetUnit.DecoyCooldownS <= 0.0 && targetUnit.ChaffIrAmmo > 0 && sam.Spec.SeekerType is SeekerType.Arh or SeekerType.Sarh or SeekerType.DatalinkCec or SeekerType.Iir or SeekerType.Dual)
            {
                targetUnit.ChaffIrAmmo--;
                targetUnit.ChaffCloudUntilS = world.TimeS + 8.0;
                targetUnit.DecoyCooldownS = targetUnit.Spec.DecoysEw.CooldownS;
                fAirSoftKill *= 1.0 - 0.16 * airEccmScale;
                world.LogEvent("soft_kill", targetUnit.Team, $"{targetUnit.Callsign} popped chaff/flares vs {sam.Spec.Id}");
            }
            if (targetUnit.ActiveRfDecoyAmmo > 0 && sam.Spec.SeekerType is SeekerType.Arh or SeekerType.Sarh or SeekerType.DatalinkCec or SeekerType.Dual
                && !sam.HomeOnJamLocked && targetUnit.ActiveRfCloudUntilS <= world.TimeS)
            {
                targetUnit.ActiveRfDecoyAmmo--;
                targetUnit.ActiveRfCloudUntilS = world.TimeS + 10.0;
                fAirSoftKill *= 1.0 - 0.22 * airEccmScale;
                world.LogEvent("soft_kill", targetUnit.Team, $"{targetUnit.Callsign} deployed towed/active RF decoy vs {sam.Spec.Id}");
            }
            if (sam.HomeOnJamLocked)
                fAirSoftKill *= 1.08;
            else if (targetUnit.JammingActive && sam.Spec.SeekerType is SeekerType.Arh or SeekerType.Sarh or SeekerType.DatalinkCec)
                fAirSoftKill *= 1.0 - System.Math.Min(0.25, 0.08 * System.Math.Sqrt(targetUnit.Spec.DecoysEw.EwJamPower)) * airEccmScale;
        }

        var basePk = System.Math.Clamp(sam.Spec.BasePk + world.GetBattlePkShift(sam.Spec.Id), 0.10, 0.96);
        var pk = System.Math.Clamp(basePk * fRange * fAspect * fStealth * fSaturation * fJamSam * fEvade * fAirSoftKill, 0.05, 0.95);

        var st = world.GetOrCreateWeaponStats(sam.Team, sam.Spec);
        if (!world.Rng.Chance(pk))
        {
            st.Missed++;
            Deactivate(world, sam, "intercept_miss");
            return;
        }

        var explosiveDmg = sam.IsDud ? 0.0 : c.WarheadScale * c.TopsideDamageMult * System.Math.Pow(System.Math.Max(sam.Spec.WarheadKg, 1.0), 0.75);
        var keJoules = 0.5 * sam.Spec.ImpactMassKg * sam.SpeedMps * sam.SpeedMps;
        var totalDmg = explosiveDmg + c.KineticEnergyCoeff * keJoules;
        if (sam.IsDud)
        {
            st.Duds++;
            world.RecordIncident("warhead_dud", sam.Team, $"{sam.Spec.Id} warhead DUD on {targetUnit.Callsign} (kinetic only: {totalDmg:F0} dmg)");
        }

        targetUnit.HullHp = System.Math.Max(0.0, targetUnit.HullHp - totalDmg);
        targetUnit.LastHitTimeS = world.TimeS;
        targetUnit.LastAttackerUnitId = sam.ShooterUnitId;
        targetUnit.LastAttackerWeaponId = sam.Spec.Id;
        targetUnit.LastAttackerCallsign = sam.ShooterCallsign;
        targetUnit.SensorsHp = System.Math.Max(0.0, targetUnit.SensorsHp - totalDmg * 0.25);
        targetUnit.WeaponsHp = System.Math.Max(0.0, targetUnit.WeaponsHp - totalDmg * 0.20);
        targetUnit.PropulsionHp = System.Math.Max(0.0, targetUnit.PropulsionHp - totalDmg * 0.20);

        st.Hits++;
        st.TotalDamage += totalDmg;
        if (shooter is not null) shooter.DamageDealt += totalDmg;

        world.LogEvent("hit", sam.Team, $"{sam.Spec.Id} HIT {targetUnit.Callsign} (Pk={pk:F2}) for {totalDmg:F0} dmg (Hull {targetUnit.HullHp:F0}/{targetUnit.Spec.HullHp:F0})");

        if (targetUnit.HullHp <= 0.0 && !targetUnit.IsSunk)
        {
            targetUnit.IsSunk = true;
            targetUnit.NeutralizedAtS = System.Math.Min(targetUnit.NeutralizedAtS, world.TimeS);
            if (!world.Scenario.StrictFogOfWar && !targetUnit.HasBdaPendingOrConfirmed)
                targetUnit.MissionKillConfirmedAtS = world.TimeS + 25.0;
            targetUnit.KilledByWeaponId = sam.Spec.Id;
            targetUnit.KilledByCallsign = sam.ShooterCallsign;
            st.Kills++;
            if (shooter is not null)
            {
                shooter.Kills++;
                shooter.InterceptsScored++;
            }
            world.LogEvent("sunk", targetUnit.Team, $"{targetUnit.Callsign} SUNK by {sam.ShooterCallsign} ({sam.Spec.Id})!");
        }
        world.RefreshCombatPhaseCaches();

        Deactivate(world, sam, "hit");
    }

    private static void ResolveSoftKill(BattleWorld world, MunitionState m, UnitState tgt)
    {
        var mult = 1.0;
        var seeker = m.Spec.SeekerType;

        if (seeker == SeekerType.Supercavitating)
        {
            // VA-111 ignores acoustic decoys completely!
            m.SoftKillPkMult = 1.0;
            return;
        }

        if (seeker == SeekerType.Acoustic)
        {
            if (tgt.AcousticDecoyBuffUntilS > world.TimeS)
            {
                mult *= 0.50;
            }
            else if (tgt.AcousticDecoyAmmo > 0 && tgt.DecoyCooldownS <= 0)
            {
                tgt.AcousticDecoyAmmo--;
                tgt.DecoyCooldownS = tgt.Spec.DecoysEw.CooldownS;
                tgt.AcousticDecoyBuffUntilS = world.TimeS + 30.0;
                mult *= 0.50;
                world.LogEvent("soft_kill", tgt.Team, $"{tgt.Callsign} launched acoustic decoy vs {m.Spec.Id}");
            }
        }
        else
        {
            var chaffActive = tgt.ChaffCloudUntilS > world.TimeS;
            var activeRfActive = tgt.ActiveRfCloudUntilS > world.TimeS;
            var deployedNewCloud = false;

            // High-altitude ballistic/hypersonic warheads diving at Mach 5+ separate rapidly from ship-level chaff/IR clouds
            var decoyEff = (m.Spec.IsHypersonic || m.Spec.IsBallistic) ? 0.35 : 1.0;
            var rfEccmScale = 1.0 - 0.45 * m.Spec.EccmResistance;
            if (chaffActive)
            {
                var raw = seeker switch
                {
                    SeekerType.Arh => 0.80,
                    SeekerType.Sarh => 0.78,
                    SeekerType.Iir => 0.82,
                    SeekerType.Dual => 0.85,
                    _ => 1.0
                };
                var scale = seeker == SeekerType.Iir ? decoyEff : decoyEff * rfEccmScale;
                mult *= 1.0 - (1.0 - raw) * scale;
            }
            else if (tgt.DecoyCooldownS <= 0 && tgt.ChaffIrAmmo > 0)
            {
                tgt.ChaffIrAmmo--;
                tgt.ChaffCloudUntilS = world.TimeS + 12.0;
                deployedNewCloud = true;
                var raw = seeker switch
                {
                    SeekerType.Arh => 0.80,
                    SeekerType.Sarh => 0.78,
                    SeekerType.Iir => 0.82,
                    SeekerType.Dual => 0.85,
                    _ => 1.0
                };
                var scale = seeker == SeekerType.Iir ? decoyEff : decoyEff * rfEccmScale;
                mult *= 1.0 - (1.0 - raw) * scale;
            }

            if (seeker is SeekerType.Arh or SeekerType.Sarh or SeekerType.Dual or SeekerType.Arm)
            {
                if (activeRfActive)
                {
                    var raw = seeker switch
                    {
                        SeekerType.Arh => 0.55,
                        SeekerType.Sarh => 0.58,
                        SeekerType.Dual => 0.82,
                        SeekerType.Arm => 0.90,
                        _ => 1.0
                    };
                    mult *= 1.0 - (1.0 - raw) * decoyEff * rfEccmScale;
                }
                else if (tgt.DecoyCooldownS <= 0 && tgt.ActiveRfDecoyAmmo > 0)
                {
                    tgt.ActiveRfDecoyAmmo--;
                    tgt.ActiveRfCloudUntilS = world.TimeS + 12.0;
                    deployedNewCloud = true;
                    var raw = seeker switch
                    {
                        SeekerType.Arh => 0.55,
                        SeekerType.Sarh => 0.58,
                        SeekerType.Dual => 0.82,
                        SeekerType.Arm => 0.90,
                        _ => 1.0
                    };
                    mult *= 1.0 - (1.0 - raw) * decoyEff * rfEccmScale;
                    world.LogEvent("soft_kill", tgt.Team, $"{tgt.Callsign} deployed active RF decoy vs {m.Spec.Id}");
                }
            }

            if (deployedNewCloud)
            {
                tgt.DecoyCooldownS = tgt.Spec.DecoysEw.CooldownS;
                tgt.ActiveDecoyBuffUntilS = System.Math.Max(tgt.ChaffCloudUntilS, tgt.ActiveRfCloudUntilS);
            }

            if (tgt.JammingActive && tgt.Spec.DecoysEw.EwJamPower > 0 && tgt.IsOperational && tgt.SensorHealthRatio > 0.05)
            {
                var jamScale = tgt.SensorHealthRatio;
                var rawJam = seeker switch
                {
                    SeekerType.Arh => 1.0 - 0.40 * jamScale * rfEccmScale,
                    SeekerType.Sarh => 1.0 - 0.35 * jamScale * rfEccmScale,
                    SeekerType.Iir => 1.00, // RF jamming 100% ineffective vs IIR!
                    SeekerType.Dual => 1.0 - 0.15 * jamScale * rfEccmScale,
                    SeekerType.Arm => 1.0 + 0.15 * jamScale, // Home-on-Jam penalty!
                    _ => 1.0
                };
                if (m.HomeOnJamLocked)
                    rawJam = 1.08;
                else if (tgt.Spec.DecoysEw.EwJamPower > 0.9 && seeker is SeekerType.Arh or SeekerType.Dual
                    && m.Spec.BasePk >= 0.84 && !m.Spec.IsHypersonic && world.Rng.Chance(0.15))
                {
                    rawJam = 1.05;
                }
                mult *= rawJam >= 1.0 ? rawJam : 1.0 - (1.0 - rawJam) * decoyEff;
            }

            // ARM counter: smart ship shuts BOTH radar and jammer off (INS fallback; MMW backup preserves terminal lock!)
            if (seeker == SeekerType.Arm && (tgt.RadarActive || tgt.JammingActive))
            {
                tgt.RadarActive = false;
                tgt.JammingActive = false;
                world.RefreshCombatPhaseCaches();
                tgt.EmconOffUntilS = world.TimeS + 20.0;
                tgt.JammingOffUntilS = world.TimeS + 20.0;
                m.JammedInsFallback = !m.Spec.HasMmwTerminalBackup;
                mult *= m.Spec.HasMmwTerminalBackup ? 0.72 : 0.35;
                world.LogEvent("soft_kill", tgt.Team, $"{tgt.Callsign} went full EMCON (radar+EW off) vs ARM {m.Spec.Id}" + (m.Spec.HasMmwTerminalBackup ? " (MMW backup active)" : " (INS fallback)"));
            }
        }

        m.SoftKillPkMult = System.Math.Clamp(mult, 0.25, 1.25);
    }

    private static void ResolvePointDefense(BattleWorld world, MunitionState m, UnitState tgt, double dist, double dt)
    {
        if (tgt.WeaponsHealthRatio <= 0.1) return;

        var c = world.Db.Constants;
        var inc = world.Db.Incidents;
        var wLaser = world.EffectiveWeatherAt(tgt.Pos) switch
        {
            WeatherType.Overcast => c.LaserWeatherOvercast,
            WeatherType.Storm => c.LaserWeatherStorm,
            _ => c.LaserWeatherClear
        };

        foreach (var mount in tgt.Mounts)
        {
            foreach (var (wid, count) in mount.Ammo)
            {
                var w = world.Db.Weapons[wid];
                if (!w.IsPointDefense) continue;
                if (dist > w.MaxRangeM) continue;
                if (m.Spec.IsHypersonic && !w.CanInterceptHypersonic) continue;
                if (m.Spec.IsBallistic && !(w.Type == WeaponType.Railgun && w.CanInterceptBallistic)) continue;

                // Point defense firing arcs / superstructure blind zones
                var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(tgt.HeadingRad, tgt.Pos, m.Pos)) * 180.0 / System.Math.PI;
                if (w.Type == WeaponType.LaserHel && relDeg > 140.0) continue;
                if (w.Type == WeaponType.Ciws)
                {
                    var ciwsMountCount = tgt.Mounts.Count(mt => mt.MountClass == "ciws_gun");
                    if (ciwsMountCount == 1)
                    {
                        var blindBow = (mount.MountId.Sum(ch => ch) & 1) == 1;
                        if (blindBow && relDeg < 15.0) continue;
                        if (!blindBow && relDeg > 165.0) continue;
                    }
                }

                // Single-target-at-a-time mount tracking + slew time
                if (mount.EngagedMunitionId >= 0)
                {
                    var cur = world.GetMunition(mount.EngagedMunitionId);
                    if (cur is null || !cur.IsActive || Vec2.Distance(cur.Pos, tgt.Pos) > w.MaxRangeM)
                    {
                        mount.EngagedMunitionId = -1;
                        mount.SlewReadyAtS = world.TimeS + 1.0;
                    }
                }
                if (world.TimeS < mount.SlewReadyAtS) continue;
                if (mount.EngagedMunitionId < 0)
                    mount.EngagedMunitionId = m.Id;
                if (mount.EngagedMunitionId != m.Id) continue;

                if (w.IsEnergyWeapon)
                {
                    if (world.TimeS < tgt.LaserOverheatUntilS) continue;
                    // Laser HEL continuous dwell time scaled by distance^2 (min floor 0.50), weather, and missile thermal hardening/speed
                    var refD = System.Math.Max(w.DwellRefRangeM, 1000.0);
                    var dFactor = System.Math.Max(0.50, System.Math.Pow(System.Math.Max(dist, 500.0) / refD, 2.0));
                    var mMach = Atmosphere.TrueMach(m.SpeedMps, m.Z);
                    var thermalHardening = 1.0 + 0.85 * System.Math.Max(0.0, mMach - 1.0);
                    var effDwell = (w.DwellTimeS * dFactor * thermalHardening) / System.Math.Max(wLaser, 0.1);
                    m.LaserDwellAccumS += dt;
                    tgt.LaserAccumHeatS += dt;
                    if (inc.Enabled && tgt.LaserAccumHeatS >= inc.LaserOverheatDwellThresholdS)
                    {
                        tgt.LaserOverheatUntilS = world.TimeS + inc.LaserOverheatCooldownS;
                        tgt.LaserAccumHeatS = 0.0;
                        world.RecordIncident("laser_overheat", tgt.Team, $"{tgt.Callsign} {w.Id} overheated (cooling {inc.LaserOverheatCooldownS:F0}s)");
                        continue;
                    }
                    if (m.LaserDwellAccumS >= effDwell)
                    {
                        var st = world.GetOrCreateWeaponStats(tgt.Team, w);
                        st.Hits++;
                        st.Kills++;
                        tgt.InterceptsScored++;
                        world.GetOrCreateWeaponStats(m.Team, m.Spec).PointDefKilled++;
                        world.LogEvent("pd_kill", tgt.Team, $"{tgt.Callsign} {w.Id} burned down {m.Spec.Id} (dwell={effDwell:F1}s)");
                        mount.EngagedMunitionId = -1;
                        mount.SlewReadyAtS = world.TimeS + 2.0; // Capacitor recharge + re-acquisition
                        Deactivate(world, m, "laser_killed");
                        return;
                    }
                }
                else
                {
                    if (count <= 0) continue;
                    var burstInterval = System.Math.Max(w.BurstIntervalS, 0.5);
                    if (world.TimeS - mount.LastBurstTimeS < burstInterval) continue;
                    if (!mount.TryConsume(wid, false)) continue;

                    mount.LastBurstTimeS = world.TimeS;
                    m.LastPointDefenseCheckS = world.TimeS;
                    tgt.AmmoCostBurned += w.AmmoCost;

                    var speedPenalty = w.Type == WeaponType.Railgun
                        ? (m.SpeedMps > 1500.0 ? 0.80 : 1.0)
                        : (m.SpeedMps > 700.0 ? 0.55 : 1.0);
                    var weavePenalty = m.Spec.TerminalManeuver is "sea_skim_weave" or "high_g_jink" ? 0.85 : 1.0;
                    var evasionPenalty = System.Math.Max(0.60, 1.0 - 0.06 * m.Spec.EvasionRating);
                    var rangeFrac = System.Math.Clamp(dist / System.Math.Max(w.MaxRangeM, 1.0), 0.0, 1.0);
                    var rangeFactor = 1.0 - 0.25 * rangeFrac;
                    var pk = System.Math.Clamp(w.BurstPk * speedPenalty * weavePenalty * evasionPenalty * rangeFactor, 0.04, 0.75);
                    var st = world.GetOrCreateWeaponStats(tgt.Team, w);
                    st.Fired++;
                    st.AmmoCostBurned += w.AmmoCost;
                    if (world.Rng.Chance(pk))
                    {
                        st.Hits++;
                        st.Kills++;
                        tgt.InterceptsScored++;
                        world.GetOrCreateWeaponStats(m.Team, m.Spec).PointDefKilled++;
                        world.LogEvent("pd_kill", tgt.Team, $"{tgt.Callsign} {w.Id} destroyed {m.Spec.Id} at {dist / 1000.0:F1} km");
                        mount.EngagedMunitionId = -1;
                        mount.SlewReadyAtS = world.TimeS + 1.0;
                        Deactivate(world, m, w.Type == WeaponType.Railgun ? "railgun_killed" : "ciws_killed");
                        return;
                    }
                }
            }
        }
    }

    private static void ResolveImpact(BattleWorld world, MunitionState m, UnitState tgt)
    {
        var c = world.Db.Constants;
        var inc = world.Db.Incidents;
        var st = world.GetOrCreateWeaponStats(m.Team, m.Spec);
        var basePk = System.Math.Clamp(m.Spec.BasePk + world.GetBattlePkShift(m.Spec.Id), 0.10, 0.98);
        var subEvasionMult = 1.0;
        if (m.Spec.IsSubsurfaceWeapon && tgt.Spec.Domain == Domain.Subsurface && m.Spec.SeekerType != SeekerType.Supercavitating)
        {
            var speedRatio = tgt.SpeedMps / System.Math.Max(m.SpeedMps, 12.0);
            if (speedRatio > 0.32)
                subEvasionMult = System.Math.Clamp(1.0 - 0.55 * (speedRatio - 0.32), 0.78, 1.0);
        }
        var finalPk = System.Math.Clamp(basePk * m.SoftKillPkMult * subEvasionMult, 0.08, 0.98);

        if (!world.Rng.Chance(finalPk))
        {
            if (m.SoftKillPkMult < 0.95)
                st.SoftKilled++;
            else
                st.Missed++;
            Deactivate(world, m, m.SoftKillPkMult < 0.95 ? "soft_killed" : "missed");
            return;
        }

        // Effective damage = k_type * warhead^0.75 + k_ke * 0.5 * m * v^2
        var kType = m.Spec.WarheadType.ToLowerInvariant() switch
        {
            "heavy_torp" => c.HeavyTorpUnderKeelMult,
            "light_torp" => c.LightTorpDamageMult,
            "mine" => c.MineDamageMult,
            _ => c.TopsideDamageMult
        };

        var explosiveDmg = m.IsDud ? 0.0 : c.WarheadScale * kType * System.Math.Pow(System.Math.Max(m.Spec.WarheadKg, 1.0), 0.75);
        var keJoules = 0.5 * m.Spec.ImpactMassKg * m.SpeedMps * m.SpeedMps;
        var kineticDmg = c.KineticEnergyCoeff * keJoules;
        var totalDmg = explosiveDmg + kineticDmg;

        if (m.IsDud)
        {
            st.Duds++;
            world.RecordIncident("warhead_dud", m.Team, $"{m.Spec.Id} warhead DUD on {tgt.Callsign} (kinetic only: {totalDmg:F0} dmg)");
        }

        // Incident: Secondary magazine/fuel explosion on damaged ships
        if (inc.Enabled && !m.IsDud && tgt.Spec.Domain == Domain.Surface
            && tgt.HullHp / System.Math.Max(tgt.Spec.HullHp, 1.0) <= inc.SecondaryExplosionHullThresholdPct
            && world.Rng.Chance(inc.SecondaryExplosionBaseProb))
        {
            var bonus = totalDmg * inc.SecondaryExplosionDmgMult;
            totalDmg += bonus;
            world.RecordIncident("secondary_explosion", tgt.Team, $"{tgt.Callsign} suffered SECONDARY EXPLOSION (+{bonus:F0} dmg!)");
        }

        tgt.HullHp = tgt.IsAirbase
            ? System.Math.Max(1.0, tgt.HullHp - totalDmg)
            : System.Math.Max(0.0, tgt.HullHp - totalDmg);
        tgt.LastHitTimeS = world.TimeS;
        tgt.LastAttackerUnitId = m.ShooterUnitId;
        tgt.LastAttackerWeaponId = m.Spec.Id;
        tgt.LastAttackerCallsign = m.ShooterCallsign;
        tgt.OngoingDps += totalDmg * c.OngoingFireRatio;

        // Incident: Propulsion casualty & CIC critical hit
        if (inc.Enabled && tgt.Spec.Domain == Domain.Surface && totalDmg > 60.0)
        {
            if (world.Rng.Chance(inc.PropulsionCasualtyProbOnHit))
            {
                tgt.PropulsionCasualtyUntilS = world.TimeS + inc.PropulsionCasualtyDurationS;
                world.RecordIncident("propulsion_casualty", tgt.Team, $"{tgt.Callsign} propulsion casualty (-40% speed for {inc.PropulsionCasualtyDurationS:F0}s)");
            }
            if (world.Rng.Chance(inc.CicCriticalHitProb))
            {
                tgt.CicDisruptedUntilS = world.TimeS + inc.CicDisruptDurationS;
                world.RecordIncident("cic_critical_hit", tgt.Team, $"{tgt.Callsign} CIC disrupted (2x SAM delay, CEC degraded for {inc.CicDisruptDurationS:F0}s)");
            }
        }

        // Subsystem split (ARM biases 75% to sensors!)
        if (m.Spec.SeekerType == SeekerType.Arm)
        {
            tgt.SensorsHp = System.Math.Max(0.0, tgt.SensorsHp - totalDmg * 0.75);
            tgt.WeaponsHp = System.Math.Max(0.0, tgt.WeaponsHp - totalDmg * 0.15);
        }
        else if (m.Spec.IsSubsurfaceWeapon)
        {
            tgt.PropulsionHp = System.Math.Max(0.0, tgt.PropulsionHp - totalDmg * 0.45);
            tgt.WeaponsHp = System.Math.Max(0.0, tgt.WeaponsHp - totalDmg * 0.20);
        }
        else
        {
            tgt.SensorsHp = System.Math.Max(0.0, tgt.SensorsHp - totalDmg * 0.20);
            tgt.WeaponsHp = System.Math.Max(0.0, tgt.WeaponsHp - totalDmg * 0.25);
            tgt.PropulsionHp = System.Math.Max(0.0, tgt.PropulsionHp - totalDmg * 0.15);
            if (tgt.IsAirbase)
            {
                var prevDeckHp = tgt.FlightDeckHp;
                tgt.FlightDeckHp = System.Math.Max(0.0, tgt.FlightDeckHp - totalDmg * 0.45);
                if (totalDmg >= 80.0 && tgt.AviationOrdnanceStock.Count > 0)
                {
                    foreach (var wid in tgt.AviationOrdnanceStock.Keys.ToList())
                    {
                        var before = tgt.AviationOrdnanceStock[wid];
                        var after = (int)System.Math.Floor(before * 0.88);
                        tgt.AviationOrdnanceStock[wid] = after;
                        if (before > after)
                            tgt.AviationOrdnanceCookedOff[wid] = tgt.AviationOrdnanceCookedOff.GetValueOrDefault(wid) + (before - after);
                    }
                }
                if (prevDeckHp > 0.0 && tgt.FlightDeckHp <= 0.0)
                {
                    tgt.IsMissionKilled = true;
                    tgt.NeutralizedAtS = System.Math.Min(tgt.NeutralizedAtS, world.TimeS);
                    tgt.RunwayRepairCompleteAtS = world.TimeS + tgt.AirbaseRepairTimeS;
                    world.LogEvent("runway_cratered", tgt.Team, $"{tgt.Callsign} runway CRATERED by {m.ShooterCallsign} ({m.Spec.Id}) — flights halted for {tgt.AirbaseRepairTimeS / 3600.0:F1}h!");
                    foreach (var parked in world.Units)
                    {
                        if (!parked.IsAlive || parked.Team != tgt.Team || parked.Spec.Domain != Domain.Air) continue;
                        if (parked.AirState == AirMissionState.Rearming && parked.HomeAirbaseUnitId == tgt.Id && world.Rng.Chance(0.20))
                        {
                            parked.IsSunk = true;
                            parked.NeutralizedAtS = System.Math.Min(parked.NeutralizedAtS, world.TimeS);
                            parked.KilledByWeaponId = m.Spec.Id;
                            parked.KilledByCallsign = m.ShooterCallsign;
                            world.LogEvent("tarmac_destroyed", tgt.Team, $"{parked.Callsign} destroyed on tarmac at {tgt.Callsign}!");
                        }
                    }
                }
                else if (prevDeckHp <= 0.0 && tgt.FlightDeckHp <= 0.0)
                {
                    tgt.RunwayRepairCompleteAtS = System.Math.Min(
                        world.TimeS + tgt.AirbaseRepairTimeS,
                        System.Math.Max(tgt.RunwayRepairCompleteAtS, world.TimeS + tgt.AirbaseRepairTimeS * 0.50));
                }
            }
            else if (tgt.Spec.HangarSpec is not null)
            {
                var prevDeckHp = tgt.FlightDeckHp;
                tgt.FlightDeckHp = System.Math.Max(0.0, tgt.FlightDeckHp - totalDmg * 0.30);
                if (prevDeckHp > 0.0 && tgt.FlightDeckHp <= 0.0)
                {
                    var deckText = tgt.Spec.HangarSpec.DeckType switch
                    {
                        DeckType.Emals => "EMALS catapult launches halted",
                        DeckType.Catobar => "CATOBAR catapult launches halted",
                        DeckType.Stobar => "STOBAR ski-jump launches halted",
                        DeckType.Stovl => "STOVL ski-jump launches halted",
                        _ => "flight operations halted"
                    };
                    world.LogEvent("flight_deck_disabled", tgt.Team, $"{tgt.Callsign} flight deck disabled — {deckText}!");
                }
            }
        }

        st.Hits++;
        st.TotalDamage += totalDmg;

        var shooter = world.GetUnit(m.ShooterUnitId);
        if (shooter is not null) shooter.DamageDealt += totalDmg;

        world.LogEvent("hit", m.Team, $"{m.Spec.Id} HIT {tgt.Callsign} for {totalDmg:F0} dmg (Hull {tgt.HullHp:F0}/{tgt.Spec.HullHp:F0})");

        if (tgt.HullHp <= 0.0 && !tgt.IsSunk && !tgt.IsAirbase)
        {
            tgt.IsSunk = true;
            tgt.NeutralizedAtS = System.Math.Min(tgt.NeutralizedAtS, world.TimeS);
            if (!world.Scenario.StrictFogOfWar && !tgt.HasBdaPendingOrConfirmed)
                tgt.MissionKillConfirmedAtS = world.TimeS + 25.0;
            tgt.KilledByWeaponId = m.Spec.Id;
            tgt.KilledByCallsign = m.ShooterCallsign;
            st.Kills++;
            if (shooter is not null) shooter.Kills++;
            world.LogEvent("sunk", tgt.Team, $"{tgt.Callsign} SUNK by {m.ShooterCallsign} ({m.Spec.Id})!");
        }
        world.RefreshCombatPhaseCaches();

        Deactivate(world, m, "hit");
    }

    private static void ApplyDamageControlAndCheckMissionKill(BattleWorld world, double dt)
    {
        var c = world.Db.Constants;
        foreach (var u in world.Units)
        {
            if (!u.IsAlive) continue;

            if (u.OngoingDps > 0.0)
            {
                var net = System.Math.Max(0.0, u.OngoingDps - u.Spec.DamageControlRate);
                if (net > 0.0)
                {
                    u.HullHp = u.IsAirbase
                        ? System.Math.Max(1.0, u.HullHp - net * dt)
                        : System.Math.Max(0.0, u.HullHp - net * dt);
                    if (u.HullHp <= 0.0 && !u.IsSunk && !u.IsAirbase)
                    {
                        u.IsSunk = true;
                        u.NeutralizedAtS = System.Math.Min(u.NeutralizedAtS, world.TimeS);
                        if (!world.Scenario.StrictFogOfWar && !u.HasBdaPendingOrConfirmed)
                            u.MissionKillConfirmedAtS = world.TimeS + 25.0;
                        var attacker = world.GetUnit(u.LastAttackerUnitId);
                        if (attacker is not null)
                            attacker.Kills++;
                        if (!string.IsNullOrEmpty(u.LastAttackerWeaponId) && attacker is not null
                            && world.Db.Weapons.TryGetValue(u.LastAttackerWeaponId, out var wSpec))
                        {
                            world.GetOrCreateWeaponStats(attacker.Team, wSpec).Kills++;
                        }
                        u.KilledByWeaponId = string.IsNullOrEmpty(u.LastAttackerWeaponId)
                            ? "flooding_fire"
                            : $"{u.LastAttackerWeaponId} (flooding)";
                        u.KilledByCallsign = u.LastAttackerCallsign;
                        world.LogEvent("sunk", u.Team, $"{u.Callsign} SUNK by flooding/fire (attributed to {u.KilledByCallsign} {u.LastAttackerWeaponId})!");
                        continue;
                    }
                }
                u.OngoingDps = System.Math.Max(0.0, u.OngoingDps - u.Spec.DamageControlRate * 0.25 * dt);
            }

            if (!u.IsMissionKilled && !u.IsAirbase && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
            {
                var hullRatio = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0);
                var blinded = u.SensorsHp <= 0.0 && u.Spec.Domain == Domain.Surface;
                var disarmed = u.WeaponsHp <= 0.0;
                var criticalFlood = hullRatio < c.HullMissionKillPct && u.OngoingDps > u.Spec.DamageControlRate;

                if (blinded || disarmed || criticalFlood)
                {
                    u.IsMissionKilled = true;
                    u.RadarActive = false;
                    u.JammingActive = false;
                    u.ActiveSonarOn = false;
                    u.TowedSonarDeployed = false;
                    u.RadarWakeReadyAtS = -1.0;
                    u.NeutralizedAtS = System.Math.Min(u.NeutralizedAtS, world.TimeS);
                    if (!world.Scenario.StrictFogOfWar && !u.HasBdaPendingOrConfirmed)
                        u.MissionKillConfirmedAtS = world.TimeS + 25.0; // Non-strict BDA confirmation delay
                    var attacker = world.GetUnit(u.LastAttackerUnitId);
                    if (attacker is not null) attacker.MissionKillsInflicted++;
                    world.LogEvent("mission_kill", u.Team, $"{u.Callsign} MISSION KILLED (hull={hullRatio * 100:F0}%)");
                }
            }
        }
    }

    private static bool HasLiveIllumination(BattleWorld world, MunitionState m, Vec2 tgtPos, double tgtZ)
    {
        var enemyTeam = m.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
        var shooter = world.GetUnit(m.ShooterUnitId);
        if (shooter is not null && shooter.IsOperational && shooter.RadarActive && shooter.SensorHealthRatio > 0.1)
        {
            var shAlt = shooter.Spec.Domain == Domain.Air ? System.Math.Max(shooter.Z, 20.0) : System.Math.Max(shooter.Spec.DefaultAltitudeM, 15.0);
            var horizon = Kinematics.RadarHorizonMeters(shAlt, System.Math.Max(tgtZ, 5.0));
            var dist = Vec2.Distance(shooter.Pos, tgtPos);
            if (dist <= horizon && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, shooter.Pos, shAlt, tgtPos, System.Math.Max(tgtZ, 5.0)))
            {
                var jam = SensorSystem.ComputeJamOnObserver(world, shooter, enemyTeam);
                if (jam < 3.0 || dist <= 25000.0)
                    return true;
            }
        }

        // SARH CEC cooperative handoff (NOT available to CommandBeam)
        if (m.Spec.SeekerType == SeekerType.Sarh && shooter is not null && world.EffectiveCecTier(shooter) == 1)
        {
            foreach (var ally in world.Units)
            {
                if (!ally.IsOperational || ally.Team != m.Team || ally.Id == m.ShooterUnitId || ally.Spec.Domain != Domain.Surface) continue;
                if (!ally.RadarActive || ally.SensorHealthRatio <= 0.1 || ally.MaxFireControlChannels <= 0) continue;
                var allyAlt = System.Math.Max(ally.Spec.DefaultAltitudeM, 15.0);
                var horizon = Kinematics.RadarHorizonMeters(allyAlt, System.Math.Max(tgtZ, 5.0));
                var dist = Vec2.Distance(ally.Pos, tgtPos);
                if (dist <= horizon && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, ally.Pos, allyAlt, tgtPos, System.Math.Max(tgtZ, 5.0))
                    && (SensorSystem.ComputeJamOnObserver(world, ally, enemyTeam) < 3.0 || dist <= 25000.0))
                    return true;
            }
        }

        return false;
    }

    private static bool CanReceiveMidcourseDatalink(BattleWorld world, MunitionState m, MidcourseGuidance mg)
    {
        if (mg != MidcourseGuidance.Datalink) return false;

        var enemyTeam = m.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
        var shooter = world.GetUnit(m.ShooterUnitId);
        var dlJam = SensorSystem.ComputeCommsJamOnPoint(world, m.Pos, enemyTeam, m.Z);

        // O(1) fast-path when zero comms jamming is present and cached relays exist
        if (dlJam <= 0.0 && world.CachedUnjammedAirRelays?[(int)m.Team] is { } fastRelays)
        {
            if (fastRelays.Count > 0) return true;
            if (!world.IsCecBlackout(m.Team) && world.CachedSurfaceCec1Ships?[(int)m.Team]?.Count > 0) return true;
            if (shooter is not null && shooter.IsOperational)
            {
                var shAlt = shooter.Spec.Domain == Domain.Air ? System.Math.Max(shooter.Z, 20.0) : System.Math.Max(shooter.Spec.DefaultAltitudeM, 15.0);
                var directLos = System.Math.Max(60000.0, Kinematics.RadarHorizonMeters(shAlt, System.Math.Max(m.Z, 20.0)) * 1.15);
                return Vec2.Distance(shooter.Pos, m.Pos) <= directLos;
            }
            return false;
        }

        // Compute nearest operational friendly uplink transmitter for continuous burn-through J/S budget
        var txDist = double.MaxValue;
        var hasDirectShooterLos = false;
        if (shooter is not null && shooter.IsOperational)
        {
            var shAlt = shooter.Spec.Domain == Domain.Air ? System.Math.Max(shooter.Z, 20.0) : System.Math.Max(shooter.Spec.DefaultAltitudeM, 15.0);
            var directLos = System.Math.Max(60000.0, Kinematics.RadarHorizonMeters(shAlt, System.Math.Max(m.Z, 20.0)) * 1.15);
            var dSh = Vec2.Distance(shooter.Pos, m.Pos);
            if (dSh <= directLos)
            {
                hasDirectShooterLos = true;
                txDist = System.Math.Min(txDist, dSh);
            }
        }

        var hasAirRelay = false;
        if (world.CachedUnjammedAirRelays?[(int)m.Team] is { } cachedRelays)
        {
            foreach (var (relay, _, _) in cachedRelays)
            {
                hasAirRelay = true;
                txDist = System.Math.Min(txDist, Vec2.Distance(relay.Pos, m.Pos));
            }
            if (!world.IsCecBlackout(m.Team) && world.CachedSurfaceCec1Ships?[(int)m.Team] is { } cachedCec1)
            {
                foreach (var s in cachedCec1)
                {
                    txDist = System.Math.Min(txDist, Vec2.Distance(s.Pos, m.Pos));
                }
            }
        }
        else
        {
            foreach (var a in world.Units)
            {
                if (!a.IsOperational || a.Team != m.Team) continue;
                if (a.Spec.Domain == Domain.Air && a.AirState != AirMissionState.Rearming && a.Z >= 3000.0)
                {
                    if (SensorSystem.ComputeCommsJamOnPoint(world, a.Pos, enemyTeam, a.Z) < 1.8)
                    {
                        hasAirRelay = true;
                        txDist = System.Math.Min(txDist, Vec2.Distance(a.Pos, m.Pos));
                    }
                }
                else if (!world.IsCecBlackout(m.Team) && a.Spec.Domain == Domain.Surface && world.EffectiveCecTier(a) == 1 && a.RadarActive)
                {
                    txDist = System.Math.Min(txDist, Vec2.Distance(a.Pos, m.Pos));
                }
            }
        }

        var hasAnyLink = hasDirectShooterLos || hasAirRelay
                         || (!world.IsCecBlackout(m.Team) && txDist < double.MaxValue);
        if (!hasAnyLink)
            return false;

        // Continuous instantaneous J/S burn-through check (recovers cleanly when leaving jammer lobe or near friendly TX!)
        if (dlJam > 0.0)
        {
            var effTxDist = txDist < double.MaxValue ? txDist : 250000.0;
            var signalBoost = System.Math.Clamp(System.Math.Pow(70000.0 / System.Math.Max(effTxDist, 10000.0), 0.75), 0.75, 2.8);
            var altShield = (m.Spec.IsHypersonic || m.Spec.IsBallistic) && m.Z >= 15000.0 ? 1.45 : 1.0;
            var effThresh = m.Spec.DatalinkJamResistance * 2.35 * signalBoost * altShield;
            if (dlJam > effThresh)
            {
                if (!m.DatalinkJammed)
                {
                    m.DatalinkJammed = true;
                    world.LogEvent("ew_datalink_jam", enemyTeam, $"EW suppressed midcourse datalink on {m.Spec.Id} #{m.Id} (J={dlJam:F1} > T={effThresh:F1})");
                }
                return false;
            }
        }

        return true;
    }

    private static void ReleaseChannel(BattleWorld world, MunitionState m)
    {
        if (!m.UsesFireControlChannel || m.ChannelReleased) return;
        m.ChannelReleased = true;
        var shooter = world.GetUnit(m.ShooterUnitId);
        if (shooter is not null && shooter.ActiveFireControlChannelsUsed > 0)
            shooter.ActiveFireControlChannelsUsed--;
    }

    private static bool TryObserveSubMissileLaunch(BattleWorld world, TeamId enemyTeam, Vec2 launchPos, out double jitterM)
    {
        var minDetectDist = double.MaxValue;
        var islands = world.Scenario.Islands;
        var wxMult = world.EffectiveWeather() switch
        {
            WeatherType.Clear => 1.0,
            WeatherType.Overcast => 0.65,
            _ => 0.30
        };

        foreach (var e in world.Units)
        {
            if (!e.IsOperational || e.Team != enemyTeam || e.SensorHealthRatio <= 0.10) continue;
            if (e.Spec.Domain == Domain.Air && e.AirState == AirMissionState.Rearming) continue;
            var dist = Vec2.Distance(e.Pos, launchPos);
            var obsAlt = e.Spec.Domain == Domain.Air ? System.Math.Max(e.Z, 20.0) : System.Math.Max(e.Spec.DefaultAltitudeM, 15.0);

            if (e.RadarActive && e.MaxRadarRangeM > 0.0)
            {
                var maxR = System.Math.Min(e.MaxRadarRangeM, Kinematics.RadarHorizonMeters(obsAlt, 150.0));
                if (dist <= maxR && !TerrainMath.IsLineBlockedByIsland(islands, e.Pos, obsAlt, launchPos, 150.0))
                    minDetectDist = System.Math.Min(minDetectDist, dist);
            }

            if (e.Sensors.Any(s => s.Type == SensorType.EoIr) || e.Spec.Domain == Domain.Air)
            {
                var eoCap = (e.Spec.Domain == Domain.Air ? 90000.0 : 30000.0) * wxMult;
                var maxEo = System.Math.Min(eoCap, Kinematics.RadarHorizonMeters(obsAlt, 200.0));
                if (dist <= maxEo && !TerrainMath.IsLineBlockedByIsland(islands, e.Pos, obsAlt, launchPos, 200.0))
                    minDetectDist = System.Math.Min(minDetectDist, dist);
            }

            if (dist <= 35000.0 && e.Sensors.Any(s => s.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar)
                && !TerrainMath.IsLineBlockedByIsland(islands, e.Pos, 0.0, launchPos, 0.0, acousticOnly: true))
            {
                minDetectDist = System.Math.Min(minDetectDist, dist);
            }
        }

        foreach (var b in world.Sonobuoys)
        {
            if (b.Team != enemyTeam || world.TimeS >= b.ExpiresAtS) continue;
            var dist = Vec2.Distance(b.Pos, launchPos);
            if (dist <= b.MaxRangeM * 1.4 && !TerrainMath.IsLineBlockedByIsland(islands, b.Pos, 0.0, launchPos, 0.0, acousticOnly: true))
                minDetectDist = System.Math.Min(minDetectDist, dist);
        }

        if (minDetectDist < double.MaxValue)
        {
            jitterM = System.Math.Clamp(minDetectDist * 0.04, 2500.0, 12000.0);
            return true;
        }
        jitterM = 0.0;
        return false;
    }

    private static void Deactivate(BattleWorld world, MunitionState m, string reason)
    {
        if (!m.IsActive) return;
        m.IsActive = false;
        m.Resolution = reason;
        ReleaseChannel(world, m);
    }
}
