using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.SimCore.Systems;

public static class MovementSystem
{
    public static void Update(BattleWorld world)
    {
        var dt = world.Dt;
        var c = world.Db.Constants;
        var seaState = world.EffectiveSeaState();

        foreach (var u in world.Units)
        {
            if (!u.IsAlive) continue;

            // Tick cooldowns
            foreach (var m in u.Mounts)
            {
                if (m.CooldownS > 0)
                    m.CooldownS = System.Math.Max(0.0, m.CooldownS - dt);
            }
            if (u.DecoyCooldownS > 0)
                u.DecoyCooldownS = System.Math.Max(0.0, u.DecoyCooldownS - dt);

            // Cool down shipboard laser heat accumulation slowly
            if (u.LaserAccumHeatS > 0 && world.TimeS >= u.LaserOverheatUntilS)
                u.LaserAccumHeatS = System.Math.Max(0.0, u.LaserAccumHeatS - 0.35 * dt);

            if (u.EmconOffUntilS > world.TimeS || u.RadarGlitchUntilS > world.TimeS)
                u.RadarActive = false;

            if (u.RadarActive)
                u.TotalRadarOnTimeS += dt;

            // Battery / AIP / Snorkel for submarines
            if (u.Spec.Domain == Domain.Subsurface && u.Spec.BatteryAipSpec is { } bat)
            {
                UpdateSubmarinePower(world, u, bat, dt);
            }

            // Handle helicopter rearming/refueling on host ship deck
            if (u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Rearming)
            {
                var home = world.GetUnit(u.HomeShipUnitId);
                if (home is null || !home.IsOperational)
                {
                    u.IsSunk = true;
                    u.KilledByWeaponId = "host_ship_lost";
                    world.LogEvent("sunk", u.Team, $"{u.Callsign} lost with deck ship!");
                    continue;
                }
                u.Pos = home.Pos;
                u.Z = home.Z + 10.0;
                u.SpeedMps = 0.0;
                u.RadarActive = false;
                u.ActiveSonarOn = false;
                if (world.TimeS >= u.RearmReadyAtS)
                {
                    u.FuelRemainingS = u.Spec.EnduranceS;
                    u.SonobuoysRemaining = u.Spec.SonobuoyCapacity > 0 ? u.Spec.SonobuoyCapacity : 16;
                    foreach (var m in u.Mounts)
                    {
                        foreach (var (wid, initCnt) in m.InitialAmmo)
                            m.Ammo[wid] = initCnt;
                        m.CooldownS = 0.0;
                    }
                    u.AirState = AirMissionState.Airborne;
                    u.Z = 180.0;
                    world.LogEvent("helo_relaunch", u.Team, $"{u.Callsign} completed rearm/refuel and relaunched from {home.Callsign}");
                }
                continue;
            }

            // Fuel for aircraft
            if (u.Spec.Domain == Domain.Air && u.FuelRemainingS > 0)
            {
                u.FuelRemainingS = System.Math.Max(0.0, u.FuelRemainingS - dt);
                if (u.FuelRemainingS <= 0.0)
                {
                    u.IsSunk = true;
                    u.KilledByWeaponId = "fuel_exhausted";
                    world.LogEvent("sunk", u.Team, $"{u.Callsign} crashed (fuel exhausted)!");
                    continue;
                }
            }

            // Smooth turning and speed clamping (with realistic turning speed bleed)
            var effMax = u.EffectiveMaxSpeedMps(seaState, world.TimeS);
            var headingErr = System.Math.Abs(Kinematics.NormalizeAngle(u.TargetHeadingRad - u.HeadingRad));
            var turnBleed = u.Spec.Domain == Domain.Surface
                ? System.Math.Max(0.82, 1.0 - 0.16 * System.Math.Min(headingErr / (System.Math.PI * 0.5), 1.0))
                : 1.0;
            var desiredSpeed = System.Math.Clamp(u.TargetSpeedMps * turnBleed, 0.0, effMax);
            if (u.IsMissionKilled && u.Spec.Domain == Domain.Surface && u.PropulsionHealthRatio < 0.1)
                desiredSpeed = 0.0;

            var maxAccel = u.Spec.Domain == Domain.Air ? 25.0 : 1.5;
            var speedDelta = desiredSpeed - u.SpeedMps;
            if (System.Math.Abs(speedDelta) <= maxAccel * dt)
                u.SpeedMps = desiredSpeed;
            else
                u.SpeedMps += System.Math.Sign(speedDelta) * maxAccel * dt;

            u.HeadingRad = Kinematics.TurnToward(u.HeadingRad, u.TargetHeadingRad, u.Spec.TurnRateRadS * dt);

            // Track undetected SSK high-speed AI sanity KPI
            if (u.Spec.Domain == Domain.Subsurface
                && u.Spec.BatteryAipSpec?.Type is SubmarinePowerType.DieselElectric or SubmarinePowerType.Aip or SubmarinePowerType.LiIon
                && !u.EverDetected
                && u.SpeedMps * Kinematics.MpsToKnot > 15.0)
            {
                u.UndetectedHighSpeedTimeS += dt;
            }

            // Depth adjustment
            var maxDiveRate = u.Spec.Domain == Domain.Air ? 35.0 : 2.5;
            var zTarget = u.TargetZ;
            if (u.Spec.Domain == Domain.Subsurface)
            {
                zTarget = System.Math.Clamp(zTarget, -(world.Scenario.WaterDepthM - 20.0), -15.0);
                if (u.IsSnorkeling) zTarget = -15.0;
            }
            var dz = zTarget - u.Z;
            if (System.Math.Abs(dz) <= maxDiveRate * dt)
                u.Z = zTarget;
            else
                u.Z += System.Math.Sign(dz) * maxDiveRate * dt;

            if (u.Spec.Domain == Domain.Subsurface && u.Z >= -45.0)
                u.LastCommsSyncS = world.TimeS;

            // Integrate flat-earth position
            u.Pos += Vec2.FromAngle(u.HeadingRad, u.SpeedMps * dt);
            u.Pos = new Vec2(
                System.Math.Clamp(u.Pos.X, 1000.0, world.Scenario.WidthM - 1000.0),
                System.Math.Clamp(u.Pos.Y, 1000.0, world.Scenario.HeightM - 1000.0));

            // Drain sequential launch queue (respects launch_cadence_s and VLS jams!)
            if (u.PendingLaunches.Count > 0 && u.IsOperational)
            {
                for (var i = u.PendingLaunches.Count - 1; i >= 0; i--)
                {
                    var pl = u.PendingLaunches[i];
                    if (world.TimeS < pl.ReadyTimeS) continue;
                    if (u.MountJamUntilS.TryGetValue(pl.MountId, out var jamUntil) && world.TimeS < jamUntil)
                        continue;

                    u.PendingLaunches.RemoveAt(i);
                    if (pl.IsInterceptor)
                    {
                        var threat = world.GetMunition(pl.InterceptTargetMunitionId);
                        if (threat is not null && threat.IsActive)
                            CombatSystem.ExecuteQueuedInterceptor(world, u, pl, threat);
                    }
                    else if (pl.IsAntiAirUnitSam)
                    {
                        CombatSystem.ExecuteQueuedAntiAirUnitSam(world, u, pl);
                    }
                    else
                    {
                        // Abort & refund queued offensive launch if target is already confirmed MissionKilled/Sunk!
                        var realTgt = world.GetUnit(pl.TargetUnitId);
                        var observedDead = world.Tracks[(int)u.Team].UnitTracks.TryGetValue(pl.TargetUnitId, out var tr) && tr.IsMissionKilledObserved;
                        var bdaDead = realTgt is not null && ((realTgt.IsSunk || realTgt.IsMissionKilled) && world.TimeS >= realTgt.MissionKillConfirmedAtS);
                        if (observedDead || bdaDead)
                        {
                            var mt = u.Mounts.FirstOrDefault(m => string.Equals(m.MountId, pl.MountId, StringComparison.OrdinalIgnoreCase));
                            if (mt is not null)
                                mt.Ammo[pl.Weapon.Id] = mt.Ammo.GetValueOrDefault(pl.Weapon.Id) + 1;
                            world.LogEvent("launch_abort", u.Team, $"{u.Callsign} aborted queued {pl.Weapon.Id} (BDA confirmed target #{pl.TargetUnitId} neutralized)");
                            continue;
                        }
                        CombatSystem.ExecuteQueuedOffensive(world, u, pl);
                    }
                }
            }
        }

        // Suppress unused warning
        _ = c;
    }

