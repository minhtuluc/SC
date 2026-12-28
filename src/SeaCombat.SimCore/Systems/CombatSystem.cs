using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class CombatSystem
{
    public static void ExecuteQueuedOffensive(BattleWorld world, UnitState shooter, PendingLaunch pl)
    {
        var track = new TrackEntry
        {
            TargetUnitId = pl.TargetUnitId,
            EstimatedPos = pl.TargetPos,
            EstimatedZ = pl.TargetZ,
            LastUpdatedS = world.TimeS - pl.TrackAgeS
        };
        SpawnOffensiveMunition(world, shooter, pl.Weapon, track);
    }

    public static void ExecuteQueuedInterceptor(BattleWorld world, UnitState shooter, PendingLaunch pl, MunitionState threat)
    {
        SpawnInterceptorMunition(world, shooter, pl.Weapon, threat, pl.WastedVsCheapDrone);
    }

    public static void ExecuteQueuedAntiAirUnitSam(BattleWorld world, UnitState shooter, PendingLaunch pl)
    {
        var track = new TrackEntry
        {
            TargetUnitId = pl.TargetUnitId,
            EstimatedPos = pl.TargetPos,
            EstimatedVel = pl.TargetVel,
            EstimatedZ = pl.TargetZ,
            LastUpdatedS = world.TimeS - pl.TrackAgeS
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
        var usesChannel = w.SeekerType is SeekerType.DatalinkCec or SeekerType.Beam;
        if (usesChannel) shooter.ActiveFireControlChannelsUsed++;

        var initZ = System.Math.Max(shooter.Z, 20.0);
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
            SpeedMps = System.Math.Min(startPhase.SpeedMps, 80.0),
            PeakBoostSpeedMps = startPhase.SpeedMps,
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

        var initZ = w.IsSubsurfaceWeapon
            ? System.Math.Min(shooter.Z, -30.0)
            : (w.IsBallistic ? System.Math.Max(shooter.Z, 15.0) : startPhase.AltitudeM);
        var initSpeed = w.IsSubsurfaceWeapon
            ? startPhase.SpeedMps
            : ((w.IsBallistic || w.IsHypersonic || w.Type is WeaponType.Sam or WeaponType.Asroc)
                ? System.Math.Min(startPhase.SpeedMps, 80.0)
                : System.Math.Min(startPhase.SpeedMps, 120.0));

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
            IsDud = isDud
        };

        world.Munitions.Add(mun);
        shooter.ShotsFired++;
        shooter.AmmoCostBurned += w.AmmoCost;

        st.Fired++;
        st.AmmoCostBurned += w.AmmoCost;

        // Track overkill sanity KPI (only counts shots fired AFTER BDA confirms mission kill!)
        var realTgt = world.GetUnit(targetTrack.TargetUnitId);
        if (realTgt is not null && w.Type is WeaponType.Ashm or WeaponType.Torpedo or WeaponType.Asroc or WeaponType.OwaUav)
        {
            world.TotalSalvoShotsVsValidTarget++;
            if ((realTgt.IsSunk || realTgt.IsMissionKilled) && world.TimeS >= realTgt.MissionKillConfirmedAtS)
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
            var enemyCanSpot = world.Units.Any(e =>
                e.IsOperational && e.Team == enemyTeam
                && e.Spec.Domain is Domain.Air or Domain.Surface
                && Vec2.Distance(e.Pos, shooter.Pos) <= 200000.0);
            if (enemyCanSpot)
                world.RegisterSubFlamingDatum(enemyTeam, shooter.Pos, shooter.Id, 2500.0);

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
        var usesChannel = w.SeekerType is SeekerType.DatalinkCec or SeekerType.Beam;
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
            if (m.IsInterceptor)
            {
                var threat = world.GetMunition(m.InterceptTargetMunitionId);
                if (threat is null || !threat.IsActive)
                {
                    Deactivate(world, m, "target_lost");
                    continue;
                }
                m.TargetPos = threat.Pos;
                m.TargetZ = threat.Z;
                m.TargetVel = Vec2.FromAngle(threat.HeadingRad, threat.SpeedMps);
                targetVz = threat.VzMps;
            }
            else if (m.IsAntiAirUnitSam)
            {
                var realTgt = world.GetUnit(m.TargetUnitId);
                if (realTgt is null || !realTgt.IsAlive)
                {
                    Deactivate(world, m, "target_lost");
                    continue;
                }
                var dReal = Vec2.Distance(m.Pos, realTgt.Pos);
                var relBearingRad = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                var samFovRad = (m.SeekerLocked ? 70.0 : 55.0) * System.Math.PI / 180.0;
                if (dReal <= 25000.0 && !m.JammedInsFallback && (m.SeekerLocked || relBearingRad <= samFovRad))
                {
                    m.SeekerLocked = true;
                    m.TargetPos = realTgt.Pos;
                    m.TargetVel = realTgt.Velocity;
                    m.TargetZ = realTgt.Z;
                }
                else if (!m.SeekerLocked && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var tr) && tr.Level >= TrackLevel.Coarse)
                {
                    m.TargetPos = tr.EstimatedPos;
                    m.TargetVel = tr.EstimatedVel;
                    m.TargetZ = tr.EstimatedZ;
                }
            }
            else if (m.TargetUnitId >= 0)
            {
                var realTgt = world.GetUnit(m.TargetUnitId);
                // In-flight AShM terminal seeker retargeting if primary target is sunk or mission-killed
                if ((realTgt is null || !realTgt.IsOperational)
                    && m.Spec.Type == WeaponType.Ashm
                    && m.Spec.SeekerType is SeekerType.Arh or SeekerType.Iir or SeekerType.Dual
                    && Vec2.Distance(m.Pos, m.TargetPos) > 2000.0)
                {
                    var maxConeRad = 55.0 * System.Math.PI / 180.0;
                    var altTgt = world.Units
                        .Where(cand => cand.IsOperational && cand.Team != m.Team && cand.Spec.Domain == Domain.Surface
                                       && cand.Id != m.TargetUnitId
                                       && Vec2.Distance(m.Pos, cand.Pos) <= 35000.0
                                       && System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, cand.Pos)) <= maxConeRad)
                        .OrderBy(cand => Vec2.Distance(m.Pos, cand.Pos))
                        .FirstOrDefault();
                    if (altTgt is not null)
                    {
                        m.TargetUnitId = altTgt.Id;
                        m.TargetPos = altTgt.Pos;
                        m.TargetZ = altTgt.Z;
                        realTgt = altTgt;
                        world.LogEvent("retarget", m.Team, $"{m.Spec.Id} retargeted onto {altTgt.Callsign} ({Vec2.Distance(m.Pos, altTgt.Pos) / 1000.0:F1} km)");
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
                        var depth = world.Scenario.WaterDepthM;
                        var thermo = world.Scenario.ThermoclineDepthM;
                        var crossThermo = depth > System.Math.Abs(thermo) + 30.0 && (m.Z < thermo) != (realTgt.Z < thermo);
                        var effTorpSeeker = crossThermo ? baseTorpSeeker * 0.55 : baseTorpSeeker;
                        var relBearing = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                        var torpFovRad = (m.SeekerLocked ? 75.0 : 55.0) * System.Math.PI / 180.0;
                        if (dReal <= effTorpSeeker && !m.JammedInsFallback && (m.SeekerLocked || relBearing <= torpFovRad))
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

                        var irWeatherMult = world.EffectiveWeather() switch
                        {
                            WeatherType.Overcast => c.IrWeatherOvercast,
                            WeatherType.Storm => c.IrWeatherStorm,
                            _ => c.IrWeatherClear
                        };

                        var rcsFactor = System.Math.Clamp(System.Math.Pow(System.Math.Max(realTgt.Spec.RcsM2, 1.0) / 100.0, 0.20), 0.55, 1.25);
                        var arhRange = System.Math.Min(horizon, System.Math.Min(38000.0, 32000.0 * rcsFactor));
                        var iirRange = System.Math.Min(horizon, 28000.0 * irWeatherMult);
                        var effSeekerRange = m.Spec.SeekerType switch
                        {
                            SeekerType.Iir => iirRange,
                            SeekerType.Dual => System.Math.Max(arhRange, iirRange),
                            SeekerType.Ballistic => System.Math.Min(horizon, 30000.0),
                            _ => arhRange
                        };

                        var relBearing = System.Math.Abs(Kinematics.RelativeBearingRad(m.HeadingRad, m.Pos, realTgt.Pos));
                        var fovRad = (m.SeekerLocked ? 65.0 : (m.Spec.SeekerType == SeekerType.Iir ? 35.0 : 45.0)) * System.Math.PI / 180.0;
                        if (dReal <= effSeekerRange && !m.JammedInsFallback && relBearing <= fovRad)
                        {
                            m.SeekerLocked = true;
                            m.TargetPos = realTgt.Pos;
                            m.TargetZ = realTgt.Z;
                        }
                        else if (!m.SeekerLocked && world.Tracks[(int)m.Team].UnitTracks.TryGetValue(m.TargetUnitId, out var tr) && tr.Level >= TrackLevel.Coarse)
                        {
                            m.TargetPos = tr.EstimatedPos;
                            m.TargetZ = tr.EstimatedZ;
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
            var aimPos = m.TargetPos;
            var aimZ = m.TargetZ;
            if (isSam)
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
                var terminalDiveRange = System.Math.Min(15000.0, m.Spec.MaxRangeM * 0.30);
                var samAltGoal = distToTarget > terminalDiveRange
                    ? System.Math.Max(aimZ, targetAlt)
                    : aimZ;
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
                m.Pos += Vec2.FromAngle(m.HeadingRad, step);
                m.TraveledM += step;

                var dz = targetAlt - m.Z;
                var maxDz = (m.Spec.IsSubsurfaceWeapon ? 8.0 : c.MaxMissileClimbMps) * dt;
                m.Z += System.Math.Abs(dz) <= maxDz ? dz : System.Math.Sign(dz) * maxDz;
                m.VzMps = (m.Z - m.PrevZ) / dt;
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
                    SpeedMps = torpStart.SpeedMps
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
        var fSeaSkim = threat.Z <= 30.0 && !sam.Spec.SeaSkimCapable ? 0.62 : (threat.Z <= 30.0 ? 0.84 : 1.0);

        // Stealth seeker lock degradation on ultra-low RCS missiles
        var fStealth = threat.Spec.RcsM2 <= c.StealthLockRcsThresholdM2 ? c.StealthLockPkMult : 1.0;

        // Outer-range kinematic energy falloff (> 70% max range)
        var rangeFrac = System.Math.Clamp(sam.TraveledM / System.Math.Max(sam.Spec.MaxRangeM, 1000.0), 0.0, 1.0);
        var fRange = rangeFrac <= 0.70
            ? 1.0
            : System.Math.Max(c.OuterRangePkFloor, 1.0 - ((rangeFrac - 0.70) / 0.30) * (1.0 - c.OuterRangePkFloor));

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

        // EW jammer penalty against SAM guidance
        var fJamSam = 1.0;
        if (shooter is not null)
        {
            var jam = SensorSystem.ComputeJamOnObserver(world, shooter, threat.Team);
            if (jam > 0.0)
                fJamSam = System.Math.Max(1.0 - c.MaxJamSamPkPenalty, 1.0 - 0.08 * System.Math.Sqrt(jam));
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
            if (jam > 0.0)
                fJamSam = System.Math.Max(1.0 - c.MaxJamSamPkPenalty, 1.0 - 0.08 * System.Math.Sqrt(jam));
        }

        var basePk = System.Math.Clamp(sam.Spec.BasePk + world.GetBattlePkShift(sam.Spec.Id), 0.10, 0.96);
        var pk = System.Math.Clamp(basePk * fRange * fAspect * fStealth * fSaturation * fJamSam * fEvade, 0.05, 0.95);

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
            if (!targetUnit.IsMissionKilled && targetUnit.MissionKillConfirmedAtS <= 0.0)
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
            if (chaffActive)
            {
                var raw = seeker switch
                {
                    SeekerType.Arh => 0.80,
                    SeekerType.Iir => 0.82,
                    SeekerType.Dual => 0.85,
                    _ => 1.0
                };
                mult *= 1.0 - (1.0 - raw) * decoyEff;
            }
            else if (tgt.DecoyCooldownS <= 0 && tgt.ChaffIrAmmo > 0)
            {
                tgt.ChaffIrAmmo--;
                tgt.ChaffCloudUntilS = world.TimeS + 12.0;
                deployedNewCloud = true;
                var raw = seeker switch
                {
                    SeekerType.Arh => 0.80,
                    SeekerType.Iir => 0.82,
                    SeekerType.Dual => 0.85,
                    _ => 1.0
                };
                mult *= 1.0 - (1.0 - raw) * decoyEff;
            }

            if (seeker is SeekerType.Arh or SeekerType.Dual or SeekerType.Arm)
            {
                if (activeRfActive)
                {
                    var raw = seeker switch
                    {
                        SeekerType.Arh => 0.55,
                        SeekerType.Dual => 0.82,
                        SeekerType.Arm => 0.90,
                        _ => 1.0
                    };
                    mult *= 1.0 - (1.0 - raw) * decoyEff;
                }
                else if (tgt.DecoyCooldownS <= 0 && tgt.ActiveRfDecoyAmmo > 0)
                {
                    tgt.ActiveRfDecoyAmmo--;
                    tgt.ActiveRfCloudUntilS = world.TimeS + 12.0;
                    deployedNewCloud = true;
                    var raw = seeker switch
                    {
                        SeekerType.Arh => 0.55,
                        SeekerType.Dual => 0.82,
                        SeekerType.Arm => 0.90,
                        _ => 1.0
                    };
                    mult *= 1.0 - (1.0 - raw) * decoyEff;
                    world.LogEvent("soft_kill", tgt.Team, $"{tgt.Callsign} deployed active RF decoy vs {m.Spec.Id}");
                }
            }

            if (deployedNewCloud)
            {
                tgt.DecoyCooldownS = tgt.Spec.DecoysEw.CooldownS;
                tgt.ActiveDecoyBuffUntilS = System.Math.Max(tgt.ChaffCloudUntilS, tgt.ActiveRfCloudUntilS);
            }

            if (tgt.Spec.DecoysEw.EwJamPower > 0 && tgt.IsOperational && tgt.SensorHealthRatio > 0.05)
            {
                var jamScale = tgt.SensorHealthRatio;
                var rawJam = seeker switch
                {
                    SeekerType.Arh => 1.0 - 0.40 * jamScale,
                    SeekerType.Iir => 1.00, // RF jamming ineffective vs IIR!
                    SeekerType.Dual => 1.0 - 0.15 * jamScale,
                    SeekerType.Arm => 1.0 + 0.15 * jamScale, // Home-on-Jam penalty!
                    _ => 1.0
                };
                // Modern ARH/Dual seekers occasionally trigger ECCM Home-on-Jam against strong active jamming
                if (tgt.Spec.DecoysEw.EwJamPower > 0.9 && seeker is SeekerType.Arh or SeekerType.Dual
                    && m.Spec.BasePk >= 0.84 && !m.Spec.IsHypersonic && world.Rng.Chance(0.15))
                {
                    rawJam = 1.05;
                }
                mult *= rawJam >= 1.0 ? rawJam : 1.0 - (1.0 - rawJam) * decoyEff;
            }

            // ARM counter: smart ship shuts radar off (INS fallback)
            if (seeker == SeekerType.Arm && tgt.RadarActive)
            {
                tgt.RadarActive = false;
                tgt.EmconOffUntilS = world.TimeS + 20.0;
                m.JammedInsFallback = true;
                mult *= 0.35;
                world.LogEvent("soft_kill", tgt.Team, $"{tgt.Callsign} shut down radar to defeat ARM {m.Spec.Id}");
            }
        }

        m.SoftKillPkMult = System.Math.Clamp(mult, 0.25, 1.25);
    }

    private static void ResolvePointDefense(BattleWorld world, MunitionState m, UnitState tgt, double dist, double dt)
    {
        if (tgt.WeaponsHealthRatio <= 0.1 || m.Spec.IsBallistic) return;

        var c = world.Db.Constants;
        var inc = world.Db.Incidents;
        var wLaser = world.EffectiveWeather() switch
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

                    var speedPenalty = m.SpeedMps > 700.0 ? 0.55 : 1.0;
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
                        Deactivate(world, m, "ciws_killed");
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
        var finalPk = System.Math.Clamp(basePk * m.SoftKillPkMult, 0.08, 0.98);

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

        tgt.HullHp = System.Math.Max(0.0, tgt.HullHp - totalDmg);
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
        }

        st.Hits++;
        st.TotalDamage += totalDmg;

        var shooter = world.GetUnit(m.ShooterUnitId);
        if (shooter is not null) shooter.DamageDealt += totalDmg;

        world.LogEvent("hit", m.Team, $"{m.Spec.Id} HIT {tgt.Callsign} for {totalDmg:F0} dmg (Hull {tgt.HullHp:F0}/{tgt.Spec.HullHp:F0})");

        if (tgt.HullHp <= 0.0 && !tgt.IsSunk)
        {
            tgt.IsSunk = true;
            if (!tgt.IsMissionKilled && tgt.MissionKillConfirmedAtS <= 0.0)
                tgt.MissionKillConfirmedAtS = world.TimeS + 25.0;
            tgt.KilledByWeaponId = m.Spec.Id;
            tgt.KilledByCallsign = m.ShooterCallsign;
            st.Kills++;
            if (shooter is not null) shooter.Kills++;
            world.LogEvent("sunk", tgt.Team, $"{tgt.Callsign} SUNK by {m.ShooterCallsign} ({m.Spec.Id})!");
        }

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
                    u.HullHp = System.Math.Max(0.0, u.HullHp - net * dt);
                    if (u.HullHp <= 0.0 && !u.IsSunk)
                    {
                        u.IsSunk = true;
                        if (!u.IsMissionKilled && u.MissionKillConfirmedAtS <= 0.0)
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

            if (!u.IsMissionKilled && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
            {
                var hullRatio = u.HullHp / System.Math.Max(u.Spec.HullHp, 1.0);
                var blinded = u.SensorsHp <= 0.0 && u.Spec.Domain == Domain.Surface;
                var disarmed = u.WeaponsHp <= 0.0;
                var criticalFlood = hullRatio < c.HullMissionKillPct && u.OngoingDps > u.Spec.DamageControlRate;

                if (blinded || disarmed || criticalFlood)
                {
                    u.IsMissionKilled = true;
                    u.MissionKillConfirmedAtS = world.TimeS + 25.0; // BDA confirmation delay
                    var attacker = world.GetUnit(u.LastAttackerUnitId);
                    if (attacker is not null) attacker.MissionKillsInflicted++;
                    world.LogEvent("mission_kill", u.Team, $"{u.Callsign} MISSION KILLED (hull={hullRatio * 100:F0}%)");
                }
            }
        }
    }

    private static void Deactivate(BattleWorld world, MunitionState m, string reason)
    {
        if (!m.IsActive) return;
        m.IsActive = false;
        m.Resolution = reason;
        if (m.UsesFireControlChannel)
        {
            var shooter = world.GetUnit(m.ShooterUnitId);
            if (shooter is not null && shooter.ActiveFireControlChannelsUsed > 0)
                shooter.ActiveFireControlChannelsUsed--;
        }
    }
}
