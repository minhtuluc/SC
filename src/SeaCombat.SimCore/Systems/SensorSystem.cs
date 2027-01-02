using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public readonly record struct ObservedMunitionAssessment(
    double TrueMach,
    bool IsHypersonic,
    bool IsBallistic,
    bool IsCheapSlowDrone,
    bool IsLowManeuver,
    UnitState? PredictedTargetShip,
    double PredictedTargetDistM,
    double EstDiveTriggerRangeM);

public static class SensorSystem
{
    public static ObservedMunitionAssessment AssessMunition(
        BattleWorld world,
        MunitionState m,
        IReadOnlyList<UnitState> friendlySurface)
    {
        var trueMach = Atmosphere.TrueMach(m.SpeedMps, m.Z);
        if (!world.Db.Constants.ObservableOnlyTewa)
        {
            var legTgt = world.GetUnit(m.TargetUnitId);
            if (legTgt is not null && (!legTgt.IsAlive || legTgt.Spec.Domain != Domain.Surface))
                legTgt = null;
            var legDist = Vec2.Distance(m.Pos, m.TargetPos);
            var legDive = m.Spec.Phases.Count > 1 ? m.Spec.Phases[^1].TriggerRangeM : 0.0;
            var legCheap = m.Spec.Type == WeaponType.OwaUav && m.Spec.AmmoCost <= 5.0;
            var legLowMan = m.Spec.EvasionRating <= 1 && m.Spec.TerminalManeuver == "none"
                            && !m.Spec.IsHypersonic && !m.Spec.IsBallistic;
            return new ObservedMunitionAssessment(
                trueMach,
                m.Spec.IsHypersonic,
                m.Spec.IsBallistic,
                legCheap,
                legLowMan,
                legTgt,
                legDist,
                legDive);
        }

        var isHypersonic = trueMach >= 4.95 || (m.DetectedBySbirs && (m.SpeedMps >= 1200.0 || m.Z >= 18000.0));
        var isBallistic = (m.Z >= 26000.0 && (trueMach >= 4.80 || System.Math.Abs(m.VzMps) >= 200.0))
                          || (m.DetectedBySbirs && m.Z >= 18000.0)
                          || (m.VzMps <= -400.0 && trueMach >= 4.80);
        var isCheapSlowDrone = !m.Spec.IsSubsurfaceWeapon
                               && m.SpeedMps <= 165.0
                               && m.Z < 5000.0
                               && (m.FlightTimeS >= 5.0 || m.TraveledM >= 1500.0);
        var isLowManeuver = !isHypersonic && !isBallistic && m.SpeedMps <= 320.0 && m.Z > 40.0;

        var vDir = Vec2.FromAngle(m.HeadingRad);
        UnitState? bestShip = null;
        var bestScore = double.MaxValue;
        var bestDist = double.MaxValue;
        for (var i = 0; i < friendlySurface.Count; i++)
        {
            var s = friendlySurface[i];
            if (!s.IsAlive || s.Spec.Domain != Domain.Surface) continue;
            var rel = s.Pos - m.Pos;
            var dist = rel.Length;
            var along = Vec2.Dot(rel, vDir);
            if (along < -1500.0) continue;
            var cross = System.Math.Abs(rel.X * vDir.Y - rel.Y * vDir.X);
            var angErr = System.Math.Atan2(cross, System.Math.Max(along, 1000.0));
            var inCorridor = dist <= 60000.0
                ? (angErr <= 0.55 || cross <= 14000.0 || (dist <= 20000.0 && along / System.Math.Max(dist, 1.0) >= 0.45))
                : (angErr <= 0.35 || cross <= 22000.0);
            if (!inCorridor) continue;
            var score = cross + 0.06 * System.Math.Max(0.0, along);
            if (score < bestScore)
            {
                bestScore = score;
                bestShip = s;
                bestDist = dist;
            }
        }

        var estDiveTriggerRangeM = System.Math.Clamp(m.Z * 1.25, 35000.0, 85000.0);
        return new ObservedMunitionAssessment(
            trueMach,
            isHypersonic,
            isBallistic,
            isCheapSlowDrone,
            isLowManeuver,
            bestShip,
            bestDist,
            estDiveTriggerRangeM);
    }

    public static bool IsAirThreatClosingOnUnit(BattleWorld world, MunitionState s, UnitState u, double maxRangeM)
    {
        var dist = Vec2.Distance(u.Pos, s.Pos);
        if (dist > maxRangeM) return false;
        if (!world.Db.Constants.ObservableOnlyTewa)
            return s.TargetUnitId == u.Id;

        if (s.TargetUnitId == u.Id
            && (s.SeekerLocked
                || s.Spec.SeekerType is SeekerType.Sarh or SeekerType.Beam
                || (dist <= 25000.0 && s.Spec.SeekerType is SeekerType.Arh or SeekerType.DatalinkCec or SeekerType.Dual)))
        {
            return true;
        }

        var vDir = Vec2.FromAngle(s.HeadingRad);
        var rel = u.Pos - s.Pos;
        var normDist = System.Math.Max(dist, 1.0);
        var along = Vec2.Dot(rel, vDir);
        var closing = along / normDist;
        var cross = System.Math.Abs(rel.X * vDir.Y - rel.Y * vDir.X);
        return closing >= 0.65 && (cross <= 12000.0 || System.Math.Atan2(cross, System.Math.Max(along, 1000.0)) <= 0.35);
    }

