using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;

namespace SeaCombat.SimCore.State;

public sealed class MountRuntimeState
{
    public string MountId { get; init; } = string.Empty;
    public string MountClass { get; init; } = string.Empty;
    public Dictionary<string, int> Ammo { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> InitialAmmo { get; } = new(StringComparer.OrdinalIgnoreCase);
    public double CooldownS { get; set; }
    public int TotalAmmoFired { get; set; }
    public int EngagedMunitionId { get; set; } = -1;
    public double SlewReadyAtS { get; set; }
    public double LastBurstTimeS { get; set; } = -1000.0;

    public int Remaining(string weaponId) =>
        Ammo.TryGetValue(weaponId, out var c) ? c : 0;

    public bool TryConsume(string weaponId, bool unlimited)
    {
        if (unlimited)
        {
            TotalAmmoFired++;
            return true;
        }
        if (!Ammo.TryGetValue(weaponId, out var c) || c <= 0) return false;
        Ammo[weaponId] = c - 1;
        TotalAmmoFired++;
        return true;
    }

    public int TotalRemaining() => Ammo.Values.Sum();
}

public sealed class PendingLaunch
{
    public double ReadyTimeS { get; init; }
    public string MountId { get; init; } = string.Empty;
    public WeaponSpec Weapon { get; init; } = null!;
    public int TargetUnitId { get; init; } = -1;
    public int InterceptTargetMunitionId { get; init; } = -1;
    public Vec2 TargetPos { get; init; }
    public double TargetZ { get; init; }
    public bool IsInterceptor => InterceptTargetMunitionId >= 0;
    public bool IsAntiAirUnitSam { get; init; }
    public Vec2 TargetVel { get; init; }
    public bool WastedVsCheapDrone { get; init; }
    public double TrackAgeS { get; init; }
}

public sealed class UnitState
{
    public int Id { get; init; }
    public string Callsign { get; init; } = string.Empty;
    public TeamId Team { get; init; }
    public string Faction { get; init; } = string.Empty;
    public PlatformSpec Spec { get; init; } = null!;
    public string? TaskGroupId { get; init; }
    public double ArrivalTimeS { get; init; }
    public bool HasArrived { get; set; } = true;

    // Kinematics (SI: m, m/s, rad)
    public Vec2 Pos { get; set; }
    public double Z { get; set; }
    public double HeadingRad { get; set; }
    public double SpeedMps { get; set; }
    public double TargetSpeedMps { get; set; }
    public double TargetHeadingRad { get; set; }
    public double TargetZ { get; set; }

    public Vec2 Velocity => Vec2.FromAngle(HeadingRad, SpeedMps);

    // Survivability
    public double InitialHullHp { get; set; }
    public double HullHp { get; set; }
    public double SensorsHp { get; set; }
    public double WeaponsHp { get; set; }
    public double PropulsionHp { get; set; }
    public double FlightDeckHp { get; set; }
    public double OngoingDps { get; set; }
    public bool IsMissionKilled { get; set; }
    public bool IsSunk { get; set; }
    public bool IsOperational => HasArrived && !IsSunk && !IsMissionKilled;
    public bool IsAlive => HasArrived && !IsSunk;

    public double SensorHealthRatio => Spec.Subsystems.Sensors > 0 ? System.Math.Clamp(SensorsHp / Spec.Subsystems.Sensors, 0.0, 1.0) : 1.0;
    public double WeaponsHealthRatio => Spec.Subsystems.Weapons > 0 ? System.Math.Clamp(WeaponsHp / Spec.Subsystems.Weapons, 0.0, 1.0) : 1.0;
    public double PropulsionHealthRatio => Spec.Subsystems.Propulsion > 0 ? System.Math.Clamp(PropulsionHp / Spec.Subsystems.Propulsion, 0.0, 1.0) : 1.0;

    // Sensors, EMCON & EW
    public List<SensorSpec> Sensors { get; init; } = new();
    public bool RadarActive { get; set; }
    public bool JammingActive { get; set; }
    public double JammingOffUntilS { get; set; }
    public double LastDrfmSpoofS { get; set; } = -1000.0;
    public double MaxRadarLpiFactor { get; set; } = 1.0;
    public bool ActiveSonarOn { get; set; }
    public bool TowedSonarDeployed { get; set; }
    public int MaxFireControlChannels { get; set; }
    public int ActiveFireControlChannelsUsed { get; set; }
    public double MaxRadarRangeM { get; set; }

