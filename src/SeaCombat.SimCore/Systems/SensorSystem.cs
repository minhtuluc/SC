using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class SensorSystem
{
    public static double ComputeEffectiveRadarRangeM(
        BattleWorld world,
        UnitState observer,
        SensorSpec sensor,
        double targetX,
        double targetY,
        double targetAltM,
        double targetRcsM2,
        Domain targetDomain,
        double jamSum = 0.0)
    {
        if (targetDomain == Domain.Subsurface) return 0.0;

        var obsAlt = observer.Spec.Domain == Domain.Air ? System.Math.Max(observer.Z, 20.0) : System.Math.Max(observer.Spec.DefaultAltitudeM, 15.0);
        var horizon = Kinematics.RadarHorizonMeters(obsAlt, targetAltM);

        // Evaporation ducting extends low-altitude surface/sea-skim radar horizon!
        if (world.TimeS < world.ActiveDuctingUntilS && obsAlt <= 80.0 && targetAltM <= 60.0)
            horizon *= world.Db.Incidents.EvaporationDuctHorizonMult;

        var bandMult = 1.0;
        if (targetRcsM2 < 0.5)
        {
            bandMult = sensor.Band.ToLowerInvariant() switch
            {
                "vhf" or "uhf" => System.Math.Max(sensor.StealthBonusMult, 1.40),
                "l" => System.Math.Max(sensor.StealthBonusMult, 1.15),
                _ => sensor.StealthBonusMult
            };
        }

        var c = world.Db.Constants;
        var seaState = world.EffectiveSeaState();
        var clutterMult = 1.0;
        if (targetAltM <= 50.0)
            clutterMult = System.Math.Max(0.60, 1.0 - 0.055 * seaState);

        // Sea-skimming multipath interference (destructive interference over wave crests <= 20m)
        var multipathMult = (targetDomain == Domain.Air && targetAltM <= 20.0) ? c.SeaSkimMultipathMult : 1.0;

        // Look-down sea clutter penalty for non-AEW airborne X/S-band radars trying to spot small sea-skimmers
        var lookDownMult = 1.0;
        var isAewRadar = sensor.Band is "uhf" or "vhf" || observer.Spec.RoleTags.Contains("aew");
        if (observer.Spec.Domain == Domain.Air && !isAewRadar && targetDomain == Domain.Air && targetAltM <= 30.0 && targetRcsM2 < 0.25)
            lookDownMult = c.LookDownNonAewClutterMult;

        var jamMult = jamSum > 0.0
            ? System.Math.Max(0.30, 1.0 / System.Math.Pow(1.0 + jamSum, 0.25))
            : 1.0;

        var damageMult = observer.SensorHealthRatio < 0.5 ? 0.60 : 1.0;

        var refRcs = System.Math.Max(sensor.RefRcsM2, 0.01);
        var rcsRatio = System.Math.Max(targetRcsM2, 0.001) / refRcs;
        var rawRange = sensor.MaxRangeM * System.Math.Pow(rcsRatio, 0.25) * bandMult * clutterMult * multipathMult * lookDownMult * jamMult * damageMult;

        return System.Math.Min(horizon, rawRange);
    }

    public static double ComputeIrRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, double targetAltM, double targetIrSig, double targetMach)
    {
        var c = world.Db.Constants;
        var weatherMult = world.EffectiveWeather() switch
        {
            WeatherType.Overcast => c.IrWeatherOvercast,
            WeatherType.Storm => c.IrWeatherStorm,
            _ => c.IrWeatherClear
        };

        var obsAlt = observer.Spec.Domain == Domain.Air ? System.Math.Max(observer.Z, 20.0) : System.Math.Max(observer.Spec.DefaultAltitudeM, 15.0);
        var horizon = Kinematics.RadarHorizonMeters(obsAlt, targetAltM);

        var aeroHeat = 1.0 + 0.6 * System.Math.Pow(System.Math.Max(0.0, targetMach - 1.0), 2.0);
        var effIr = System.Math.Max(targetIrSig, 0.05) * aeroHeat;
        var damageMult = observer.SensorHealthRatio < 0.5 ? 0.60 : 1.0;

        return System.Math.Min(horizon, sensor.MaxRangeM * System.Math.Sqrt(effIr) * weatherMult * damageMult);
    }

    public static double ComputeSubSourceLevelDb(BattleWorld world, UnitState target)
    {
        var c = world.Db.Constants;
        var vKt = target.SpeedMps * Kinematics.MpsToKnot;
        var excess = System.Math.Max(0.0, vKt - c.QuietSpeedKt);
        var sl = target.Spec.AcousticBaseDb + c.SonarSpeedNoiseSlope * excess * excess;

        if (target.Spec.Domain == Domain.Subsurface)
        {
            var vCav = target.Spec.CavitationSpeedKt + 0.03 * System.Math.Abs(target.Z);
            if (vKt > vCav)
                sl += c.CavitationJumpDb;
            if (target.IsSnorkeling)
                sl += c.SnorkelNoiseDb;
        }
        return sl;
    }

    public static double ComputePassiveSonarRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, UnitState target)
    {
        if (target.Spec.Domain == Domain.Air) return 0.0;
        var c = world.Db.Constants;

        var sl = ComputeSubSourceLevelDb(world, target);
        var ambientNl = world.Scenario.AmbientNoiseDb + 1.5 * world.EffectiveSeaState();
        var obsKt = observer.SpeedMps * Kinematics.MpsToKnot;
        var selfNoise = observer.Spec.Domain == Domain.Air
            ? 0.0
            : c.SelfNoiseSlope * System.Math.Max(0.0, obsKt - c.SelfNoiseThresholdKt);

        var bafflePenalty = 0.0;
        if (observer.Spec.Domain == Domain.Subsurface && !observer.TowedSonarDeployed && sensor.Type != SensorType.TowedSonar)
        {
            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(observer.HeadingRad, observer.Pos, target.Pos)) * 180.0 / System.Math.PI;
            if (relDeg > 180.0 - c.BaffleHalfAngleDeg)
                bafflePenalty = c.BafflePenaltyDb;
        }

        var thermoMult = ComputeThermoclineMultiplier(world, observer, sensor, target);
        var snrDb = sl - ambientNl - selfNoise - bafflePenalty + (sensor.Sensitivity - 1.0) * 14.0 - 42.0;
        var range = c.PassiveSonarRefRangeM * System.Math.Pow(10.0, snrDb / 20.0) * thermoMult;

        if (observer.SensorHealthRatio < 0.5) range *= 0.60;
        return System.Math.Clamp(range, 0.0, sensor.MaxRangeM);
    }

    public static double ComputeActiveSonarRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, UnitState target)
    {
        if (target.Spec.Domain != Domain.Subsurface) return 0.0;
        var c = world.Db.Constants;

        var thermoMult = ComputeThermoclineMultiplier(world, observer, sensor, target);
        var seaStateMult = System.Math.Max(0.75, 1.0 - 0.04 * System.Math.Max(0, world.EffectiveSeaState() - 2));
        var obsKt = observer.SpeedMps * Kinematics.MpsToKnot;
        var speedMult = observer.Spec.Domain == Domain.Air
            ? 1.0
            : System.Math.Max(0.55, 1.0 - 0.025 * System.Math.Max(0.0, obsKt - c.SelfNoiseThresholdKt));
        var tsDiff = target.Spec.TargetStrengthDb - sensor.RefTsDb;
        var range = c.ActiveSonarRefRangeM * System.Math.Pow(10.0, tsDiff / 20.0) * sensor.Sensitivity * thermoMult * seaStateMult * speedMult;
        if (observer.SensorHealthRatio < 0.5) range *= 0.60;
        return System.Math.Clamp(range, 0.0, sensor.MaxRangeM);
    }

    public static double ComputeTorpedoDetectRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, MunitionState torp)
    {
        if (sensor.Type == SensorType.TowedSonar && !observer.TowedSonarDeployed) return 0.0;
        if (sensor.Type == SensorType.DippingSonar && (observer.Z > 65.0 || observer.SpeedMps > 12.0)) return 0.0;
        if (observer.SensorHealthRatio <= 0.05) return 0.0;

        var c = world.Db.Constants;
        var vKt = torp.SpeedMps * Kinematics.MpsToKnot;
        double torpSl;
        if (torp.Spec.SeekerType == SeekerType.Supercavitating)
        {
            torpSl = 140.0;
        }
        else if (torp.Spec.Id.Equals("DM2A4", StringComparison.OrdinalIgnoreCase))
        {
            torpSl = 114.0 + 0.35 * System.Math.Max(0.0, vKt - 35.0);
        }
        else if (torp.Spec.MaxRangeM <= 20000.0)
        {
            torpSl = 117.0 + 0.40 * System.Math.Max(0.0, vKt - 35.0);
        }
        else
        {
            torpSl = 119.0 + 0.45 * System.Math.Max(0.0, vKt - 35.0);
        }

        var ambientNl = world.Scenario.AmbientNoiseDb + 1.5 * world.EffectiveSeaState();
        var obsKt = observer.SpeedMps * Kinematics.MpsToKnot;
        var selfNoise = observer.Spec.Domain == Domain.Air
            ? 0.0
            : c.SelfNoiseSlope * System.Math.Max(0.0, obsKt - c.SelfNoiseThresholdKt);

        var bafflePenalty = 0.0;
        if (observer.Spec.Domain == Domain.Subsurface && !observer.TowedSonarDeployed && sensor.Type != SensorType.TowedSonar)
        {
            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(observer.HeadingRad, observer.Pos, torp.Pos)) * 180.0 / System.Math.PI;
            if (relDeg > 180.0 - c.BaffleHalfAngleDeg)
                bafflePenalty = c.BafflePenaltyDb;
        }

        var thermoMult = 1.0;
        var depth = world.Scenario.WaterDepthM;
        var thermo = world.Scenario.ThermoclineDepthM;
        if (depth > System.Math.Abs(thermo) + 30.0 && !sensor.IgnoresThermocline)
        {
            var obsDeep = observer.IsBelowThermocline(thermo);
            var torpDeep = torp.Z < thermo;
            if (obsDeep != torpDeep)
                thermoMult = c.ThermoclinePenaltyMult;
        }

        var snrDb = torpSl - ambientNl - selfNoise - bafflePenalty + (sensor.Sensitivity - 1.0) * 14.0 - 42.0;
        var range = c.PassiveSonarRefRangeM * System.Math.Pow(10.0, snrDb / 20.0) * thermoMult;
        if (observer.SensorHealthRatio < 0.5) range *= 0.60;
        return System.Math.Clamp(range, 0.0, sensor.MaxRangeM);
    }

    private static double ComputeThermoclineMultiplier(BattleWorld world, UnitState observer, SensorSpec sensor, UnitState target)
    {
        var depth = world.Scenario.WaterDepthM;
        var thermo = world.Scenario.ThermoclineDepthM;
        if (depth <= System.Math.Abs(thermo) + 30.0)
            return 1.0;

        if (sensor.IgnoresThermocline)
            return 1.0;

        var obsDeep = observer.IsBelowThermocline(thermo);
        var tgtDeep = target.IsBelowThermocline(thermo);
        return obsDeep == tgtDeep ? 1.0 : world.Db.Constants.ThermoclinePenaltyMult;
    }

    public static TrackLevel GetEffectiveTrackLevel(BattleWorld world, UnitState reader, TrackEntry track)
    {
        if (reader.Id == track.DetectedByUnitId)
            return track.Level;

        var readerCec = world.EffectiveCecTier(reader);
        if (reader.Spec.Domain == Domain.Subsurface)
        {
            if (reader.Z < -45.0)
            {
                if (world.TimeS - reader.LastCommsSyncS <= 150.0 && track.LastUpdatedS <= reader.LastCommsSyncS + 5.0)
                    return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
                return TrackLevel.Undetected;
            }
            if (world.TimeS < track.SharedAvailableAtS)
                return TrackLevel.Undetected;
            var subEffTier = track.SourceCecTier == 0 ? readerCec : System.Math.Max(readerCec, track.SourceCecTier);
            if (subEffTier >= 3 && track.SourceCecTier > 0)
            {
                var detector = world.GetUnit(track.DetectedByUnitId);
                if (detector is not null && Vec2.Distance(detector.Pos, reader.Pos) > 180000.0)
                    return TrackLevel.Undetected;
            }
            return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
        }

        if (world.TimeS < track.SharedAvailableAtS)
            return TrackLevel.Undetected;

        var effTier = track.SourceCecTier == 0 ? readerCec : System.Math.Max(readerCec, track.SourceCecTier);
        if (effTier == 1)
            return track.Level;
        if (effTier == 2)
            return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);

        if (track.SourceCecTier > 0)
        {
            var detector = world.GetUnit(track.DetectedByUnitId);
            if (detector is not null && Vec2.Distance(detector.Pos, reader.Pos) > 180000.0)
                return TrackLevel.Undetected;
        }
        return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
    }

    public static void Update(BattleWorld world)
    {
        var c = world.Db.Constants;
        var dt = world.Dt;

        // 1. Dead-Reckoning Area of Uncertainty (DR AoU) decay instead of abrupt deletion at TrackTtlS
        foreach (var table in world.Tracks)
        {
            var maxDrS = System.Math.Max(180.0, world.GetDoctrine(table.Team).SatRevisitS + 30.0);
            var expired = new List<int>();
            foreach (var (id, tr) in table.UnitTracks)
            {
                var realU = world.GetUnit(id);
                if (realU is null || (realU.IsSunk && world.TimeS >= realU.MissionKillConfirmedAtS))
                {
                    tr.IsMissionKilledObserved = true;
                    expired.Add(id);
                    continue;
                }
                if (realU.IsMissionKilled && world.TimeS >= realU.MissionKillConfirmedAtS)
                {
                    tr.IsMissionKilledObserved = true;
                }

                var age = world.TimeS - tr.LastUpdatedS;
                if (age > c.TrackTtlS)
                {
                    if (age > maxDrS || tr.UncertaintyM > 25000.0)
                    {
                        expired.Add(id);
                    }
                    else
                    {
                        tr.IsDeadReckoned = true;
                        if (tr.Level > TrackLevel.Coarse)
                            tr.Level = TrackLevel.Coarse;
                        tr.EstimatedPos += tr.EstimatedVel * dt;
                        tr.UncertaintyM += 12.0 * dt;
                    }
                }
            }
            foreach (var id in expired)
                table.UnitTracks.Remove(id);

            var expiredEsm = table.EsmBearings
                .Where(kv => world.TimeS - kv.Value.TimeS > c.TrackTtlS)
                .Select(kv => kv.Key)
                .ToList();
            foreach (var id in expiredEsm)
                table.EsmBearings.Remove(id);

            table.FlamingDatums.RemoveAll(d => world.TimeS - d.TimeS > 360.0);
        }

        // 1b. Active deployable sonobuoy passive scanning (below thermocline, zero self-noise!)
        world.Sonobuoys.RemoveAll(b => world.TimeS >= b.ExpiresAtS);
        if (world.Sonobuoys.Count > 0)
        {
            var ambientNl = world.Scenario.AmbientNoiseDb + 1.5 * world.EffectiveSeaState();
            foreach (var tgt in world.Units)
            {
                if (!tgt.IsAlive || tgt.Spec.Domain != Domain.Subsurface) continue;
                var sl = ComputeSubSourceLevelDb(world, tgt);
                foreach (var team in new[] { TeamId.TeamA, TeamId.TeamB })
                {
                    if (tgt.Team == team) continue;
                    var table = world.Tracks[(int)team];
                    var hearingBuoys = 0;
                    var bestBuoyId = -1;
                    var bestDist = double.MaxValue;
                    var bestRange = 0.0;

                    foreach (var b in world.Sonobuoys)
                    {
                        if (b.Team != team) continue;
                        var snrDb = sl - ambientNl + (b.Sensitivity - 1.0) * 14.0 - 42.0;
                        var pRange = System.Math.Clamp(c.PassiveSonarRefRangeM * System.Math.Pow(10.0, snrDb / 20.0), 0.0, b.MaxRangeM);
                        var dist = Vec2.Distance(b.Pos, tgt.Pos);
                        if (dist <= pRange && pRange > 0)
                        {
                            hearingBuoys++;
                            if (dist < bestDist)
                            {
                                bestDist = dist;
                                bestRange = pRange;
                                bestBuoyId = b.Id;
                            }
                        }
                    }

                    if (hearingBuoys > 0 && bestBuoyId >= 0)
                    {
                        var lvl = bestDist <= bestRange * 0.45
                            ? TrackLevel.FireControl
                            : (hearingBuoys >= 2 || bestDist <= bestRange * 0.72 ? TrackLevel.Coarse : TrackLevel.BearingOnly);
                        var unc = lvl == TrackLevel.FireControl ? 200.0 : (lvl == TrackLevel.Coarse ? 1400.0 : 5000.0);
                        var existing = table.UnitTracks.GetValueOrDefault(tgt.Id);
                        var finalLvl = existing is not null && existing.Level > lvl && (world.TimeS - existing.LastUpdatedS < 10.0)
                            ? existing.Level
                            : lvl;
                        if (existing is null)
                        {
                            MarkFirstDetection(world, team);
                            world.LogEvent("detect", team, $"Sonobuoy #{bestBuoyId} detected {tgt.Callsign} ({finalLvl}) at {bestDist / 1000.0:F1} km");
                        }
                        tgt.EverDetected = true;
                        table.UnitTracks[tgt.Id] = new TrackEntry
                        {
                            TargetUnitId = tgt.Id,
                            Level = finalLvl,
                            EstimatedPos = tgt.Pos,
                            EstimatedVel = tgt.Velocity,
                            EstimatedZ = tgt.Z,
                            Domain = tgt.Spec.Domain,
                            UncertaintyM = unc,
                            LastUpdatedS = world.TimeS,
                            HasActiveEmitter = false,
                            IsMissionKilledObserved = tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS),
                            DetectedByUnitId = -1000 - bestBuoyId,
                            SourceCecTier = 1,
                            FirstDetectedS = existing is not null ? existing.FirstDetectedS : world.TimeS,
                            SharedAvailableAtS = existing is not null ? existing.SharedAvailableAtS : world.TimeS + 0.5,
                            IsDeadReckoned = false
                        };
                    }
                }
            }
        }

        // 1c. High-altitude / ballistic missile launch early warning (SBIRS/OPIR):
        // alerts radars & evasion, does NOT grant SAM fire-control lock (DetectedBySurfaceRadar remains false!)
        foreach (var m in world.Munitions)
        {
            if (!m.IsActive || m.IsInterceptor || m.IsAntiAirUnitSam) continue;
            if (!(m.Spec.IsBallistic || m.Spec.IsHypersonic) || m.Z < 10000.0 || m.FlightTimeS < 12.0) continue;

            var enemyTeam = m.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var eTable = world.Tracks[(int)enemyTeam];
            if (eTable.DetectedMunitionIds.Add(m.Id))
            {
                if (!eTable.MunitionFirstSeenS.ContainsKey(m.Id))
                    eTable.MunitionFirstSeenS[m.Id] = world.TimeS;
                if (!m.DetectedByEnemy)
                {
                    m.DetectedByEnemy = true;
                    m.FirstDetectedTimeS = world.TimeS;
                }
                world.LogEvent("sbirs_warning", enemyTeam, $"SBIRS launch warning: {m.Spec.Id} climbing through {m.Z / 1000.0:F1} km");
            }
        }

        // 2. Satellite ISR sweeps (off-map, gives Coarse Track on surface ships)
        CheckSatelliteSweep(world, TeamId.TeamA);
        CheckSatelliteSweep(world, TeamId.TeamB);

        // 3. Unit-to-unit sensing
        foreach (var obs in world.Units)
        {
            if (!obs.IsOperational && obs.SensorHealthRatio <= 0.01) continue;
            if (!obs.IsAlive) continue;

            var teamIdx = (int)obs.Team;
            var table = world.Tracks[teamIdx];
            var enemyTeam = obs.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;

            var activePingDue = obs.ActiveSonarOn && world.TimeS >= obs.NextActivePingS;
            var didActivePing = false;

            foreach (var tgt in world.Units)
            {
                if (!tgt.IsAlive || tgt.Team != enemyTeam) continue;

                var dist = Vec2.Distance(obs.Pos, tgt.Pos);
                var jamPower = ComputeJamOnObserver(world, obs, tgt.Team);

                foreach (var sensor in obs.Sensors)
                {
                    if (sensor.Type == SensorType.ActiveRadar)
                    {
                        if (!obs.RadarActive || tgt.Spec.Domain == Domain.Subsurface && !tgt.IsSnorkeling) continue;
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : (tgt.IsSnorkeling ? 2.0 : tgt.Spec.DefaultAltitudeM);
                        var effR = ComputeEffectiveRadarRangeM(world, obs, sensor, tgt.Pos.X, tgt.Pos.Y, tgtAlt, tgt.EffectiveRcsM2(c.SnorkelRcsM2), tgt.Spec.Domain == Domain.Subsurface ? Domain.Surface : tgt.Spec.Domain, jamPower);
                        if (dist <= effR && DetectProbCheck(world, dist, effR, sensor.ScanRateHz, dt))
                        {
                            var lvl = sensor.MaxTrackLevel;
                            // VHF/UHF caps at Coarse Track
                            if (sensor.Band is "vhf" or "uhf" && lvl > TrackLevel.Coarse)
                                lvl = TrackLevel.Coarse;
                            // Long-range UAV SAR (no fire-control channels) builds Coarse first, upgrades to FC after 12s dwell
                            if (sensor.FireControlChannels == 0 && dist > 160000.0 && lvl > TrackLevel.Coarse)
                            {
                                var existing = table.UnitTracks.GetValueOrDefault(tgt.Id);
                                if (existing is null || world.TimeS - existing.FirstDetectedS < 12.0)
                                    lvl = TrackLevel.Coarse;
                            }
                            UpsertTrack(world, table, obs, tgt, lvl, lvl == TrackLevel.FireControl ? 40.0 : 1200.0);
                        }
                    }
                    else if (sensor.Type == SensorType.PassiveEsm)
                    {
                        if (!tgt.RadarActive || tgt.Spec.Domain == Domain.Subsurface) continue;
                        var obsAlt = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : tgt.Spec.DefaultAltitudeM;
                        var horizon = Kinematics.RadarHorizonMeters(obsAlt, tgtAlt);
                        var esmMult = System.Math.Clamp(c.EsmRangeMinMult + (sensor.Sensitivity - 1.0) * 0.8, c.EsmRangeMinMult, c.EsmRangeMaxMult);
                        var esmRange = System.Math.Min(horizon * 1.25, tgt.MaxRadarRangeM * esmMult);
                        if (dist <= esmRange && esmRange > 0)
                        {
                            var bearing = (tgt.Pos - obs.Pos).AngleRad;
                            if (table.EsmBearings.TryGetValue(tgt.Id, out var prev) && Vec2.Distance(prev.ObserverPos, obs.Pos) > 5000.0)
                            {
                                var crossDeg = System.Math.Abs(Kinematics.NormalizeAngle(bearing - prev.BearingRad)) * 180.0 / System.Math.PI;
                                if (crossDeg >= c.TriangulationMinDeg && crossDeg <= c.TriangulationMaxDeg && obs.Spec.CecTier <= 2)
                                {
                                    UpsertTrack(world, table, obs, tgt, TrackLevel.Coarse, 2200.0);
                                }
                            }
                            table.EsmBearings[tgt.Id] = (bearing, obs.Pos, world.TimeS);
                            UpsertTrack(world, table, obs, tgt, TrackLevel.BearingOnly, 8000.0);
                        }
                    }
                    else if (sensor.Type == SensorType.EoIr)
                    {
                        if (tgt.Spec.Domain == Domain.Subsurface && !tgt.IsSnorkeling) continue;
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : (tgt.IsSnorkeling ? 2.0 : tgt.Spec.DefaultAltitudeM);
                        var effR = ComputeIrRangeM(world, obs, sensor, tgtAlt, tgt.Spec.IrSignature, tgt.SpeedMps / Kinematics.SeaLevelMachMps);
                        if (dist <= effR && DetectProbCheck(world, dist, effR, sensor.ScanRateHz, dt))
                        {
                            UpsertTrack(world, table, obs, tgt, sensor.MaxTrackLevel, 100.0);
                        }
                    }
                    else if (sensor.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar or SensorType.Sonobuoy)
                    {
                        if (tgt.Spec.Domain == Domain.Air) continue;
                        if (sensor.Type == SensorType.TowedSonar && !obs.TowedSonarDeployed) continue;
                        if (sensor.Type == SensorType.DippingSonar && (obs.Z > 65.0 || obs.SpeedMps > 12.0)) continue;

                        var pRange = ComputePassiveSonarRangeM(world, obs, sensor, tgt);
                        if (dist <= pRange && pRange > 0 && DetectProbCheck(world, dist, pRange, 0.35, dt))
                        {
                            var lvl = dist <= pRange * 0.45 && (sensor.IgnoresThermocline || tgt.Spec.Domain == Domain.Surface)
                                ? TrackLevel.FireControl
                                : (dist <= pRange * 0.72 ? TrackLevel.Coarse : TrackLevel.BearingOnly);
                            UpsertTrack(world, table, obs, tgt, lvl, lvl == TrackLevel.FireControl ? 150.0 : 1800.0);
                        }

                        if (activePingDue && tgt.Spec.Domain == Domain.Subsurface)
                        {
                            didActivePing = true;
                            var aRange = ComputeActiveSonarRangeM(world, obs, sensor, tgt);
                            if (dist <= aRange && aRange > 0)
                            {
                                var detectedActive = dist <= aRange * 0.85
                                    || world.Rng.Chance(System.Math.Clamp(((1.0 - dist / aRange) / 0.15) * 0.75 + 0.20, 0.20, 0.95));
                                if (detectedActive)
                                    UpsertTrack(world, table, obs, tgt, TrackLevel.FireControl, 80.0);
                            }
                            // Counter-detection warning for the submarine!
                            var counterRange = aRange * c.ActiveSonarCounterDetectMult;
                            if (dist <= counterRange && counterRange > 0)
                            {
                                var enemyTable = world.Tracks[(int)enemyTeam];
                                UpsertTrack(world, enemyTable, tgt, obs, TrackLevel.BearingOnly, 4000.0);
                            }
                        }
                    }
                }
            }

            if (didActivePing)
                obs.NextActivePingS = world.TimeS + 4.0;

            // 4. Detect incoming hostile munitions (Layer 1 of IAMD)
            foreach (var m in world.Munitions)
            {
                if (!m.IsActive || m.Team == obs.Team || m.IsInterceptor) continue;

                var dist = Vec2.Distance(obs.Pos, m.Pos);
                var detected = false;

                if (m.Spec.IsSubsurfaceWeapon)
                {
                    foreach (var s in obs.Sensors)
                    {
                        if (s.Type is not (SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar or SensorType.Sonobuoy))
                            continue;
                        var torpRange = ComputeTorpedoDetectRangeM(world, obs, s, m);
                        if (dist <= torpRange && torpRange > 0 && DetectProbCheck(world, dist, torpRange, 0.55, dt))
                        {
                            detected = true;
                            break;
                        }
                    }
                }
                else
                {
                    var jamPower = ComputeJamOnObserver(world, obs, m.Team);
                    foreach (var s in obs.Sensors)
                    {
                        var mMach = Atmosphere.TrueMach(m.SpeedMps, m.Z);
                        if (s.Type == SensorType.ActiveRadar && obs.RadarActive)
                        {
                            if (m.IsAntiAirUnitSam && obs.Spec.Domain == Domain.Air && s.FireControlChannels == 0
                                && !obs.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase))
                                continue;

                            var effR = ComputeEffectiveRadarRangeM(world, obs, s, m.Pos.X, m.Pos.Y, m.Z, m.Spec.RcsM2, Domain.Air, jamPower);
                            if (dist <= effR && DetectProbCheck(world, dist, effR, System.Math.Max(s.ScanRateHz, 1.0), dt))
                            {
                                detected = true;
                                if (obs.Spec.Domain == Domain.Surface) m.DetectedBySurfaceRadar = true;
                                break;
                            }
                        }
                        else if (s.Type == SensorType.EoIr)
                        {
                            var effR = ComputeIrRangeM(world, obs, s, m.Z, m.Spec.IrSignature, mMach);
                            if (dist <= effR && DetectProbCheck(world, dist, effR, System.Math.Max(s.ScanRateHz, 1.0), dt))
                            {
                                detected = true;
                                if (obs.Spec.Domain == Domain.Surface) m.DetectedBySurfaceRadar = true;
                                break;
                            }
                        }
                    }

                    // Own-aircraft self-protection warning (RWR pitbull / Beam illumination + helicopter optical/UV MAWS)
                    if (!detected && obs.Spec.Domain == Domain.Air && m.IsAntiAirUnitSam
                        && m.TargetUnitId == obs.Id && obs.SensorHealthRatio > 0.05)
                    {
                        var horizon = Kinematics.RadarHorizonMeters(System.Math.Max(obs.Z, 20.0), System.Math.Max(m.Z, 10.0));
                        var isActiveRfSeeker = m.Spec.SeekerType is SeekerType.Arh or SeekerType.DatalinkCec or SeekerType.Dual;
                        var rwrPitbull = isActiveRfSeeker && dist <= horizon && (dist <= 25000.0 || (m.SeekerLocked && dist <= 28000.0));
                        var rwrBeam = m.Spec.SeekerType == SeekerType.Beam && dist <= System.Math.Min(horizon, 45000.0);

                        var isHeli = obs.Spec.RoleTags.Contains("heli", StringComparer.OrdinalIgnoreCase);
                        var irWeatherMult = world.EffectiveWeather() switch
                        {
                            WeatherType.Overcast => c.IrWeatherOvercast,
                            WeatherType.Storm => c.IrWeatherStorm,
                            _ => c.IrWeatherClear
                        };
                        var mawsRange = 16000.0 * irWeatherMult;
                        var mawsWarn = isHeli && dist <= System.Math.Min(horizon, mawsRange);

                        if (rwrPitbull || rwrBeam || mawsWarn)
                        {
                            detected = true;
                        }
                    }
                }

                if (detected)
                {
                    table.DetectedMunitionIds.Add(m.Id);
                    if (!table.MunitionFirstSeenS.ContainsKey(m.Id))
                        table.MunitionFirstSeenS[m.Id] = world.TimeS;
                    if (!m.DetectedByEnemy)
                    {
                        m.DetectedByEnemy = true;
                        m.FirstDetectedTimeS = world.TimeS;
                        world.LogEvent("detect_munition", obs.Team, $"{obs.Callsign} detected incoming {m.Spec.Id} at {dist / 1000.0:F1} km");
                        if (m.Spec.IsSubsurfaceWeapon)
                        {
                            var datumPos = m.Pos - Vec2.FromAngle(m.HeadingRad, 7500.0);
                            world.RegisterSubFlamingDatum(obs.Team, datumPos, m.ShooterUnitId, 2000.0);
                        }
                    }
                }
            }
        }
    }

    public static double ComputeJamOnObserver(BattleWorld world, UnitState obs, TeamId enemyTeam)
    {
        var sum = 0.0;
        foreach (var e in world.Units)
        {
            if (!e.IsOperational || e.Team != enemyTeam || e.Spec.DecoysEw.EwJamPower <= 0.0 || e.SensorHealthRatio <= 0.05) continue;
            var d = Vec2.Distance(obs.Pos, e.Pos);
            if (d > 250000.0) continue;

            // Directional sector weight (main-lobe ±65°) + close-range burn-through
            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(e.HeadingRad, e.Pos, obs.Pos)) * 180.0 / System.Math.PI;
            var lobeWeight = relDeg <= 65.0 ? 1.0 : 0.45;
            var burnThrough = d >= 18000.0 ? 1.0 : System.Math.Clamp((d - 4000.0) / 14000.0, 0.0, 1.0);

            var refD = 60000.0;
            var term = e.Spec.DecoysEw.EwJamPower * e.SensorHealthRatio * lobeWeight * burnThrough * System.Math.Pow(refD / System.Math.Max(d, 5000.0), 2.0);
            sum += term;
        }
        return sum;
    }

    private static bool DetectProbCheck(BattleWorld world, double dist, double maxRange, double scanRateHz, double dt)
    {
        if (maxRange <= 0.0 || dist > maxRange) return false;
        var ratio = maxRange / System.Math.Max(dist, 500.0);
        // Quick guaranteed detect inside 40% range; probabilistic further out
        if (ratio >= 2.5) return true;
        var p = 1.0 - System.Math.Exp(-scanRateHz * ratio * ratio * dt * 2.2);
        return world.Rng.Chance(p);
    }

    private static void CheckSatelliteSweep(BattleWorld world, TeamId team)
    {
        var isA = team == TeamId.TeamA;
        var next = isA ? world.NextSatSweepA : world.NextSatSweepB;
        if (world.TimeS < next) return;

        var doc = world.GetDoctrine(team);
        var hasEo = doc.SatMode.Contains("eo", StringComparison.OrdinalIgnoreCase);
        if (isA) world.NextSatSweepA = world.TimeS + doc.SatRevisitS;
        else world.NextSatSweepB = world.TimeS + doc.SatRevisitS;

        var enemyTeam = isA ? TeamId.TeamB : TeamId.TeamA;
        var table = world.Tracks[(int)team];
        var weather = world.EffectiveWeather();
        var eoFactor = weather switch
        {
            WeatherType.Clear => 1.0,
            WeatherType.Overcast => 0.25,
            _ => 0.0
        };

        foreach (var tgt in world.Units)
        {
            if (!tgt.IsAlive || tgt.Team != enemyTeam || tgt.Spec.Domain != Domain.Surface) continue;
            var isLarge = tgt.Spec.DisplacementTons >= 1200.0 || tgt.Spec.RcsM2 >= 50.0;
            if (!isLarge && !hasEo) continue;
            var chance = isLarge ? 0.85 : eoFactor * 0.65;
            if (world.Rng.Chance(chance))
            {
                if (!table.UnitTracks.TryGetValue(tgt.Id, out var existing) || existing.Level < TrackLevel.Coarse)
                {
                    table.UnitTracks[tgt.Id] = new TrackEntry
                    {
                        TargetUnitId = tgt.Id,
                        Level = TrackLevel.Coarse,
                        EstimatedPos = ApplyTrackNoise(world, null, tgt.Pos, TrackLevel.Coarse, 1500.0),
                        EstimatedVel = tgt.Velocity,
                        EstimatedZ = tgt.Z,
                        Domain = tgt.Spec.Domain,
                        UncertaintyM = 1500.0,
                        LastUpdatedS = world.TimeS,
                        HasActiveEmitter = tgt.RadarActive,
                        IsMissionKilledObserved = tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS),
                        DetectedByUnitId = -1,
                        SourceCecTier = 0,
                        FirstDetectedS = world.TimeS,
                        SharedAvailableAtS = world.TimeS + (hasEo ? 8.0 : 15.0),
                        IsDeadReckoned = false
                    };
                    MarkFirstDetection(world, team);
                    tgt.EverDetected = true;
                    world.LogEvent("sat_detect", team, $"Sat-ISR detected {tgt.Callsign} ({tgt.Pos.X / 1000.0:F0}, {tgt.Pos.Y / 1000.0:F0}) km");
                }
            }
        }
    }

    private static void UpsertTrack(BattleWorld world, FactionTrackTable table, UnitState obs, UnitState tgt, TrackLevel level, double uncertaintyM)
    {
        var existing = table.UnitTracks.GetValueOrDefault(tgt.Id);
        // Apply CEC tier limit: Tier 3 shares Coarse only unless same unit sees it
        if (existing is null || level >= existing.Level || world.TimeS - existing.LastUpdatedS > 2.0)
        {
            var finalLevel = existing is not null && existing.Level > level && (world.TimeS - existing.LastUpdatedS < 10.0)
                ? existing.Level
                : level;

            if (existing is null)
            {
                MarkFirstDetection(world, table.Team);
                world.LogEvent("detect", table.Team, $"{obs.Callsign} detected {tgt.Callsign} ({finalLevel}) at {Vec2.Distance(obs.Pos, tgt.Pos) / 1000.0:F1} km");
            }

            tgt.EverDetected = true;
            var effUncertainty = existing is not null && finalLevel > level ? existing.UncertaintyM : uncertaintyM;
            var obsCec = world.EffectiveCecTier(obs);
            var delayS = obsCec == 1 ? 0.5 : (obsCec == 2 ? 3.0 : 8.0);
            table.UnitTracks[tgt.Id] = new TrackEntry
            {
                TargetUnitId = tgt.Id,
                Level = finalLevel,
                EstimatedPos = ApplyTrackNoise(world, obs, tgt.Pos, finalLevel, effUncertainty),
                EstimatedVel = tgt.Velocity,
                EstimatedZ = tgt.Z,
                Domain = tgt.Spec.Domain,
                UncertaintyM = effUncertainty,
                LastUpdatedS = world.TimeS,
                LastBearingRad = (tgt.Pos - obs.Pos).AngleRad,
                HasActiveEmitter = tgt.RadarActive,
                IsMissionKilledObserved = tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS),
                DetectedByUnitId = obs.Id,
                SourceCecTier = obsCec,
                FirstDetectedS = existing is not null ? existing.FirstDetectedS : world.TimeS,
                SharedAvailableAtS = existing is not null ? existing.SharedAvailableAtS : world.TimeS + delayS,
                IsDeadReckoned = false
            };
        }
    }

    private static Vec2 ApplyTrackNoise(BattleWorld world, UnitState? obs, Vec2 truePos, TrackLevel level, double uncertaintyM)
    {
        var sigma = uncertaintyM * 0.35;
        if (sigma <= 0.0) return truePos;

        Vec2 noisy;
        if (level == TrackLevel.BearingOnly && obs is not null)
        {
            var delta = truePos - obs.Pos;
            var range = delta.Length;
            var noisyRange = System.Math.Max(500.0, range + world.Rng.NextGaussian(0.0, sigma));
            noisy = obs.Pos + Vec2.FromAngle(delta.AngleRad, noisyRange);
        }
        else
        {
            noisy = new Vec2(
                truePos.X + world.Rng.NextGaussian(0.0, sigma),
                truePos.Y + world.Rng.NextGaussian(0.0, sigma));
        }

        return new Vec2(
            System.Math.Clamp(noisy.X, 1000.0, world.Scenario.WidthM - 1000.0),
            System.Math.Clamp(noisy.Y, 1000.0, world.Scenario.HeightM - 1000.0));
    }

    private static void MarkFirstDetection(BattleWorld world, TeamId team)
    {
        if (team == TeamId.TeamA && world.FirstDetectionTeamAS < 0)
            world.FirstDetectionTeamAS = world.TimeS;
        else if (team == TeamId.TeamB && world.FirstDetectionTeamBS < 0)
            world.FirstDetectionTeamBS = world.TimeS;
    }
}