    public static bool IsShipInThreatCorridor(MunitionState m, UnitState ship)
    {
        var vDir = Vec2.FromAngle(m.HeadingRad);
        var rel = ship.Pos - m.Pos;
        var dist = rel.Length;
        var along = Vec2.Dot(rel, vDir);
        if (along < -1500.0) return false;
        var cross = System.Math.Abs(rel.X * vDir.Y - rel.Y * vDir.X);
        var angErr = System.Math.Atan2(cross, System.Math.Max(along, 1000.0));
        return dist <= 60000.0
            ? (angErr <= 0.55 || cross <= 14000.0 || (dist <= 20000.0 && along / System.Math.Max(dist, 1.0) >= 0.45))
            : (angErr <= 0.35 || cross <= 22000.0);
    }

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
            bandMult = sensor.IsVhfOrUhf
                ? System.Math.Max(sensor.StealthBonusMult, 1.40)
                : (sensor.IsLBand ? System.Math.Max(sensor.StealthBonusMult, 1.15) : sensor.StealthBonusMult);
        }

        var c = world.Db.Constants;
        var evalPos = new Vec2(targetX, targetY);
        var seaState = world.EffectiveSeaStateAt(evalPos);
        var clutterMult = 1.0;
        if (targetAltM <= 50.0)
            clutterMult = System.Math.Max(0.60, 1.0 - 0.055 * seaState);

        // Sea-skimming multipath interference (destructive interference over wave crests <= 20m)
        var multipathMult = (targetDomain == Domain.Air && targetAltM <= 20.0) ? c.SeaSkimMultipathMult : 1.0;

        // Look-down sea clutter penalty for non-AEW airborne X/S-band radars trying to spot small sea-skimmers or small surface craft
        var lookDownMult = 1.0;
        var isAewRadar = sensor.IsVhfOrUhf || observer.Spec.IsAew;
        if (observer.Spec.Domain == Domain.Air && !isAewRadar && targetDomain == Domain.Air && targetAltM <= 30.0 && targetRcsM2 < 0.25)
            lookDownMult = c.LookDownNonAewClutterMult;
        if (observer.Spec.Domain == Domain.Air && !isAewRadar && targetDomain == Domain.Surface && targetRcsM2 <= 10.0)
            lookDownMult *= System.Math.Max(0.28, 0.55 - 0.05 * seaState);

        var jamMult = jamSum > 0.0
            ? System.Math.Max(0.30, 1.0 / System.Math.Sqrt(System.Math.Sqrt(1.0 + jamSum)))
            : 1.0;

        var damageMult = observer.SensorHealthRatio < 0.5 ? 0.60 : 1.0;

        // Storm rain-clutter attenuation (X-band heavily attenuated by heavy precipitation)
        var obsWeather = world.EffectiveWeatherAt(observer.Pos);
        var tgtWeather = world.EffectiveWeatherAt(evalPos);
        var worstWeather = obsWeather > tgtWeather ? obsWeather : tgtWeather;
        if (world.Scenario.DiurnalCycle is { Enabled: true } dc && obsAlt <= 80.0 && targetAltM <= 60.0 && worstWeather != WeatherType.Storm)
        {
            var nf = world.EffectiveNightFactor();
            if (nf > 0.0)
                horizon *= 1.0 + nf * (dc.NightDuctingBonusMult - 1.0);
        }
        var rainMult = 1.0;
        if (worstWeather == WeatherType.Storm)
        {
            rainMult = sensor.IsXBand ? 0.84 : (sensor.IsSOrCBand ? 0.94 : 1.0);
        }

        var refRcs = System.Math.Max(sensor.RefRcsM2, 0.01);
        var rcsRatio = System.Math.Max(targetRcsM2, 0.001) / refRcs;
        var rawRange = sensor.MaxRangeM * System.Math.Sqrt(System.Math.Sqrt(rcsRatio)) * bandMult * clutterMult * multipathMult * lookDownMult * jamMult * damageMult * rainMult;
        rawRange = System.Math.Min(rawRange, sensor.MaxRangeM * 1.10);

        return System.Math.Min(horizon, rawRange);
    }

    public static double ComputeIrRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, double targetAltM, double targetIrSig, double targetMach, Vec2? targetPos = null)
    {
        var weatherMult = world.EffectiveIrWeatherMultAt(observer.Pos, targetPos ?? observer.Pos);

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
        var ambientNl = world.EffectiveAmbientNoiseDbAt(target.Pos) + 1.5 * world.EffectiveSeaStateAt(target.Pos);
        var obsKt = observer.SpeedMps * Kinematics.MpsToKnot;
        var selfNoise = observer.Spec.Domain == Domain.Air
            ? 0.0
            : c.SelfNoiseSlope * System.Math.Max(0.0, obsKt - c.SelfNoiseThresholdKt);
        if (sensor.Type == SensorType.TowedSonar)
            selfNoise *= c.TowedSonarSelfNoiseMult;

        var diBonus = sensor.Type == SensorType.TowedSonar
            ? c.TowedSonarDiBonusDb
            : (observer.Spec.Domain == Domain.Subsurface ? c.SubSonarDiBonusDb : 0.0);

        var bafflePenalty = 0.0;
        if (observer.Spec.Domain == Domain.Subsurface && !observer.TowedSonarDeployed && sensor.Type != SensorType.TowedSonar)
        {
            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(observer.HeadingRad, observer.Pos, target.Pos)) * 180.0 / System.Math.PI;
            if (relDeg > 180.0 - c.BaffleHalfAngleDeg)
                bafflePenalty = c.BafflePenaltyDb;
        }

        var thermoMult = ComputeThermoclineMultiplier(world, observer, sensor, target);
        var snrDb = sl - ambientNl - selfNoise - bafflePenalty + diBonus + (sensor.Sensitivity - 1.0) * c.PassiveSonarSensGainDb - c.PassiveSonarSnrOffsetDb;
        var range = c.PassiveSonarRefRangeM * System.Math.Pow(10.0, snrDb / 20.0) * thermoMult;

        if (observer.SensorHealthRatio < 0.5) range *= 0.60;
        return System.Math.Clamp(range, 0.0, sensor.MaxRangeM);
    }

    public static double ComputeActiveSonarRangeM(BattleWorld world, UnitState observer, SensorSpec sensor, UnitState target)
    {
        if (target.Spec.Domain != Domain.Subsurface) return 0.0;
        var c = world.Db.Constants;

        var thermoMult = ComputeThermoclineMultiplier(world, observer, sensor, target);
        var seaStateMult = System.Math.Max(0.75, 1.0 - 0.04 * System.Math.Max(0, world.EffectiveSeaStateAt(target.Pos) - 2));
        var obsKt = observer.SpeedMps * Kinematics.MpsToKnot;
        var speedMult = observer.Spec.Domain == Domain.Air
            ? 1.0
            : System.Math.Max(0.55, 1.0 - 0.025 * System.Math.Max(0.0, obsKt - c.SelfNoiseThresholdKt));
        var tsDiff = target.Spec.TargetStrengthDb - sensor.RefTsDb;
        var reverbMult = world.EffectiveActiveSonarReverbMultAt(target.Pos);
        var range = c.ActiveSonarRefRangeM * System.Math.Pow(10.0, tsDiff / 20.0) * sensor.Sensitivity * thermoMult * seaStateMult * speedMult * reverbMult;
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

        var ambientNl = world.EffectiveAmbientNoiseDbAt(torp.Pos) + 1.5 * world.EffectiveSeaStateAt(torp.Pos);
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
        var depth = world.EffectiveWaterDepthAt(torp.Pos);
        var thermo = world.EffectiveThermoclineAt(torp.Pos);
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
        var depth = world.EffectiveWaterDepthAt(target.Pos);
        var thermo = world.EffectiveThermoclineAt(target.Pos);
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
                var subDetector = world.GetUnit(track.DetectedByUnitId);
                if (subDetector is not null && Vec2.Distance(subDetector.Pos, reader.Pos) > 180000.0)
                    return TrackLevel.Undetected;
            }
            return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
        }

        var effTier = track.SourceCecTier == 0 ? readerCec : System.Math.Max(readerCec, track.SourceCecTier);
        var enemyTeam = reader.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
        if (world.TimeS < track.SharedAvailableAtS)
            return TrackLevel.Undetected;
        double commsJam;
        if (world.CachedReaderCommsJam is { } jamCache)
        {
            if (!jamCache.TryGetValue(reader.Id, out commsJam))
            {
                commsJam = ComputeCommsJamOnPoint(world, reader.Pos, enemyTeam);
                jamCache[reader.Id] = commsJam;
            }
        }
        else
        {
            commsJam = ComputeCommsJamOnPoint(world, reader.Pos, enemyTeam);
        }
        var shareDelayBonus = 0.0;
        if (commsJam >= 1.2)
        {
            effTier = System.Math.Min(3, effTier + 1);
            shareDelayBonus += 6.0;
        }

        var detector = track.SourceCecTier > 0 ? world.GetUnit(track.DetectedByUnitId) : null;
        if (detector is not null && detector.Id != reader.Id && world.Scenario.StrictFogOfWar)
        {
            var detAlt = detector.Spec.Domain == Domain.Air ? System.Math.Max(detector.Z, 20.0) : System.Math.Max(detector.Spec.DefaultAltitudeM, 15.0);
            var rdrAlt = reader.Spec.Domain == Domain.Air ? System.Math.Max(reader.Z, 20.0) : System.Math.Max(reader.Spec.DefaultAltitudeM, 15.0);
            var directLos = System.Math.Max(60000.0, Kinematics.RadarHorizonMeters(detAlt, rdrAlt) * 1.15);
            if (Vec2.Distance(detector.Pos, reader.Pos) > directLos)
            {
                bool hasRelay;
                if (world.CachedRelayPair is { } pairCache)
                {
                    var key = (detector.Id, reader.Id);
                    if (!pairCache.TryGetValue(key, out hasRelay))
                    {
                        hasRelay = HasAirborneDatalinkRelay(world, reader.Team, detector.Pos, reader.Pos, enemyTeam);
                        pairCache[key] = hasRelay;
                    }
                }
                else
                {
                    hasRelay = HasAirborneDatalinkRelay(world, reader.Team, detector.Pos, reader.Pos, enemyTeam);
                }
                if (!hasRelay)
                {
                    if (world.IsCecBlackout(reader.Team))
                        return TrackLevel.Undetected;
                    if (world.TimeS < track.SharedAvailableAtS + 14.0 + shareDelayBonus)
                        return TrackLevel.Undetected;
                    return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
                }
            }
        }

        if (world.TimeS < track.SharedAvailableAtS + shareDelayBonus)
            return TrackLevel.Undetected;

        if (effTier == 1)
            return track.Level;
        if (effTier == 2)
            return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);

        if (track.SourceCecTier > 0 && detector is not null && Vec2.Distance(detector.Pos, reader.Pos) > 180000.0)
            return TrackLevel.Undetected;
        return (TrackLevel)System.Math.Min((int)track.Level, (int)TrackLevel.Coarse);
    }

    public static bool HasAirborneDatalinkRelay(BattleWorld world, TeamId team, Vec2 posA, Vec2 posB, TeamId enemyTeam)
    {
        if (world.CachedUnjammedAirRelays?[(int)team] is { } cached)
        {
            foreach (var (relay, _, relayLosSq) in cached)
            {
                var dxA = relay.Pos.X - posA.X;
                var dyA = relay.Pos.Y - posA.Y;
                if (dxA * dxA + dyA * dyA > relayLosSq) continue;
                var dxB = relay.Pos.X - posB.X;
                var dyB = relay.Pos.Y - posB.Y;
                if (dxB * dxB + dyB * dyB <= relayLosSq)
                    return true;
            }
            return false;
        }
        foreach (var relay in world.Units)
        {
            if (!relay.IsOperational || relay.Team != team || relay.Spec.Domain != Domain.Air) continue;
            if (relay.AirState == AirMissionState.Rearming || relay.Z < 3000.0) continue;
            var relayLos = Kinematics.RadarHorizonMeters(relay.Z, 20.0) * 1.15;
            if (Vec2.Distance(relay.Pos, posA) > relayLos || Vec2.Distance(relay.Pos, posB) > relayLos) continue;
            if (ComputeCommsJamOnPoint(world, relay.Pos, enemyTeam) >= 1.8) continue;
            return true;
        }
        return false;
    }

    public static void Update(BattleWorld world, bool runUnitScan = true, double unitScanDt = -1.0)
    {
        world.BuildJammerCaches();
        try
        {
            UpdateCore(world, runUnitScan, unitScanDt);
        }
        finally
        {
            world.ClearPhaseCaches();
        }
    }

    private static void UpdateCore(BattleWorld world, bool runUnitScan, double unitScanDt)
    {
        var c = world.Db.Constants;
        var dt = world.Dt;
        var scanDt = unitScanDt > 0.0 ? unitScanDt : dt;

        // 1. Dead-Reckoning Area of Uncertainty (DR AoU) decay + Authentic Strict-FOW BDA confirmation
        foreach (var table in world.Tracks)
        {
            var enemyTeam = table.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            if (world.Scenario.StrictFogOfWar)
            {
                foreach (var enemy in world.Units)
                {
                    if (enemy.Team != enemyTeam) continue;
                    if (!(enemy.IsSunk || enemy.IsMissionKilled) || enemy.HasBdaPendingOrConfirmed) continue;
                    if (world.TimeS < enemy.NeutralizedAtS + 25.0) continue;
                    if (!enemy.EverDetected && !table.UnitTracks.ContainsKey(enemy.Id)) continue;
                    if (HasSensorCoverageForBda(world, table.Team, enemy))
                    {
                        enemy.MissionKillConfirmedAtS = world.TimeS;
                        if (table.UnitTracks.TryGetValue(enemy.Id, out var bdaTr))
                            bdaTr.IsMissionKilledObserved = true;
                    }
                }
            }

            var expired = new List<int>();
            foreach (var (id, tr) in table.UnitTracks)
            {
                var maxDrS = tr.Domain == Domain.Air ? 20.0 : System.Math.Min(420.0, System.Math.Max(180.0, world.GetEffectiveSatRevisitS(table.Team) + 30.0));
                if (tr.IsFalseGhost)
                {
                    // Ghost tracks are managed by UpdateDrfmSpoofing
                    continue;
                }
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

            var expiredHist = new List<int>();
            foreach (var (tid, hist) in table.EsmBearingHistory)
            {
                hist.RemoveAll(h => world.TimeS - h.TimeS > 15.0);
                if (hist.Count == 0) expiredHist.Add(tid);
            }
            foreach (var tid in expiredHist)
                table.EsmBearingHistory.Remove(tid);

            table.FlamingDatums.RemoveAll(d => world.TimeS - d.TimeS > 360.0);
        }

        // Expire stale surface radar illumination flags on incoming munitions
        foreach (var m in world.Munitions)
        {
            if (m.IsActive && m.LastSurfaceRadarSeenS >= 0.0 && world.TimeS - m.LastSurfaceRadarSeenS > 3.5)
                m.DetectedBySurfaceRadar = false;
        }

        // 1a. DRFM radar spoofing ghost lifecycle & generation
        UpdateDrfmSpoofing(world);

        // 1b. Active deployable sonobuoy passive scanning (below thermocline, zero self-noise!)
        world.Sonobuoys.RemoveAll(b => world.TimeS >= b.ExpiresAtS);
        if (runUnitScan && world.Sonobuoys.Count > 0)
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
                        if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, b.Pos, 0.0, tgt.Pos, 0.0, acousticOnly: true)) continue;
                        var localNl = world.EffectiveAmbientNoiseDbAt(b.Pos) + 1.5 * world.EffectiveSeaStateAt(b.Pos);
                        var snrDb = sl - localNl + (b.Sensitivity - 1.0) * c.PassiveSonarSensGainDb - c.SonobuoySnrOffsetDb;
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
                        var lvl = (hearingBuoys >= 2 && bestDist <= bestRange * 0.45) || bestDist <= 2200.0
                            ? TrackLevel.FireControl
                            : (hearingBuoys >= 2 || bestDist <= System.Math.Min(bestRange * 0.35, 3500.0)
                                ? TrackLevel.Coarse
                                : TrackLevel.BearingOnly);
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
                            IsMissionKilledObserved = world.Scenario.StrictFogOfWar
                                ? (tgt.IsSunk || tgt.IsMissionKilled) && world.TimeS >= tgt.MissionKillConfirmedAtS
                                : tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS),
                            DetectedByUnitId = -1000 - bestBuoyId,
                            SourceCecTier = 1,
                            FirstDetectedS = existing is not null ? existing.FirstDetectedS : world.TimeS,
                            SharedAvailableAtS = existing is not null ? existing.SharedAvailableAtS : world.TimeS + 0.5,
                            ObservedRoleClass = "sub",
                            IsDeadReckoned = false
                        };
                    }
                }
            }
        }

        // 1c. High-altitude / ballistic missile launch early warning (SBIRS/OPIR):
        // alerts radars & evasion, does NOT grant SAM fire-control lock (DetectedBySurfaceRadar remains false!)
        if (world.Scenario.EnableSbirsWarning)
        {
            foreach (var m in world.Munitions)
            {
                if (!m.IsActive || m.IsInterceptor || m.IsAntiAirUnitSam) continue;
                if (!(m.Spec.IsBallistic || m.Spec.IsHypersonic) || m.Z < 10000.0 || m.FlightTimeS < 12.0) continue;

                var enemyTeam = m.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
                var eTable = world.Tracks[(int)enemyTeam];
                if (eTable.DetectedMunitionIds.Add(m.Id))
                {
                    m.DetectedBySbirs = true;
                    if (!eTable.MunitionFirstSeenS.ContainsKey(m.Id))
                        eTable.MunitionFirstSeenS[m.Id] = world.TimeS;
                    if (!m.DetectedByEnemy)
                    {
                        m.DetectedByEnemy = true;
                        m.FirstDetectedTimeS = world.TimeS;
                    }
                    eTable.HasObservedHypersonicThreat = true;
                    world.LogEvent("sbirs_warning", enemyTeam, $"SBIRS launch warning: {m.Spec.Id} climbing through {m.Z / 1000.0:F1} km");
                }
            }
        }

        // 2. Satellite ISR sweeps (off-map, gives Coarse Track on surface ships)
        if (world.Scenario.EnableSatIsr)
        {
            CheckSatelliteSweep(world, TeamId.TeamA);
            CheckSatelliteSweep(world, TeamId.TeamB);
        }

        // 3. Unit-to-unit sensing (pre-partitioned & jammer-hoisted; skip target allocation & targetGrid when !runUnitScan)
        var hostileMunitionsByTeam = new[] { new List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>(), new List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>() };
        foreach (var m in world.Munitions)
        {
            if (!m.IsActive || m.IsInterceptor) continue;
            if (!m.Spec.IsSubsurfaceWeapon)
            {
                var mach = Atmosphere.TrueMach(m.SpeedMps, m.Z);
                var eff = System.Math.Max(m.Spec.IrSignature, 0.05) * (1.0 + 0.6 * System.Math.Pow(System.Math.Max(0.0, mach - 1.0), 2.0));
                var canEsm = !m.IsAntiAirUnitSam && m.SeekerLocked && m.Spec.SeekerType is SeekerType.Arh or SeekerType.Dual;
                hostileMunitionsByTeam[(int)m.Team].Add((m, mach, System.Math.Sqrt(eff), canEsm));
            }
            else
            {
                hostileMunitionsByTeam[(int)m.Team].Add((m, 0.0, 0.0, false));
            }
        }
        var irWeatherMult = (world.EffectiveWeather() switch
        {
            WeatherType.Overcast => c.IrWeatherOvercast,
            WeatherType.Storm => c.IrWeatherStorm,
            _ => c.IrWeatherClear
        }) * world.EffectiveNightIrContrastMult();

        // Lightweight 2D spatial cell grid broadphase for large theaters (>= 150 units)
        var useSpatialGrid = world.Units.Count >= 150;
        const double GridCellSizeM = 250000.0;
        var gridCols = 1;
        var gridRows = 1;
        List<UnitState>[]? aliveTargetsByTeam = null;
        var sqrtMaxTgtEffIr = 1.0;
        List<UnitState>?[][]? targetGrid = null;
        List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>?[][]? munGrid = null;
        var maxMunSqrtIr = new double[2];
        var queryCandidates = (useSpatialGrid && runUnitScan) ? new List<UnitState>(64) : null;
        var queryMunCandidates = useSpatialGrid ? new List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>(32) : null;

        if (runUnitScan)
        {
            aliveTargetsByTeam = new[] { new List<UnitState>(), new List<UnitState>() };
            foreach (var u in world.Units)
            {
                if (!u.IsAlive) continue;
                if (u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Rearming) continue;
                aliveTargetsByTeam[(int)u.Team].Add(u);
            }
            var maxTgtEffIr = 0.05;
            for (var ti = 0; ti <= 1; ti++)
            {
                foreach (var t in aliveTargetsByTeam[ti])
                {
                    var mach = t.SpeedMps / Kinematics.SeaLevelMachMps;
                    var eff = System.Math.Max(t.Spec.IrSignature, 0.05) * (1.0 + 0.6 * System.Math.Pow(System.Math.Max(0.0, mach - 1.0), 2.0));
                    if (eff > maxTgtEffIr) maxTgtEffIr = eff;
                }
            }
            sqrtMaxTgtEffIr = System.Math.Sqrt(maxTgtEffIr);
        }

        if (useSpatialGrid)
        {
            gridCols = System.Math.Max(1, (int)System.Math.Ceiling(world.Scenario.WidthM / GridCellSizeM) + 1);
            gridRows = System.Math.Max(1, (int)System.Math.Ceiling(world.Scenario.HeightM / GridCellSizeM) + 1);
            if (runUnitScan && aliveTargetsByTeam is not null)
                targetGrid = new List<UnitState>?[2][];
            munGrid = new List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>?[2][];
            for (var ti = 0; ti <= 1; ti++)
            {
                if (runUnitScan && targetGrid is not null && aliveTargetsByTeam is not null)
                {
                    var buckets = new List<UnitState>?[gridCols * gridRows];
                    targetGrid[ti] = buckets;
                    foreach (var t in aliveTargetsByTeam[ti])
                    {
                        var cx = System.Math.Clamp((int)(t.Pos.X / GridCellSizeM), 0, gridCols - 1);
                        var cy = System.Math.Clamp((int)(t.Pos.Y / GridCellSizeM), 0, gridRows - 1);
                        var cellIdx = cy * gridCols + cx;
                        buckets[cellIdx] ??= new List<UnitState>(8);
                        buckets[cellIdx]!.Add(t);
                    }
                }

                var mList = hostileMunitionsByTeam[ti];
                if (mList.Count >= 20)
                {
                    var mBuckets = new List<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)>?[gridCols * gridRows];
                    munGrid[ti] = mBuckets;
                    var maxSqrt = 0.0;
                    for (var mi = 0; mi < mList.Count; mi++)
                    {
                        var item = mList[mi];
                        if (item.SqrtEffIr > maxSqrt) maxSqrt = item.SqrtEffIr;
                        var cx = System.Math.Clamp((int)(item.Mun.Pos.X / GridCellSizeM), 0, gridCols - 1);
                        var cy = System.Math.Clamp((int)(item.Mun.Pos.Y / GridCellSizeM), 0, gridRows - 1);
                        var cellIdx = cy * gridCols + cx;
                        mBuckets[cellIdx] ??= new List<(MunitionState, double, double, bool)>(8);
                        mBuckets[cellIdx]!.Add(item);
                    }
                    maxMunSqrtIr[ti] = maxSqrt;
                }
            }
        }

        foreach (var obs in world.Units)
        {
            if (!obs.IsOperational && obs.SensorHealthRatio <= 0.01) continue;
            if (!obs.IsAlive) continue;
            if (obs.Spec.Domain == Domain.Air && obs.AirState == AirMissionState.Rearming) continue;
            if (obs.Sensors.Count == 0 && obs.Spec.Domain != Domain.Air) continue;

            var teamIdx = (int)obs.Team;
            var table = world.Tracks[teamIdx];
            var enemyTeam = obs.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var enemyTargets = aliveTargetsByTeam?[(int)enemyTeam] ?? (IReadOnlyList<UnitState>)Array.Empty<UnitState>();
            var enemyMunitions = hostileMunitionsByTeam[(int)enemyTeam];
            if (!runUnitScan && enemyMunitions.Count == 0) continue;

            var obsJamPower = obs.RadarActive ? ComputeJamOnObserver(world, obs, enemyTeam) : 0.0;
            var obsDamageMult = obs.SensorHealthRatio < 0.5 ? 0.60 : 1.0;
            var obsMaxSonarRange = 0.0;
            var obsMaxTgtNoEsmRange = 0.0;
            var obsMaxTgtEsmRange = 0.0;
            var obsMaxMunRadarRwrRange = obs.Spec.Domain == Domain.Air ? 75000.0 : 0.0;
            var obsMaxMunEsmRange = 0.0;
            var obsMaxMunEoIrBase = 0.0;
            foreach (var s in obs.Sensors)
            {
                if (s.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar or SensorType.Sonobuoy)
                {
                    if (s.MaxRangeM > obsMaxSonarRange) obsMaxSonarRange = s.MaxRangeM;
                    if (s.MaxRangeM > obsMaxTgtNoEsmRange) obsMaxTgtNoEsmRange = s.MaxRangeM;
                }
                else if (s.Type == SensorType.ActiveRadar)
                {
                    if (!obs.RadarActive) continue;
                    var r = s.MaxRangeM * 1.10;
                    if (r > obsMaxTgtNoEsmRange) obsMaxTgtNoEsmRange = r;
                    if (r > obsMaxMunRadarRwrRange) obsMaxMunRadarRwrRange = r;
                }
                else if (s.Type == SensorType.EoIr)
                {
                    var rt = s.MaxRangeM * sqrtMaxTgtEffIr * irWeatherMult * obsDamageMult;
                    if (rt > obsMaxTgtNoEsmRange) obsMaxTgtNoEsmRange = rt;
                    var rmBase = s.MaxRangeM * irWeatherMult * obsDamageMult;
                    if (rmBase > obsMaxMunEoIrBase) obsMaxMunEoIrBase = rmBase;
                }
                else if (s.Type == SensorType.PassiveEsm)
                {
                    if (s.MaxRangeM > obsMaxTgtEsmRange) obsMaxTgtEsmRange = s.MaxRangeM;
                    if (s.MaxRangeM > obsMaxMunEsmRange) obsMaxMunEsmRange = s.MaxRangeM;
                }
                else
                {
                    if (s.MaxRangeM > obsMaxTgtNoEsmRange) obsMaxTgtNoEsmRange = s.MaxRangeM;
                    if (s.MaxRangeM > obsMaxMunRadarRwrRange) obsMaxMunRadarRwrRange = s.MaxRangeM;
                }
            }

            var obsMaxTgtWithEsmRange = System.Math.Max(obsMaxTgtNoEsmRange, obsMaxTgtEsmRange);
            var obsMaxTgtNoEsmRangeSq = obsMaxTgtNoEsmRange * obsMaxTgtNoEsmRange;
            var obsMaxTgtWithEsmRangeSq = obsMaxTgtWithEsmRange * obsMaxTgtWithEsmRange;
            var obsMaxSonarRangeSq = obsMaxSonarRange * obsMaxSonarRange;
            var obsMaxMunRadarEsmRange = System.Math.Max(obsMaxMunRadarRwrRange, obsMaxMunEsmRange);

            var activePingDue = obs.ActiveSonarOn && world.TimeS >= obs.NextActivePingS;
            var didActivePing = false;

            if (runUnitScan)
            {
            IReadOnlyList<UnitState> targetsToCheck = enemyTargets;
            if (useSpatialGrid && targetGrid is not null && queryCandidates is not null)
            {
                var obsQueryR = activePingDue
                    ? System.Math.Max(obsMaxTgtWithEsmRange, obsMaxSonarRange * System.Math.Max(1.0, c.ActiveSonarCounterDetectMult))
                    : obsMaxTgtWithEsmRange;
                if (obsQueryR <= 0.0)
                {
                    targetsToCheck = Array.Empty<UnitState>();
                }
                else
                {
                    queryCandidates.Clear();
                    var minCx = System.Math.Clamp((int)((obs.Pos.X - obsQueryR) / GridCellSizeM), 0, gridCols - 1);
                    var maxCx = System.Math.Clamp((int)((obs.Pos.X + obsQueryR) / GridCellSizeM), 0, gridCols - 1);
                    var minCy = System.Math.Clamp((int)((obs.Pos.Y - obsQueryR) / GridCellSizeM), 0, gridRows - 1);
                    var maxCy = System.Math.Clamp((int)((obs.Pos.Y + obsQueryR) / GridCellSizeM), 0, gridRows - 1);
                    var buckets = targetGrid[(int)enemyTeam];
                    for (var cy = minCy; cy <= maxCy; cy++)
                    {
                        var rowOff = cy * gridCols;
                        for (var cx = minCx; cx <= maxCx; cx++)
                        {
                            var cell = buckets[rowOff + cx];
                            if (cell is not null)
                                queryCandidates.AddRange(cell);
                        }
                    }
                    if (queryCandidates.Count > 1)
                        queryCandidates.Sort(static (a, b) => a.Id.CompareTo(b.Id));
                    targetsToCheck = queryCandidates;
                }
            }

            foreach (var tgt in targetsToCheck)
            {
                var dxT = tgt.Pos.X - obs.Pos.X;
                var dyT = tgt.Pos.Y - obs.Pos.Y;
                var distSqT = dxT * dxT + dyT * dyT;
                var canEsmTgt = (tgt.RadarActive || tgt.JammingActive) && tgt.Spec.Domain != Domain.Subsurface;
                var maxTgtSq = canEsmTgt ? obsMaxTgtWithEsmRangeSq : obsMaxTgtNoEsmRangeSq;
                if (!activePingDue && distSqT > maxTgtSq) continue;
                var dist = System.Math.Sqrt(distSqT);

                foreach (var sensor in obs.Sensors)
                {
                    if (sensor.Type == SensorType.ActiveRadar)
                    {
                        if (!obs.RadarActive || tgt.Spec.Domain == Domain.Subsurface && !tgt.IsSnorkeling) continue;
                        if (dist > sensor.MaxRangeM * 1.10) continue;
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : (tgt.IsSnorkeling ? 2.0 : tgt.Spec.DefaultAltitudeM);
                        var effR = ComputeEffectiveRadarRangeM(world, obs, sensor, tgt.Pos.X, tgt.Pos.Y, tgtAlt, tgt.EffectiveRcsM2(c.SnorkelRcsM2), tgt.Spec.Domain == Domain.Surface ? Domain.Surface : (tgt.Spec.Domain == Domain.Subsurface ? Domain.Surface : tgt.Spec.Domain), obsJamPower);
                        if (dist > effR) continue;
                        var obsAltR = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
                        if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAltR, tgt.Pos, tgtAlt)) continue;
                        if (DetectProbCheck(world, dist, effR, sensor.ScanRateHz, scanDt))
                        {
                            var lvl = sensor.MaxTrackLevel;
                            // VHF/UHF caps at Coarse Track
                            if (sensor.Band is "vhf" or "uhf" && lvl > TrackLevel.Coarse)
                                lvl = TrackLevel.Coarse;
                            // Non-fire-control airborne radars (e.g., SAR/HALE UAVs) cap at Coarse beyond standoff
                            if (sensor.FireControlChannels == 0 && lvl > TrackLevel.Coarse
                                && ((tgt.Spec.Domain == Domain.Air && dist > 160000.0) || (tgt.Spec.Domain == Domain.Surface && dist > 120000.0)))
                            {
                                lvl = TrackLevel.Coarse;
                            }
                            else if (sensor.FireControlChannels == 0 && dist > 160000.0 && lvl > TrackLevel.Coarse)
                            {
                                var existing = table.UnitTracks.GetValueOrDefault(tgt.Id);
                                if (existing is null || world.TimeS - existing.FirstDetectedS < 12.0)
                                    lvl = TrackLevel.Coarse;
                            }
                            // Airborne long-range surface-search radars require dwell time to refine Coarse -> FireControl (longer in Storm)
                            if (obs.Spec.Domain == Domain.Air && tgt.Spec.Domain == Domain.Surface && dist > 180000.0 && lvl > TrackLevel.Coarse)
                            {
                                var dwellReq = world.EffectiveWeatherAt(tgt.Pos) == WeatherType.Storm ? 25.0 : 15.0;
                                var existing = table.UnitTracks.GetValueOrDefault(tgt.Id);
                                if (existing is null || world.TimeS - existing.FirstDetectedS < dwellReq)
                                    lvl = TrackLevel.Coarse;
                            }
                            var unc = lvl == TrackLevel.FireControl ? 40.0 : 1200.0;
                            if (obsJamPower > 0.6)
                                unc *= 1.0 + 1.8 * obsJamPower;
                            if (obsJamPower >= 1.5 && dist > 40000.0 && lvl > TrackLevel.Coarse)
                                lvl = TrackLevel.Coarse;
                            UpsertTrack(world, table, obs, tgt, lvl, unc);
                        }
                    }
                    else if (sensor.Type == SensorType.PassiveEsm)
                    {
                        if ((!tgt.RadarActive && !tgt.JammingActive) || tgt.Spec.Domain == Domain.Subsurface) continue;
                        if (dist > sensor.MaxRangeM) continue;
                        var obsAlt = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : tgt.Spec.DefaultAltitudeM;
                        var horizon = Kinematics.RadarHorizonMeters(obsAlt, tgtAlt);
                        var esmMult = System.Math.Clamp(c.EsmRangeMinMult + (sensor.Sensitivity - 1.0) * 0.8, c.EsmRangeMinMult, c.EsmRangeMaxMult);
                        var radarEmit = tgt.RadarActive ? tgt.MaxRadarRangeM * tgt.MaxRadarLpiFactor : 0.0;
                        var jamEmit = tgt.JammingActive ? 260000.0 * System.Math.Sqrt(System.Math.Max(tgt.Spec.DecoysEw.EwJamPower, 0.2)) : 0.0;
                        var emitRange = System.Math.Max(radarEmit, jamEmit);
                        var esmRange = System.Math.Min(sensor.MaxRangeM, System.Math.Min(horizon * 1.15, emitRange * esmMult));
                        if (dist > esmRange || esmRange <= 0) continue;
                        if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAlt, tgt.Pos, tgtAlt)) continue;
                        {
                            var bearing = (tgt.Pos - obs.Pos).AngleRad;
                            if (!table.EsmBearingHistory.TryGetValue(tgt.Id, out var hist))
                            {
                                hist = new List<(double BearingRad, Vec2 ObserverPos, double TimeS, int ObserverId)>();
                                table.EsmBearingHistory[tgt.Id] = hist;
                            }
                            var triangulated = false;
                            if (obs.Spec.CecTier <= 2 && !world.IsCecBlackout(obs.Team))
                            {
                                foreach (var prev in hist)
                                {
                                    var minBase = prev.ObserverId != obs.Id ? 15000.0 : 5000.0;
                                    var bdx = prev.ObserverPos.X - obs.Pos.X;
                                    var bdy = prev.ObserverPos.Y - obs.Pos.Y;
                                    var baseSq = bdx * bdx + bdy * bdy;
                                    if (baseSq < minBase * minBase) continue;
                                    var crossDeg = System.Math.Abs(Kinematics.NormalizeAngle(bearing - prev.BearingRad)) * 180.0 / System.Math.PI;
                                    if (crossDeg >= c.TriangulationMinDeg && crossDeg <= c.TriangulationMaxDeg)
                                    {
                                        var estPos = IntersectBearings(prev.ObserverPos, prev.BearingRad, obs.Pos, bearing) ?? tgt.Pos;
                                        estPos = new Vec2(
                                            System.Math.Clamp(estPos.X, 1000.0, world.Scenario.WidthM - 1000.0),
                                            System.Math.Clamp(estPos.Y, 1000.0, world.Scenario.HeightM - 1000.0));
                                        var isCoop = prev.ObserverId != obs.Id;
                                        UpsertTrack(world, table, obs, tgt, TrackLevel.Coarse, isCoop ? 2800.0 : 2200.0, estPosOverride: estPos, forceClassified: true);
                                        if (isCoop && (!table.LastEsmTriangulateLogS.TryGetValue(tgt.Id, out var lastLog) || world.TimeS - lastLog >= 360.0))
                                        {
                                            var baseline = System.Math.Sqrt(baseSq);
                                            table.LastEsmTriangulateLogS[tgt.Id] = world.TimeS;
                                            world.LogEvent("esm_triangulate", table.Team, $"Cooperative ESM triangulated {tgt.Callsign} (baseline {baseline / 1000.0:F1} km, cross {crossDeg:F0} deg)");
                                        }
                                        triangulated = true;
                                        break;
                                    }
                                }
                            }
                            var foundRecent = false;
                            var firstObsIdx = -1;
                            for (var hi = 0; hi < hist.Count; hi++)
                            {
                                var h = hist[hi];
                                if (h.ObserverId == obs.Id)
                                {
                                    if (firstObsIdx < 0) firstObsIdx = hi;
                                    if (world.TimeS - h.TimeS < 2.0)
                                    {
                                        foundRecent = true;
                                        break;
                                    }
                                }
                            }
                            if (!foundRecent)
                                hist.Add((bearing, obs.Pos, world.TimeS, obs.Id));
                            else if (firstObsIdx >= 0)
                                hist[firstObsIdx] = (bearing, obs.Pos, world.TimeS, obs.Id);
                            table.EsmBearings[tgt.Id] = (bearing, obs.Pos, world.TimeS);
                            if (!triangulated)
                                UpsertTrack(world, table, obs, tgt, TrackLevel.BearingOnly, 8000.0, forceClassified: true);
                        }
                    }
                    else if (sensor.Type == SensorType.EoIr)
                    {
                        if (tgt.Spec.Domain == Domain.Subsurface && !tgt.IsSnorkeling) continue;
                        var tgtAlt = tgt.Spec.Domain == Domain.Air ? tgt.Z : (tgt.IsSnorkeling ? 2.0 : tgt.Spec.DefaultAltitudeM);
                        var effR = ComputeIrRangeM(world, obs, sensor, tgtAlt, tgt.Spec.IrSignature, tgt.SpeedMps / Kinematics.SeaLevelMachMps, tgt.Pos);
                        if (dist > effR) continue;
                        var obsAltIr = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
                        if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAltIr, tgt.Pos, tgtAlt)) continue;
                        if (DetectProbCheck(world, dist, effR, sensor.ScanRateHz, scanDt))
                        {
                            UpsertTrack(world, table, obs, tgt, sensor.MaxTrackLevel, 100.0, forceClassified: true);
                        }
                    }
                    else if (sensor.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar or SensorType.Sonobuoy)
                    {
                        if (tgt.Spec.Domain == Domain.Air) continue;
                        if (sensor.Type == SensorType.TowedSonar && !obs.TowedSonarDeployed) continue;
                        if (sensor.Type == SensorType.DippingSonar && (obs.Z > 65.0 || obs.SpeedMps > 12.0)) continue;
                        if (!(activePingDue && tgt.Spec.Domain == Domain.Subsurface) && dist > sensor.MaxRangeM) continue;
                        if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, 0.0, tgt.Pos, 0.0, acousticOnly: true)) continue;

                        var pRange = ComputePassiveSonarRangeM(world, obs, sensor, tgt);
                        if (dist <= pRange && pRange > 0 && DetectProbCheck(world, dist, pRange, 0.35, scanDt))
                        {
                            var lvl = dist <= pRange * 0.45 && (ComputeThermoclineMultiplier(world, obs, sensor, tgt) >= 0.99 || tgt.Spec.Domain == Domain.Surface)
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
            }

            // 4. Detect incoming hostile munitions (Layer 1 of IAMD)
            IReadOnlyList<(MunitionState Mun, double TrueMach, double SqrtEffIr, bool CanPassiveEsm)> munsToCheck = enemyMunitions;
            if (useSpatialGrid && munGrid?[(int)enemyTeam] is { } mBuckets && queryMunCandidates is not null && enemyMunitions.Count >= 20)
            {
                var obsMunQueryR = System.Math.Max(
                    System.Math.Max(obsMaxMunRadarEsmRange, obsMaxSonarRange),
                    obsMaxMunEoIrBase * maxMunSqrtIr[(int)enemyTeam]);
                if (obsMunQueryR <= 0.0)
                {
                    munsToCheck = Array.Empty<(MunitionState, double, double, bool)>();
                }
                else
                {
                    queryMunCandidates.Clear();
                    var minCx = System.Math.Clamp((int)((obs.Pos.X - obsMunQueryR) / GridCellSizeM), 0, gridCols - 1);
                    var maxCx = System.Math.Clamp((int)((obs.Pos.X + obsMunQueryR) / GridCellSizeM), 0, gridCols - 1);
                    var minCy = System.Math.Clamp((int)((obs.Pos.Y - obsMunQueryR) / GridCellSizeM), 0, gridRows - 1);
                    var maxCy = System.Math.Clamp((int)((obs.Pos.Y + obsMunQueryR) / GridCellSizeM), 0, gridRows - 1);
                    for (var cy = minCy; cy <= maxCy; cy++)
                    {
                        var rowOff = cy * gridCols;
                        for (var cx = minCx; cx <= maxCx; cx++)
                        {
                            var cell = mBuckets[rowOff + cx];
                            if (cell is not null)
                                queryMunCandidates.AddRange(cell);
                        }
                    }
                    if (queryMunCandidates.Count > 1)
                        queryMunCandidates.Sort(static (a, b) => a.Mun.Id.CompareTo(b.Mun.Id));
                    munsToCheck = queryMunCandidates;
                }
            }
            foreach (var (m, mMach, mSqrtEffIr, mCanEsm) in munsToCheck)
            {
                var dxM = m.Pos.X - obs.Pos.X;
                var dyM = m.Pos.Y - obs.Pos.Y;
                var distSqM = dxM * dxM + dyM * dyM;
                if (m.Spec.IsSubsurfaceWeapon)
                {
                    if (obsMaxSonarRange <= 0.0 || distSqM > obsMaxSonarRangeSq) continue;
                }
                else
                {
                    var mNonIr = mCanEsm ? obsMaxMunRadarEsmRange : obsMaxMunRadarRwrRange;
                    var mBound = System.Math.Max(mNonIr, obsMaxMunEoIrBase * mSqrtEffIr);
                    if (distSqM > mBound * mBound) continue;
                }
                var dist = System.Math.Sqrt(distSqM);
                var detected = false;

                if (m.Spec.IsSubsurfaceWeapon)
                {
                    if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, 0.0, m.Pos, 0.0, acousticOnly: true))
                        continue;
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
                    var obsAltM = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
                    var mHorizon = Kinematics.RadarHorizonMeters(obsAltM, System.Math.Max(m.Z, 10.0));
                    if (world.TimeS < world.ActiveDuctingUntilS && obsAltM <= 80.0 && m.Z <= 60.0)
                        mHorizon *= world.Db.Incidents.EvaporationDuctHorizonMult;
                    if (dist > mHorizon) continue;
                    var mIslandBlocked = -1;
                    bool IsMunIslandBlocked()
                    {
                        if (mIslandBlocked < 0)
                            mIslandBlocked = TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAltM, m.Pos, System.Math.Max(m.Z, 5.0)) ? 1 : 0;
                        return mIslandBlocked == 1;
                    }
                    var jamPower = obsJamPower;
                    foreach (var s in obs.Sensors)
                    {
                        if (s.Type == SensorType.ActiveRadar && obs.RadarActive)
                        {
                            if (m.IsAntiAirUnitSam && obs.Spec.Domain == Domain.Air && s.FireControlChannels == 0
                                && !obs.Spec.IsAew)
                                continue;

                            var effR = ComputeEffectiveRadarRangeM(world, obs, s, m.Pos.X, m.Pos.Y, m.Z, m.Spec.RcsM2, Domain.Air, jamPower);
                            if (dist <= effR && !IsMunIslandBlocked() && DetectProbCheck(world, dist, effR, System.Math.Max(s.ScanRateHz, 1.0), dt))
                            {
                                detected = true;
                                if (obs.Spec.Domain == Domain.Surface)
                                {
                                    m.DetectedBySurfaceRadar = true;
                                    m.LastSurfaceRadarSeenS = world.TimeS;
                                }
                                break;
                            }
                        }
                        else if (s.Type == SensorType.EoIr)
                        {
                            var irHor = Kinematics.RadarHorizonMeters(obsAltM, m.Z);
                            var effR = System.Math.Min(irHor, s.MaxRangeM * mSqrtEffIr * world.EffectiveIrWeatherMultAt(obs.Pos, m.Pos) * obsDamageMult);
                            if (dist <= effR && !IsMunIslandBlocked() && DetectProbCheck(world, dist, effR, System.Math.Max(s.ScanRateHz, 1.0), dt))
                            {
                                detected = true;
                                if (obs.Spec.Domain == Domain.Surface)
                                {
                                    m.DetectedBySurfaceRadar = true;
                                    m.LastSurfaceRadarSeenS = world.TimeS;
                                }
                                break;
                            }
                        }
                        else if (s.Type == SensorType.PassiveEsm && !m.IsAntiAirUnitSam && m.SeekerLocked
                                 && m.Spec.SeekerType is SeekerType.Arh or SeekerType.Dual)
                        {
                            // Active offensive seeker pitbull alert via Passive ESM (IIR/ARM remain completely silent!)
                            var horizon = Kinematics.RadarHorizonMeters(obsAltM, System.Math.Max(m.Z, 5.0));
                            if (dist <= System.Math.Min(s.MaxRangeM, horizon) && !IsMunIslandBlocked())
                            {
                                detected = true;
                                break;
                            }
                        }
                    }

                    // Own-aircraft self-protection warning (RWR pitbull / SARH CW illumination / Beam illumination + helicopter optical/UV MAWS)
                    if (!detected && obs.Spec.Domain == Domain.Air && m.IsAntiAirUnitSam
                        && m.TargetUnitId == obs.Id && obs.SensorHealthRatio > 0.05)
                    {
                        var horizon = Kinematics.RadarHorizonMeters(System.Math.Max(obs.Z, 20.0), System.Math.Max(m.Z, 10.0));
                        var isActiveRfSeeker = m.Spec.SeekerType is SeekerType.Arh or SeekerType.DatalinkCec or SeekerType.Dual;
                        var rwrPitbull = isActiveRfSeeker && dist <= horizon && (dist <= 25000.0 || (m.SeekerLocked && dist <= 28000.0));
                        var rwrSarh = m.Spec.SeekerType == SeekerType.Sarh && dist <= System.Math.Min(horizon, 75000.0);
                        var rwrBeam = m.Spec.SeekerType == SeekerType.Beam && dist <= System.Math.Min(horizon, 45000.0);

                        var mawsRange = 16000.0 * world.EffectiveIrWeatherMultAt(obs.Pos, m.Pos);
                        var mawsWarn = obs.Spec.IsHeli && dist <= System.Math.Min(horizon, mawsRange);

                        if ((rwrPitbull || rwrSarh || rwrBeam || mawsWarn) && !IsMunIslandBlocked())
                        {
                            detected = true;
                        }
                    }
                }

                if (detected)
                {
                    var isObsHypOrBal = world.Db.Constants.ObservableOnlyTewa
                        ? (Atmosphere.TrueMach(m.SpeedMps, m.Z) >= 4.95 || m.Z >= 26000.0 || m.DetectedBySbirs)
                        : (m.Spec.IsHypersonic || m.Spec.IsBallistic);
                    if (isObsHypOrBal)
                        table.HasObservedHypersonicThreat = true;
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
                            var torpShooter = world.GetUnit(m.ShooterUnitId);
                            if (torpShooter is not null && torpShooter.Spec.Domain == Domain.Subsurface)
                            {
                                var datumPos = m.Pos - Vec2.FromAngle(m.HeadingRad, 7500.0);
                                world.RegisterSubFlamingDatum(obs.Team, datumPos, m.ShooterUnitId, 2000.0);
                            }
                        }
                    }
                }
            }
        }
    }

    public static double ComputeJamOnObserver(BattleWorld world, UnitState obs, TeamId enemyTeam)
    {
        var sumSq = 0.0;
        var source = world.CachedRadarJammers is not null ? world.CachedRadarJammers[(int)enemyTeam] : world.Units;
        foreach (var e in source)
        {
            if (!e.IsOperational || !e.JammingActive || e.Team != enemyTeam || e.Spec.DecoysEw.EwJamPower <= 0.0 || e.SensorHealthRatio <= 0.05) continue;
            if (e.Spec.Domain == Domain.Air && e.AirState == AirMissionState.Rearming) continue;
            var d = Vec2.Distance(obs.Pos, e.Pos);
            if (d > 250000.0) continue;
            var obsAltJ = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
            var eAltJ = e.Spec.Domain == Domain.Air ? System.Math.Max(e.Z, 20.0) : System.Math.Max(e.Spec.DefaultAltitudeM, 15.0);
            if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, e.Pos, eAltJ, obs.Pos, obsAltJ)) continue;

            // Directional sector weight (main-lobe ±65°) + close-range burn-through
            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(e.HeadingRad, e.Pos, obs.Pos)) * 180.0 / System.Math.PI;
            var lobeWeight = relDeg <= 65.0 ? 1.0 : 0.45;
            var burnThrough = d >= 18000.0 ? 1.0 : System.Math.Clamp((d - 4000.0) / 14000.0, 0.0, 1.0);

            var refD = 60000.0;
            var term = e.Spec.DecoysEw.EwJamPower * e.SensorHealthRatio * lobeWeight * burnThrough * System.Math.Pow(refD / System.Math.Max(d, 5000.0), 2.0);
            sumSq += term * term;
        }
        return System.Math.Sqrt(sumSq);
    }

    public static double ComputeCommsJamOnPoint(BattleWorld world, Vec2 pos, TeamId enemyTeam, double posZ = 50.0)
    {
        var sumSq = 0.0;
        var source = world.CachedCommsJammers is not null ? world.CachedCommsJammers[(int)enemyTeam] : world.Units;
        foreach (var e in source)
        {
            if (!e.IsOperational || !e.JammingActive || e.Team != enemyTeam || e.SensorHealthRatio <= 0.05) continue;
            if (e.Spec.DecoysEw.EwJamPower < 1.2) continue;
            if (e.Spec.Domain == Domain.Air && e.AirState == AirMissionState.Rearming) continue;
            var maxRange = e.Spec.Domain == Domain.Air ? 240000.0 : 110000.0;
            var d = Vec2.Distance(pos, e.Pos);
            if (d > maxRange) continue;
            var eAltC = e.Spec.Domain == Domain.Air ? System.Math.Max(e.Z, 20.0) : System.Math.Max(e.Spec.DefaultAltitudeM, 15.0);
            if (TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, e.Pos, eAltC, pos, System.Math.Max(posZ, 10.0))) continue;

            var relDeg = System.Math.Abs(Kinematics.RelativeBearingRad(e.HeadingRad, e.Pos, pos)) * 180.0 / System.Math.PI;
            var lobeWeight = relDeg <= 70.0 ? 1.0 : 0.50;
            var elevAtten = (e.Spec.Domain == Domain.Surface && posZ >= 5000.0) ? 0.45 : 1.0;
            var refD = e.Spec.Domain == Domain.Air ? 75000.0 : 35000.0;
            var term = e.Spec.DecoysEw.EwJamPower * e.SensorHealthRatio * lobeWeight * elevAtten * System.Math.Pow(refD / System.Math.Max(d, 10000.0), 2.0);
            sumSq += term * term;
        }
        return System.Math.Sqrt(sumSq);
    }

    private static Vec2? IntersectBearings(Vec2 p1, double a1, Vec2 p2, double a2)
    {
        var d1 = Vec2.FromAngle(a1);
        var d2 = Vec2.FromAngle(a2);
        var denom = d1.X * d2.Y - d1.Y * d2.X;
        if (System.Math.Abs(denom) < 0.08) return null;
        var diff = p2 - p1;
        var t = (diff.X * d2.Y - diff.Y * d2.X) / denom;
        var u = (diff.X * d1.Y - diff.Y * d1.X) / denom;
        if (t <= 0.0 || u <= 0.0 || t > 700000.0 || u > 700000.0) return null;
        return p1 + d1 * t;
    }

    private static void UpdateDrfmSpoofing(BattleWorld world)
    {
        // Maintain & burn through existing DRFM ghost tracks
        for (var i = world.FalseRadarContacts.Count - 1; i >= 0; i--)
        {
            var fc = world.FalseRadarContacts[i];
            var victimTable = world.Tracks[(int)fc.Team];
            var victimTeam = fc.Team;
            var sourceUnit = world.GetUnit(fc.SourceUnitId);
            var sourceLost = sourceUnit is null || !sourceUnit.IsOperational || !sourceUnit.JammingActive
                             || (sourceUnit.Spec.Domain == Domain.Air && sourceUnit.AirState == AirMissionState.Rearming);
            var driftedPos = new Vec2(
                System.Math.Clamp(fc.Pos.X + fc.Vel.X * world.Dt, 2000.0, world.Scenario.WidthM - 2000.0),
                System.Math.Clamp(fc.Pos.Y + fc.Vel.Y * world.Dt, 2000.0, world.Scenario.HeightM - 2000.0));
            fc.Pos = driftedPos;
            var burned = world.TimeS - fc.CreatedAtS > 12.0 && world.Units.Any(u =>
                u.IsOperational && u.Team == victimTeam && Vec2.Distance(u.Pos, fc.Pos) < 50000.0
                && (u.RadarActive || u.Sensors.Any(s => s.Type == SensorType.EoIr)));
            var expired = world.TimeS >= fc.ExpiresAtS || burned || sourceLost;
            if (expired)
            {
                victimTable.UnitTracks.Remove(fc.SyntheticId);
                world.FalseRadarContacts.RemoveAt(i);
            }
            else if (victimTable.UnitTracks.TryGetValue(fc.SyntheticId, out var gtr))
            {
                gtr.LastUpdatedS = world.TimeS;
                gtr.EstimatedPos = fc.Pos;
            }
        }

        // Check new DRFM ghost spawns every ~5s (TickCount % 10 == 0)
        if (world.TickCount % 10 != 0) return;

        foreach (var e in world.Units)
        {
            if (!e.IsOperational || !e.JammingActive || e.Spec.DecoysEw.EwJamPower < 1.2 || e.SensorHealthRatio <= 0.05) continue;
            if (e.Spec.Domain == Domain.Air && e.AirState == AirMissionState.Rearming) continue;
            if (world.TimeS - e.LastDrfmSpoofS < 75.0) continue;

            var victimTeam = e.Team == TeamId.TeamA ? TeamId.TeamB : TeamId.TeamA;
            var maxRange = e.Spec.Domain == Domain.Air ? 220000.0 : 95000.0;
            var victim = world.Units
                .Where(u => u.IsOperational && u.Team == victimTeam && u.RadarActive && u.MaxRadarRangeM > 0
                            && Vec2.Distance(u.Pos, e.Pos) <= maxRange)
                .OrderBy(u => Vec2.Distance(u.Pos, e.Pos))
                .FirstOrDefault();
            if (victim is null) continue;

            e.LastDrfmSpoofS = world.TimeS;
            if (!world.Rng.Chance(0.35)) continue;

            var los = (e.Pos - victim.Pos).Normalized();
            var perp = new Vec2(-los.Y, los.X) * (world.Rng.Chance(0.5) ? 1.0 : -1.0);
            var offset = world.Rng.NextRange(10000.0, 22000.0);
            var ghostPos = new Vec2(
                System.Math.Clamp(e.Pos.X + perp.X * offset, 2000.0, world.Scenario.WidthM - 2000.0),
                System.Math.Clamp(e.Pos.Y + perp.Y * offset, 2000.0, world.Scenario.HeightM - 2000.0));
            var synId = world.NextFalseRadarId++;
            var fc = new FalseRadarContact
            {
                SyntheticId = synId,
                Team = victimTeam,
                SourceUnitId = e.Id,
                Pos = ghostPos,
                Vel = e.Velocity,
                Domain = e.Spec.Domain,
                CreatedAtS = world.TimeS,
                ExpiresAtS = world.TimeS + 35.0
            };
            world.FalseRadarContacts.Add(fc);
            var isCoherentGhost = e.Spec.DecoysEw.EwJamPower >= 2.0 || world.Rng.Chance(0.50);
            world.Tracks[(int)victimTeam].UnitTracks[synId] = new TrackEntry
            {
                TargetUnitId = synId,
                Level = TrackLevel.Coarse,
                EstimatedPos = ghostPos,
                EstimatedVel = e.Velocity,
                EstimatedZ = e.Z,
                Domain = e.Spec.Domain,
                UncertaintyM = isCoherentGhost ? 1800.0 : 2800.0,
                LastUpdatedS = world.TimeS,
                HasActiveEmitter = true,
                DetectedByUnitId = victim.Id,
                SourceCecTier = world.EffectiveCecTier(victim),
                FirstDetectedS = world.TimeS,
                SharedAvailableAtS = world.TimeS + 1.0,
                IsClassified = isCoherentGhost,
                IsFalseGhost = true,
                ObservedRoleClass = isCoherentGhost ? ClassifyRoleClass(e) : e.Spec.Domain.ToString().ToLowerInvariant(),
                ObservedDisplacementTons = isCoherentGhost ? e.Spec.DisplacementTons : 4000.0,
                ObservedIsStealth = false
            };
            world.LogEvent("drfm_spoof", e.Team, $"{e.Callsign} projected DRFM false radar target #{synId} ({(isCoherentGhost ? "coherent" : "noisy")}) against {victim.Callsign}");
        }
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

        if (world.GetSatIsrHealthFraction() <= 0.0)
        {
            world.NextSatSweepA = double.MaxValue;
            world.NextSatSweepB = double.MaxValue;
            return;
        }

        var doc = world.GetDoctrine(team);
        var hasEo = doc.SatMode.Contains("eo", StringComparison.OrdinalIgnoreCase);
        var revisitS = world.GetEffectiveSatRevisitS(team);
        var effSwath = world.GetEffectiveSatSwathWidthM();
        var passProb = world.GetEffectiveSatPassProb();
        if (isA) world.NextSatSweepA = world.TimeS + revisitS;
        else world.NextSatSweepB = world.TimeS + revisitS;

        if (world.IsCecBlackout(team))
        {
            world.LogEvent("sat_pass", team, $"Sat-ISR pass degraded by CEC/orbital blackout (next in {revisitS / 60.0:F0} min)");
            return;
        }
        if (passProb < 1.0 && !world.Rng.Chance(passProb))
        {
            world.LogEvent("sat_pass", team, $"Sat-ISR pass disrupted by counter-space jamming/attrition (p={passProb * 100.0:F0}%, next in {revisitS / 60.0:F0} min)");
            return;
        }

        double? swathCenterX = null;
        var halfSwath = 0.0;
        if (effSwath is { } swathW && swathW > 0.0 && swathW < world.Scenario.WidthM)
        {
            halfSwath = swathW * 0.5;
            swathCenterX = world.Rng.NextRange(halfSwath, world.Scenario.WidthM - halfSwath);
            world.LogEvent("sat_pass", team, $"Sat-ISR orbital swath X={(swathCenterX.Value - halfSwath) / 1000.0:F0}..{(swathCenterX.Value + halfSwath) / 1000.0:F0} km (next in {revisitS / 60.0:F0} min)");
        }

        var enemyTeam = isA ? TeamId.TeamB : TeamId.TeamA;
        var table = world.Tracks[(int)team];
        var diurnalEo = world.EffectiveDiurnalEoMult();

        foreach (var tgt in world.Units)
        {
            if (!tgt.HasArrived) continue;
            if (tgt.Team != enemyTeam || tgt.Spec.Domain != Domain.Surface) continue;
            if (swathCenterX.HasValue && System.Math.Abs(tgt.Pos.X - swathCenterX.Value) > halfSwath) continue;
            var weather = world.EffectiveWeatherAt(tgt.Pos);
            var eoFactor = (weather switch
            {
                WeatherType.Clear => 1.0,
                WeatherType.Overcast => 0.25,
                _ => 0.0
            }) * diurnalEo;
            var isLarge = tgt.Spec.DisplacementTons >= 1200.0 || tgt.Spec.RcsM2 >= 50.0;
            var eoClassifies = hasEo && (eoFactor >= 0.85 || (eoFactor >= 0.15 && world.Rng.Chance(eoFactor * 0.70)));

            // Authentic Sat-ISR BDA for previously detected neutralized surface hulls
            if (world.Scenario.StrictFogOfWar && (!tgt.IsAlive || tgt.IsMissionKilled)
                && tgt.EverDetected && !tgt.HasBdaPendingOrConfirmed
                && world.TimeS >= tgt.NeutralizedAtS + 25.0)
            {
                var eoConfirm = eoClassifies && world.Rng.Chance(eoFactor * 0.85);
                var sarConfirm = isLarge
                    && (tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.NeutralizedAtS + 90.0 && (tgt.SpeedMps <= 1.5 || tgt.OngoingDps > 0.0)))
                    && world.Rng.Chance(0.75);
                if (eoConfirm || sarConfirm)
                {
                    tgt.MissionKillConfirmedAtS = world.TimeS;
                    if (table.UnitTracks.TryGetValue(tgt.Id, out var bdaTr))
                        bdaTr.IsMissionKilledObserved = true;
                }
            }

            if (!tgt.IsAlive) continue;
            if (!isLarge && !hasEo) continue;
            var chance = isLarge ? 0.85 : eoFactor * 0.65;
            if (world.Rng.Chance(chance))
            {
                if (!table.UnitTracks.TryGetValue(tgt.Id, out var existing))
                {
                    var isClassified = eoClassifies || !world.Scenario.StrictFogOfWar;
                    var obsClass = isClassified ? ClassifyRoleClass(tgt) : "surface";
                    var obsDisp = isClassified ? tgt.Spec.DisplacementTons : 4000.0;
                    var obsStealth = isClassified && tgt.Spec.RcsM2 <= 0.05;
                    if (isClassified && !table.HasObservedHypersonicThreat && IsHypersonicCapablePlatformClass(world, tgt.Spec))
                        table.HasObservedHypersonicThreat = true;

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
                        IsMissionKilledObserved = world.Scenario.StrictFogOfWar
                                ? (tgt.IsSunk || tgt.IsMissionKilled) && world.TimeS >= tgt.MissionKillConfirmedAtS
                                : tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS),
                        DetectedByUnitId = -1,
                        SourceCecTier = 0,
                        FirstDetectedS = world.TimeS,
                        SharedAvailableAtS = world.TimeS + (hasEo ? 8.0 : 15.0),
                        IsClassified = isClassified,
                        ObservedRoleClass = obsClass,
                        ObservedDisplacementTons = obsDisp,
                        ObservedIsStealth = obsStealth,
                        IsDeadReckoned = false
                    };
                    MarkFirstDetection(world, team);
                    tgt.EverDetected = true;
                    world.LogEvent("sat_detect", team, $"Sat-ISR detected {tgt.Callsign} ({tgt.Pos.X / 1000.0:F0}, {tgt.Pos.Y / 1000.0:F0}) km");
                }
                else if (existing.Level <= TrackLevel.Coarse)
                {
                    existing.Level = TrackLevel.Coarse;
                    existing.EstimatedPos = ApplyTrackNoise(world, null, tgt.Pos, TrackLevel.Coarse, 1500.0);
                    existing.EstimatedVel = tgt.Velocity;
                    existing.EstimatedZ = tgt.Z;
                    existing.UncertaintyM = 1500.0;
                    existing.LastUpdatedS = world.TimeS;
                    existing.HasActiveEmitter = tgt.RadarActive;
                    existing.IsMissionKilledObserved = world.Scenario.StrictFogOfWar
                        ? (tgt.IsSunk || tgt.IsMissionKilled) && world.TimeS >= tgt.MissionKillConfirmedAtS
                        : tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS);
                    if (eoClassifies || !world.Scenario.StrictFogOfWar)
                    {
                        existing.IsClassified = true;
                        existing.ObservedRoleClass = ClassifyRoleClass(tgt);
                        existing.ObservedDisplacementTons = tgt.Spec.DisplacementTons;
                        existing.ObservedIsStealth = tgt.Spec.RcsM2 <= 0.05;
                        if (!table.HasObservedHypersonicThreat && IsHypersonicCapablePlatformClass(world, tgt.Spec))
                            table.HasObservedHypersonicThreat = true;
                    }
                    existing.IsDeadReckoned = false;
                }
            }
        }
    }

    private static void UpsertTrack(
        BattleWorld world,
        FactionTrackTable table,
        UnitState obs,
        UnitState tgt,
        TrackLevel level,
        double uncertaintyM,
        Vec2? estPosOverride = null,
        bool forceClassified = false)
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
            var firstDet = existing is not null ? existing.FirstDetectedS : world.TimeS;
            var isClassified = forceClassified
                               || finalLevel == TrackLevel.FireControl
                               || (existing is not null && existing.IsClassified)
                               || (world.TimeS - firstDet >= 8.0);
            if (!table.HasObservedHypersonicThreat && isClassified && IsHypersonicCapablePlatformClass(world, tgt.Spec))
                table.HasObservedHypersonicThreat = true;

            var knownDead = world.Scenario.StrictFogOfWar
                ? (tgt.IsSunk || tgt.IsMissionKilled) && world.TimeS >= tgt.MissionKillConfirmedAtS
                : tgt.IsSunk || (tgt.IsMissionKilled && world.TimeS >= tgt.MissionKillConfirmedAtS);
            var obsClass = (isClassified || !world.Scenario.StrictFogOfWar)
                ? ClassifyRoleClass(tgt)
                : tgt.Spec.Domain.ToString().ToLowerInvariant();
            var obsDisp = (isClassified || !world.Scenario.StrictFogOfWar) ? tgt.Spec.DisplacementTons : 4000.0;
            var obsStealth = (isClassified || !world.Scenario.StrictFogOfWar) && tgt.Spec.RcsM2 <= 0.05;

            table.UnitTracks[tgt.Id] = new TrackEntry
            {
                TargetUnitId = tgt.Id,
                Level = finalLevel,
                EstimatedPos = estPosOverride ?? ApplyTrackNoise(world, obs, tgt.Pos, finalLevel, effUncertainty),
                EstimatedVel = tgt.Velocity,
                EstimatedZ = tgt.Z,
                Domain = tgt.Spec.Domain,
                UncertaintyM = effUncertainty,
                LastUpdatedS = world.TimeS,
                LastBearingRad = (tgt.Pos - obs.Pos).AngleRad,
                HasActiveEmitter = tgt.HasActiveEmitter,
                IsMissionKilledObserved = knownDead,
                DetectedByUnitId = obs.Id,
                SourceCecTier = obsCec,
                FirstDetectedS = firstDet,
                SharedAvailableAtS = existing is not null ? existing.SharedAvailableAtS : world.TimeS + delayS,
                IsDeadReckoned = false,
                IsClassified = isClassified,
                ObservedRoleClass = obsClass,
                ObservedDisplacementTons = obsDisp,
                ObservedIsStealth = obsStealth
            };
        }
    }

    private static bool IsHypersonicCapablePlatformClass(BattleWorld world, PlatformSpec spec) =>
        spec.LaunchMounts.Any(lm => lm.AllowedWeaponIds.Any(wid =>
        {
            var w = world.Db.Weapons[wid];
            return w.TargetDomains.Contains(Domain.Surface) && (w.IsHypersonic || w.IsBallistic);
        }));

    private static string ClassifyRoleClass(UnitState u)
    {
        var tags = u.Spec.RoleTags;
        if (u.Spec.Domain == Domain.Subsurface) return "sub";
        if (u.Spec.Domain == Domain.Air)
        {
            if (tags.Contains("aew", StringComparer.OrdinalIgnoreCase)) return "aew";
            if (tags.Contains("bomber", StringComparer.OrdinalIgnoreCase)) return "bomber";
            if (tags.Contains("ew", StringComparer.OrdinalIgnoreCase)) return "ew";
            if (tags.Contains("mpa", StringComparer.OrdinalIgnoreCase)) return "mpa";
            if (tags.Contains("fighter", StringComparer.OrdinalIgnoreCase)) return "fighter";
            if (tags.Contains("isr", StringComparer.OrdinalIgnoreCase)) return "isr";
            if (tags.Contains("uav", StringComparer.OrdinalIgnoreCase)) return "uav";
            return "air";
        }
        if (tags.Contains("airbase", StringComparer.OrdinalIgnoreCase)) return "airbase";
        if (tags.Contains("convoy", StringComparer.OrdinalIgnoreCase)) return "convoy";
        if (tags.Contains("carrier", StringComparer.OrdinalIgnoreCase) || tags.Contains("cvn", StringComparer.OrdinalIgnoreCase)) return "carrier";
        if (tags.Contains("usv", StringComparer.OrdinalIgnoreCase)) return "usv";
        if (tags.Contains("cruiser", StringComparer.OrdinalIgnoreCase)) return "cruiser";
        if (tags.Contains("ddg", StringComparer.OrdinalIgnoreCase) || tags.Contains("iamd", StringComparer.OrdinalIgnoreCase)) return "ddg";
        if (tags.Contains("frigate", StringComparer.OrdinalIgnoreCase) || tags.Contains("ffg", StringComparer.OrdinalIgnoreCase)) return "frigate";
        if (tags.Contains("corvette", StringComparer.OrdinalIgnoreCase)) return "corvette";
        return "surface";
    }

    private static bool HasSensorCoverageForBda(BattleWorld world, TeamId observerTeam, UnitState tgt)
    {
        if (tgt.Spec.Domain == Domain.Subsurface)
        {
            foreach (var b in world.Sonobuoys)
            {
                if (b.Team == observerTeam && world.TimeS < b.ExpiresAtS && Vec2.Distance(b.Pos, tgt.Pos) <= b.MaxRangeM)
                    return true;
            }
            foreach (var obs in world.Units)
            {
                if (!obs.IsOperational || obs.Team != observerTeam || obs.SensorHealthRatio <= 0.1) continue;
                if (obs.Spec.Domain == Domain.Air && obs.AirState == AirMissionState.Rearming) continue;
                var hasSonar = obs.Sensors.Any(s => s.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar);
                if (hasSonar && Vec2.Distance(obs.Pos, tgt.Pos) <= 35000.0)
                    return true;
            }
            return false;
        }

        var tgtAlt = tgt.Spec.Domain == Domain.Air ? System.Math.Max(tgt.Z, 20.0) : System.Math.Max(tgt.Spec.DefaultAltitudeM, 15.0);
        foreach (var obs in world.Units)
        {
            if (!obs.IsOperational || obs.Team != observerTeam || obs.SensorHealthRatio <= 0.1) continue;
            if (obs.Spec.Domain == Domain.Air && obs.AirState == AirMissionState.Rearming) continue;
            var obsAlt = obs.Spec.Domain == Domain.Air ? System.Math.Max(obs.Z, 20.0) : System.Math.Max(obs.Spec.DefaultAltitudeM, 15.0);
            var dist = Vec2.Distance(obs.Pos, tgt.Pos);

            // Acoustic breakup signature for a sunken surface ship heard by nearby sonar/hydrophones
            if (tgt.Spec.Domain == Domain.Surface && tgt.IsSunk && dist <= 35000.0
                && obs.Sensors.Any(s => s.Type is SensorType.HullSonar or SensorType.TowedSonar or SensorType.DippingSonar))
                return true;

            if (obs.RadarActive && obs.MaxRadarRangeM > 0.0)
            {
                var horizon = Kinematics.RadarHorizonMeters(obsAlt, tgtAlt);
                if (dist <= System.Math.Min(obs.MaxRadarRangeM, horizon)
                    && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAlt, tgt.Pos, tgtAlt))
                    return true;
            }
            var eo = obs.Sensors.FirstOrDefault(s => s.Type == SensorType.EoIr);
            if (eo is not null)
            {
                var wxMult = (world.EffectiveWeatherAt(tgt.Pos) switch
                {
                    WeatherType.Clear => 1.0,
                    WeatherType.Overcast => 0.65,
                    _ => 0.30
                }) * world.EffectiveDiurnalEoMult();
                if (dist <= eo.MaxRangeM * wxMult
                    && !TerrainMath.IsLineBlockedByIsland(world.Scenario.Islands, obs.Pos, obsAlt, tgt.Pos, tgtAlt))
                    return true;
            }
        }
        return false;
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
