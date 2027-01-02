using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;

namespace SeaCombat.SimCore.State;

public sealed class MunitionState
{
    public int Id { get; init; }
    public WeaponSpec Spec { get; init; } = null!;
    public TeamId Team { get; init; }
    public int ShooterUnitId { get; init; }
    public string ShooterCallsign { get; init; } = string.Empty;

    // Targeting (either a unit or another munition for SAM interceptors)
    public int TargetUnitId { get; set; } = -1;
    public int InterceptTargetMunitionId { get; set; } = -1;
    public Vec2 TargetPos { get; set; }
    public Vec2 TargetVel { get; set; }
    public double TargetZ { get; set; }

    public bool IsInterceptor => InterceptTargetMunitionId >= 0;
    public bool IsAntiAirUnitSam { get; init; }
    public bool IsActive { get; set; } = true;
    public bool UsesFireControlChannel { get; init; }
    public bool ChannelReleased { get; set; }

    // Kinematics
    public Vec2 LaunchPos { get; init; }
    public Vec2 Pos { get; set; }
    public Vec2 PrevPos { get; set; }
    public double Z { get; set; }
    public double PrevZ { get; set; }
    public double VzMps { get; set; }
    public double HeadingRad { get; set; }
    public double SpeedMps { get; set; }
    public double PeakBoostSpeedMps { get; init; }
    public bool SeekerLocked { get; set; }
    public bool HasRetargeted { get; set; }
    public int PhaseIndex { get; set; }
    public double FlightTimeS { get; set; }
    public double TraveledM { get; set; }
    public double WeavePhaseRad { get; init; }
    public double TrackAgeAtLaunchS { get; init; }
    public double LaunchedAtS { get; init; }
    public bool IsDud { get; set; }
    public bool LaunchFailed { get; set; }

    // Defense tracking
    public bool DetectedByEnemy { get; set; }
    public bool DetectedBySurfaceRadar { get; set; }
    public bool DetectedBySbirs { get; set; }
    public double LastSurfaceRadarSeenS { get; set; } = -1.0;
    public double FirstDetectedTimeS { get; set; } = -1.0;
    public bool SoftKillAttempted { get; set; }
    public bool JammedInsFallback { get; set; }
    public bool DatalinkJammed { get; set; }
    public bool HomeOnJamLocked { get; set; }
    public double IlluminationLostS { get; set; }
    public double NextDatalinkJamCheckS { get; set; }
    public double SoftKillPkMult { get; set; } = 1.0;
    public double LaserDwellAccumS { get; set; }
    public double LastPointDefenseCheckS { get; set; }
    public List<int> PendingInterceptorIds { get; } = new();
    public double TimeToImpactEstimateS { get; set; } = double.MaxValue;
    public string Resolution { get; set; } = "in_flight";
}

public sealed class FalseSonarContact
{
    public int SyntheticId { get; init; }
    public TeamId Team { get; init; }
    public Vec2 Pos { get; init; }
    public double ExpiresAtS { get; init; }
}

public sealed class FalseRadarContact
{
    public int SyntheticId { get; init; }
    public TeamId Team { get; init; }
    public int SourceUnitId { get; init; }
    public Vec2 Pos { get; set; }
    public Vec2 Vel { get; init; }
    public Domain Domain { get; init; }
    public double CreatedAtS { get; init; }
    public double ExpiresAtS { get; init; }
}

public sealed class TrackEntry
{
    public int TargetUnitId { get; init; }
    public TrackLevel Level { get; set; }
    public Vec2 EstimatedPos { get; set; }
    public Vec2 EstimatedVel { get; set; }
    public double EstimatedZ { get; set; }
    public Domain Domain { get; set; }
    public double UncertaintyM { get; set; }
    public double LastUpdatedS { get; set; }
    public double LastBearingRad { get; set; }
    public bool HasActiveEmitter { get; set; }
    public bool IsMissionKilledObserved { get; set; }
    public int DetectedByUnitId { get; set; }
    public int SourceCecTier { get; set; } = 1;
    public double FirstDetectedS { get; set; }
    public double SharedAvailableAtS { get; set; }
    public bool IsSubLaunchDatum { get; set; }
    public bool IsDeadReckoned { get; set; }
    public bool IsClassified { get; set; }
    public bool IsFalseGhost { get; set; }