    private static void UpdateSubmarinePower(BattleWorld world, UnitState u, Data.BatteryAipSpec bat, double dt)
    {
        if (bat.Type == SubmarinePowerType.Nuclear)
        {
            u.BatteryPct = 100.0;
            u.IsSnorkeling = false;
            return;
        }

        var c = world.Db.Constants;
        var powerDrawKw = c.SubHotelPowerKw + c.SubDragPowerCoeff * System.Math.Pow(u.SpeedMps, 3.0);

        if (u.IsSnorkeling)
        {
            u.SnorkelTimeS += dt;
            var netChargeKw = System.Math.Max(0.0, bat.SnorkelChargeRateKw - powerDrawKw);
            var deltaPct = (netChargeKw * (dt / 3600.0) / System.Math.Max(bat.BatteryCapacityKwh, 100.0)) * 100.0;
            u.BatteryPct = System.Math.Min(100.0, u.BatteryPct + deltaPct);

            if (u.BatteryPct >= c.SnorkelExitPct)
            {
                u.IsSnorkeling = false;
                u.TargetZ = System.Math.Max(-(world.Scenario.WaterDepthM - 30.0), -150.0);
                world.LogEvent("snorkel_end", u.Team, $"{u.Callsign} finished snorkeling ({u.BatteryPct:F0}%) and dived");
            }
            return;
        }

        var remainingDrawKw = powerDrawKw;
        if (bat.Type == SubmarinePowerType.Aip && u.AipRemainingS > 0 && u.SpeedMps <= bat.AipMaxSpeedMps)
        {
            u.AipRemainingS = System.Math.Max(0.0, u.AipRemainingS - dt);
            remainingDrawKw = 0.0;
        }
        else if (bat.Type == SubmarinePowerType.Aip && u.AipRemainingS > 0 && u.SpeedMps > bat.AipMaxSpeedMps)
        {
            var aipCover = c.SubHotelPowerKw + c.SubDragPowerCoeff * System.Math.Pow(bat.AipMaxSpeedMps, 3.0);
            remainingDrawKw = System.Math.Max(0.0, powerDrawKw - aipCover);
            u.AipRemainingS = System.Math.Max(0.0, u.AipRemainingS - dt);
        }

        if (remainingDrawKw > 0)
        {
            var drainPct = (remainingDrawKw * (dt / 3600.0) / System.Math.Max(bat.BatteryCapacityKwh, 100.0)) * 100.0;
            u.BatteryPct = System.Math.Max(0.0, u.BatteryPct - drainPct);
        }

        if (u.BatteryPct <= bat.SnorkelThresholdPct)
        {
            u.IsSnorkeling = true;
            u.TargetZ = -15.0;
            u.TargetSpeedMps = System.Math.Min(u.TargetSpeedMps, 3.5);
            world.LogEvent("snorkel_start", u.Team, $"{u.Callsign} battery low ({u.BatteryPct:F0}%), rising to snorkel depth");
        }
    }
}
