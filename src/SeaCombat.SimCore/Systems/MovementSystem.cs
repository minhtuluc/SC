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
            if (!u.HasArrived)
            {
                if (world.TimeS < u.ArrivalTimeS) continue;
                u.HasArrived = true;
                if (u.Spec.Domain == Domain.Air && !u.IsLandBasedAir && u.HomeShipUnitId > 0)
                {
                    var homeCheck = world.GetUnit(u.HomeShipUnitId);
                    if (homeCheck is not null && homeCheck.HasArrived && !homeCheck.IsAlive)
                    {
                        u.IsSunk = true;
                        u.KilledByWeaponId = "host_ship_lost";
                        continue;
                    }
                    if (homeCheck is not null && homeCheck.IsAlive)
                    {
                        u.Pos = homeCheck.Pos;
                        if (u.AirState == AirMissionState.Rearming)
                            u.Z = homeCheck.Z + 10.0;
                    }
                }
                var tgNote = string.IsNullOrEmpty(u.TaskGroupId) ? string.Empty : $" [{u.TaskGroupId}]";
                world.LogEvent("echelon_arrival", u.Team, $"{u.Callsign} ({u.Spec.Id}) entered theater{tgNote}");
            }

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

            // Handle carrier field flight-deck repair (opt-in CampaignLogistics)
            var cl = world.Scenario.CampaignLogistics;
            if (cl is { Enabled: true } && u.Spec.IsCarrier && u.IsAlive && !u.IsSunk && !u.IsMissionKilled && u.OngoingDps <= 0.0
                && u.Spec.Subsystems.FlightDeck > 0.0 && u.FlightDeckHp < u.Spec.Subsystems.FlightDeck * 0.40)
            {
                var prevDeck = u.FlightDeckHp;
                var repairPerS = u.Spec.Subsystems.FlightDeck * (cl.CarrierFieldRepairRatePerHour / 3600.0);
                u.FlightDeckHp = System.Math.Min(u.Spec.Subsystems.FlightDeck * 0.40, u.FlightDeckHp + repairPerS * dt);
                var threshold = u.Spec.Subsystems.FlightDeck * 0.25;
                if (prevDeck <= 0.0 && u.FlightDeckHp >= threshold)
                    world.LogEvent("deck_repaired", u.Team, $"{u.Callsign} completed field flight-deck repairs ({100.0 * u.FlightDeckHp / u.Spec.Subsystems.FlightDeck:F0}%)");
                else if (prevDeck < threshold && u.FlightDeckHp >= threshold)
                    world.LogEvent("deck_repaired", u.Team, $"{u.Callsign} restored flight-deck operations ({100.0 * u.FlightDeckHp / u.Spec.Subsystems.FlightDeck:F0}%)");
            }

            // Handle UNREP completion timer
            if (cl is { Enabled: true, EnableUnrep: true } && u.UnrepTargetHvuId > 0 && u.UnrepCompleteAtS > 0.0 && u.IsOperational)
            {
                var hvu = world.GetUnit(u.UnrepTargetHvuId);
                if (hvu is null || !hvu.IsOperational || Vec2.Distance(u.Pos, hvu.Pos) > 18000.0)
                {
                    u.UnrepCompleteAtS = -1.0;
                }
                else if (world.TimeS >= u.UnrepCompleteAtS)
                {
                    foreach (var m in u.Mounts)
                    {
                        if (hvu.UnrepSupplyUnits <= 0) break;
                        foreach (var (wid, initCnt) in m.InitialAmmo)
                        {
                            if (hvu.UnrepSupplyUnits <= 0) break;
                            var wSpec = world.Db.Weapons[wid];
                            if (wSpec.IsEnergyWeapon || wSpec.Type is WeaponType.Ciws or WeaponType.MainGun or WeaponType.Railgun) continue;
                            var cur = m.Ammo.GetValueOrDefault(wid);
                            var addMax = (int)System.Math.Ceiling(initCnt * cl.UnrepReplenishFraction);
                            var targetCnt = System.Math.Min(initCnt, cur + addMax);
                            var add = System.Math.Min(hvu.UnrepSupplyUnits, System.Math.Max(0, targetCnt - cur));
                            if (add > 0)
                            {
                                m.Ammo[wid] = cur + add;
                                hvu.UnrepSupplyUnits -= add;
                            }
                        }
                    }
                    u.SensorsHp = System.Math.Min(u.Spec.Subsystems.Sensors, u.SensorsHp + (u.Spec.Subsystems.Sensors - u.SensorsHp) * 0.25);
                    u.WeaponsHp = System.Math.Min(u.Spec.Subsystems.Weapons, u.WeaponsHp + (u.Spec.Subsystems.Weapons - u.WeaponsHp) * 0.25);
                    u.PropulsionHp = System.Math.Min(u.Spec.Subsystems.Propulsion, u.PropulsionHp + (u.Spec.Subsystems.Propulsion - u.PropulsionHp) * 0.25);
                    world.LogEvent("unrep_complete", u.Team, $"{u.Callsign} completed UNREP from {hvu.Callsign} (ammo={u.RemainingTotalAmmo()}/{u.InitialTotalAmmo}, HVU stock={hvu.UnrepSupplyUnits})");
                    u.UnrepTargetHvuId = -1;
                    u.UnrepCompleteAtS = -1.0;
                }
            }

            // Handle land-based airbase and carrier/ship deck rearming, alert standby, and launch queue
            if (u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Rearming)
            {
                var finiteMag = cl is { Enabled: true, FiniteAviationMagazines: true };
                var waveGateHold = IsHeldForStrikeWave(world, u, cl);

                if (u.IsLandBasedAir)
                {
                    u.Pos = u.HomeAirbasePos;
                    u.Z = 0.0;
                    u.SpeedMps = 0.0;
                    u.RadarActive = false;
                    u.JammingActive = false;
                    u.ActiveSonarOn = false;
                    var ab = u.HomeAirbaseUnitId > 0 ? world.GetUnit(u.HomeAirbaseUnitId) : null;
                    var abCanLaunch = ab is null || (ab.IsAlive && ab.FlightDeckHp > 0.0 && world.TimeS >= ab.NextDeckLaunchAtS);
                    if (world.TimeS >= u.RearmReadyAtS && !world.TeamWithdrawing[(int)u.Team] && abCanLaunch && !waveGateHold)
                    {
                        if (!TryRearmFromHostMagazine(world, u, ab, finiteMag))
                        {
                            u.RearmReadyAtS = world.TimeS + 3600.0;
                            continue;
                        }
                        if (ab is not null)
                            ab.NextDeckLaunchAtS = world.TimeS + ab.AirbaseLaunchIntervalS;
                        u.FuelRemainingS = u.Spec.EnduranceS;
                        u.SonobuoysRemaining = u.Spec.SonobuoyCapacity > 0 ? u.Spec.SonobuoyCapacity : 16;
                        foreach (var m in u.Mounts) m.CooldownS = 0.0;
                        u.AirState = AirMissionState.Airborne;
                        u.Z = u.Spec.DefaultAltitudeM;
                        u.SpeedMps = u.Spec.CruiseSpeedMps;
                        u.HeadingRad = u.Team == TeamId.TeamA ? 0.0 : System.Math.PI;
                        u.LaunchOnContact = false;
                        u.HasLaunchedBefore = true;
                        world.LogEvent("air_relaunch", u.Team, $"{u.Callsign} completed turnaround and relaunched from {(ab is not null ? ab.Callsign : "land airbase")}");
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
                u.JammingActive = false;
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
                    foreach (var m in u.Mounts) m.CooldownS = 0.0;
                    if (!world.TeamWithdrawing[(int)u.Team] && home.IsOperational && home.FlightDeckHp > 0.0 && world.TimeS >= home.NextDeckLaunchAtS && !waveGateHold)
                    {
                        if (!TryRearmFromHostMagazine(world, u, home, finiteMag))
                        {
                            u.RearmReadyAtS = world.TimeS + 3600.0;
                            continue;
                        }
                        var baseInterval = home.Spec.HangarSpec?.LaunchIntervalS ?? 20.0;
                        var homeSea = world.EffectiveSeaStateAt(home.Pos);
                        var seaMult = homeSea >= 6
                            ? (deckType is DeckType.Stobar or DeckType.Catobar or DeckType.Emals ? 1.35 : 1.20)
                            : (homeSea >= 5
                                ? (deckType is DeckType.Stobar or DeckType.Catobar or DeckType.Emals ? 1.20 : 1.10)
                                : 1.0);
                        var nightDeckMult = (home.Spec.IsCarrier && world.Scenario.DiurnalCycle is { Enabled: true } dc)
                            ? 1.0 + world.EffectiveNightFactor() * (dc.NightDeckIntervalMult - 1.0)
                            : 1.0;
                        home.NextDeckLaunchAtS = world.TimeS + baseInterval * seaMult * nightDeckMult;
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

            // Stationary coastal TEL batteries and airbases stay pinned and proceed directly to draining PendingLaunches
            if (u.IsStationarySite)
            {
                u.SpeedMps = 0.0;
                u.TargetSpeedMps = 0.0;
                if (u.IsAirbase && u.FlightDeckHp <= 0.0 && u.RunwayRepairCompleteAtS > 0.0 && world.TimeS >= u.RunwayRepairCompleteAtS)
                {
                    u.FlightDeckHp = u.Spec.Subsystems.FlightDeck * 0.65;
                    u.IsMissionKilled = false;
                    u.MissionKillConfirmedAtS = double.MaxValue;
                    u.RunwayRepairCompleteAtS = -1.0;
                    world.LogEvent("runway_repaired", u.Team, $"{u.Callsign} runway crater repairs completed (flight ops resumed)");
                }
            }
            else
            {
            // Smooth turning and speed clamping (with realistic turning speed bleed)
            var localSea = world.EffectiveSeaStateAt(u.Pos);
            var effMax = u.EffectiveMaxSpeedMps(localSea, world.TimeS);
            var headingErr = System.Math.Abs(Kinematics.NormalizeAngle(u.TargetHeadingRad - u.HeadingRad));
            var turnBleed = u.Spec.Domain == Domain.Surface
                ? System.Math.Max(0.82, 1.0 - 0.16 * System.Math.Min(headingErr / (System.Math.PI * 0.5), 1.0))
                : 1.0;
            var desiredSpeed = System.Math.Clamp(u.TargetSpeedMps * turnBleed, 0.0, effMax);
            if (u.IsMissionKilled && u.Spec.Domain is Domain.Surface or Domain.Subsurface)
            {
                u.RadarActive = false;
                u.JammingActive = false;
                u.ActiveSonarOn = false;
                u.TowedSonarDeployed = false;
                u.RadarWakeReadyAtS = -1.0;

                if (u.PropulsionHealthRatio < 0.1)
                {
                    desiredSpeed = 0.0;
                }
                else
                {
                    var rearX = u.Team == TeamId.TeamA ? 85000.0 : world.Scenario.WidthM - 85000.0;
                    var safeY = System.Math.Clamp(u.Pos.Y, 120000.0, System.Math.Max(120000.0, world.Scenario.HeightM - 120000.0));
                    var retreatPt = new Vec2(rearX, safeY);
                    if (Vec2.Distance(u.Pos, retreatPt) <= 35000.0)
                    {
                        desiredSpeed = 0.0;
                    }
                    else
                    {
                        u.TargetHeadingRad = (retreatPt - u.Pos).AngleRad;
                        desiredSpeed = System.Math.Min(effMax, u.Spec.Domain == Domain.Surface ? 3.5 : 2.0);
                    }
                }
            }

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
                zTarget = System.Math.Clamp(zTarget, -(world.EffectiveWaterDepthAt(u.Pos) - 20.0), -15.0);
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
                        {
                            CombatSystem.ExecuteQueuedInterceptor(world, u, pl, threat);
                        }
                        else
                        {
                            var mt = u.Mounts.FirstOrDefault(m => string.Equals(m.MountId, pl.MountId, StringComparison.OrdinalIgnoreCase));
                            if (mt is not null)
                                mt.Ammo[pl.Weapon.Id] = mt.Ammo.GetValueOrDefault(pl.Weapon.Id) + 1;
                        }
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
                u.TargetZ = System.Math.Max(-(world.EffectiveWaterDepthAt(u.Pos) - 30.0), -150.0);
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
            var knownThreatNear = false;
            if (u.BatteryPct > 10.0)
            {
                var table = world.Tracks[(int)u.Team];
                foreach (var tr in table.UnitTracks.Values)
                {
                    if (tr.IsMissionKilledObserved) continue;
                    if (tr.Domain == Domain.Air && tr.IsClassified && tr.ObservedRoleClass is not ("mpa" or "helo")) continue;
                    if (Vec2.DistanceSquared(u.Pos, tr.EstimatedPos) <= 60000.0 * 60000.0)
                    {
                        knownThreatNear = true;
                        break;
                    }
                }
            }
            if (!knownThreatNear)
            {
                u.IsSnorkeling = true;
                u.TargetZ = -15.0;
                u.TargetSpeedMps = System.Math.Min(u.TargetSpeedMps, 3.5);
                world.LogEvent("snorkel_start", u.Team, $"{u.Callsign} battery low ({u.BatteryPct:F0}%), rising to snorkel depth");
            }
        }
    }

    private static bool IsHeldForStrikeWave(BattleWorld world, UnitState air, Data.CampaignLogisticsSpec? cl)
    {
        if (cl is null || !cl.Enabled || cl.StrikeWaveCycleS <= 0.0 || !air.HasLaunchedBefore)
            return false;
        var isOffensiveRole = air.Spec.IsBomber || air.Spec.IsFighter || (air.Spec.IsIsr && air.InitialTotalAmmo > 0);
        if (!isOffensiveRole) return false;
        var hasStrikeOrd = false;
        foreach (var mt in air.Mounts)
        {
            foreach (var (wid, cnt) in mt.InitialAmmo)
            {
                if (cnt <= 0) continue;
                var wt = world.Db.Weapons[wid].Type;
                if (wt is WeaponType.Ashm or WeaponType.Arm) { hasStrikeOrd = true; break; }
            }
            if (hasStrikeOrd) break;
        }
        if (!hasStrikeOrd) return false;
        // Allow launches inside a 25-minute wave surge window every StrikeWaveCycleS
        return (world.TimeS % cl.StrikeWaveCycleS) > 1500.0;
    }

    private static bool HasRemainingAam(BattleWorld world, UnitState air) =>
        air.Mounts.Any(m => m.Ammo.Any(kv =>
            kv.Value > 0 && world.Db.Weapons.TryGetValue(kv.Key, out var w) && w.Type == WeaponType.Aam));

    private static bool HostHasMatchingAam(BattleWorld world, UnitState air, UnitState host) =>
        air.Mounts.Any(m => m.InitialAmmo.Any(kv =>
            kv.Value > 0
            && world.Db.Weapons.TryGetValue(kv.Key, out var w)
            && w.Type == WeaponType.Aam
            && host.AviationOrdnanceStock.GetValueOrDefault(kv.Key) > 0));

    private static bool TryRearmFromHostMagazine(BattleWorld world, UnitState air, UnitState? host, bool finiteMag)
    {
        if (!air.HasLaunchedBefore)
        {
            if (air.Spec.IsFighter && !HasRemainingAam(world, air))
            {
                if (!air.MagazineDepletedLogged)
                {
                    air.MagazineDepletedLogged = true;
                    world.LogEvent("magazine_depleted", air.Team, $"{air.Callsign} held grounded — no AAM loaded");
                }
                return false;
            }
            return true;
        }
        if (!finiteMag)
        {
            foreach (var m in air.Mounts)
            {
                foreach (var (wid, initCnt) in m.InitialAmmo)
                    m.Ammo[wid] = initCnt;
            }
            if (air.Spec.IsFighter && !HasRemainingAam(world, air))
            {
                if (!air.MagazineDepletedLogged)
                {
                    air.MagazineDepletedLogged = true;
                    world.LogEvent("magazine_depleted", air.Team, $"{air.Callsign} held grounded — no AAM loaded");
                }
                return false;
            }
            return true;
        }

        if (host is null)
        {
            if (air.Spec.IsFighter && !HasRemainingAam(world, air))
            {
                if (!air.MagazineDepletedLogged)
                {
                    air.MagazineDepletedLogged = true;
                    world.LogEvent("magazine_depleted", air.Team, $"{air.Callsign} held grounded — no AAM loaded");
                }
                return false;
            }
        }
        else
        {
            if (air.Spec.IsFighter && !HasRemainingAam(world, air) && !HostHasMatchingAam(world, air, host))
            {
                if (!air.MagazineDepletedLogged)
                {
                    air.MagazineDepletedLogged = true;
                    world.LogEvent("magazine_depleted", air.Team, $"{air.Callsign} held grounded — no AAM available on {host.Callsign}");
                }
                return false;
            }

            foreach (var m in air.Mounts)
            {
                foreach (var (wid, initCnt) in m.InitialAmmo)
                {
                    var cur = m.Ammo.GetValueOrDefault(wid);
                    if (cur >= initCnt) continue;
                    var avail = host.AviationOrdnanceStock.GetValueOrDefault(wid);
                    var draw = System.Math.Min(initCnt - cur, avail);
                    if (draw > 0)
                    {
                        m.Ammo[wid] = cur + draw;
                        host.AviationOrdnanceStock[wid] = avail - draw;
                    }
                }
            }
        }
        if (air.InitialTotalAmmo > 0 && air.RemainingTotalAmmo() == 0)
        {
            var hasNonWeaponMission = air.Spec.IsAew
                || (air.Spec.IsEw && air.Spec.DecoysEw.EwJamPower > 0.0)
                || air.Spec.IsIsr
                || (air.Spec.IsMpa && air.Spec.SonobuoyCapacity > 0);
            if (hasNonWeaponMission)
                return true;

            if (!air.MagazineDepletedLogged)
            {
                air.MagazineDepletedLogged = true;
                var hostLabel = host?.Callsign ?? "off-map base";
                world.LogEvent("magazine_depleted", air.Team, $"{air.Callsign} held grounded — {hostLabel} aviation magazine depleted");
            }
            return false;
        }
        return true;
    }
}