    // FOW-safe observed classification populated only by SensorSystem
    public string ObservedRoleClass { get; set; } = string.Empty;
    public double ObservedDisplacementTons { get; set; } = 4000.0;
    public bool ObservedIsStealth { get; set; }
    public bool ObservedIsAirbase => ObservedRoleClass == "airbase";
    public bool ObservedIsDdgOrIamd => ObservedRoleClass is "ddg" or "cruiser" or "iamd";
    public bool ObservedIsCapitalOrDdg =>
        ObservedRoleClass is "carrier" or "cruiser" or "ddg" or "iamd" or "airbase"
        || (ObservedRoleClass is not ("frigate" or "corvette" or "convoy" or "usv") && ObservedDisplacementTons >= 8500.0);
    public bool ObservedIsUsv => ObservedRoleClass == "usv";
    public bool ObservedIsIsrOrUav => ObservedRoleClass is "isr" or "uav";
    public bool ObservedIsAewOrIsr => ObservedRoleClass is "aew" or "isr" or "uav";
    public bool ObservedIsSlowHvt => ObservedRoleClass is "aew" or "bomber" or "ew" or "mpa";
}

public sealed class SonobuoyState
{
    public int Id { get; init; }
    public TeamId Team { get; init; }
    public Vec2 Pos { get; init; }
    public double DepthM { get; init; } = -120.0;
    public double DeployedAtS { get; init; }
    public double ExpiresAtS { get; init; }
    public double MaxRangeM { get; init; } = 18000.0;
    public double Sensitivity { get; init; } = 1.15;
}

public sealed class SubLaunchDatum
{
    public Vec2 Pos { get; init; }
    public double TimeS { get; init; }
    public int SuspectUnitId { get; init; }
}

public sealed class SalvoOrder
{
    public int UnitId { get; init; }
    public string MountId { get; init; } = string.Empty;
    public string WeaponId { get; init; } = string.Empty;
    public int Count { get; init; }
    public int TargetUnitId { get; set; } = -1;
    public double LaunchAtS { get; set; }
    public bool Dispatched { get; set; }
}

public sealed class FleetSalvoPlan
{
    public int TargetUnitId { get; set; }
    public double PlannedImpactTimeS { get; set; }
    public double CreatedAtS { get; set; }
    public int RemainingBudget { get; set; }
    public Vec2 LastKnownTargetPos { get; set; }
    public Vec2 LastKnownTargetVel { get; set; }
    public double LastKnownTargetZ { get; set; }
    public double LastTargetSeenS { get; set; }
    public HashSet<int> ContributedUnits { get; } = new();
    public List<SalvoOrder> Orders { get; } = new();
}

public sealed class FactionTrackTable
{
    public TeamId Team { get; init; }
    public Dictionary<int, TrackEntry> UnitTracks { get; } = new();
    public Dictionary<int, (double BearingRad, Vec2 ObserverPos, double TimeS)> EsmBearings { get; } = new();
    public Dictionary<int, List<(double BearingRad, Vec2 ObserverPos, double TimeS, int ObserverId)>> EsmBearingHistory { get; } = new();
    public Dictionary<int, double> LastEsmTriangulateLogS { get; } = new();
    public HashSet<int> DetectedMunitionIds { get; } = new();
    public Dictionary<int, double> MunitionFirstSeenS { get; } = new();
    public List<SubLaunchDatum> FlamingDatums { get; } = new();
    public Dictionary<int, List<int>> PendingAntiAirUnitSams { get; } = new();
    public Dictionary<int, double> CounterAirCooldownByTarget { get; } = new();
    public double LastSurfaceEnemySeenS { get; set; } = -1000.0;
    public bool HasObservedHypersonicThreat { get; set; }
    public FleetSalvoPlan? ActiveSalvoPlan { get; set; }
}

public sealed class SimEvent
{
    public double TimeS { get; init; }
    public string Type { get; init; } = string.Empty;
    public string Team { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}

public sealed class WeaponStats
{
    public string WeaponId { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public int Fired { get; set; }
    public int Misfired { get; set; }
    public int Duds { get; set; }
    public int SamIntercepted { get; set; }
    public int SoftKilled { get; set; }
    public int PointDefKilled { get; set; }
    public int Missed { get; set; }
    public int Hits { get; set; }
    public int Kills { get; set; }
    public int PayloadDropped { get; set; }
    public double TotalDamage { get; set; }
    public double AmmoCostBurned { get; set; }
    public int WastedVsCheapDrone { get; set; }
    public int OverkillVsMissionKill { get; set; }
}
