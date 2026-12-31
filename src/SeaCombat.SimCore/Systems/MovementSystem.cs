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

            // Handle land-based airbase and carrier/ship deck rearming, alert standby, and launch queue
            if (u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Rearming)
            {
                if (u.IsLandBasedAir)
                {
                    u.Pos = u.HomeAirbasePos;
                    u.Z = 0.0;
                    u.SpeedMps = 0.0;
                    u.RadarActive = false;
                    u.ActiveSonarOn = false;
                    if (world.TimeS >= u.RearmReadyAtS && !world.TeamWithdrawing[(int)u.Team])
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
                        u.Z = u.Spec.DefaultAltitudeM;
                        u.SpeedMps = u.Spec.CruiseSpeedMps;
                        u.HeadingRad = u.Team == TeamId.TeamA ? 0.0 : System.Math.PI;
                        u.LaunchOnContact = false;
                        u.HasLaunchedBefore = true;
                        world.LogEvent("air_relaunch", u.Team, $"{u.Callsign} completed turnaround and relaunched from land airbase");
                    }
                    continue;
                }

                var home = world.GetUnit(u.HomeShipUnitId);
                if (home is null || !home.IsAlive)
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

                if (u.LaunchOnContact)
                {
                    var firstDet = u.Team == TeamId.TeamA ? world.FirstDetectionTeamAS : world.FirstDetectionTeamBS;
                    if (firstDet >= 0.0 && u.RearmReadyAtS > firstDet + 30.0)
                        u.RearmReadyAtS = firstDet + 30.0;
                }

                if (world.TimeS >= u.RearmReadyAtS)
                {
                    var deckType = home.Spec.HangarSpec?.DeckType ?? DeckType.Helipad;
                    var isFixedWingAew = u.Spec.RoleTags.Contains("aew", StringComparer.OrdinalIgnoreCase) && u.Spec.MaxSpeedMps > 120.0;
                    if (isFixedWingAew && deckType is not (DeckType.Catobar or DeckType.Emals))
                        continue; // Fixed-wing AEW cannot launch from ski-jump/helipad decks

                    var payloadFactor = deckType is DeckType.Stobar or DeckType.Stovl
                        ? System.Math.Clamp(home.Spec.HangarSpec?.LaunchPayloadFactor ?? 0.90, 0.5, 1.0)
                        : 1.0;
                    u.FuelRemainingS = u.Spec.EnduranceS * payloadFactor;
                    u.SonobuoysRemaining = u.Spec.SonobuoyCapacity > 0 ? u.Spec.SonobuoyCapacity : 16;
                    foreach (var m in u.Mounts)
                    {
                        foreach (var (wid, initCnt) in m.InitialAmmo)
                            m.Ammo[wid] = initCnt;
                        m.CooldownS = 0.0;
                    }
                    if (!world.TeamWithdrawing[(int)u.Team] && home.IsOperational && home.FlightDeckHp > 0.0 && world.TimeS >= home.NextDeckLaunchAtS)
                    {
                        var baseInterval = home.Spec.HangarSpec?.LaunchIntervalS ?? 20.0;
                        var seaMult = seaState >= 5
                            ? (deckType is DeckType.Stobar or DeckType.Catobar ? 1.20 : 1.10)
                            : 1.0;
                        home.NextDeckLaunchAtS = world.TimeS + baseInterval * seaMult;
                        var isHeli = u.Spec.RoleTags.Contains("heli", StringComparer.OrdinalIgnoreCase);
                        u.AirState = AirMissionState.Airborne;
                        u.Z = isHeli ? 180.0 : u.Spec.DefaultAltitudeM;
                        u.SpeedMps = u.Spec.CruiseSpeedMps;
                        u.HeadingRad = home.HeadingRad;
                        u.LaunchOnContact = false;
                        if (u.HasLaunchedBefore)
                        {
                            world.LogEvent(isHeli ? "helo_relaunch" : "air_relaunch", u.Team, $"{u.Callsign} completed rearm/refuel and relaunched from {home.Callsign} ({deckType})");
                        }
                        else
                        {
                            u.HasLaunchedBefore = true;
                            var launchVerb = deckType switch
                            {
                                DeckType.Emals => $"launched via EMALS catapult from {home.Callsign}",
                                DeckType.Catobar => $"catapulted from {home.Callsign} (CATOBAR)",
                                DeckType.Stobar => $"launched via ski-jump (STOBAR) from {home.Callsign} (fuel={payloadFactor * 100:F0}%)",
                                DeckType.Stovl => $"launched via ski-jump (STOVL) from {home.Callsign} (fuel={payloadFactor * 100:F0}%)",
                                _ => $"lifted off from {home.Callsign}"
                            };
                            world.LogEvent("deck_launch", u.Team, $"{u.Callsign} {launchVerb}");
                        }
                    }
                }
                continue;
            }

            // Fuel for aircraft (realistic higher consumption during low-altitude dense-air penetration)
            if (u.Spec.Domain == Domain.Air && u.FuelRemainingS > 0)
            {
                var lowAltFuelMult = (!u.Spec.IsHeli && u.Spec.DefaultAltitudeM >= 5000.0 && u.Z < 2000.0)
                    ? 1.0 + 0.25 * System.Math.Clamp((2000.0 - u.Z) / 2000.0, 0.0, 1.0)
                    : 1.0;
                u.FuelRemainingS = System.Math.Max(0.0, u.FuelRemainingS - dt * lowAltFuelMult);
                if (u.FuelRemainingS <= 0.0)
                {
                    u.IsSunk = true;
                    u.KilledByWeaponId = "fuel_exhausted";
                    world.LogEvent("sunk", u.Team, $"{u.Callsign} crashed (fuel exhausted)!");
                    continue;
                }
            }

            // Stationary coastal TEL batteries stay pinned and proceed directly to draining PendingLaunches
            if (u.IsCoastalTel)
            {
                u.SpeedMps = 0.0;
                u.TargetSpeedMps = 0.0;
            }
            else
            {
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

            if (u.Spec.Domain is Domain.Surface or Domain.Subsurface && world.Scenario.Islands.Count > 0)
            {
                var safeHeading = TerrainMath.ComputeIslandAvoidanceHeading(
                    world.Scenario.Islands, u.Pos, u.TargetHeadingRad,
                    u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ? 14000.0 : 22000.0,
                    u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase) ? 1800.0 : 3500.0);
                if (System.Math.Abs(Kinematics.NormalizeAngle(safeHeading - u.TargetHeadingRad)) > 0.01)
                {
                    u.TargetHeadingRad = safeHeading;
                    u.HeadingRad = Kinematics.TurnToward(u.HeadingRad, safeHeading, u.Spec.TurnRateRadS * dt);
                }
            }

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
            if (u.Spec.Domain is Domain.Surface or Domain.Subsurface && world.Scenario.Islands.Count > 0)
                u.Pos = TerrainMath.PushOutOfIslands(world.Scenario.Islands, u.Pos, 450.0);
            }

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
                        // Abort & refund queued offensive launch ONLY if friendly BDA has confirmed target neutralized!
                        var realTgt = world.GetUnit(pl.TargetUnitId);
                        var observedDead = world.Tracks[(int)u.Team].UnitTracks.TryGetValue(pl.TargetUnitId, out var tr) && tr.IsMissionKilledObserved;
                        var bdaDead = realTgt is not null && world.TimeS >= realTgt.MissionKillConfirmedAtS;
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