    // Weapons & Decoys
    public List<MountRuntimeState> Mounts { get; } = new();
    public Dictionary<string, double> ReactionTimersByThreat { get; } = new(); // TrackId/MunitionId -> ready time
    public int ChaffIrAmmo { get; set; }
    public int ActiveRfDecoyAmmo { get; set; }
    public int AcousticDecoyAmmo { get; set; }
    public double DecoyCooldownS { get; set; }
    public double ActiveDecoyBuffUntilS { get; set; }
    public double ChaffCloudUntilS { get; set; }
    public double ActiveRfCloudUntilS { get; set; }
    public double AcousticDecoyBuffUntilS { get; set; }
    public double NextActivePingS { get; set; }
    public double EmconOffUntilS { get; set; }
    public double RadarWakeReadyAtS { get; set; } = -1.0;

    // Submarine Battery / AIP
    public double BatteryPct { get; set; } = 100.0;
    public double AipRemainingS { get; set; }
    public bool IsSnorkeling { get; set; }

    // Air / Helo resources
    public double FuelRemainingS { get; set; }
    public int SonobuoysRemaining { get; set; }
    public double NextSalvoReadyS { get; set; }
    public double NextEvadeDecisionS { get; set; }
    public double LastHitTimeS { get; set; } = -1000.0;
    public int LastAttackerUnitId { get; set; } = -1;
    public string LastAttackerWeaponId { get; set; } = string.Empty;
    public string LastAttackerCallsign { get; set; } = string.Empty;
    public double NeutralizedAtS { get; set; } = double.MaxValue;
    public double MissionKillConfirmedAtS { get; set; } = double.MaxValue;
    public bool HasBdaPendingOrConfirmed => MissionKillConfirmedAtS < 1e9;
    public double NextSubMissileCycleS { get; set; }
    public int HomeShipUnitId { get; set; } = -1;
    public int EscortCarrierUnitId { get; set; } = -1;
    public bool IsLandBasedAir { get; set; }
    public bool IsCoastalTel => Spec.RoleTags.Contains("coastal_tel", StringComparer.OrdinalIgnoreCase);
    public bool IsAirbase => Spec.RoleTags.Contains("airbase", StringComparer.OrdinalIgnoreCase);
    public bool IsStationarySite => IsCoastalTel || IsAirbase;
    public Vec2 HomeAirbasePos { get; set; }
    public string? HomeAirbaseId { get; set; }
    public int HomeAirbaseUnitId { get; set; } = -1;
    public Dictionary<string, int> AviationOrdnanceStock { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> AviationOrdnanceCookedOff { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool MagazineDepletedLogged { get; set; }
    public double RunwayRepairCompleteAtS { get; set; } = -1.0;
    public double AirbaseRepairTimeS { get; set; } = 21600.0;
    public double AirbaseLaunchIntervalS { get; set; } = 45.0;
    public int UnrepSupplyUnits { get; set; }
    public int UnrepTargetHvuId { get; set; } = -1;
    public double UnrepCompleteAtS { get; set; } = -1.0;
    public bool IsUnrepActive => UnrepCompleteAtS > 0.0;
    public AirMissionState AirState { get; set; } = AirMissionState.Airborne;
    public double RearmReadyAtS { get; set; }
    public double NextDeckLaunchAtS { get; set; }
    public bool LaunchOnContact { get; set; }
    public bool HasLaunchedBefore { get; set; } = true;
    public double NextSonobuoyDropS { get; set; }
    public double RadarToggleReadyAtS { get; set; }
    public double EvadeUntilS { get; set; }
    public double EvadeHeadingRad { get; set; }
    public double TowedTransitionUntilS { get; set; }
    public double LastCommsSyncS { get; set; } = -1000.0;
    public double NextCommsPeekS { get; set; }
    public double CommsPeekUntilS { get; set; }
    public double SubLaunchClearUntilS { get; set; }
    public double SubLaunchClearHeadingRad { get; set; }
    public Vec2? SubMemoryContactPos { get; set; }
    public Vec2 SubMemoryContactVel { get; set; }
    public double SubMemoryContactTimeS { get; set; } = -1.0;
    public Vec2 SearchWaypoint { get; set; }
    public bool HasSearchWaypoint { get; set; }
    public int PatrolLegIndex { get; set; }
    public double EvadeSamUntilS { get; set; }
    public double EvadeSamHeadingRad { get; set; }

    // Layer 1 & 2 bounded tactical randomization (seeded via world.Rng)
    public int CrankPreferenceSign { get; set; } = 1;
    public double CrankJitterRad { get; set; }
    public double NextCrankFlipS { get; set; } = 90.0;
    public int MultiAxisApproachSign { get; set; } = 1;
    public double MultiAxisOffsetRad { get; set; } = 0.35;
    public double RadarBlinkPhaseS { get; set; }
    public double PatrolPhaseJitterM { get; set; }
    public bool IsFeintElement { get; set; }
    public double ShootScootUntilS { get; set; } = -1000.0;
    public double ShootScootHeadingRad { get; set; }

    // Sequential launch queue & incident runtime timers
    public List<PendingLaunch> PendingLaunches { get; } = new();
    public double RadarGlitchUntilS { get; set; }
    public double LaserOverheatUntilS { get; set; }
    public double LaserAccumHeatS { get; set; }
    public double PropulsionCasualtyUntilS { get; set; }
    public double CicDisruptedUntilS { get; set; }
    public double DippingHoverUntilS { get; set; }
    public Dictionary<string, double> MountJamUntilS { get; } = new(StringComparer.OrdinalIgnoreCase);

    // Telemetry / Combat Stats
    public double DamageDealt { get; set; }
    public int Kills { get; set; }
    public int MissionKillsInflicted { get; set; }
    public double AmmoCostBurned { get; set; }
    public int InitialTotalAmmo { get; set; }
    public int ShotsFired { get; set; }
    public int InterceptsScored { get; set; }
    public double TotalRadarOnTimeS { get; set; }
    public double SnorkelTimeS { get; set; }
    public bool EverDetected { get; set; }
    public double UndetectedHighSpeedTimeS { get; set; }
    public string KilledByWeaponId { get; set; } = string.Empty;
    public string KilledByCallsign { get; set; } = string.Empty;

    public bool HasActiveEmitter => IsAlive && (RadarActive || JammingActive);

    public int RemainingTotalAmmo() => Mounts.Sum(m => m.TotalRemaining());

    public int CountWeapon(string weaponId) => Mounts.Sum(m => m.Remaining(weaponId));

    public int InitialWeaponCount(string weaponId) => Mounts.Sum(m => m.InitialAmmo.TryGetValue(weaponId, out var c) ? c : 0);

    public int AvailableChannels()
    {
        var effMax = SensorHealthRatio < 0.5
            ? System.Math.Max(1, (int)System.Math.Floor(MaxFireControlChannels * 0.6))
            : MaxFireControlChannels;
        return System.Math.Max(0, effMax - ActiveFireControlChannelsUsed);
    }

    public double EffectiveRcsM2(double snorkelRcsM2) =>
        Spec.Domain == Domain.Subsurface && IsSnorkeling ? snorkelRcsM2 : Spec.RcsM2;

    public bool IsBelowThermocline(double thermoclineDepthM) =>
        Spec.Domain == Domain.Subsurface && Z < thermoclineDepthM;

    public double EffectiveMaxSpeedMps(int seaState, double currentTimeS = 0.0)
    {
        var speed = Spec.MaxSpeedMps;
        if (PropulsionHealthRatio < 0.3)
            speed *= 0.35;
        else if (PropulsionHealthRatio < 0.7)
            speed *= 0.75;

        if (currentTimeS < PropulsionCasualtyUntilS)
            speed *= 0.60;

        if (Spec.Domain == Domain.Air && currentTimeS < DippingHoverUntilS)
            speed = System.Math.Min(speed, 10.0);

        if (TowedSonarDeployed)
        {
            var cap = Sensors.Where(s => s.TowedSpeedCapMps.HasValue).Select(s => s.TowedSpeedCapMps!.Value).DefaultIfEmpty(9.5).Min();
            speed = System.Math.Min(speed, cap);
        }

        if (Spec.Domain == Domain.Surface)
        {
            if (Spec.HullHp > 0)
            {
                var hullRatio = HullHp / Spec.HullHp;
                if (hullRatio < 0.35)
                    speed *= 0.45 + 0.55 * (hullRatio / 0.35);
            }
            if (Spec.DisplacementTons < 1500.0 && seaState >= 4)
            {
                speed *= System.Math.Max(0.55, 1.0 - 0.09 * (seaState - 3));
            }
            else if (seaState >= 5)
            {
                // Wave drag slows large warships in high sea states too
                speed *= System.Math.Max(0.82, 1.0 - 0.08 * (seaState - 4));
            }
        }

        return speed;
    }
}
