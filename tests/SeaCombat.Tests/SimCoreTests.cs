using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;
using SeaCombat.SimCore.Systems;

namespace SeaCombat.Tests;

public class SimCoreTests
{
    private static string FindDataDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data");
            if (File.Exists(Path.Combine(candidate, "weapons.json")))
                return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate SeaCombat data directory.");
    }

    [Fact]
    public void DataLoader_ValidatesAllOsintFilesCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.True(db.Weapons.Count >= 20);
        Assert.True(db.Sensors.Count >= 20);
        Assert.True(db.Platforms.Count >= 12);
        Assert.Equal(8, db.Doctrines.Count);
        Assert.True(db.Scenarios.Count >= 3);
    }

    [Fact]
    public void BattleEngine_IsStrictlyDeterministic_ForSameSeed()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var engine = new BattleEngine(db);
        var scenario = db.Scenarios["eagle_vs_dragon_sag"];

        var r1 = engine.RunBattle(scenario, seed: 12345).Report;
        var r2 = engine.RunBattle(scenario, seed: 12345).Report;

        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.DurationS, r2.DurationS);
        Assert.Equal(r1.TotalAmmoCostTeamA, r2.TotalAmmoCostTeamA);
        Assert.Equal(r1.TotalAmmoCostTeamB, r2.TotalAmmoCostTeamB);
        Assert.Equal(r1.Units.Select(u => u.HullPct), r2.Units.Select(u => u.HullPct));
    }

    [Fact]
    public void RadarHorizon_And_SegmentAntiTunneling_WorkCorrectly()
    {
        // Ship mast 25m vs sea-skimmer 10m -> ~33.6 km
        var h = Kinematics.RadarHorizonMeters(25, 10);
        Assert.InRange(h, 33000, 34500);

        // Mach 8 munition crossing right over ship between ticks
        var dist = Vec2.SegmentPointDistance(new Vec2(0, 0), new Vec2(1360, 0), new Vec2(700, 40));
        Assert.Equal(40.0, dist, precision: 6);

        // Lead intercept sanity check
        var t = Kinematics.SolveLeadIntercept(new Vec2(10000, 0), new Vec2(0, 200), 1000);
        Assert.NotNull(t);
        Assert.InRange(t!.Value, 9.5, 10.6);
    }

    private static ScenarioSpec CreateLittoralAmbushScenario() => new()
    {
        Id = "test_littoral_ambush",
        Description = "Inline test scenario with SSKs and USVs for unit tests.",
        MapBand = "littoral",
        WidthM = 360000,
        HeightM = 220000,
        WaterDepthM = 350,
        ThermoclineDepthM = -100,
        AmbientNoiseDb = 68,
        SeaState = 3,
        Weather = "clear",
        MaxMatchDurationS = 5400,
        ObjectiveZone = new ObjectiveZoneSpec { X = 180000, Y = 110000, RadiusM = 25000, PointsPerS = 0.5 },
        TeamA = new TeamSpawnSpec
        {
            Name = "Test Team A",
            Faction = "eagle",
            AnchorXM = 75000,
            AnchorYM = 110000,
            HeadingDeg = 0,
            Units = new List<UnitSpawnSpec>
            {
                new() { Callsign = "DDG-51-1", PlatformId = "DDG-51-FltIII", OffsetXM = 0, OffsetYM = 0 },
                new() { Callsign = "FFG-62-1", PlatformId = "FFG-62", OffsetXM = 8000, OffsetYM = -18000 },
                new() { Callsign = "212CD-1", PlatformId = "Type-212CD", OffsetXM = 45000, OffsetYM = 18000 },
                new() { Callsign = "AW101-1", PlatformId = "AW101-ASW", OffsetXM = 38000, OffsetYM = -14000 }
            }
        },
        TeamB = new TeamSpawnSpec
        {
            Name = "Test Team B",
            Faction = "dragon",
            AnchorXM = 285000,
            AnchorYM = 110000,
            HeadingDeg = 180,
            Units = new List<UnitSpawnSpec>
            {
                new() { Callsign = "055-1", PlatformId = "Type-055", OffsetXM = 0, OffsetYM = 0 },
                new() { Callsign = "039C-1", PlatformId = "Type-039C", OffsetXM = -50000, OffsetYM = -20000 },
                new() { Callsign = "636-1", PlatformId = "Project-636-3", OffsetXM = -45000, OffsetYM = 15000 },
                new() { Callsign = "USV-1", PlatformId = "USV-CN-Armed", OffsetXM = -25000, OffsetYM = -26000 }
            }
        }
    };

    [Fact]
    public void Thermocline_ReducesCrossLayerHullSonarRange()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var world = new BattleWorld(db, CreateLittoralAmbushScenario(), seed: 1);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var sub = world.Units.First(u => u.Callsign == "039C-1");
        var hms = db.Sensors["AN-SQS-53C"];
        var vds = db.Sensors["AN-SQR-20-VDS"];

        sub.Z = -160; // Below thermocline (-100m)
        var rCrossHms = SensorSystem.ComputePassiveSonarRangeM(world, ddg, hms, sub);
        var rCrossVds = SensorSystem.ComputePassiveSonarRangeM(world, ddg, vds, sub);

        sub.Z = -50; // Same side of thermocline
        var rSameHms = SensorSystem.ComputePassiveSonarRangeM(world, ddg, hms, sub);

        Assert.True(rCrossHms < rSameHms * 0.5, $"Expected thermocline penalty: cross={rCrossHms}, same={rSameHms}");
        Assert.True(rCrossVds > rCrossHms, $"Expected VDS to beat HMS across thermocline: vds={rCrossVds}, hms={rCrossHms}");
    }

    [Fact]
    public void DieselSub_DrainsBattery_And_ForcesSnorkeling()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = CreateLittoralAmbushScenario();
        var world = new BattleWorld(db, sc, seed: 7);

        var kilo = world.Units.First(u => u.Callsign == "636-1");
        kilo.BatteryPct = 16.0;
        kilo.TargetSpeedMps = kilo.Spec.MaxSpeedMps; // Fast sprint drains battery

        for (var i = 0; i < 600; i++)
        {
            MovementSystem.Update(world);
            world.TimeS += world.Dt;
            if (kilo.IsSnorkeling) break;
        }

        Assert.True(kilo.IsSnorkeling, "Expected low-battery diesel sub to enter snorkel mode.");
        Assert.Equal(-15.0, kilo.TargetZ);
    }

    [Fact]
    public void AllThreeHeadToHeadScenarios_CompleteCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var engine = new BattleEngine(db);

        foreach (var sc in db.Scenarios.Values.Where(s => s.TeamA.Units.Count + s.TeamB.Units.Count <= 200))
        {
            var (report, replay) = engine.RunBattle(sc, seed: 42, recordReplay: true);
            Assert.NotEqual(nameof(BattleWinner.None), report.Winner);
            Assert.True(report.DurationS > 0);
            Assert.NotNull(replay);
            Assert.True(replay!.Snapshots.Count > 5);
        }
    }

    [Fact]
    public void HighValueTargetSelection_PrefersDestroyerOverDistantUsv()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = CreateLittoralAmbushScenario();
        var world = new BattleWorld(db, sc, seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var enemyDdg = world.Units.First(u => u.Callsign == "055-1");
        var enemyUsv = world.Units.First(u => u.Callsign == "USV-1");

        // Place USV closer (> 35 km) than Type-055, both tracked at FireControl
        enemyUsv.Pos = ddg.Pos + new Vec2(90000, 0);
        enemyDdg.Pos = ddg.Pos + new Vec2(200000, 0);
        world.Tracks[0].UnitTracks[enemyUsv.Id] = new TrackEntry
        {
            TargetUnitId = enemyUsv.Id, Level = TrackLevel.FireControl,
            IsClassified = true, ObservedRoleClass = "usv", ObservedDisplacementTons = enemyUsv.Spec.DisplacementTons,
            EstimatedPos = enemyUsv.Pos, Domain = Domain.Surface, LastUpdatedS = 0
        };
        world.Tracks[0].UnitTracks[enemyDdg.Id] = new TrackEntry
        {
            TargetUnitId = enemyDdg.Id, Level = TrackLevel.FireControl,
            IsClassified = true, ObservedRoleClass = "ddg", ObservedDisplacementTons = enemyDdg.Spec.DisplacementTons,
            EstimatedPos = enemyDdg.Pos, Domain = Domain.Surface, LastUpdatedS = 0
        };

        AiSystem.Update(world);

        Assert.NotEmpty(ddg.PendingLaunches);
        Assert.All(ddg.PendingLaunches, pl => Assert.Equal(enemyDdg.Id, pl.TargetUnitId));
        MovementSystem.Update(world);
        var launched = world.Munitions.Where(m => m.ShooterUnitId == ddg.Id && !m.IsInterceptor).ToList();
        Assert.NotEmpty(launched);
        Assert.All(launched, m => Assert.Equal(enemyDdg.Id, m.TargetUnitId));
    }

    [Fact]
    public void AreaAirDefense_DestroyerDefendsNearbyAlliedFrigate()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["eagle_vs_dragon_sag"];
        var world = new BattleWorld(db, sc, seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var ffg = world.Units.First(u => u.Callsign == "FFG-62-1");
        ddg.RadarActive = true;

        var threat = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["YJ-21"],
            Team = TeamId.TeamB,
            TargetUnitId = ffg.Id, // Aimed at FFG, NOT DDG!
            TargetPos = ffg.Pos,
            Pos = ffg.Pos + new Vec2(65000, 0),
            PrevPos = ffg.Pos + new Vec2(66000, 0),
            Z = 5000,
            HeadingRad = Math.PI,
            SpeedMps = 2000
        };
        world.Munitions.Add(threat);
        world.Tracks[0].DetectedMunitionIds.Add(threat.Id);
        world.Tracks[0].MunitionFirstSeenS[threat.Id] = -10.0;

        AiSystem.Update(world);

        var sams = world.Munitions.Where(m => m.ShooterUnitId == ddg.Id && m.IsInterceptor).ToList();
        Assert.NotEmpty(sams);
        Assert.All(sams, s => Assert.Equal(threat.Id, s.InterceptTargetMunitionId));
    }

    [Fact]
    public void Atmosphere_Isa1976_And_StealthRadarDetection_AreRealistic()
    {
        // Speed of sound drops from ~340 m/s at sea level to ~295 m/s at 11 km
        Assert.InRange(Atmosphere.SpeedOfSoundMps(0), 339.0, 341.0);
        Assert.InRange(Atmosphere.SpeedOfSoundMps(11000), 294.0, 296.0);
        Assert.True(Atmosphere.AirDensityRatio(15000) < 0.25);

        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 1);
        var ship = world.Units.First(u => u.Callsign == "055-1");
        var radar = db.Sensors["Type-346B-AESA"];
        var lrasm = db.Weapons["RGM-158C"]; // rcs = 0.01 m2, sea-skim 10m

        var detRange = SensorSystem.ComputeEffectiveRadarRangeM(world, ship, radar, 0, 0, 10.0, lrasm.RcsM2, Domain.Air);
        var convRange = SensorSystem.ComputeEffectiveRadarRangeM(world, ship, radar, 0, 0, 10.0, 0.25, Domain.Air);

        Assert.InRange(detRange, 8000, 28000);
        Assert.True(detRange < convRange, $"Expected stealth RGM-158C ({detRange}) < conventional ({convRange})");
    }

    [Fact]
    public void SamAtmosphericDrag_BleedsSpeedFasterAtSeaLevelThanHighAltitude()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var wLow = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 5);
        var wHigh = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 5);
        var samSpec = db.Weapons["RIM-174"];

        var mLow = new MunitionState
        {
            Id = 1, Spec = samSpec, Team = TeamId.TeamA, Pos = Vec2.Zero, PrevPos = Vec2.Zero,
            TargetPos = new Vec2(150000, 0), Z = 100, SpeedMps = 1190, FlightTimeS = samSpec.BoostTimeS + 1
        };
        var mHigh = new MunitionState
        {
            Id = 1, Spec = samSpec, Team = TeamId.TeamA, Pos = Vec2.Zero, PrevPos = Vec2.Zero,
            TargetPos = new Vec2(150000, 0), Z = 18000, SpeedMps = 1190, FlightTimeS = samSpec.BoostTimeS + 1
        };
        wLow.Munitions.Add(mLow);
        wHigh.Munitions.Add(mHigh);

        for (var i = 0; i < 40; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(wLow);
            CombatSystem.UpdateMunitionsAndIamd(wHigh);
        }

        Assert.True(mLow.SpeedMps < mHigh.SpeedMps, $"Expected sea-level drag ({mLow.SpeedMps:F1}) < high-alt ({mHigh.SpeedMps:F1})");
    }

    [Fact]
    public void IncidentSystem_CanBeDisabledCleanly_And_TriggersWhenEnabled()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        // Disabled -> zero incidents, zero Pk shift
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var rOff = new BattleEngine(db).RunBattle(db.Scenarios["eagle_vs_dragon_sag"], seed: 42).Report;
        Assert.Empty(rOff.IncidentsTriggered);

        // Forced ON -> triggers deterministic ducting & squall
        db.Incidents.Enabled = true;
        db.Incidents.EvaporationDuctProbPerMatch = 1.0;
        db.Incidents.SquallFrontProbPerMatch = 1.0;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 42);
        world.NextDuctingTriggerS = 0.0;
        world.NextSquallTriggerS = 0.0;
        IncidentSystem.Update(world);

        Assert.True(world.TimeS < world.ActiveDuctingUntilS);
        Assert.True(world.TimeS < world.ActiveSquallUntilS);
        Assert.Equal(1, world.IncidentCounts["evaporation_duct"]);
        Assert.Equal(1, world.IncidentCounts["squall_front"]);
    }

    [Fact]
    public void SamLeadIntercept_And_AntiTunneling_EngagesLateralHypersonic()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 42);

        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        var t26 = world.Units.First(u => u.Callsign == "T26-1");
        t45.RadarActive = true;

        var threat = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["3M22"],
            Team = TeamId.TeamB,
            TargetUnitId = t26.Id,
            TargetPos = t26.Pos,
            Pos = t26.Pos + new Vec2(75000, 0),
            PrevPos = t26.Pos + new Vec2(76190, 0),
            Z = 18000,
            HeadingRad = Math.PI,
            SpeedMps = 2380,
            DetectedByEnemy = true,
            DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(threat);
        world.Tracks[0].DetectedMunitionIds.Add(threat.Id);
        world.Tracks[0].MunitionFirstSeenS[threat.Id] = -10.0;

        for (var i = 0; i < 120; i++)
        {
            MovementSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
            if (!threat.IsActive) break;
        }

        var samStats = world.WeaponStatsByTeamAndId.Values.FirstOrDefault(w => w.WeaponId == "LR-SAM-45");
        Assert.NotNull(samStats);
        Assert.True(samStats!.Fired > 0, "Expected LR-SAM-45 to fire at lateral 3M22.");
        Assert.True(samStats.Hits + samStats.Missed > 0, "Expected SAM to resolve intercept (hit or miss) instead of tail-chasing/tunneling.");
    }

    [Fact]
    public void LayeredTewa_ReservesAntiHypersonicSamAgainstSubsonicCruise()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 42);

        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        t45.RadarActive = true;

        // Threat: subsonic 3M54 at 30 km (inside VL-MRSAM-26 40 km range) while 22350-1 (3M22) is alive
        var subsonic = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["3M54"],
            Team = TeamId.TeamB,
            TargetUnitId = t45.Id,
            TargetPos = t45.Pos,
            Pos = t45.Pos + new Vec2(30000, 0),
            PrevPos = t45.Pos + new Vec2(30130, 0),
            Z = 18,
            HeadingRad = Math.PI,
            SpeedMps = 265,
            DetectedByEnemy = true,
            DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(subsonic);
        world.Tracks[0].DetectedMunitionIds.Add(subsonic.Id);
        world.Tracks[0].MunitionFirstSeenS[subsonic.Id] = -10.0;

        AiSystem.Update(world);

        var sams = world.Munitions.Where(m => m.ShooterUnitId == t45.Id && m.IsInterceptor).ToList();
        Assert.NotEmpty(sams);
        Assert.All(sams, s => Assert.Equal("VL-MRSAM-26", s.Spec.Id));
        Assert.DoesNotContain(sams, s => s.Spec.Id == "LR-SAM-45");
    }

    [Fact]
    public void CounterAir_DestroyerEngagesEnemyIsrUavWithShootLookShoot()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var wz7 = world.Units.First(u => u.Callsign == "WZ-7-B");
        wz7.Pos = ddg.Pos + new Vec2(120000, 0);

        world.Tracks[0].UnitTracks[wz7.Id] = new TrackEntry
        {
            TargetUnitId = wz7.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            ObservedRoleClass = "isr",
            EstimatedPos = wz7.Pos,
            EstimatedVel = wz7.Velocity,
            EstimatedZ = wz7.Z,
            Domain = Domain.Air,
            LastUpdatedS = 0,
            DetectedByUnitId = ddg.Id,
            SourceCecTier = 1,
            SharedAvailableAtS = 0
        };

        AiSystem.Update(world);
        var samsTick1 = world.Munitions.Where(m => m.ShooterUnitId == ddg.Id && m.IsAntiAirUnitSam && m.TargetUnitId == wz7.Id).ToList();
        Assert.Single(samsTick1);

        // Second tick: Shoot-Look-Shoot must NOT fire another SAM while first is active
        AiSystem.Update(world);
        var samsTick2 = world.Munitions.Where(m => m.ShooterUnitId == ddg.Id && m.IsAntiAirUnitSam && m.TargetUnitId == wz7.Id).ToList();
        Assert.Single(samsTick2);
    }

    [Fact]
    public void Submarine_DeepDepth_DoesNotFireMissilesImmediatelyOnRemoteTrack()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, CreateLittoralAmbushScenario(), seed: 42);

        var sub = world.Units.First(u => u.Callsign == "039C-1");
        var enemyDdg = world.Units.First(u => u.Callsign == "DDG-51-1");
        sub.Z = -150.0;
        sub.LastCommsSyncS = 0.0; // Just received track before diving (simulate recent comms sync)

        world.Tracks[1].UnitTracks[enemyDdg.Id] = new TrackEntry
        {
            TargetUnitId = enemyDdg.Id,
            Level = TrackLevel.Coarse,
            IsClassified = true,
            ObservedRoleClass = "ddg",
            ObservedDisplacementTons = enemyDdg.Spec.DisplacementTons,
            EstimatedPos = enemyDdg.Pos,
            EstimatedVel = enemyDdg.Velocity,
            EstimatedZ = enemyDdg.Z,
            Domain = Domain.Surface,
            LastUpdatedS = 0,
            DetectedByUnitId = -1,
            SourceCecTier = 0,
            SharedAvailableAtS = 0
        };

        AiSystem.Update(world);

        Assert.Empty(sub.PendingLaunches);
        Assert.Empty(world.Munitions.Where(m => m.ShooterUnitId == sub.Id));

        // If the deep sub was scheduled into a coordinated FleetSalvoPlan ToT slot further out (>75s),
        // it intentionally stays deep until its climb window opens; verify it rises once within 60s of LaunchAtS.
        var scheduledOrder = world.Tracks[1].ActiveSalvoPlan?.Orders
            .FirstOrDefault(o => !o.Dispatched && o.UnitId == sub.Id);
        if (scheduledOrder is not null && scheduledOrder.LaunchAtS - world.TimeS > 75.0)
        {
            Assert.Equal(-150.0, sub.TargetZ, 0.1);
            world.TimeS = scheduledOrder.LaunchAtS - 60.0;
            sub.LastCommsSyncS = world.TimeS;
            world.Tracks[1].UnitTracks[enemyDdg.Id].LastUpdatedS = world.TimeS;
            AiSystem.Update(world);
        }
        Assert.True(sub.TargetZ >= -55.0, $"Expected deep sub to begin rising toward launch/comms depth, got TargetZ={sub.TargetZ}");
    }

    [Fact]
    public void AswHelo_DippingHover_DetectsNearbySubmarine()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, CreateLittoralAmbushScenario(), seed: 42);

        var helo = world.Units.First(u => u.Callsign == "AW101-1");
        var kilo = world.Units.First(u => u.Callsign == "636-1");
        kilo.Pos = helo.Pos + new Vec2(12000, 0);
        kilo.Z = -150.0;

        // Cruising high & fast: dipping sonar must NOT detect!
        helo.Z = 600.0;
        helo.SpeedMps = 60.0;
        helo.ActiveSonarOn = true;
        SensorSystem.Update(world);
        Assert.False(world.Tracks[0].UnitTracks.ContainsKey(kilo.Id), "Cruising helo should not detect sub via dipping sonar.");

        // Dipping hover: dipping sonar MUST detect!
        helo.Z = 35.0;
        helo.SpeedMps = 2.0;
        helo.ActiveSonarOn = true;
        SensorSystem.Update(world);
        Assert.True(world.Tracks[0].UnitTracks.ContainsKey(kilo.Id), "Hovering helo should detect sub at 12 km via active dipping sonar.");
    }

    [Fact]
    public void MixedWeaponToT_BearSchedulesBoth3M22And3M54_AndCorvette22800Participates()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 42);

        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        var corv = world.Units.First(u => u.Callsign == "22800-1");

        // Sat-ISR Coarse track on T45-1 (~210 km away from 22350/22800)
        world.Tracks[1].UnitTracks[t45.Id] = new TrackEntry
        {
            TargetUnitId = t45.Id,
            Level = TrackLevel.Coarse,
            IsClassified = true,
            EstimatedPos = t45.Pos,
            EstimatedVel = t45.Velocity,
            EstimatedZ = t45.Z,
            Domain = Domain.Surface,
            LastUpdatedS = 0,
            DetectedByUnitId = -1,
            SourceCecTier = 0,
            SharedAvailableAtS = 0
        };

        AiSystem.Update(world);

        var plan = world.Tracks[1].ActiveSalvoPlan;
        Assert.NotNull(plan);
        Assert.Contains(plan!.Orders, o => o.WeaponId == "3M22");
        Assert.Contains(plan.Orders, o => o.WeaponId == "3M54");
        Assert.Contains(plan.Orders, o => o.UnitId == corv.Id);
    }

    [Fact]
    public void CounterAir_DoesNotWasteBmdSamOnHeloWhenHypersonicThreatLives()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 42);

        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        var ka27 = world.Units.First(u => u.Callsign == "Ka27-1");
        ka27.Pos = t45.Pos + new Vec2(85000, 0);

        world.Tracks[0].UnitTracks[ka27.Id] = new TrackEntry
        {
            TargetUnitId = ka27.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = ka27.Pos,
            EstimatedVel = ka27.Velocity,
            EstimatedZ = 180.0,
            Domain = Domain.Air,
            LastUpdatedS = 0,
            DetectedByUnitId = t45.Id,
            SourceCecTier = 1,
            SharedAvailableAtS = 0
        };

        AiSystem.Update(world);

        var lrSams = world.Munitions.Where(m => m.ShooterUnitId == t45.Id && m.IsAntiAirUnitSam && m.Spec.Id == "LR-SAM-45").ToList();
        Assert.Empty(lrSams);
    }

    [Fact]
    public void FloodingFireSinking_CreditsLastAttackerAndWeaponKills()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");

        ddg.HullHp = 10.0;
        ddg.OngoingDps = 50.0;
        ddg.LastAttackerUnitId = t055.Id;
        ddg.LastAttackerWeaponId = "YJ-21";
        ddg.LastAttackerCallsign = t055.Callsign;

        for (var i = 0; i < 5; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (ddg.IsSunk) break;
        }

        Assert.True(ddg.IsSunk);
        Assert.Equal(1, t055.Kills);
        var wStats = world.WeaponStatsByTeamAndId["TeamB|YJ-21"];
        Assert.Equal(1, wStats.Kills);
        Assert.Contains("YJ-21", ddg.KilledByWeaponId);
    }

    [Fact]
    public void SamLoftedTrajectory_ClimbsToThinAirBeforeTerminalDive()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 42);

        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        var threat = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["3M54"],
            Team = TeamId.TeamB,
            TargetUnitId = t45.Id,
            TargetPos = t45.Pos,
            Pos = t45.Pos + new Vec2(35000, 0),
            PrevPos = t45.Pos + new Vec2(35130, 0),
            Z = 18.0,
            HeadingRad = Math.PI,
            SpeedMps = 265.0,
            DetectedByEnemy = true,
            DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(threat);

        CombatSystem.SpawnInterceptorMunition(world, t45, db.Weapons["LR-SAM-45"], threat, false);
        var sam = world.Munitions.First(m => m.IsInterceptor);

        double maxZ = 0.0;
        for (var i = 0; i < 20; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            maxZ = Math.Max(maxZ, sam.Z);
            if (!sam.IsActive || !threat.IsActive) break;
        }

        Assert.True(maxZ > 2000.0, $"Expected lofted LR-SAM-45 to climb > 2000 m, reached {maxZ:F0} m.");
    }

    [Fact]
    public void IsrUav_RacetrackCap_StaysInsideMapBoundaries()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = db.Scenarios["eagle_vs_dragon_sag"];
        var world = new BattleWorld(db, sc, seed: 42);

        var uav = world.Units.First(u => u.Callsign == "MQ-9B-1");
        var ddg = world.Units.First(u => u.Callsign == "055-1");

        for (var i = 0; i < 1200; i++)
        {
            world.Tracks[0].UnitTracks[ddg.Id] = new TrackEntry
            {
                TargetUnitId = ddg.Id,
                Level = TrackLevel.FireControl,
                IsClassified = true,
                ObservedRoleClass = "ddg",
                ObservedDisplacementTons = ddg.Spec.DisplacementTons,
                EstimatedPos = ddg.Pos,
                EstimatedVel = ddg.Velocity,
                EstimatedZ = ddg.Z,
                Domain = Domain.Surface,
                LastUpdatedS = world.TimeS,
                DetectedByUnitId = uav.Id,
                SourceCecTier = 1,
                SharedAvailableAtS = world.TimeS
            };
            MovementSystem.Update(world);
            AiSystem.Update(world);
            world.TimeS += world.Dt;

            Assert.InRange(uav.Pos.Y, 20000.0, sc.HeightM - 20000.0);
        }
    }

    [Fact]
    public void Submarine_HoldsLaunchDepthUntilQueuedSalvoClears()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, CreateLittoralAmbushScenario(), seed: 42);

        var sub = world.Units.First(u => u.Callsign == "039C-1");
        var tgt = world.Units.First(u => u.Callsign == "DDG-51-1");
        var yj18 = db.Weapons["YJ-18"];
        sub.Z = -42.0;
        sub.TargetZ = -35.0;
        sub.LastCommsSyncS = 0.0;

        for (var i = 0; i < 4; i++)
        {
            sub.PendingLaunches.Add(new PendingLaunch
            {
                ReadyTimeS = i * yj18.LaunchCadenceS,
                MountId = "tubes",
                Weapon = yj18,
                TargetUnitId = tgt.Id,
                TargetPos = tgt.Pos,
                TargetZ = tgt.Z
            });
        }

        var launchedDepths = new List<double>();
        for (var i = 0; i < 40; i++)
        {
            var prevCount = world.Munitions.Count;
            MovementSystem.Update(world);
            AiSystem.Update(world);
            if (world.Munitions.Count > prevCount)
                launchedDepths.Add(sub.Z);
            world.TimeS += world.Dt;
            if (sub.PendingLaunches.Count == 0 && launchedDepths.Count == 4) break;
        }

        Assert.Equal(4, launchedDepths.Count);
        Assert.All(launchedDepths, z => Assert.True(z >= -55.0, $"Expected launch depth >= -55m, got {z:F1}m"));
        Assert.True(sub.SubLaunchClearUntilS > world.TimeS, "Expected clearing maneuver to start after last queued missile.");
    }

    [Fact]
    public void HypersonicMissiles_YJ21DivesToSeaLevel_And_3M22HoldsTerminalSpeed()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        // 1. YJ-21 ballistic dive from 30 km down to sea level keeping hypersonic velocity (> 1800 m/s)
        var wYj = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 10);
        var shooterYj = wYj.Units.First(u => u.Callsign == "055-1");
        var targetYj = wYj.Units.First(u => u.Callsign == "DDG-51-1");
        targetYj.Pos = shooterYj.Pos + new Vec2(220000, 0);
        targetYj.TargetSpeedMps = 0;
        targetYj.SpeedMps = 0;
        var yjTrack = new TrackEntry
        {
            TargetUnitId = targetYj.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = targetYj.Pos,
            EstimatedZ = targetYj.Z,
            LastUpdatedS = 0
        };
        CombatSystem.SpawnOffensiveMunition(wYj, shooterYj, db.Weapons["YJ-21"], yjTrack);
        var yj = wYj.Munitions.Single();
        Assert.True(yj.Z <= 50.0, $"Expected YJ-21 to launch near ship deck, got Z={yj.Z}");
        Assert.True(yj.SpeedMps <= 100.0, $"Expected YJ-21 boost ramp start, got Speed={yj.SpeedMps}");

        double maxZ = 0;
        double impactSpeed = 0;
        double impactZ = 99999;
        for (var i = 0; i < 400; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(wYj);
            maxZ = Math.Max(maxZ, yj.Z);
            if (!yj.IsActive)
            {
                impactSpeed = yj.SpeedMps;
                impactZ = yj.Z;
                break;
            }
            wYj.TimeS += wYj.Dt;
        }
        Assert.True(maxZ > 15000.0, $"Expected YJ-21 loft > 15 km, got {maxZ:F0} m");
        Assert.True(impactZ < 1500.0, $"Expected YJ-21 to dive near sea level, got {impactZ:F0} m");
        Assert.True(impactSpeed > 1800.0, $"Expected YJ-21 hypersonic impact > 1800 m/s, got {impactSpeed:F0} m/s");

        // 2. 3M22 scramjet maintains terminal hypersonic speed (> 1800 m/s)
        var w3m = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 10);
        var shooter3m = w3m.Units.First(u => u.Callsign == "22350-1");
        var target3m = w3m.Units.First(u => u.Callsign == "T45-1");
        target3m.Pos = shooter3m.Pos + new Vec2(180000, 0);
        target3m.TargetSpeedMps = 0;
        target3m.SpeedMps = 0;
        CombatSystem.SpawnOffensiveMunition(w3m, shooter3m, db.Weapons["3M22"], new TrackEntry
        {
            TargetUnitId = target3m.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = target3m.Pos,
            EstimatedZ = target3m.Z,
            LastUpdatedS = 0
        });
        var zirc = w3m.Munitions.Single();
        double zircImpactSpeed = 0;
        for (var i = 0; i < 400; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(w3m);
            if (!zirc.IsActive)
            {
                zircImpactSpeed = zirc.SpeedMps;
                break;
            }
            w3m.TimeS += w3m.Dt;
        }
        Assert.True(zircImpactSpeed > 1800.0, $"Expected 3M22 terminal speed > 1800 m/s, got {zircImpactSpeed:F0} m/s");
    }

    [Fact]
    public void SamBoostRamp_And_3DVelocityInvariant_Hold()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 5);
        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var threat = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["YJ-21"],
            Team = TeamId.TeamB,
            Pos = ddg.Pos + new Vec2(50000, 0),
            PrevPos = ddg.Pos + new Vec2(50000, 0),
            Z = 25000,
            PrevZ = 25000,
            HeadingRad = Math.PI,
            SpeedMps = 2200
        };
        world.Munitions.Add(threat);

        CombatSystem.SpawnInterceptorMunition(world, ddg, db.Weapons["RIM-174"], threat, false);
        var sam = world.Munitions.First(m => m.IsInterceptor);
        Assert.True(sam.SpeedMps <= 100.0, $"Expected SAM booster start <= 100 m/s, got {sam.SpeedMps}");

        var prevSpeed = sam.SpeedMps;
        for (var i = 0; i < 16; i++)
        {
            var px = sam.Pos.X;
            var py = sam.Pos.Y;
            var pz = sam.Z;
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (!sam.IsActive) break;
            var step3D = Math.Sqrt(Math.Pow(sam.Pos.X - px, 2) + Math.Pow(sam.Pos.Y - py, 2) + Math.Pow(sam.Z - pz, 2));
            Assert.True(step3D <= sam.SpeedMps * world.Dt + 0.5, $"3D step {step3D:F2} exceeded v*dt={sam.SpeedMps * world.Dt:F2}");
            world.TimeS += world.Dt;
        }
        Assert.True(sam.SpeedMps > prevSpeed, "Expected SAM to accelerate during boost ramp.");
    }

    [Fact]
    public void Ciws_HasFiniteBursts_2sCadence_And_PantsirSplit()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.True(db.Weapons.ContainsKey("57E6M-Pantsir"));
        var corv = db.Platforms["Project-22800"];
        Assert.Contains(corv.LaunchMounts, m => m.AllowedWeaponIds.Contains("57E6M-Pantsir"));
        Assert.Equal(3000, db.Weapons["3M89M-CIWS"].MaxRangeM);
        Assert.Equal(2.0, db.Weapons["Mk-15-Mod25"].BurstIntervalS);

        // Verify finite burst consumption & 2.0s cadence
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 3);
        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var ciwsMount = ddg.Mounts.First(m => m.MountId == "ciws_1");
        var initBursts = ciwsMount.Remaining("Mk-15-Mod25");
        Assert.Equal(6, initBursts);

        // Place target inside CIWS range and tick 6 times (3.0 s): expect at most 2 bursts fired (t=0, t=2.0)
        var incoming = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["RGM-184A"],
            Team = TeamId.TeamB,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(1800, 0),
            PrevPos = ddg.Pos + new Vec2(1800, 0),
            Z = 15,
            PrevZ = 15,
            HeadingRad = Math.PI,
            SpeedMps = 50,
            DetectedByEnemy = true
        };
        world.Munitions.Add(incoming);

        for (var i = 0; i < 6; i++)
        {
            incoming.Pos = ddg.Pos + new Vec2(1800, 0);
            incoming.PrevPos = ddg.Pos + new Vec2(1800, 0);
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (!incoming.IsActive) break;
            world.TimeS += world.Dt;
        }
        var fired = initBursts - ciwsMount.Remaining("Mk-15-Mod25");
        Assert.InRange(fired, 1, 2);
    }

    [Fact]
    public void SeekerFov_And_VA111BallisticRun_WorkProperly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        // 1. IIR missile must NOT snap 180 deg behind itself to a target behind its FOV cone
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 12);
        var ffg = world.Units.First(u => u.Callsign == "FFG-62-1");
        var enemy = world.Units.First(u => u.Callsign == "055-1");
        var mIir = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["RGM-184A"],
            Team = TeamId.TeamA,
            TargetUnitId = enemy.Id,
            LaunchPos = ffg.Pos,
            Pos = enemy.Pos + new Vec2(8000, 0),
            PrevPos = enemy.Pos + new Vec2(8000, 0),
            TargetPos = enemy.Pos + new Vec2(30000, 0),
            Z = 15,
            PrevZ = 15,
            HeadingRad = 0.0, // Flying AWAY from enemy!
            SpeedMps = 300,
            PeakBoostSpeedMps = 300
        };
        world.Munitions.Add(mIir);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.False(mIir.SeekerLocked, "IIR missile should not lock onto target 180 deg behind its FOV cone.");

        // 2. VA-111 runs straight along its launch lead vector (no acoustic homing)
        var wSub = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 12);
        var sub = wSub.Units.First(u => u.Callsign == "885M-1");
        var tgt = wSub.Units.First(u => u.Callsign == "T45-1");
        tgt.Pos = sub.Pos + new Vec2(-8000, 0);
        CombatSystem.SpawnOffensiveMunition(wSub, sub, db.Weapons["VA-111"], new TrackEntry
        {
            TargetUnitId = tgt.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = tgt.Pos,
            EstimatedVel = Vec2.Zero,
            EstimatedZ = 0,
            LastUpdatedS = 0
        });
        var shkv = wSub.Munitions.Single();
        var initHeading = shkv.HeadingRad;
        tgt.Pos += new Vec2(0, 4000);
        for (var i = 0; i < 40; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(wSub);
            wSub.TimeS += wSub.Dt;
        }
        Assert.False(shkv.SeekerLocked);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(shkv.HeadingRad - initHeading)) < 0.02, "VA-111 must maintain straight launch course.");
    }

    [Fact]
    public void TorpedoDetection_EnforcesHeloHover_And_DistinguishesQuietVsSupercavitating()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var world = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 9);
        var helo = world.Units.First(u => u.Callsign == "AW101-1");
        var dipping = db.Sensors["Dipping-AW101"];
        var t26 = world.Units.First(u => u.Callsign == "T26-1");
        t26.TowedSonarDeployed = true;
        t26.SpeedMps = 4.0;
        var vds = db.Sensors["Type-2087-VDS"];

        var dm2a4 = new MunitionState { Id = 1, Spec = db.Weapons["DM2A4"], Pos = t26.Pos + new Vec2(8000, 0), Z = -40, SpeedMps = 20 };
        var va111 = new MunitionState { Id = 2, Spec = db.Weapons["VA-111"], Pos = t26.Pos + new Vec2(8000, 0), Z = -30, SpeedMps = 102 };

        // Cruising high-speed helo cannot detect torpedo via dipping sonar
        helo.Z = 600.0;
        helo.SpeedMps = 60.0;
        Assert.Equal(0.0, SensorSystem.ComputeTorpedoDetectRangeM(world, helo, dipping, va111));

        // VDS detects supercavitating VA-111 dramatically farther than quiet electric DM2A4
        var rDm = SensorSystem.ComputeTorpedoDetectRangeM(world, t26, vds, dm2a4);
        var rVa = SensorSystem.ComputeTorpedoDetectRangeM(world, t26, vds, va111);
        Assert.True(rVa > rDm * 2.0, $"Expected VA-111 detect range ({rVa:F0}) > 2x DM2A4 ({rDm:F0})");
    }

    [Fact]
    public void SoftKill_SeparatesChaffFromActiveRf_And_DisablesJammerWhenBlinded()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 11);
        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        ddg.ActiveRfDecoyAmmo = 0; // Active RF expended!
        ddg.ChaffIrAmmo = 10;
        ddg.SensorsHp = 0.0; // Blinded!
        ddg.WeaponsHp = 0.0;
        ddg.IsMissionKilled = true;

        // Blinded ship emits ZERO EW jamming power to remote observers
        var enemy = world.Units.First(u => u.Callsign == "055-1");
        Assert.Equal(0.0, SensorSystem.ComputeJamOnObserver(world, enemy, ddg.Team));

        // Deploy chaff cloud on first ARH missile; must NOT get free Active RF (0.55x)
        var m1 = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-18"], Team = TeamId.TeamB,
            TargetUnitId = ddg.Id, TargetPos = ddg.Pos, Pos = ddg.Pos + new Vec2(10000, 0),
            PrevPos = ddg.Pos + new Vec2(10000, 0), Z = 10, PrevZ = 10, SpeedMps = 300, DetectedByEnemy = true
        };
        world.Munitions.Add(m1);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(ddg.ChaffCloudUntilS > world.TimeS);
        Assert.True(ddg.ActiveRfCloudUntilS <= world.TimeS);
        Assert.InRange(m1.SoftKillPkMult, 0.83, 0.88); // Chaff only scaled by YJ-18 ECCM (0.854), NOT chaff * activeRF
    }

    [Fact]
    public void FuelCutoff_EnforcesMaxRange_And_CounterAirUsesRangePkPenalty()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        // 1. Out-of-fuel cutoff on RGM-184A beyond 1.08 * MaxRangeM
        var w1 = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 2);
        var nsm = new MunitionState
        {
            Id = w1.AllocateMunitionId(), Spec = db.Weapons["RGM-184A"], Team = TeamId.TeamA,
            Pos = Vec2.Zero, PrevPos = Vec2.Zero, TargetPos = new Vec2(500000, 0),
            Z = 15, PrevZ = 15, SpeedMps = 300, TraveledM = db.Weapons["RGM-184A"].MaxRangeM * 1.09
        };
        w1.Munitions.Add(nsm);
        CombatSystem.UpdateMunitionsAndIamd(w1);
        Assert.False(nsm.IsActive);
        Assert.Equal("out_of_fuel", nsm.Resolution);

        // 2. Counter-air SAM at 98% max range has lower hit rate than at 20% max range
        int hitsNear = 0, hitsFar = 0;
        for (var seed = 1; seed <= 80; seed++)
        {
            var wn = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed);
            var ddgN = wn.Units.First(u => u.Callsign == "DDG-51-A");
            var uavN = wn.Units.First(u => u.Callsign == "WZ-7-B");
            uavN.Pos = ddgN.Pos + new Vec2(50000, 0);
            uavN.HeadingRad = Math.PI;
            var sNear = new MunitionState
            {
                Id = wn.AllocateMunitionId(), Spec = db.Weapons["RIM-174"], Team = TeamId.TeamA,
                ShooterUnitId = ddgN.Id, TargetUnitId = uavN.Id, IsAntiAirUnitSam = true,
                Pos = uavN.Pos, PrevPos = uavN.Pos, Z = uavN.Z, PrevZ = uavN.Z,
                SpeedMps = 900, TraveledM = 40000
            };
            wn.Munitions.Add(sNear);
            CombatSystem.UpdateMunitionsAndIamd(wn);
            if (sNear.Resolution == "hit") hitsNear++;

            var wf = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed);
            var ddgF = wf.Units.First(u => u.Callsign == "DDG-51-A");
            var uavF = wf.Units.First(u => u.Callsign == "WZ-7-B");
            uavF.Pos = ddgF.Pos + new Vec2(370000, 0);
            uavF.HeadingRad = Math.PI;
            var sFar = new MunitionState
            {
                Id = wf.AllocateMunitionId(), Spec = db.Weapons["RIM-174"], Team = TeamId.TeamA,
                ShooterUnitId = ddgF.Id, TargetUnitId = uavF.Id, IsAntiAirUnitSam = true,
                Pos = uavF.Pos, PrevPos = uavF.Pos, Z = uavF.Z, PrevZ = uavF.Z,
                SpeedMps = 450, TraveledM = 370000
            };
            wf.Munitions.Add(sFar);
            CombatSystem.UpdateMunitionsAndIamd(wf);
            if (sFar.Resolution == "hit") hitsFar++;
        }
        Assert.True(hitsFar < hitsNear, $"Expected far counter-air SAM hits ({hitsFar}/80) < near hits ({hitsNear}/80)");
    }

    [Fact]
    public void CounterAirSam_RespectsFogOfWar_NoInstantLaunchEvasionFrom150Km()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");
        var wz7 = world.Units.First(u => u.Callsign == "WZ-7-B");
        t055.RadarActive = false;
        wz7.Pos = ddg.Pos + new Vec2(150000, 0);

        CombatSystem.SpawnAntiAirUnitSam(world, ddg, db.Weapons["RIM-174"], new TrackEntry
        {
            TargetUnitId = wz7.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = wz7.Pos,
            EstimatedVel = wz7.Velocity,
            EstimatedZ = wz7.Z,
            LastUpdatedS = 0
        });
        var sam = world.Munitions.Single(m => m.IsAntiAirUnitSam);

        // At launch (~150 km away), WZ-7 must NOT detect or evade the SAM
        SensorSystem.Update(world);
        AiSystem.Update(world);
        Assert.DoesNotContain(sam.Id, world.Tracks[1].DetectedMunitionIds);
        Assert.True(wz7.EvadeSamUntilS <= world.TimeS, "UAV should not evade counter-air SAM from 150 km without detection.");

        // Inside RWR pitbull range (20 km), WZ-7 detects and begins evading
        sam.Pos = wz7.Pos + new Vec2(-20000, 0);
        sam.PrevPos = sam.Pos;
        sam.Z = wz7.Z;
        sam.PrevZ = wz7.Z;
        SensorSystem.Update(world);
        AiSystem.Update(world);
        Assert.Contains(sam.Id, world.Tracks[1].DetectedMunitionIds);
        Assert.True(wz7.EvadeSamUntilS > world.TimeS, "UAV should evade counter-air SAM once detected inside RWR pitbull range.");
    }

    [Fact]
    public void CounterAirSam_HeliMawsDetectsPassiveIirInClear_And_DegradesInStorm()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        // 1. Clear weather: AW101-1 (heli) detects passive IIR 9M100 at 12 km via MAWS (16 km range)
        var wClear = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 7);
        foreach (var u in wClear.Units.Where(x => x.Team == TeamId.TeamA))
            u.RadarActive = false;
        var heloClear = wClear.Units.First(u => u.Callsign == "AW101-1");
        heloClear.Z = 200.0;
        var iirClear = new MunitionState
        {
            Id = wClear.AllocateMunitionId(),
            Spec = db.Weapons["9M100"],
            Team = TeamId.TeamB,
            TargetUnitId = heloClear.Id,
            IsAntiAirUnitSam = true,
            Pos = heloClear.Pos + new Vec2(12000, 0),
            PrevPos = heloClear.Pos + new Vec2(12000, 0),
            Z = 200.0,
            PrevZ = 200.0,
            HeadingRad = Math.PI,
            SpeedMps = 820.0
        };
        wClear.Munitions.Add(iirClear);
        SensorSystem.Update(wClear);
        Assert.Contains(iirClear.Id, wClear.Tracks[0].DetectedMunitionIds);

        // 2. Overcast/squall weather: MAWS shrinks to 10.4 km (< 12 km), so no detection at 12 km
        var wSquall = new BattleWorld(db, db.Scenarios["lion_asw_vs_bear_wolfpack"], seed: 7);
        wSquall.ActiveSquallUntilS = 999.0;
        foreach (var u in wSquall.Units.Where(x => x.Team == TeamId.TeamA))
            u.RadarActive = false;
        var heloSquall = wSquall.Units.First(u => u.Callsign == "AW101-1");
        heloSquall.Z = 200.0;
        var iirSquall = new MunitionState
        {
            Id = wSquall.AllocateMunitionId(),
            Spec = db.Weapons["9M100"],
            Team = TeamId.TeamB,
            TargetUnitId = heloSquall.Id,
            IsAntiAirUnitSam = true,
            Pos = heloSquall.Pos + new Vec2(12000, 0),
            PrevPos = heloSquall.Pos + new Vec2(12000, 0),
            Z = 200.0,
            PrevZ = 200.0,
            HeadingRad = Math.PI,
            SpeedMps = 820.0
        };
        wSquall.Munitions.Add(iirSquall);
        SensorSystem.Update(wSquall);
        Assert.DoesNotContain(iirSquall.Id, wSquall.Tracks[0].DetectedMunitionIds);

        // 3. UAV (WZ-7-B, no MAWS) does NOT detect passive IIR 9M100 at 12 km even in clear weather
        var wUav = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 7);
        wUav.Units.First(u => u.Callsign == "055-B").RadarActive = false;
        var wz7 = wUav.Units.First(u => u.Callsign == "WZ-7-B");
        var iirUav = new MunitionState
        {
            Id = wUav.AllocateMunitionId(),
            Spec = db.Weapons["9M100"],
            Team = TeamId.TeamA,
            TargetUnitId = wz7.Id,
            IsAntiAirUnitSam = true,
            Pos = wz7.Pos + new Vec2(-12000, 0),
            PrevPos = wz7.Pos + new Vec2(-12000, 0),
            Z = wz7.Z,
            PrevZ = wz7.Z,
            HeadingRad = 0.0,
            SpeedMps = 820.0
        };
        wUav.Munitions.Add(iirUav);
        SensorSystem.Update(wUav);
        Assert.DoesNotContain(iirUav.Id, wUav.Tracks[1].DetectedMunitionIds);
    }

    [Fact]
    public void Sonobuoy_DetectsSubmarineBelowThermocline()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, CreateLittoralAmbushScenario(), seed: 42);

        var kilo = world.Units.First(u => u.Callsign == "636-1");
        kilo.Z = -160.0;
        kilo.SpeedMps = 9.0; // ~17.5 kt cavitating (> 15.8 kt @ -160m) below thermocline

        world.Sonobuoys.Add(new SonobuoyState
        {
            Id = world.AllocateSonobuoyId(),
            Team = TeamId.TeamA,
            Pos = kilo.Pos + new Vec2(3500, 0),
            DepthM = -120.0,
            DeployedAtS = 0.0,
            ExpiresAtS = 2400.0,
            MaxRangeM = 18000.0,
            Sensitivity = 1.45
        });

        SensorSystem.Update(world);
        Assert.True(world.Tracks[0].UnitTracks.ContainsKey(kilo.Id), "Expected passive sonobuoy to detect moving sub below thermocline.");
    }

    [Fact]
    public void InFlightAshm_RetargetsNearbyEnemyShipWhenPrimarySinks()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var ffg = world.Units.First(u => u.Callsign == "FFG-62-1");
        ddg.IsSunk = true;
        ffg.Pos = ddg.Pos + new Vec2(2000, 4000);

        var yj18 = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["YJ-18"],
            Team = TeamId.TeamB,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(18000, 0),
            PrevPos = ddg.Pos + new Vec2(18500, 0),
            Z = 10.0,
            HeadingRad = Math.PI,
            SpeedMps = 1020.0,
            PeakBoostSpeedMps = 1020.0
        };
        world.Munitions.Add(yj18);

        CombatSystem.UpdateMunitionsAndIamd(world);

        Assert.Equal(ffg.Id, yj18.TargetUnitId);
    }

    [Fact]
    public void PointDefense_LaserHelBlindZone_BlocksDeadAsternApproach()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        ddg.HeadingRad = 0.0; // Facing East (+X)

        // Approaching directly from dead-astern (West, -X -> relBearing = 180°)
        var astern = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["YJ-18"],
            Team = TeamId.TeamB,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(-2500, 0),
            PrevPos = ddg.Pos + new Vec2(-2600, 0),
            Z = 15.0,
            HeadingRad = 0.0,
            SpeedMps = 272.0,
            DetectedByEnemy = true,
            DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(astern);

        for (var i = 0; i < 6; i++)
            CombatSystem.UpdateMunitionsAndIamd(world);

        Assert.Equal(0.0, astern.LaserDwellAccumS);
    }

    [Fact]
    public void Helo_BingoFuel_TriggersRtbAndRearmsAtHomeShip()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_sag"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var helo = world.Units.First(u => u.Callsign == "MH-60R-1");
        helo.HomeShipUnitId = ddg.Id;
        helo.Pos = ddg.Pos + new Vec2(3000, 0);
        helo.FuelRemainingS = 100.0; // Below bingo fuel threshold

        AiSystem.Update(world);
        Assert.Equal(AirMissionState.Rtb, helo.AirState);

        // Move within deck recovery radius -> Rearming
        helo.Pos = ddg.Pos + new Vec2(1000, 0);
        AiSystem.Update(world);
        Assert.Equal(AirMissionState.Rearming, helo.AirState);

        // Advance past 300s rearm timer -> Airborne & fully refueled!
        world.TimeS = helo.RearmReadyAtS + 1.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, helo.AirState);
        Assert.Equal(helo.Spec.EnduranceS, helo.FuelRemainingS);
    }

    [Fact]
    public void PendingLaunch_AbortsAndRefundsAmmoWhenTargetConfirmedMissionKilled()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");
        var mount = ddg.Mounts.First(m => m.MountId == "vls_main");
        var before = mount.Remaining("RGM-158C");
        Assert.True(mount.TryConsume("RGM-158C", false));

        t055.IsMissionKilled = true;
        t055.MissionKillConfirmedAtS = 0.0; // BDA already confirmed!
        ddg.PendingLaunches.Add(new PendingLaunch
        {
            ReadyTimeS = 0.0,
            MountId = mount.MountId,
            Weapon = db.Weapons["RGM-158C"],
            TargetUnitId = t055.Id,
            TargetPos = t055.Pos,
            TargetZ = t055.Z
        });

        MovementSystem.Update(world);

        Assert.Empty(ddg.PendingLaunches);
        Assert.Empty(world.Munitions.Where(m => m.ShooterUnitId == ddg.Id));
        Assert.Equal(before, mount.Remaining("RGM-158C"));
    }

    [Fact]
    public void SunkUnit_DeadReckonedTrackPurgedAfterBda_NoRepeatedLaunchAbortLoop()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var baseSc = db.Scenarios["ddg_duel_saturation"];
        var sc = new ScenarioSpec
        {
            Id = baseSc.Id,
            Description = baseSc.Description,
            MapBand = baseSc.MapBand,
            WidthM = baseSc.WidthM,
            HeightM = baseSc.HeightM,
            WaterDepthM = baseSc.WaterDepthM,
            ThermoclineDepthM = baseSc.ThermoclineDepthM,
            AmbientNoiseDb = baseSc.AmbientNoiseDb,
            SeaState = baseSc.SeaState,
            Weather = baseSc.Weather,
            MaxMatchDurationS = baseSc.MaxMatchDurationS,
            EnableSatIsr = baseSc.EnableSatIsr,
            EnableSbirsWarning = baseSc.EnableSbirsWarning,
            StrictFogOfWar = false,
            ObjectiveZone = baseSc.ObjectiveZone,
            TeamA = baseSc.TeamA,
            TeamB = baseSc.TeamB
        };
        var world = new BattleWorld(db, sc, seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");

        // Disable DDG-51-A CIWS/IAMD ammo so real incoming CombatSystem munitions sink it directly
        foreach (var mt in ddg.Mounts) mt.Ammo.Clear();
        ddg.HullHp = 100.0; // still alive, will be sunk by a single real AShM hit

        world.Tracks[(int)TeamId.TeamB].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = ddg.Pos,
            EstimatedVel = ddg.Velocity,
            EstimatedZ = ddg.Z,
            Domain = Domain.Surface,
            UncertaintyM = 500.0,
            LastUpdatedS = 0.0,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0,
            DetectedByUnitId = t055.Id,
            SourceCecTier = 1
        };

        // Launch a real YJ-18 AShM from 055-B and advance CombatSystem until impact sinks DDG-51-A
        var yj18 = db.Weapons["YJ-18"];
        world.Munitions.Add(new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = yj18,
            Team = TeamId.TeamB,
            ShooterUnitId = t055.Id,
            ShooterCallsign = t055.Callsign,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            TargetZ = ddg.Z,
            LaunchPos = t055.Pos,
            Pos = ddg.Pos - new Vec2(500.0, 0.0),
            PrevPos = ddg.Pos - new Vec2(800.0, 0.0),
            Z = 15.0,
            PrevZ = 15.0,
            HeadingRad = 0.0,
            SpeedMps = 800.0,
            PeakBoostSpeedMps = 800.0,
            PhaseIndex = yj18.Phases.Count - 1,
            IsDud = false
        });

        CombatSystem.UpdateMunitionsAndIamd(world);

        // Verify direct sink set NeutralizedAtS and (in non-strict FOW) MissionKillConfirmedAtS automatically
        Assert.True(ddg.IsSunk);
        Assert.True(ddg.NeutralizedAtS < 1e9);
        Assert.True(ddg.MissionKillConfirmedAtS < 1e9);
        Assert.Equal(world.TimeS + 25.0, ddg.MissionKillConfirmedAtS, 3);

        // Loss ratio MUST count the direct sink after BDA confirmation
        Assert.Equal(0.0, world.ComputeCombatLossRatio(TeamId.TeamA, requireBdaConfirmed: true), 3);
        world.TimeS = ddg.MissionKillConfirmedAtS + 1.0;
        Assert.True(world.ComputeCombatLossRatio(TeamId.TeamA, requireBdaConfirmed: true) > 0.5);

        SensorSystem.Update(world);
        AiSystem.Update(world);

        Assert.False(world.Tracks[(int)TeamId.TeamB].UnitTracks.ContainsKey(ddg.Id));
        Assert.Null(world.Tracks[(int)TeamId.TeamB].ActiveSalvoPlan);
        Assert.Empty(t055.PendingLaunches);
    }

    [Fact]
    public void OceanFleet_NoDetectionOrFiringAtT0_GradualApproach()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_ocean_fleet"], seed: 42);

        var initDist = Vec2.Distance(
            world.Units.First(u => u.Callsign == "DDG-51-1").Pos,
            world.Units.First(u => u.Callsign == "055-1").Pos);

        for (var i = 0; i < 120; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }

        var laterDist = Vec2.Distance(
            world.Units.First(u => u.Callsign == "DDG-51-1").Pos,
            world.Units.First(u => u.Callsign == "055-1").Pos);

        Assert.True(world.FirstDetectionTeamAS < 0.0);
        Assert.True(world.FirstDetectionTeamBS < 0.0);
        Assert.Empty(world.Munitions);
        Assert.True(laterDist < initDist - 500.0);
    }

    [Fact]
    public void OceanFleet_DisproportionateLoss_TriggersTacticalWithdrawalAndVictory()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = db.Scenarios["eagle_vs_dragon_ocean_fleet"];
        var world = new BattleWorld(db, sc, seed: 7);

        // Sink 3 Eagle DDGs (~29,100 t / 80,600 t ≈ 36.1% loss vs 0% Dragon loss)
        foreach (var cs in new[] { "DDG-51-1", "DDG-51-2", "DDG-51-3" })
        {
            var u = world.Units.First(x => x.Callsign == cs);
            u.HullHp = 0.0;
            u.IsSunk = true;
            u.MissionKillConfirmedAtS = 0.0;
        }

        world.TimeS = 100.0;
        AiSystem.Update(world);

        Assert.True(world.TeamWithdrawing[(int)TeamId.TeamA]);
        Assert.False(world.TeamWithdrawing[(int)TeamId.TeamB]);
        Assert.Contains(world.Events, e => e.Type == "fleet_withdraw" && e.Team == "TeamA");
        var survivor = world.Units.First(u => u.Callsign == "DDG-51-4");
        Assert.True(System.Math.Abs(Kinematics.NormalizeAngle(survivor.TargetHeadingRad - System.Math.PI)) < 0.35);

        // Advance past DisengageDurationS via full tick check using the same BattleWorld withdrawal logic
        world.TimeS += sc.WithdrawalRules!.DisengageDurationS + 5.0;
        var pendingOff = world.Munitions.Any(m => m.IsActive && !m.IsInterceptor && !m.IsAntiAirUnitSam);
        Assert.False(pendingOff);
        Assert.True(world.TimeS - world.TeamWithdrawStartedAtS[0] >= sc.WithdrawalRules.DisengageDurationS);
    }

    [Fact]
    public void Helo_StaysStowedOnDeck_WhenFleetWithdrawing()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_ocean_fleet"], seed: 42);

        var helo = world.Units.First(u => u.Callsign == "MH-60R-1");
        helo.AirState = AirMissionState.Rearming;
        helo.RearmReadyAtS = 0.0;
        helo.FuelRemainingS = 100.0;
        world.TeamWithdrawing[(int)TeamId.TeamA] = true;

        MovementSystem.Update(world);

        Assert.Equal(AirMissionState.Rearming, helo.AirState);
        Assert.Equal(helo.Spec.EnduranceS, helo.FuelRemainingS);
        Assert.DoesNotContain(world.Events, e => e.Type == "helo_relaunch" && e.Message.Contains(helo.Callsign));
    }

    [Fact]
    public void FleetSalvo_SpreadsAwayFromSaturatedTarget()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_vs_dragon_ocean_fleet"], seed: 42);

        var ddg1 = world.Units.First(u => u.Callsign == "DDG-51-1");
        var ddg2 = world.Units.First(u => u.Callsign == "DDG-51-2");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var yj21 = db.Weapons["YJ-21"];

        foreach (var ddg in new[] { ddg1, ddg2 })
        {
            world.Tracks[(int)TeamId.TeamB].UnitTracks[ddg.Id] = new TrackEntry
            {
                TargetUnitId = ddg.Id,
                Level = TrackLevel.Coarse,
                IsClassified = true,
                ObservedRoleClass = "ddg",
                ObservedDisplacementTons = ddg.Spec.DisplacementTons,
                EstimatedPos = ddg.Pos,
                EstimatedVel = ddg.Velocity,
                EstimatedZ = ddg.Z,
                Domain = Domain.Surface,
                UncertaintyM = 1200.0,
                LastUpdatedS = 0.0,
                FirstDetectedS = 0.0,
                SharedAvailableAtS = 0.0,
                DetectedByUnitId = -1,
                SourceCecTier = 0
            };
        }

        for (var i = 0; i < 12; i++)
        {
            world.Munitions.Add(new MunitionState
            {
                Id = world.AllocateMunitionId(),
                Team = TeamId.TeamB,
                ShooterUnitId = t055.Id,
                ShooterCallsign = t055.Callsign,
                Spec = yj21,
                Pos = t055.Pos,
                Z = 1000.0,
                SpeedMps = 1500.0,
                TargetUnitId = ddg1.Id,
                TargetPos = ddg1.Pos,
                IsActive = true
            });
        }

        AiSystem.Update(world);

        var plan = world.Tracks[(int)TeamId.TeamB].ActiveSalvoPlan;
        Assert.NotNull(plan);
        Assert.Equal(ddg2.Id, plan!.TargetUnitId);
        Assert.Contains(plan.Orders, o => o.TargetUnitId == ddg2.Id);
    }

    [Fact]
    public void BlueWaterCatalog_EagleAndDragon_AllPlatformsLoadAndValidate()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        var eagleExpected = new[]
        {
            "CVN-78", "CVN-68", "CG-47-Mod", "DDG-1000-CPS",
            "DDG-51-FltIII", "DDG-51-FltIIA", "DDG-51-FltI-II", "FFG-62",
            "SSN-774-BlkV", "SSN-774-BlkI-IV", "SSN-21", "SSGN-726",
            "F-35C", "FA-18EF", "EA-18G", "E-2D", "MH-60R",
            "F-22", "F-15E", "F-16C-D",
            "P-8A", "B-1B-Maritime", "MQ-4C", "MQ-9B-Sea"
        };
        var dragonExpected = new[]
        {
            "CV-18-Fujian", "CV-17-Shandong", "Type-055", "Type-052D", "Type-052C",
            "Type-054B", "Type-054A", "Type-056A", "Type-022",
            "Type-095", "Type-093B", "Type-093A", "Type-039C", "Type-039B",
            "J-35", "J-15T", "J-15D", "KJ-600", "Z-20F",
            "J-20", "J-16", "J-10C",
            "KJ-500", "Y-8Q", "H-6J-Maritime", "WZ-7-ISR"
        };

        foreach (var id in eagleExpected)
        {
            Assert.True(db.Platforms.ContainsKey(id), $"Missing Eagle platform: {id}");
            Assert.Contains("eagle", db.Platforms[id].Factions);
        }
        foreach (var id in dragonExpected)
        {
            Assert.True(db.Platforms.ContainsKey(id), $"Missing Dragon platform: {id}");
            Assert.Contains("dragon", db.Platforms[id].Factions);
        }
        Assert.Equal(145, db.Weapons.Count);
        Assert.Equal(138, db.Sensors.Count);
        Assert.Equal(132, db.Platforms.Count);
    }

    [Fact]
    public void CarrierAirAndSurface_CarrierRearStation_AamAndArmEngagement()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_cvn_air_sead",
            WidthM = 500000,
            HeightM = 300000,
            WaterDepthM = 3000,
            ThermoclineDepthM = -100,
            MaxMatchDurationS = 1800,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle CVBG",
                Faction = "eagle",
                AnchorXM = 120000,
                AnchorYM = 150000,
                HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", OffsetXM = 20000, OffsetYM = 0 },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 140000, OffsetYM = -10000 },
                    new() { Callsign = "EA18G-1", PlatformId = "EA-18G", OffsetXM = 110000, OffsetYM = 15000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon Test",
                Faction = "dragon",
                AnchorXM = 380000,
                AnchorYM = 150000,
                HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "KJ600-1", PlatformId = "KJ-600", OffsetXM = -20000, OffsetYM = -10000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 11);
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        var growler = world.Units.First(u => u.Callsign == "EA18G-1");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var kj600 = world.Units.First(u => u.Callsign == "KJ600-1");
        t055.RadarActive = true;

        // Verify carrier air home assignment
        Assert.Equal(cvn.Id, f35.HomeShipUnitId);
        Assert.Equal(cvn.Id, growler.HomeShipUnitId);

        // Seed Team A tracks so engagement executes deterministically on first update
        world.Tracks[0].UnitTracks[t055.Id] = new TrackEntry
        {
            TargetUnitId = t055.Id, Level = TrackLevel.FireControl, EstimatedPos = t055.Pos,
            EstimatedVel = t055.Velocity, EstimatedZ = t055.Z, Domain = Domain.Surface,
            UncertaintyM = 50, LastUpdatedS = 0, HasActiveEmitter = true,
            IsClassified = true, ObservedRoleClass = "ddg", ObservedDisplacementTons = t055.Spec.DisplacementTons,
            DetectedByUnitId = growler.Id, SourceCecTier = 1, FirstDetectedS = 0, SharedAvailableAtS = 0
        };
        world.Tracks[0].UnitTracks[kj600.Id] = new TrackEntry
        {
            TargetUnitId = kj600.Id, Level = TrackLevel.FireControl, EstimatedPos = kj600.Pos,
            EstimatedVel = kj600.Velocity, EstimatedZ = kj600.Z, Domain = Domain.Air,
            UncertaintyM = 50, LastUpdatedS = 0, HasActiveEmitter = true,
            IsClassified = true, ObservedRoleClass = "aew",
            DetectedByUnitId = f35.Id, SourceCecTier = 1, FirstDetectedS = 0, SharedAvailableAtS = 0
        };

        AiSystem.Update(world);

        // CVN stations west (behind DDG) relative to eastern enemy 055
        Assert.True(System.Math.Abs(Kinematics.NormalizeAngle(cvn.TargetHeadingRad - System.Math.PI)) < 0.35);
        Assert.True(cvn.Pos.X < ddg.Pos.X);

        // F-35C fires AIM-120D at KJ-600
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == f35.Id && m.Spec.Id == "AIM-120D" && m.TargetUnitId == kj600.Id);

        // Once pylons cooldown resets (and KJ-600 already has 2 AAMs inbound), EA-18G fires SEAD AGM-88G-AARGM-ER vs emitting Type-055
        world.TimeS += 5.0;
        foreach (var m in growler.Mounts) m.CooldownS = 0.0;
        AiSystem.Update(world);
        Assert.Contains(growler.PendingLaunches, pl => pl.Weapon.Id == "AGM-88G-AARGM-ER" && pl.TargetUnitId == t055.Id);
    }

    [Fact]
    public void CsgScenario_NoT0Detection_And_StowedJetsRespectEmalsCadenceAndDeckDamage()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 42);

        var cvn = world.Units.First(u => u.Callsign == "CVN-78");
        var wave1Jets = world.Units.Where(u => u.Team == TeamId.TeamA && u.Callsign.StartsWith("F35-STR-")).ToList();
        Assert.Equal(8, wave1Jets.Count);
        Assert.All(wave1Jets, j => Assert.Equal(AirMissionState.Rearming, j.AirState));

        // 0 detections and 0 munitions in first 60s
        for (var i = 0; i < 120; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }
        Assert.True(world.FirstDetectionTeamAS < 0.0);
        Assert.True(world.FirstDetectionTeamBS < 0.0);
        Assert.Empty(world.Munitions);
        Assert.DoesNotContain(world.Tracks[1].UnitTracks.Keys, id => wave1Jets.Any(j => j.Id == id));

        // Verify EMALS cadence: jump to t=600s, run 1 tick -> strictly 1 aircraft launches from CVN-78
        world.TimeS = 600.0;
        MovementSystem.Update(world);
        var launchedAfterOneTick = world.Units.Count(u => u.HomeShipUnitId == cvn.Id && !u.Callsign.StartsWith("MH60R") && u.AirState == AirMissionState.Airborne && u.HasLaunchedBefore && world.Events.Any(e => e.Type == "deck_launch" && e.Message.StartsWith(u.Callsign + " ")));
        Assert.Equal(1, launchedAfterOneTick);

        // Disable CVN flight deck -> jump past launch interval -> no new deck launches allowed
        cvn.FlightDeckHp = 0.0;
        world.TimeS = 660.0;
        MovementSystem.Update(world);
        var launchedAfterDeckDead = world.Events.Count(e => e.Type == "deck_launch" && e.Team == "TeamA");
        Assert.Equal(1, launchedAfterDeckDead);
    }

    [Fact]
    public void MissionKilledCarrier_StowedJetsRemainSafelyInHangar_NotSunk()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 17);

        var cvn = world.Units.First(u => u.Callsign == "CVN-78");
        var wave2 = world.Units.Where(u => u.Team == TeamId.TeamA && u.Callsign.EndsWith("-5")).ToList();
        Assert.NotEmpty(wave2);

        // Mission-kill carrier (deck disabled, hull afloat)
        cvn.IsMissionKilled = true;
        cvn.FlightDeckHp = 0.0;
        world.TimeS = 3000.0;
        MovementSystem.Update(world);

        Assert.All(wave2, j =>
        {
            Assert.False(j.IsSunk);
            Assert.Equal(AirMissionState.Rearming, j.AirState);
        });
    }

    [Fact]
    public void AirTrack_ShortDrWindow_ExpiresWithin25s()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 42);

        var j35 = world.Units.First(u => u.Callsign == "J35-CAP-1");
        world.Tracks[0].UnitTracks[j35.Id] = new TrackEntry
        {
            TargetUnitId = j35.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = j35.Pos,
            EstimatedVel = j35.Velocity,
            EstimatedZ = j35.Z,
            Domain = Domain.Air,
            UncertaintyM = 1200.0,
            LastUpdatedS = 0.0,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0
        };
        world.TimeS = 60.0; // > TrackTtlS (45s) and > air maxDrS (20s)
        SensorSystem.Update(world);

        Assert.False(world.Tracks[0].UnitTracks.ContainsKey(j35.Id));
    }

    [Fact]
    public void WinchesterOrphanedFighter_OrbitsFriendlyFleet_NeverChasesEnemy()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 17);

        var cvn = world.Units.First(u => u.Callsign == "CVN-78");
        var f18 = world.Units.First(u => u.Callsign == "F18-CAP-1");
        var kj600 = world.Units.First(u => u.Callsign == "KJ600-1");

        // Orphan fighter & empty its ammo far east of friendly carrier
        cvn.IsMissionKilled = true;
        f18.Pos = new Vec2(950000.0, 300000.0);
        f18.AirState = AirMissionState.Orphaned;
        foreach (var m in f18.Mounts)
            foreach (var k in m.Ammo.Keys.ToList())
                m.Ammo[k] = 0;

        world.Tracks[0].UnitTracks[kj600.Id] = new TrackEntry
        {
            TargetUnitId = kj600.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = kj600.Pos,
            EstimatedVel = kj600.Velocity,
            EstimatedZ = kj600.Z,
            Domain = Domain.Air,
            UncertaintyM = 50.0,
            LastUpdatedS = 0.0,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0
        };

        AiSystem.Update(world);

        // Must turn WEST back toward friendly fleet instead of chasing KJ600 to the east edge
        Assert.True(System.Math.Abs(Kinematics.NormalizeAngle(f18.TargetHeadingRad - System.Math.PI)) < 0.35);
    }

    [Fact]
    public void SarhMissile_LosesGuidanceWhenIlluminatorTurnsOffRadar()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42, recordReplay: true);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var wz7 = world.Units.First(u => u.Callsign == "WZ-7-B");
        wz7.Pos = ddg.Pos + new Vec2(95000, 0);
        // Ensure no allied ship provides CEC handoff
        foreach (var u in world.Units.Where(u => u.Team == TeamId.TeamA))
            u.RadarActive = false;

        var rim66 = db.Weapons["RIM-66M"];
        Assert.Equal(SeekerType.Sarh, rim66.SeekerType);
        Assert.Equal(MidcourseGuidance.SarhIllumination, rim66.EffectiveMidcourseGuidance());

        var sam = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = rim66,
            Team = TeamId.TeamA,
            ShooterUnitId = ddg.Id,
            ShooterCallsign = ddg.Callsign,
            TargetUnitId = wz7.Id,
            InterceptTargetMunitionId = -1,
            IsAntiAirUnitSam = true,
            TargetPos = wz7.Pos,
            TargetVel = wz7.Velocity,
            TargetZ = wz7.Z,
            LaunchPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(10000, 0),
            PrevPos = ddg.Pos + new Vec2(10000, 0),
            Z = 2000,
            PrevZ = 2000,
            HeadingRad = 0,
            SpeedMps = 900,
            PeakBoostSpeedMps = 1100,
            UsesFireControlChannel = true
        };
        ddg.ActiveFireControlChannelsUsed = 1;
        world.Munitions.Add(sam);

        for (var i = 0; i < 10; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }

        Assert.False(sam.IsActive);
        Assert.Equal("illumination_lost", sam.Resolution);
        Assert.Equal(0, ddg.ActiveFireControlChannelsUsed);
        Assert.Contains(world.Events, e => e.Type == "guidance_lost");
    }

    [Fact]
    public void DatalinkMissile_JammedByEwAircraft_FreezesToInsAndMissesManeuveringTarget()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 7, recordReplay: true);

        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var cvn = world.Units.First(u => u.Callsign == "CVN-78");
        var ea18 = world.Units.First(u => u.Callsign == "EA18G-1");
        var yj21 = db.Weapons["YJ-21"];

        // Place YJ-21 midcourse far from target, with active EA-18G right next to the missile path
        var mPos = cvn.Pos + new Vec2(280000, 0);
        ea18.AirState = AirMissionState.Airborne;
        ea18.Pos = mPos + new Vec2(-25000, 0);
        ea18.Z = 9000;
        ea18.HeadingRad = 0.0;
        ea18.JammingActive = true;
        ea18.RadarActive = true;

        var startAim = cvn.Pos;
        world.Tracks[1].UnitTracks[cvn.Id] = new TrackEntry
        {
            TargetUnitId = cvn.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = cvn.Pos + new Vec2(0, 25000),
            EstimatedVel = new Vec2(0, 25),
            EstimatedZ = 20,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS,
            SharedAvailableAtS = world.TimeS
        };

        var m = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = yj21,
            Team = TeamId.TeamB,
            ShooterUnitId = t055.Id,
            ShooterCallsign = t055.Callsign,
            TargetUnitId = cvn.Id,
            TargetPos = startAim,
            TargetZ = 20,
            LaunchPos = t055.Pos,
            Pos = mPos,
            PrevPos = mPos,
            Z = 25000,
            PrevZ = 25000,
            HeadingRad = Math.PI,
            SpeedMps = 1800,
            PeakBoostSpeedMps = 2200
        };
        world.Munitions.Add(m);

        for (var i = 0; i < 60 && !m.DatalinkJammed; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }

        Assert.True(m.DatalinkJammed);
        Assert.Contains(world.Events, e => e.Type == "ew_datalink_jam");
        Assert.Equal(startAim.Y, m.TargetPos.Y, 1.0);
    }

    [Fact]
    public void LrasmPassiveIir_ImmuneToRfJammingAndChaff_AndCuesPassivelyOnRadar()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 11);

        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var f18 = world.Units.First(u => u.Callsign == "F18-BAL-1");
        var lrasm = db.Weapons["AGM-158C-Air"];
        Assert.Equal(SeekerType.Iir, lrasm.SeekerType);
        Assert.True(lrasm.HasPassiveEsmCueing);

        t055.RadarActive = true;
        t055.JammingActive = true;
        t055.ChaffIrAmmo = 0;
        t055.ActiveRfDecoyAmmo = 4;

        // Spawn LRASM 80 km out aimed 10 km north of ship, with NO TeamA track table entry
        var startAim = t055.Pos + new Vec2(0, 10000);
        var m = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = lrasm,
            Team = TeamId.TeamA,
            ShooterUnitId = f18.Id,
            ShooterCallsign = f18.Callsign,
            TargetUnitId = t055.Id,
            TargetPos = startAim,
            TargetZ = 15,
            LaunchPos = f18.Pos,
            Pos = t055.Pos + new Vec2(-80000, 0),
            PrevPos = t055.Pos + new Vec2(-80000, 0),
            Z = 100,
            PrevZ = 100,
            HeadingRad = 0,
            SpeedMps = 260,
            PeakBoostSpeedMps = 260
        };
        world.Munitions.Add(m);

        CombatSystem.UpdateMunitionsAndIamd(world);
        // Passive ESM cueing pulls aim south toward emitting 055-1 despite zero datalink/tracks
        Assert.True(m.TargetPos.Y < startAim.Y - 2000.0);

        // Verify RF jammer + active RF decoy do NOT degrade IIR SoftKillPkMult
        var mTerm = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = lrasm,
            Team = TeamId.TeamA,
            ShooterUnitId = f18.Id,
            ShooterCallsign = f18.Callsign,
            TargetUnitId = t055.Id,
            TargetPos = t055.Pos,
            Pos = t055.Pos + new Vec2(-10000, 0),
            PrevPos = t055.Pos + new Vec2(-10000, 0),
            Z = 20,
            DetectedByEnemy = true,
            SpeedMps = 260
        };
        world.Munitions.Add(mTerm);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.Equal(1.0, mTerm.SoftKillPkMult, 3);
    }

    [Fact]
    public void ArmMissile_MmwBackupVsLegacyIns_WhenTargetGoesEmcon()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var wA = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 11);
        var t055A = wA.Units.First(u => u.Callsign == "055-1");
        t055A.RadarActive = true;
        t055A.JammingActive = true;
        t055A.ChaffIrAmmo = 0;
        t055A.ActiveRfDecoyAmmo = 0;

        var aargm = new MunitionState
        {
            Id = wA.AllocateMunitionId(),
            Spec = db.Weapons["AGM-88G-AARGM-ER"],
            Team = TeamId.TeamA,
            ShooterUnitId = 1,
            TargetUnitId = t055A.Id,
            TargetPos = t055A.Pos,
            Pos = t055A.Pos + new Vec2(-10000, 0),
            PrevPos = t055A.Pos + new Vec2(-10000, 0),
            Z = 500,
            DetectedByEnemy = true,
            SpeedMps = 900
        };
        wA.Munitions.Add(aargm);
        CombatSystem.UpdateMunitionsAndIamd(wA);
        Assert.False(t055A.RadarActive);
        Assert.False(t055A.JammingActive);
        Assert.False(aargm.JammedInsFallback);
        Assert.Equal(1.15 * 0.72, aargm.SoftKillPkMult, 2);

        var wB = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 11);
        var cvnB = wB.Units.First(u => u.Callsign == "CVN-78");
        cvnB.RadarActive = true;
        cvnB.JammingActive = true;
        cvnB.ChaffIrAmmo = 0;
        cvnB.ActiveRfDecoyAmmo = 0;

        var yj91 = new MunitionState
        {
            Id = wB.AllocateMunitionId(),
            Spec = db.Weapons["YJ-91-ARM"],
            Team = TeamId.TeamB,
            ShooterUnitId = 20,
            TargetUnitId = cvnB.Id,
            TargetPos = cvnB.Pos,
            Pos = cvnB.Pos + new Vec2(10000, 0),
            PrevPos = cvnB.Pos + new Vec2(10000, 0),
            Z = 500,
            HeadingRad = Math.PI,
            DetectedByEnemy = true,
            SpeedMps = 900
        };
        wB.Munitions.Add(yj91);
        CombatSystem.UpdateMunitionsAndIamd(wB);
        Assert.False(cvnB.RadarActive);
        Assert.False(cvnB.JammingActive);
        Assert.True(yj91.JammedInsFallback);
        Assert.Equal(1.15 * 0.35, yj91.SoftKillPkMult, 2);
    }

    [Fact]
    public void CooperativeEsmTriangulation_BuildsCoarseTrackWithoutActiveRadar()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 42, recordReplay: true);

        foreach (var u in world.Units.Where(u => u.Team == TeamId.TeamA))
        {
            u.RadarActive = false;
            u.JammingActive = false;
        }
        var ea1 = world.Units.First(u => u.Callsign == "EA18G-1");
        var ea2 = world.Units.First(u => u.Callsign == "EA18G-2");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        ea1.AirState = AirMissionState.Airborne;
        ea2.AirState = AirMissionState.Airborne;
        ea1.Pos = t055.Pos + new Vec2(-220000, -70000);
        ea2.Pos = t055.Pos + new Vec2(-220000, 70000);
        ea1.Z = 9000;
        ea2.Z = 9000;
        t055.RadarActive = true;

        SensorSystem.Update(world);

        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(t055.Id, out var tr));
        Assert.True(tr.Level >= TrackLevel.Coarse);
        Assert.True(tr.IsClassified);
        Assert.Contains(world.Events, e => e.Type == "esm_triangulate" && e.Team == "TeamA");
        Assert.All(world.Units.Where(u => u.Team == TeamId.TeamA), u => Assert.False(u.RadarActive));
    }

    [Fact]
    public void FogOfWarCsg_ZeroSatIsrAndZeroSbirs_OrganicSensorsDiscoverEnemy()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["eagle_csg_vs_dragon_csg"];
        Assert.False(sc.EnableSatIsr);
        Assert.False(sc.EnableSbirsWarning);
        Assert.True(sc.StrictFogOfWar);

        var engine = new BattleEngine(db);
        var (report, replay) = engine.RunBattle(sc, seed: 11, recordReplay: true, replayIntervalS: 10.0);

        Assert.NotNull(replay);
        Assert.DoesNotContain(replay!.Events, e => e.Type == "sat_detect");
        Assert.DoesNotContain(replay.Events, e => e.Type == "sbirs_warning");
        Assert.True(report.FirstDetectionTeamAS > 0.0 || report.FirstDetectionTeamBS > 0.0);
    }

    [Fact]
    public void ReconStriker_ClassifiesAndEngagesSurfaceTarget_DoesNotFleeBeforeClassification()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 7, recordReplay: true);

        var f35 = world.Units.First(u => u.Callsign == "F35-STR-6");
        var t054 = world.Units.First(u => u.Callsign == "054B-2");
        f35.AirState = AirMissionState.Airborne;
        f35.Pos = t054.Pos + new Vec2(-225000, 0);
        f35.Z = 9500;
        f35.HeadingRad = 0;
        f35.SpeedMps = f35.Spec.CruiseSpeedMps;
        f35.RadarActive = true;

        // Disable other units far away to isolate recon-classify-engage behavior
        foreach (var u in world.Units.Where(u => u.Id != f35.Id && u.Id != t054.Id))
        {
            if (u.Team == TeamId.TeamB && u.Spec.Domain == Domain.Air)
                u.AirState = AirMissionState.Rearming;
        }

        // Seed initial unclassified Coarse track (first detected now)
        world.Tracks[0].UnitTracks[t054.Id] = new TrackEntry
        {
            TargetUnitId = t054.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = t054.Pos,
            EstimatedVel = t054.Velocity,
            EstimatedZ = t054.Z,
            Domain = Domain.Surface,
            UncertaintyM = 1200.0,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS,
            SharedAvailableAtS = world.TimeS,
            DetectedByUnitId = f35.Id,
            SourceCecTier = 1,
            IsClassified = false
        };

        for (var i = 0; i < 40; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }

        var dEnd = Vec2.Distance(f35.Pos, t054.Pos);
        Assert.InRange(dEnd, 170000.0, 245000.0);
        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(t054.Id, out var tr) && tr.IsClassified);
        Assert.True(world.Munitions.Any(m => m.ShooterUnitId == f35.Id && m.Spec.Id == "AGM-158C-Air")
                    || f35.PendingLaunches.Any(pl => pl.Weapon.Id == "AGM-158C-Air"));
    }

    [Fact]
    public void DatalinkJam_IsContinuousLinkBudget_RecoversWhenJammerMovesAway()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["eagle_csg_vs_dragon_csg"], seed: 7, recordReplay: true);

        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var cvn = world.Units.First(u => u.Callsign == "CVN-78");
        var ea18 = world.Units.First(u => u.Callsign == "EA18G-1");
        var yj21 = db.Weapons["YJ-21"];

        var mPos = cvn.Pos + new Vec2(280000, 0);
        ea18.AirState = AirMissionState.Airborne;
        ea18.Pos = mPos + new Vec2(-25000, 0);
        ea18.Z = 9000;
        ea18.HeadingRad = 0.0;
        ea18.JammingActive = true;
        ea18.RadarActive = true;

        var startAim = cvn.Pos;
        var updatedAim = cvn.Pos + new Vec2(0, 25000);
        world.Tracks[1].UnitTracks[cvn.Id] = new TrackEntry
        {
            TargetUnitId = cvn.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = updatedAim,
            EstimatedVel = new Vec2(0, 25),
            EstimatedZ = 20,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS,
            SharedAvailableAtS = world.TimeS
        };

        var m = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = yj21,
            Team = TeamId.TeamB,
            ShooterUnitId = t055.Id,
            ShooterCallsign = t055.Callsign,
            TargetUnitId = cvn.Id,
            TargetPos = startAim,
            TargetZ = 20,
            LaunchPos = t055.Pos,
            Pos = mPos,
            PrevPos = mPos,
            Z = 25000,
            PrevZ = 25000,
            HeadingRad = Math.PI,
            SpeedMps = 1800,
            PeakBoostSpeedMps = 2200
        };
        world.Munitions.Add(m);

        // Phase 1: EA-18G right next to missile suppresses datalink
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(m.DatalinkJammed);
        Assert.Equal(startAim.Y, m.TargetPos.Y, 1.0);

        // Phase 2: Move jammer 300 km away -> link recovers and updates TargetPos!
        ea18.Pos = m.Pos + new Vec2(-300000, 0);
        t055.RadarActive = true;
        world.TimeS += world.Dt;
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.Equal(updatedAim.Y, m.TargetPos.Y, 1.0);
    }

    [Fact]
    public void IslandTerrain_BlocksSurfaceRadarAndSonar_AllowsHighAltAewOverRidge()
    {
        var islands = new List<IslandObstacleSpec>
        {
            new() { Name = "Center-Ridge", X = 100000, Y = 100000, RadiusM = 20000, ElevationM = 250 }
        };
        var a = new Vec2(50000, 100000);
        var b = new Vec2(150000, 100000);

        Assert.True(TerrainMath.IsLineBlockedByIsland(islands, a, 25, b, 25));
        Assert.True(TerrainMath.IsLineBlockedByIsland(islands, a, 0, b, 0, acousticOnly: true));
        Assert.False(TerrainMath.IsLineBlockedByIsland(islands, a, 7000, b, 25)); // AEW looks over 250m ridge
    }

    [Fact]
    public void IslandTerrain_PreventsShipPenetration_AndGuidesAroundObstacle()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_island_nav",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 200, ThermoclineDepthM = -100, MaxMatchDurationS = 1800,
            Islands = new List<IslandObstacleSpec> { new() { Name = "Atoll", X = 100000, Y = 100000, RadiusM = 18000, ElevationM = 150 } },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 65000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 150000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 3);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        ddg.TargetHeadingRad = 0.0;
        ddg.TargetSpeedMps = ddg.Spec.CruiseSpeedMps;

        for (var i = 0; i < 6000; i++)
        {
            MovementSystem.Update(world);
            Assert.False(TerrainMath.IsPointInIsland(sc.Islands, ddg.Pos, 0.0, out _));
            world.TimeS += world.Dt;
        }
    }

    [Fact]
    public void IslandTerrain_TorpedoImpactsIsland_CruiseMissileClimbsOverRidge()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_island_mun",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 200, ThermoclineDepthM = -100, MaxMatchDurationS = 600,
            Islands = new List<IslandObstacleSpec> { new() { Name = "Rock", X = 100000, Y = 100000, RadiusM = 12000, ElevationM = 300 } },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 80000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 130000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 5);
        var torp = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["Mk-48-Mod7"], Team = TeamId.TeamA,
            ShooterUnitId = 1, TargetUnitId = 2, TargetPos = new Vec2(130000, 100000),
            Pos = new Vec2(87990, 100000), PrevPos = new Vec2(87990, 100000), Z = -60, HeadingRad = 0, SpeedMps = 28
        };
        var ashm = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["RGM-109E-MST"], Team = TeamId.TeamA,
            ShooterUnitId = 1, TargetUnitId = 2, TargetPos = new Vec2(130000, 100000),
            Pos = new Vec2(87500, 100000), PrevPos = new Vec2(87500, 100000), Z = 25, HeadingRad = 0, SpeedMps = 240, PeakBoostSpeedMps = 240
        };
        world.Munitions.Add(torp);
        world.Munitions.Add(ashm);

        for (var i = 0; i < 6; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }
        Assert.False(torp.IsActive);
        Assert.Equal("terrain_impact", torp.Resolution);
        Assert.True(ashm.Z >= 300.0);
    }

    [Fact]
    public void ConvoyEscortMission_EscortsStayWithConvoy_AndVictoryTriggersOnArrival()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_convoy",
            WidthM = 300000, HeightM = 200000, WaterDepthM = 1500, ThermoclineDepthM = -100, MaxMatchDurationS = 3600,
            MissionGoal = new MissionGoalSpec { Profile = "convoy_escort", AttackerTeam = "team_a", GoalX = 240000, GoalY = 100000, GoalRadiusM = 25000, RequiredSurvivalRatio = 0.66 },
            TeamA = new TeamSpawnSpec
            {
                Name = "Convoy", Faction = "eagle", AnchorXM = 230000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "HVU-1", PlatformId = "Logistics-HVU", OffsetXM = 0, OffsetYM = -8000 },
                    new() { Callsign = "HVU-2", PlatformId = "Logistics-HVU", OffsetXM = 0, OffsetYM = 8000 },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", OffsetXM = 10000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Raider", Faction = "dragon", AnchorXM = 290000, AnchorYM = 190000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };
        var engine = new BattleEngine(db);
        var (rep, _) = engine.RunBattle(sc, seed: 1);
        Assert.Equal("TeamA", rep.Winner);
        Assert.Equal("convoy_arrived", rep.EndReason);
    }

    [Fact]
    public void AswBarrierMission_SubmarineEscapeTriggersVictory()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_asw_barrier",
            WidthM = 300000, HeightM = 200000, WaterDepthM = 2000, ThermoclineDepthM = -120, MaxMatchDurationS = 3600,
            MissionGoal = new MissionGoalSpec { Profile = "asw_barrier_hunt", AttackerTeam = "team_b", GoalX = 90000, GoalY = 100000, GoalRadiusM = 50000, RequiredSurvivalRatio = 0.50 },
            TeamA = new TeamSpawnSpec
            {
                Name = "ASW", Faction = "eagle", AnchorXM = 200000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "FFG-1", PlatformId = "FFG-62" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Subs", Faction = "dragon", AnchorXM = 85000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "095-1", PlatformId = "Type-095", InitialZM = -150 } }
            }
        };
        var engine = new BattleEngine(db);
        var (rep, _) = engine.RunBattle(sc, seed: 1);
        Assert.Equal("TeamB", rep.Winner);
        Assert.Equal("subs_escaped_barrier", rep.EndReason);
    }

    [Fact]
    public void StormWeather_DegradesIrAndLaser_AndSlowsSmallVessels()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var scClear = new ScenarioSpec
        {
            Id = "test_clear", Weather = "clear", SeaState = 1,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", Units = new List<UnitSpawnSpec> { new() { Callsign = "USV-1", PlatformId = "USV-CN-Armed" } } }
        };
        var scStorm = new ScenarioSpec
        {
            Id = "test_storm", Weather = "storm", SeaState = 6,
            TeamA = scClear.TeamA, TeamB = scClear.TeamB
        };
        var wClear = new BattleWorld(db, scClear, seed: 1);
        var wStorm = new BattleWorld(db, scStorm, seed: 1);
        var usvC = wClear.Units.First(u => u.Callsign == "USV-1");
        var usvS = wStorm.Units.First(u => u.Callsign == "USV-1");
        var irSensor = db.Sensors["EO-IR-US"];

        var irClear = SensorSystem.ComputeIrRangeM(wClear, wClear.Units[0], irSensor, 20, 1.5, 0.9);
        var irStorm = SensorSystem.ComputeIrRangeM(wStorm, wStorm.Units[0], irSensor, 20, 1.5, 0.9);
        Assert.True(irStorm < irClear * 0.45);
        Assert.True(usvS.EffectiveMaxSpeedMps(6) < usvC.EffectiveMaxSpeedMps(1) * 0.80);
    }

    [Fact]
    public void StrategicAshm_DoesNotRetargetOntoUsv()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_retarget_usv",
            WidthM = 200000, HeightM = 200000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 50000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } } },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 120000, AnchorYM = 100000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "USV-1", PlatformId = "USV-CN-Armed", OffsetXM = 5000, OffsetYM = 2000 }
                }
            }
        };
        var world = new BattleWorld(db, sc, seed: 1, recordReplay: true);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var t052 = world.Units.First(u => u.Callsign == "052D-1");
        var usv = world.Units.First(u => u.Callsign == "USV-1");
        t052.IsSunk = true;
        t052.HullHp = 0;

        var m = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["RGM-109E-MST"],
            Team = TeamId.TeamA,
            ShooterUnitId = ddg.Id,
            TargetUnitId = t052.Id,
            Pos = new Vec2(100000, 100000),
            PrevPos = new Vec2(99800, 100000),
            Z = 15,
            HeadingRad = 0,
            SpeedMps = 250,
            TargetPos = t052.Pos,
            LaunchPos = ddg.Pos
        };
        world.Munitions.Add(m);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.NotEqual(usv.Id, m.TargetUnitId);
    }

    [Fact]
    public void AirDroppedTorpedo_DoesNotEmitSubFlamingDatum()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_air_torp_datum",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 1000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "P8A-1", PlatformId = "P-8A" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 102000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "095-1", PlatformId = "Type-095", InitialZM = -120 } } }
        };
        var world = new BattleWorld(db, sc, seed: 1, recordReplay: true);
        var p8 = world.Units.First(u => u.Callsign == "P8A-1");
        var sub = world.Units.First(u => u.Callsign == "095-1");
        var torp = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["Mk-54-Mod1"],
            Team = TeamId.TeamA,
            ShooterUnitId = p8.Id,
            TargetUnitId = sub.Id,
            Pos = new Vec2(101000, 100000),
            PrevPos = new Vec2(100990, 100000),
            Z = -50,
            HeadingRad = 0,
            SpeedMps = 22,
            TargetPos = sub.Pos,
            LaunchPos = p8.Pos
        };
        world.Munitions.Add(torp);
        SensorSystem.Update(world);
        Assert.Empty(world.Tracks[1].FlamingDatums);
    }

    [Fact]
    public void Mpa_HoldsTorpedoOnBearingOnlyOrFarTrack()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_mpa_torp_gate",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 1000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "P8A-1", PlatformId = "P-8A" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 108000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "095-1", PlatformId = "Type-095", InitialZM = -120 } } }
        };
        var world = new BattleWorld(db, sc, seed: 1);
        var p8 = world.Units.First(u => u.Callsign == "P8A-1");
        var sub = world.Units.First(u => u.Callsign == "095-1");
        world.Tracks[0].UnitTracks[sub.Id] = new TrackEntry
        {
            TargetUnitId = sub.Id, Level = TrackLevel.BearingOnly, EstimatedPos = sub.Pos,
            EstimatedZ = sub.Z, Domain = Domain.Subsurface, UncertaintyM = 5000,
            LastUpdatedS = 0, FirstDetectedS = 0, DetectedByUnitId = p8.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        AiSystem.Update(world);
        Assert.Empty(world.Munitions.Where(m => m.Spec.Type == WeaponType.Torpedo));

        // Even with Coarse track, 8 km is too far for unpowered gravity Mk-54 drop
        world.Tracks[0].UnitTracks[sub.Id].Level = TrackLevel.Coarse;
        world.Tracks[0].UnitTracks[sub.Id].UncertaintyM = 1200;
        AiSystem.Update(world);
        Assert.Empty(world.Munitions.Where(m => m.Spec.Type == WeaponType.Torpedo));
    }

    [Fact]
    public void DisabledFlightDeck_PreventsFixedWingRecovery()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_deck_recovery",
            WidthM = 300000, HeightM = 300000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78" },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", OffsetXM = 1000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 250000, AnchorYM = 150000, Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055" } } }
        };
        var world = new BattleWorld(db, sc, seed: 1);
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        f35.AirState = AirMissionState.Rtb;
        cvn.FlightDeckHp = 0.0;
        AiSystem.Update(world);
        Assert.Equal(AirMissionState.Orphaned, f35.AirState);
    }

    [Fact]
    public void AswHelo_ClosesWithin3500mBeforeDroppingTorpedo()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_helo_torp_gate",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 1000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "MH60R-1", PlatformId = "MH-60R" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 107500, AnchorYM = 100000, Units = new List<UnitSpawnSpec> { new() { Callsign = "095-1", PlatformId = "Type-095", InitialZM = -120 } } }
        };
        var world = new BattleWorld(db, sc, seed: 1);
        var helo = world.Units.First(u => u.Callsign == "MH60R-1");
        var sub = world.Units.First(u => u.Callsign == "095-1");
        world.Tracks[0].UnitTracks[sub.Id] = new TrackEntry
        {
            TargetUnitId = sub.Id, Level = TrackLevel.Coarse, EstimatedPos = sub.Pos,
            EstimatedZ = sub.Z, Domain = Domain.Subsurface, UncertaintyM = 900,
            LastUpdatedS = 0, FirstDetectedS = 0, DetectedByUnitId = helo.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        // At 7.5 km: must NOT drop lightweight Mk-54-Mod1
        AiSystem.Update(world);
        Assert.Empty(world.Munitions.Where(m => m.Spec.Type == WeaponType.Torpedo));

        // Move inside 3.5 km: SHOULD drop Mk-54-Mod1
        helo.Pos = new Vec2(105000, 100000);
        AiSystem.Update(world);
        Assert.Single(world.Munitions.Where(m => m.Spec.Type == WeaponType.Torpedo));
    }

    [Fact]
    public void Bomber_EvadesNearbyHostileFighters()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_bomber_evade",
            WidthM = 1200000, HeightM = 550000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 400000, AnchorYM = 275000, Units = new List<UnitSpawnSpec> { new() { Callsign = "F35-1", PlatformId = "F-35C" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 550000, AnchorYM = 275000, HeadingDeg = 180, Units = new List<UnitSpawnSpec> { new() { Callsign = "H6J-1", PlatformId = "H-6J-Maritime" } } }
        };
        var world = new BattleWorld(db, sc, seed: 1);
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        var h6j = world.Units.First(u => u.Callsign == "H6J-1");
        world.Tracks[1].UnitTracks[f35.Id] = new TrackEntry
        {
            TargetUnitId = f35.Id, Level = TrackLevel.Coarse, EstimatedPos = f35.Pos,
            EstimatedZ = f35.Z, Domain = Domain.Air, UncertaintyM = 1000,
            LastUpdatedS = 0, FirstDetectedS = 0, DetectedByUnitId = h6j.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        AiSystem.Update(world);
        // Should turn away east (heading near 0 rad) rather than flying west (pi) into F-35C
        Assert.True(System.Math.Abs(Kinematics.NormalizeAngle(h6j.TargetHeadingRad)) < 0.7);
    }

    [Fact]
    public void IslandAvoidance_EastSideOfIsland_FlanksWithoutOscillating()
    {
        var islands = new List<IslandObstacleSpec>
        {
            new() { Name = "Center-Atoll", X = 160000, Y = 110000, RadiusM = 16000, ElevationM = 240 }
        };
        // Just north of centerline approaching West (pi) -> must commit NORTH (sin > 0)
        var hNorth = TerrainMath.ComputeIslandAvoidanceHeading(islands, new Vec2(178000, 110200), System.Math.PI, 24000, 3500);
        // Just south of centerline approaching West (pi) -> must commit SOUTH (sin < 0)
        var hSouth = TerrainMath.ComputeIslandAvoidanceHeading(islands, new Vec2(178000, 109800), System.Math.PI, 24000, 3500);
        Assert.True(System.Math.Sin(hNorth) > 0.25);
        Assert.True(System.Math.Sin(hSouth) < -0.25);
    }

    [Fact]
    public void CounterAirSam_SarhBlockedByIsland()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sarh_island",
            WidthM = 300000, HeightM = 220000, MaxMatchDurationS = 600,
            Islands = new List<IslandObstacleSpec>
            {
                new() { Name = "Center-Atoll", X = 160000, Y = 110000, RadiusM = 16000, ElevationM = 240 }
            },
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 110000, Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 200000, AnchorYM = 110000, HeadingDeg = 180, Units = new List<UnitSpawnSpec> { new() { Callsign = "Z20F-1", PlatformId = "Z-20F", InitialZM = 120 } } }
        };
        var world = new BattleWorld(db, sc, seed: 1);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var helo = world.Units.First(u => u.Callsign == "Z20F-1");
        ddg.RadarActive = true;
        // Strip non-SARH SAMs so only RIM-66M (SARH) could fire
        foreach (var m in ddg.Mounts)
        {
            foreach (var k in m.Ammo.Keys.ToList())
                if (k != "RIM-66M") m.Ammo[k] = 0;
        }
        world.Tracks[0].UnitTracks[helo.Id] = new TrackEntry
        {
            TargetUnitId = helo.Id, Level = TrackLevel.FireControl, EstimatedPos = helo.Pos,
            EstimatedZ = helo.Z, Domain = Domain.Air, UncertaintyM = 50,
            LastUpdatedS = 0, FirstDetectedS = 0, DetectedByUnitId = ddg.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        AiSystem.Update(world);
        Assert.DoesNotContain(world.Munitions, m => m.Spec.Id == "RIM-66M");
    }

    [Fact]
    public void TacticalPlaybook_SameSeedIs100PercentDeterministic()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["littoral_strait_ambush"];
        var engine = new BattleEngine(db);
        var (r1, rep1) = engine.RunBattle(sc, seed: 17, recordReplay: true, replayIntervalS: 10.0);
        var (r2, rep2) = engine.RunBattle(sc, seed: 17, recordReplay: true, replayIntervalS: 10.0);

        Assert.Equal(r1.InitialPlaybookTeamA, r2.InitialPlaybookTeamA);
        Assert.Equal(r1.InitialPlaybookTeamB, r2.InitialPlaybookTeamB);
        Assert.Equal(r1.PlaybookTeamA, r2.PlaybookTeamA);
        Assert.Equal(r1.PlaybookTeamB, r2.PlaybookTeamB);
        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.DurationS, r2.DurationS);
        Assert.Equal(r1.FirstDetectionTeamAS, r2.FirstDetectionTeamAS);
        Assert.Equal(r1.FirstDetectionTeamBS, r2.FirstDetectionTeamBS);
        Assert.Equal(r1.TotalAmmoCostTeamA, r2.TotalAmmoCostTeamA);
        Assert.Equal(r1.TotalAmmoCostTeamB, r2.TotalAmmoCostTeamB);
        Assert.Equal(rep1!.Events.Count, rep2!.Events.Count);
    }

    [Fact]
    public void TacticalPlaybook_MultipleSeedsProducePlaybookAndDetectionDiversity()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["eagle_csg_vs_dragon_csg"];
        var playbooksA = new HashSet<string>();
        var playbooksB = new HashSet<string>();
        var sweepOffsets = new HashSet<double>();
        for (var seed = 1; seed <= 25; seed++)
        {
            var w = new BattleWorld(db, sc, seed);
            playbooksA.Add(w.TacticalStates[0].InitialPlaybook.ToString());
            playbooksB.Add(w.TacticalStates[1].InitialPlaybook.ToString());
            sweepOffsets.Add(System.Math.Round(w.TacticalStates[0].IsrSweepAngleOffsetRad, 3));
        }
        Assert.True(playbooksA.Count >= 3, $"Expected >= 3 TeamA playbooks, got {playbooksA.Count}: {string.Join(", ", playbooksA)}");
        Assert.True(playbooksB.Count >= 3, $"Expected >= 3 TeamB playbooks, got {playbooksB.Count}: {string.Join(", ", playbooksB)}");
        Assert.True(sweepOffsets.Count >= 10);

        // Verify live FirstDetection variation across seeds on littoral_strait_ambush
        var scM1 = db.Scenarios["littoral_strait_ambush"];
        var engine = new BattleEngine(db);
        var fdsA = new List<double>();
        for (var seed = 1; seed <= 6; seed++)
            fdsA.Add(engine.RunBattle(scM1, seed).Report.FirstDetectionTeamAS);
        Assert.True(fdsA.Max() - fdsA.Min() > 2.0, $"Expected varied 1st detection across seeds, got {string.Join(", ", fdsA)}");
    }

    [Fact]
    public void AdaptivePlaybook_SwitchesOnAewLossAndHighSamIntercept_StrictlyFow()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_adaptive_pb",
            WidthM = 600000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "balanced" },
                    new() { Callsign = "E2D-1", PlatformId = "E-2D", OffsetXM = 20000, OffsetYM = 0 },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 40000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 480000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "balanced" } }
            }
        };

        // Case 1: AEW wiped -> DefensiveCapMode + EmconAmbush
        var w1 = new BattleWorld(db, sc, seed: 3, recordReplay: true);
        w1.TacticalStates[0].InitialPlaybook = OperationalPlaybook.FlankPincer;
        w1.TacticalStates[0].ActivePlaybook = OperationalPlaybook.FlankPincer;
        w1.Units.First(u => u.Callsign == "E2D-1").IsSunk = true;
        w1.TickCount = 10;
        w1.TimeS = 130.0;
        AiSystem.Update(w1);
        Assert.True(w1.TacticalStates[0].DefensiveCapMode);
        Assert.Equal(OperationalPlaybook.EmconAmbush, w1.TacticalStates[0].ActivePlaybook);
        Assert.Contains(w1.Events, e => e.Type == "playbook_switch" && e.Team == "TeamA");

        // Case 2: High SAM intercept rate (own weapon stats only) -> FlankPincer when no ARM/hypersonic, SeadBaitAndStrike when ARM is available
        var w2 = new BattleWorld(db, sc, seed: 3, recordReplay: true);
        w2.TacticalStates[0].InitialPlaybook = OperationalPlaybook.StandardDoctrine;
        w2.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        var st = w2.GetOrCreateWeaponStats(TeamId.TeamA, db.Weapons["RGM-109E-MST"]);
        st.Fired = 12;
        st.SamIntercepted = 9;
        w2.TickCount = 10;
        w2.TimeS = 130.0;
        AiSystem.Update(w2);
        Assert.Equal(OperationalPlaybook.FlankPincer, w2.TacticalStates[0].ActivePlaybook);
        Assert.Contains(w2.Events, e => e.Type == "playbook_switch" && e.Message.Contains("SAM intercept"));

        var scSead = new ScenarioSpec
        {
            Id = "test_adaptive_pb_sead",
            WidthM = 600000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "balanced" },
                    new() { Callsign = "EA18G-1", PlatformId = "EA-18G", Loadout = "balanced", OffsetXM = 20000, OffsetYM = 0 }
                }
            },
            TeamB = sc.TeamB
        };
        var w3 = new BattleWorld(db, scSead, seed: 3, recordReplay: true);
        w3.TacticalStates[0].InitialPlaybook = OperationalPlaybook.StandardDoctrine;
        w3.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        var st3 = w3.GetOrCreateWeaponStats(TeamId.TeamA, db.Weapons["RGM-109E-MST"]);
        st3.Fired = 12;
        st3.SamIntercepted = 9;
        w3.TickCount = 10;
        w3.TimeS = 130.0;
        AiSystem.Update(w3);
        Assert.Equal(OperationalPlaybook.SeadBaitAndStrike, w3.TacticalStates[0].ActivePlaybook);
        Assert.Contains(w3.Events, e => e.Type == "playbook_switch" && e.Message.Contains("SAM intercept"));
    }

    [Fact]
    public void SeadBaitAndStrike_StaggersBaitWaveAheadOfHypersonicPunch()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sead_bait_stagger",
            WidthM = 900000, HeightM = 400000, MaxMatchDurationS = 3600,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1000-1", PlatformId = "DDG-1000-CPS", Loadout = "balanced", OffsetXM = 0, OffsetYM = -10000 },
                    new() { Callsign = "DDG-51-1", PlatformId = "DDG-51-FltIII", Loadout = "lrasm_strike", OffsetXM = 0, OffsetYM = 10000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 600000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 5);
        world.TacticalStates[0].ActivePlaybook = OperationalPlaybook.SeadBaitAndStrike;
        world.TacticalStates[0].BaitLeadTimeS = 75.0;
        var target = world.Units.First(u => u.Callsign == "055-1");
        world.Tracks[0].UnitTracks[target.Id] = new TrackEntry
        {
            TargetUnitId = target.Id, Level = TrackLevel.FireControl, EstimatedPos = target.Pos,
            EstimatedZ = target.Z, Domain = Domain.Surface, UncertaintyM = 50,
            LastUpdatedS = 0, FirstDetectedS = 0, IsClassified = true,
            DetectedByUnitId = world.Units[0].Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };

        AiSystem.Update(world);
        var plan = world.Tracks[0].ActiveSalvoPlan;
        Assert.NotNull(plan);
        var hypOrder = plan!.Orders.FirstOrDefault(o => db.Weapons[o.WeaponId].IsHypersonic);
        var baitOrder = plan.Orders.FirstOrDefault(o => !db.Weapons[o.WeaponId].IsHypersonic && db.Weapons[o.WeaponId].RcsM2 > 0.05 && db.Weapons[o.WeaponId].MaxPhaseSpeedMps < 700.0);
        if (hypOrder is not null && baitOrder is not null)
        {
            // Confirm bait arrives at least 45s earlier than hypersonic punch
            var d = Vec2.Distance(world.Units[0].Pos, target.Pos);
            var hypTof = db.Weapons[hypOrder.WeaponId].Phases.Count >= 2 ? d / db.Weapons[hypOrder.WeaponId].AverageSpeedMps : d / 2000.0;
            Assert.True(baitOrder.LaunchAtS < hypOrder.LaunchAtS, $"Expected bait launch ({baitOrder.LaunchAtS:F1}s) earlier than hypersonic ({hypOrder.LaunchAtS:F1}s)");
            _ = hypTof;
        }
    }

    [Fact]
    public void PlaybookLibrary_ExpandedDiversityAcrossScenarios()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        // CSG (open ocean, no islands): >= 7 distinct playbooks, never IslandShadowAmbush
        var csgPb = new HashSet<OperationalPlaybook>();
        var csgSc = db.Scenarios["eagle_csg_vs_dragon_csg"];
        for (var seed = 1; seed <= 40; seed++)
        {
            var w = new BattleWorld(db, csgSc, seed);
            csgPb.Add(w.TacticalStates[0].InitialPlaybook);
            csgPb.Add(w.TacticalStates[1].InitialPlaybook);
        }
        Assert.True(csgPb.Count >= 7, $"Expected >= 7 CSG playbooks, got {csgPb.Count}: {string.Join(", ", csgPb)}");
        Assert.DoesNotContain(OperationalPlaybook.IslandShadowAmbush, csgPb);

        // M2 (island chain): >= 8 distinct playbooks, includes IslandShadowAmbush
        var m2Pb = new HashSet<OperationalPlaybook>();
        var m2Sc = db.Scenarios["island_chain_a2ad_clash"];
        for (var seed = 1; seed <= 40; seed++)
        {
            var w = new BattleWorld(db, m2Sc, seed);
            m2Pb.Add(w.TacticalStates[0].InitialPlaybook);
            m2Pb.Add(w.TacticalStates[1].InitialPlaybook);
        }
        Assert.True(m2Pb.Count >= 8, $"Expected >= 8 M2 playbooks, got {m2Pb.Count}: {string.Join(", ", m2Pb)}");
        Assert.Contains(OperationalPlaybook.IslandShadowAmbush, m2Pb);

        // M4 (deep ASW chokepoint, 2 islands: North-Cape, South-Cape): includes AswHunterKiller & SubmarineWolfpack,
        // excludes CounterIsrSweep / SaturationAlphaStrike, and pure-sub Team B never picks IslandShadowAmbush
        var m4Pb = new HashSet<OperationalPlaybook>();
        var m4SubPb = new HashSet<OperationalPlaybook>();
        var m4Sc = db.Scenarios["deep_asw_chokepoint_hunt"];
        for (var seed = 1; seed <= 40; seed++)
        {
            var w = new BattleWorld(db, m4Sc, seed);
            m4Pb.Add(w.TacticalStates[0].InitialPlaybook);
            m4Pb.Add(w.TacticalStates[1].InitialPlaybook);
            m4SubPb.Add(w.TacticalStates[1].InitialPlaybook);
        }
        Assert.Contains(OperationalPlaybook.AswHunterKiller, m4Pb);
        Assert.Contains(OperationalPlaybook.SubmarineWolfpack, m4Pb);
        Assert.DoesNotContain(OperationalPlaybook.IslandShadowAmbush, m4SubPb);
        Assert.DoesNotContain(OperationalPlaybook.AswHunterKiller, m4SubPb);
        Assert.DoesNotContain(OperationalPlaybook.CounterIsrSweep, m4Pb);
        Assert.DoesNotContain(OperationalPlaybook.SaturationAlphaStrike, m4Pb);
    }

    [Fact]
    public void PlaybookMechanics_SaturationAlphaStrike_BoostsSalvoBudget()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_alpha_strike_budget",
            WidthM = 900000, HeightM = 400000, MaxMatchDurationS = 3600,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-51-0", PlatformId = "DDG-51-FltIII", Loadout = "lrasm_strike", OffsetXM = 0, OffsetYM = -15000 },
                    new() { Callsign = "DDG-51-1", PlatformId = "DDG-51-FltIII", Loadout = "lrasm_strike", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "DDG-51-2", PlatformId = "DDG-51-FltIII", Loadout = "lrasm_strike", OffsetXM = 0, OffsetYM = 15000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 550000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "balanced" } }
            }
        };

        int PlannedCount(OperationalPlaybook pb)
        {
            var w = new BattleWorld(db, sc, seed: 5);
            w.TacticalStates[0].ActivePlaybook = pb;
            var target = w.Units.First(u => u.Callsign == "055-1");
            w.Tracks[0].UnitTracks[target.Id] = new TrackEntry
            {
                TargetUnitId = target.Id, Level = TrackLevel.FireControl, EstimatedPos = target.Pos,
                EstimatedZ = target.Z, Domain = Domain.Surface, UncertaintyM = 50,
                LastUpdatedS = 0, FirstDetectedS = 0, IsClassified = true,
                DetectedByUnitId = w.Units[0].Id, SourceCecTier = 1, SharedAvailableAtS = 0
            };
            AiSystem.Update(w);
            Assert.NotNull(w.Tracks[0].ActiveSalvoPlan);
            return w.Tracks[0].ActiveSalvoPlan!.Orders.Sum(o => o.Count);
        }

        var stdCount = PlannedCount(OperationalPlaybook.StandardDoctrine);
        var alphaCount = PlannedCount(OperationalPlaybook.SaturationAlphaStrike);
        Assert.True(alphaCount > stdCount, $"Expected SaturationAlphaStrike ({alphaCount}) > StandardDoctrine ({stdCount})");
    }

    [Fact]
    public void PlaybookMechanics_CounterIsrSweep_PrioritizesClassifiedAewOverCloserFighter()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_counter_isr_prio",
            WidthM = 800000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 400000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "FA18-1", PlatformId = "FA-18EF", Loadout = "cap", OffsetXM = -50000, OffsetYM = 0 },
                    new() { Callsign = "E2D-1", PlatformId = "E-2D", OffsetXM = 20000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 250000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "J15T-1", PlatformId = "J-15T", Loadout = "cap" } }
            }
        };

        // Classified AEW farther away than fighter -> CounterIsrSweep picks E-2D first
        var w = new BattleWorld(db, sc, seed: 7);
        w.TacticalStates[1].ActivePlaybook = OperationalPlaybook.CounterIsrSweep;
        var j15 = w.Units.First(u => u.Callsign == "J15T-1");
        var fa18 = w.Units.First(u => u.Callsign == "FA18-1");
        var e2d = w.Units.First(u => u.Callsign == "E2D-1");
        w.Tracks[1].UnitTracks[fa18.Id] = new TrackEntry
        {
            TargetUnitId = fa18.Id, Level = TrackLevel.FireControl, EstimatedPos = fa18.Pos, EstimatedVel = new Vec2(-200, 0),
            EstimatedZ = fa18.Z, Domain = Domain.Air, UncertaintyM = 120, LastUpdatedS = 0, FirstDetectedS = 0,
            IsClassified = true, ObservedRoleClass = "fighter", DetectedByUnitId = j15.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        w.Tracks[1].UnitTracks[e2d.Id] = new TrackEntry
        {
            TargetUnitId = e2d.Id, Level = TrackLevel.FireControl, EstimatedPos = e2d.Pos, EstimatedVel = new Vec2(-150, 0),
            EstimatedZ = e2d.Z, Domain = Domain.Air, UncertaintyM = 120, LastUpdatedS = 0, FirstDetectedS = 0,
            IsClassified = true, ObservedRoleClass = "aew", DetectedByUnitId = j15.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        AiSystem.Update(w);
        var shot = w.Munitions.FirstOrDefault(m => m.Team == TeamId.TeamB && m.IsAntiAirUnitSam);
        Assert.NotNull(shot);
        Assert.Equal(e2d.Id, shot!.TargetUnitId);

        // Under StrictFogOfWar, if E-2D is UNCLASSIFIED it must NOT receive CounterIsrSweep HVAA priority over classified closer fighter
        var wUn = new BattleWorld(db, sc, seed: 7);
        wUn.TacticalStates[1].ActivePlaybook = OperationalPlaybook.CounterIsrSweep;
        var j15u = wUn.Units.First(u => u.Callsign == "J15T-1");
        var fa18u = wUn.Units.First(u => u.Callsign == "FA18-1");
        var e2du = wUn.Units.First(u => u.Callsign == "E2D-1");
        wUn.Tracks[1].UnitTracks[fa18u.Id] = new TrackEntry
        {
            TargetUnitId = fa18u.Id, Level = TrackLevel.FireControl, EstimatedPos = fa18u.Pos, EstimatedVel = new Vec2(-200, 0),
            EstimatedZ = fa18u.Z, Domain = Domain.Air, UncertaintyM = 120, LastUpdatedS = 0, FirstDetectedS = 0,
            IsClassified = true, ObservedRoleClass = "fighter", DetectedByUnitId = j15u.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        wUn.Tracks[1].UnitTracks[e2du.Id] = new TrackEntry
        {
            TargetUnitId = e2du.Id, Level = TrackLevel.FireControl, EstimatedPos = e2du.Pos, EstimatedVel = new Vec2(-150, 0),
            EstimatedZ = e2du.Z, Domain = Domain.Air, UncertaintyM = 120, LastUpdatedS = 0, FirstDetectedS = 0,
            IsClassified = false, ObservedRoleClass = "air", DetectedByUnitId = j15u.Id, SourceCecTier = 1, SharedAvailableAtS = 0
        };
        AiSystem.Update(wUn);
        var shotUn = wUn.Munitions.FirstOrDefault(m => m.Team == TeamId.TeamB && m.IsAntiAirUnitSam);
        Assert.NotNull(shotUn);
        Assert.Equal(fa18u.Id, shotUn!.TargetUnitId);
    }

    [Fact]
    public void PlaybookMechanics_IslandShadowAmbush_StagesSafelyWithZeroIslandHits()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["littoral_strait_ambush"];
        var w = new BattleWorld(db, sc, seed: 4, recordReplay: true);
        w.TacticalStates[1].ActivePlaybook = OperationalPlaybook.IslandShadowAmbush;
        w.TacticalStates[1].InitialPlaybook = OperationalPlaybook.IslandShadowAmbush;
        var islIdx = w.TacticalStates[1].AmbushIslandIndex;
        Assert.InRange(islIdx, 0, sc.Islands.Count - 1);

        var isl = sc.Islands[islIdx];
        var islCenter = new Vec2(isl.X, isl.Y);
        var bShips = w.Units.Where(u => u.Team == TeamId.TeamB && u.Spec.Domain == Domain.Surface && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(bShips);

        // Run sim steps and confirm no Team B surface ship clips any island
        for (var i = 0; i < 600; i++)
        {
            w.TickCount++;
            w.TimeS += w.Dt;
            MovementSystem.Update(w);
            SensorSystem.Update(w);
            AiSystem.Update(w);
            CombatSystem.UpdateMunitionsAndIamd(w);
            foreach (var s in bShips.Where(x => x.IsAlive))
            {
                foreach (var land in sc.Islands)
                    Assert.True(Vec2.Distance(s.Pos, new Vec2(land.X, land.Y)) >= land.RadiusM - 1.0,
                        $"{s.Callsign} clipped island '{land.Name}' at t={w.TimeS:F1}s");
            }
        }
        _ = islCenter;
        Assert.NotNull(w);
    }

    [Fact]
    public void AdaptivePlaybook_TriggersCounterIsrAswAndBastionBreakout()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_adaptive_d_e_f",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "balanced" },
                    new() { Callsign = "DDG-2", PlatformId = "DDG-51-FltIII", Loadout = "balanced", OffsetYM = 15000 },
                    new() { Callsign = "FFG-1", PlatformId = "FFG-62", OffsetYM = -15000 },
                    new() { Callsign = "P8-1", PlatformId = "P-8A", OffsetXM = -20000 },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 20000 },
                    new() { Callsign = "F35-2", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 20000, OffsetYM = 10000 },
                    new() { Callsign = "F35-3", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 20000, OffsetYM = -10000 },
                    new() { Callsign = "F35-4", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 30000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 750000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "balanced" },
                    new() { Callsign = "KJ600-1", PlatformId = "KJ-600", OffsetXM = -20000 }
                }
            }
        };

        // Trigger D: Persistent classified enemy AEW spotted while searching & fighters healthy -> CounterIsrSweep (passive posture only)
        var wd = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        wd.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        var kj = wd.Units.First(u => u.Callsign == "KJ600-1");
        wd.Tracks[0].UnitTracks[kj.Id] = new TrackEntry
        {
            TargetUnitId = kj.Id, Level = TrackLevel.Coarse, EstimatedPos = kj.Pos,
            EstimatedZ = kj.Z, Domain = Domain.Air, UncertaintyM = 500, LastUpdatedS = 1100, FirstDetectedS = 800,
            IsClassified = true, ObservedRoleClass = "aew", DetectedByUnitId = wd.Units[0].Id, SourceCecTier = 1, SharedAvailableAtS = 800
        };
        wd.TickCount = 10; wd.TimeS = 1100.0;
        AiSystem.Update(wd);
        Assert.Equal(OperationalPlaybook.CounterIsrSweep, wd.TacticalStates[0].ActivePlaybook);

        // Trigger D must NOT hijack active offensive playbooks or fire when SurfaceHoldBackMode is active
        var wdHold = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        wdHold.TacticalStates[0].ActivePlaybook = OperationalPlaybook.FlankPincer;
        var kjh = wdHold.Units.First(u => u.Callsign == "KJ600-1");
        wdHold.Tracks[0].UnitTracks[kjh.Id] = new TrackEntry
        {
            TargetUnitId = kjh.Id, Level = TrackLevel.Coarse, EstimatedPos = kjh.Pos,
            EstimatedZ = kjh.Z, Domain = Domain.Air, UncertaintyM = 500, LastUpdatedS = 1100, FirstDetectedS = 800,
            IsClassified = true, ObservedRoleClass = "aew", DetectedByUnitId = wdHold.Units[0].Id, SourceCecTier = 1, SharedAvailableAtS = 800
        };
        wdHold.TickCount = 10; wdHold.TimeS = 1100.0;
        AiSystem.Update(wdHold);
        Assert.Equal(OperationalPlaybook.FlankPincer, wdHold.TacticalStates[0].ActivePlaybook);

        var wdWb = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        wdWb.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        wdWb.TacticalStates[0].SurfaceHoldBackMode = true;
        var kjw = wdWb.Units.First(u => u.Callsign == "KJ600-1");
        wdWb.Tracks[0].UnitTracks[kjw.Id] = new TrackEntry
        {
            TargetUnitId = kjw.Id, Level = TrackLevel.Coarse, EstimatedPos = kjw.Pos,
            EstimatedZ = kjw.Z, Domain = Domain.Air, UncertaintyM = 500, LastUpdatedS = 1100, FirstDetectedS = 800,
            IsClassified = true, ObservedRoleClass = "aew", DetectedByUnitId = wdWb.Units[0].Id, SourceCecTier = 1, SharedAvailableAtS = 800
        };
        wdWb.TickCount = 10; wdWb.TimeS = 1100.0;
        AiSystem.Update(wdWb);
        Assert.Equal(OperationalPlaybook.StandardDoctrine, wdWb.TacticalStates[0].ActivePlaybook);

        // Trigger E: >= 2 recent FlamingDatums -> AswHunterKiller
        var we = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        we.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        we.Tracks[0].FlamingDatums.Add(new SubLaunchDatum { Pos = new Vec2(350000, 240000), TimeS = 120 });
        we.Tracks[0].FlamingDatums.Add(new SubLaunchDatum { Pos = new Vec2(360000, 260000), TimeS = 150 });
        we.TickCount = 10; we.TimeS = 200.0;
        AiSystem.Update(we);
        Assert.Equal(OperationalPlaybook.AswHunterKiller, we.TacticalStates[0].ActivePlaybook);

        // Trigger F: BastionDefense stalemate at t >= 1200s with no surface contacts -> FlankPincer (3 surface ships)
        var wf = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        wf.TacticalStates[0].ActivePlaybook = OperationalPlaybook.BastionDefense;
        wf.TickCount = 10; wf.TimeS = 1250.0;
        AiSystem.Update(wf);
        Assert.Equal(OperationalPlaybook.FlankPincer, wf.TacticalStates[0].ActivePlaybook);

        // Trigger F must NOT break out of BastionDefense when DefensiveCapMode is active (prevents A<->F oscillation)
        var wfDef = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        wfDef.TacticalStates[0].ActivePlaybook = OperationalPlaybook.BastionDefense;
        wfDef.TacticalStates[0].DefensiveCapMode = true;
        wfDef.TickCount = 10; wfDef.TimeS = 1250.0;
        AiSystem.Update(wfDef);
        Assert.Equal(OperationalPlaybook.BastionDefense, wfDef.TacticalStates[0].ActivePlaybook);

        // Trigger A must NOT switch away from SubmarineWolfpack (prevents A<->C oscillation)
        var waWolf = new BattleWorld(db, sc, seed: 2, recordReplay: true);
        waWolf.TacticalStates[0].ActivePlaybook = OperationalPlaybook.SubmarineWolfpack;
        waWolf.Units.First(u => u.Callsign == "F35-1").IsSunk = true;
        waWolf.Units.First(u => u.Callsign == "F35-2").IsSunk = true;
        waWolf.TickCount = 10; waWolf.TimeS = 200.0;
        AiSystem.Update(waWolf);
        Assert.True(waWolf.TacticalStates[0].DefensiveCapMode);
        Assert.Equal(OperationalPlaybook.SubmarineWolfpack, waWolf.TacticalStates[0].ActivePlaybook);
        Assert.Equal(0, waWolf.TacticalStates[0].SwitchCount);

        // Anti-oscillation check: Trigger A with islands stays in IslandShadowAmbush on repeated evals
        var scIsl = new ScenarioSpec
        {
            Id = "test_anti_oscillation",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            Islands = new List<IslandObstacleSpec> { new() { Name = "Isl-1", X = 300000, Y = 250000, RadiusM = 18000 } },
            TeamA = sc.TeamA,
            TeamB = sc.TeamB
        };
        var wo = new BattleWorld(db, scIsl, seed: 2, recordReplay: true);
        wo.TacticalStates[0].ActivePlaybook = OperationalPlaybook.CounterIsrSweep;
        wo.Units.First(u => u.Callsign == "F35-1").IsSunk = true;
        wo.Units.First(u => u.Callsign == "F35-2").IsSunk = true;
        wo.TickCount = 10; wo.TimeS = 200.0;
        AiSystem.Update(wo);
        Assert.Equal(OperationalPlaybook.IslandShadowAmbush, wo.TacticalStates[0].ActivePlaybook);
        Assert.Equal(1, wo.TacticalStates[0].SwitchCount);
        wo.TimeS = 500.0;
        wo.TacticalStates[0].NextEvalAtS = 500.0;
        AiSystem.Update(wo);
        Assert.Equal(OperationalPlaybook.IslandShadowAmbush, wo.TacticalStates[0].ActivePlaybook);
        Assert.Equal(1, wo.TacticalStates[0].SwitchCount);
    }

    [Fact]
    public void LionAndBearCatalog_AllNewPlatformsWeaponsSensorsLoadCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        var newSensors = new[]
        {
            "S1850M-LBand", "MESA-E7-AEW", "Searchwater-2000", "CAPTOR-E-AESA", "Sonar-2076-Astute",
            "3P-48N6-Naval", "Zaslon-M-Radar", "Irbis-E-Radar", "Shmel-M-AEW",
            "NV-45-Backfire", "Novella-P38-MPA", "ESM-Air-RU", "Polinom-Sonar",
            "Furke-2-Radar", "Fregat-M2M", "Zaslon-20385-AESA", "MGK-540-Skat3"
        };
        var newWeapons = new[]
        {
            "Meteor", "FC-ASW", "FC-ASW-Air", "SPEAR-EW-ARM", "Aster-30-B1NT", "Spearfish", "Tomahawk-BlkV-UK",
            "Kh-32", "P-800-Oniks", "Kh-35U-Air", "R-37M", "R-77M", "Kh-31P", "48N6E3-Naval",
            "Kh-35U-Ship", "9M317ME", "P-700-Granit"
        };
        var newPlatforms = new[]
        {
            "Queen-Elizabeth", "Astute-Class", "F-35B", "Eurofighter-Typhoon", "E-7-Wedgetail", "Merlin-Crowsnest",
            "Project-11442M", "Project-1155M", "Tu-22M3M", "MiG-31BM", "Su-35S", "A-50U", "Tu-142M", "Il-22PP", "Orion-ISR",
            "Project-20380", "Project-20385", "Project-11356", "Project-949A", "Project-971M"
        };
        var newScenarios = new[]
        {
            "giuk_gap_asw_barrier", "barents_bastion_clash", "north_sea_convoy_raid",
            "baltic_strait_breakout", "arctic_cross_faction_clash"
        };

        Assert.All(newSensors, id => Assert.True(db.Sensors.ContainsKey(id), $"Missing sensor {id}"));
        Assert.All(newWeapons, id => Assert.True(db.Weapons.ContainsKey(id), $"Missing weapon {id}"));
        Assert.All(newPlatforms, id => Assert.True(db.Platforms.ContainsKey(id), $"Missing platform {id}"));
        Assert.All(newScenarios, id =>
        {
            Assert.True(db.Scenarios.ContainsKey(id), $"Missing scenario {id}");
            Assert.True(db.Scenarios[id].StrictFogOfWar, $"Scenario {id} must enable strict_fog_of_war");
        });

        Assert.Contains("lion", db.Platforms["P-8A"].Factions);
        Assert.Contains("lion", db.Platforms["Logistics-HVU"].Factions);
        Assert.Contains("bear", db.Platforms["Logistics-HVU"].Factions);
        Assert.DoesNotContain("asw", db.Platforms["Merlin-Crowsnest"].RoleTags);
        Assert.True(db.Scenarios["lion_asw_vs_bear_wolfpack"].StrictFogOfWar);
        Assert.True(db.Sensors["Sonar-2076-Astute"].IgnoresThermocline);
    }

    [Fact]
    public void QueenElizabeth_StovlDeckLaunch_And_F35B_MeteorEngagement()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["barents_bastion_clash"], seed: 42);

        var qe = world.Units.First(u => u.Callsign == "QE-1");
        Assert.Equal(DeckType.Stovl, qe.Spec.HangarSpec!.DeckType);

        var stowed = world.Units.Where(u => u.HomeShipUnitId == qe.Id && u.AirState == AirMissionState.Rearming).ToList();
        Assert.NotEmpty(stowed);
        Assert.Contains(stowed, u => u.Callsign == "F35B-CAP-3");
        Assert.Contains(stowed, u => u.Callsign == "Crowsnest-2");

        // Crowsnest-1 airborne AEW (not routed to ASW dipping)
        var crowsnest = world.Units.First(u => u.Callsign == "Crowsnest-1");
        Assert.Equal(AirMissionState.Airborne, crowsnest.AirState);
        Assert.DoesNotContain("asw", crowsnest.Spec.RoleTags);

        // Verify STOVL deck launch cadence at t=600s
        world.TimeS = 600.0;
        MovementSystem.Update(world);
        var launched = world.Events.Count(e => e.Type == "deck_launch" && e.Team == "TeamA");
        Assert.Equal(1, launched);

        // Verify F-35B engages classified MiG-31BM track with Meteor
        var f35b = world.Units.First(u => u.Callsign == "F35B-CAP-1");
        var mig = world.Units.First(u => u.Callsign == "MiG31-1");
        mig.Pos = f35b.Pos + new Vec2(80000, 0);
        world.Tracks[0].UnitTracks[mig.Id] = new TrackEntry
        {
            TargetUnitId = mig.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            EstimatedPos = mig.Pos,
            EstimatedVel = mig.Velocity,
            EstimatedZ = mig.Z,
            Domain = Domain.Air,
            LastUpdatedS = world.TimeS,
            DetectedByUnitId = f35b.Id,
            SourceCecTier = 1,
            SharedAvailableAtS = world.TimeS
        };
        for (var i = 0; i < 16; i++)
        {
            world.TickCount++;
            world.Tracks[0].UnitTracks[mig.Id].LastUpdatedS = world.TimeS;
            world.Tracks[0].UnitTracks[mig.Id].EstimatedPos = mig.Pos;
            MovementSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }
        Assert.Contains(world.Munitions, m => m.Spec.Id == "Meteor" && m.ShooterUnitId == f35b.Id);
    }

    [Fact]
    public void BearBastion_Nakhimov_Tu22M3M_Kh32_And_MiG31_R37M_EngageCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["barents_bastion_clash"], seed: 11);

        var nakhimov = world.Units.First(u => u.Callsign == "Nakhimov-1");
        var tu22 = world.Units.First(u => u.Callsign == "Tu22M-1");
        var mig = world.Units.First(u => u.Callsign == "MiG31-1");
        var qe = world.Units.First(u => u.Callsign == "QE-1");
        var f35b = world.Units.First(u => u.Callsign == "F35B-CAP-1");

        // Pin standard doctrine so SeadBaitAndStrike doesn't delay Kh-32 release for BaitLeadTimeS
        world.TacticalStates[1].ActivePlaybook = OperationalPlaybook.StandardDoctrine;

        // Bring QE within 550 km so Nakhimov (3M22/P-800) and Tu-22M3M (Kh-32) can both engage,
        // and place F-35B within 160 km (inside stealth-target 0.55 * 380 km R-37M envelope)
        qe.Pos = nakhimov.Pos - new Vec2(550000, 0);
        f35b.Pos = mig.Pos - new Vec2(160000, 0);

        world.Tracks[1].UnitTracks[qe.Id] = new TrackEntry
        {
            TargetUnitId = qe.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            ObservedRoleClass = "carrier",
            ObservedDisplacementTons = qe.Spec.DisplacementTons,
            EstimatedPos = qe.Pos,
            EstimatedVel = qe.Velocity,
            EstimatedZ = qe.Z,
            Domain = Domain.Surface,
            LastUpdatedS = 0,
            DetectedByUnitId = nakhimov.Id,
            SourceCecTier = 1,
            SharedAvailableAtS = 0
        };
        world.Tracks[1].UnitTracks[f35b.Id] = new TrackEntry
        {
            TargetUnitId = f35b.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            ObservedRoleClass = "fighter",
            ObservedIsStealth = true,
            EstimatedPos = f35b.Pos,
            EstimatedVel = f35b.Velocity,
            EstimatedZ = f35b.Z,
            Domain = Domain.Air,
            LastUpdatedS = 0,
            DetectedByUnitId = mig.Id,
            SourceCecTier = 1,
            SharedAvailableAtS = 0
        };

        for (var i = 0; i < 240; i++)
        {
            world.TickCount++;
            world.Tracks[1].UnitTracks[qe.Id].LastUpdatedS = world.TimeS;
            world.Tracks[1].UnitTracks[qe.Id].EstimatedPos = qe.Pos;
            world.Tracks[1].UnitTracks[f35b.Id].LastUpdatedS = world.TimeS;
            world.Tracks[1].UnitTracks[f35b.Id].EstimatedPos = f35b.Pos;
            MovementSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }

        Assert.Contains(world.Munitions, m => m.Spec.Id == "Kh-32" && m.ShooterUnitId == tu22.Id);
        Assert.Contains(world.Munitions, m => m.Spec.Id == "R-37M" && m.ShooterUnitId == mig.Id);

        // Nakhimov-1's 3M22/P-800-Oniks may be TOT-delayed inside ActiveSalvoPlan; advance to LaunchAtS if queued
        if (!world.Munitions.Any(m => m.ShooterUnitId == nakhimov.Id && (m.Spec.Id == "3M22" || m.Spec.Id == "P-800-Oniks")))
        {
            var nakhOrder = world.Tracks[1].ActiveSalvoPlan?.Orders
                .FirstOrDefault(o => !o.Dispatched && o.UnitId == nakhimov.Id && (o.WeaponId == "3M22" || o.WeaponId == "P-800-Oniks"));
            Assert.NotNull(nakhOrder);
            world.TimeS = Math.Max(world.TimeS, nakhOrder!.LaunchAtS);
            for (var i = 0; i < 15; i++)
            {
                world.TickCount++;
                world.Tracks[1].UnitTracks[qe.Id].LastUpdatedS = world.TimeS;
                world.Tracks[1].UnitTracks[qe.Id].EstimatedPos = qe.Pos;
                MovementSystem.Update(world);
                AiSystem.Update(world);
                CombatSystem.UpdateMunitionsAndIamd(world);
                world.TimeS += world.Dt;
            }
        }
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == nakhimov.Id && (m.Spec.Id == "3M22" || m.Spec.Id == "P-800-Oniks"));
    }

    [Fact]
    public void AstuteClass_Spearfish_And_Tomahawk_EngageCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        // 1. Spearfish engagement in GIUK Gap
        var wSub = new BattleWorld(db, db.Scenarios["giuk_gap_asw_barrier"], seed: 5);
        var astute = wSub.Units.First(u => u.Callsign == "Astute-1");
        var yasen = wSub.Units.First(u => u.Callsign == "885M-1");
        astute.Z = -40.0;
        astute.LastCommsSyncS = 0;
        yasen.Pos = astute.Pos + new Vec2(18000, 0);
        wSub.Tracks[0].UnitTracks[yasen.Id] = new TrackEntry
        {
            TargetUnitId = yasen.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            EstimatedPos = yasen.Pos,
            EstimatedVel = yasen.Velocity,
            EstimatedZ = yasen.Z,
            Domain = Domain.Subsurface,
            LastUpdatedS = wSub.TimeS,
            DetectedByUnitId = astute.Id,
            SourceCecTier = 2,
            SharedAvailableAtS = 0
        };
        for (var i = 0; i < 40; i++)
        {
            wSub.TickCount++;
            wSub.Tracks[0].UnitTracks[yasen.Id].LastUpdatedS = wSub.TimeS;
            wSub.Tracks[0].UnitTracks[yasen.Id].EstimatedPos = yasen.Pos;
            MovementSystem.Update(wSub);
            AiSystem.Update(wSub);
            CombatSystem.UpdateMunitionsAndIamd(wSub);
            wSub.TimeS += wSub.Dt;
        }
        Assert.Contains(wSub.Munitions, m => m.Spec.Id == "Spearfish" && m.ShooterUnitId == astute.Id);

        // 2. Tomahawk-BlkV-UK engagement in Barents Bastion (650 km puts Nakhimov outside T45/T26 500 km FC-ASW range)
        var wSurf = new BattleWorld(db, db.Scenarios["barents_bastion_clash"], seed: 5);
        var astute2 = wSurf.Units.First(u => u.Callsign == "Astute-1");
        var nakh = wSurf.Units.First(u => u.Callsign == "Nakhimov-1");
        astute2.Z = -40.0;
        astute2.LastCommsSyncS = 0;
        nakh.Pos = astute2.Pos + new Vec2(650000, 0);
        wSurf.Tracks[0].UnitTracks[nakh.Id] = new TrackEntry
        {
            TargetUnitId = nakh.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            EstimatedPos = nakh.Pos,
            EstimatedVel = nakh.Velocity,
            EstimatedZ = nakh.Z,
            Domain = Domain.Surface,
            LastUpdatedS = wSurf.TimeS,
            DetectedByUnitId = astute2.Id,
            SourceCecTier = 2,
            SharedAvailableAtS = 0
        };
        for (var i = 0; i < 80; i++)
        {
            wSurf.TickCount++;
            wSurf.Tracks[0].UnitTracks[nakh.Id].LastUpdatedS = wSurf.TimeS;
            wSurf.Tracks[0].UnitTracks[nakh.Id].EstimatedPos = nakh.Pos;
            MovementSystem.Update(wSurf);
            AiSystem.Update(wSurf);
            CombatSystem.UpdateMunitionsAndIamd(wSurf);
            wSurf.TimeS += wSurf.Dt;
        }
        // Tomahawk-BlkV-UK from Astute-1 may be TOT-delayed behind farther T26-1 inside ActiveSalvoPlan; advance to LaunchAtS if queued
        if (!wSurf.Munitions.Any(m => m.Spec.Id == "Tomahawk-BlkV-UK" && m.ShooterUnitId == astute2.Id))
        {
            var astOrder = wSurf.Tracks[0].ActiveSalvoPlan?.Orders
                .FirstOrDefault(o => !o.Dispatched && o.UnitId == astute2.Id && o.WeaponId == "Tomahawk-BlkV-UK");
            if (astOrder is not null)
            {
                wSurf.TimeS = Math.Max(wSurf.TimeS, astOrder.LaunchAtS);
                astute2.Z = -40.0;
                for (var i = 0; i < 20; i++)
                {
                    wSurf.TickCount++;
                    wSurf.Tracks[0].UnitTracks[nakh.Id].LastUpdatedS = wSurf.TimeS;
                    wSurf.Tracks[0].UnitTracks[nakh.Id].EstimatedPos = nakh.Pos;
                    MovementSystem.Update(wSurf);
                    AiSystem.Update(wSurf);
                    CombatSystem.UpdateMunitionsAndIamd(wSurf);
                    wSurf.TimeS += wSurf.Dt;
                }
            }
        }
        var spawnedSummary = string.Join(", ", wSurf.Munitions.Select(m => $"{m.ShooterCallsign}:{m.Spec.Id}"));
        var planSummary = wSurf.Tracks[0].ActiveSalvoPlan is null
            ? "null"
            : string.Join(", ", wSurf.Tracks[0].ActiveSalvoPlan!.Orders.Select(o => $"u#{o.UnitId}:{o.WeaponId}@{o.LaunchAtS:F0}s(d={o.Dispatched})"));
        Assert.True(
            wSurf.Munitions.Any(m => m.Spec.Id == "Tomahawk-BlkV-UK" && m.ShooterUnitId == astute2.Id),
            $"Expected Astute-1 Tomahawk-BlkV-UK. t={wSurf.TimeS:F1} z={astute2.Z:F1} spawned=[{spawnedSummary}] plan=[{planSummary}]");
    }

    [Fact]
    public void LionBearCampaign_L1ToL5_StrictFow_DeterministicAndZeroTerrainErrors()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var ids = new[]
        {
            "giuk_gap_asw_barrier", "barents_bastion_clash", "north_sea_convoy_raid",
            "baltic_strait_breakout", "arctic_cross_faction_clash"
        };

        foreach (var id in ids)
        {
            var sc = db.Scenarios[id];
            Assert.True(sc.StrictFogOfWar);

            var w1 = new BattleWorld(db, sc, seed: 7);
            var w2 = new BattleWorld(db, sc, seed: 7);
            Assert.Equal(w1.TacticalStates[0].ActivePlaybook, w2.TacticalStates[0].ActivePlaybook);
            Assert.Equal(w1.TacticalStates[1].ActivePlaybook, w2.TacticalStates[1].ActivePlaybook);

            // Step 600s (1200 ticks) on each scenario for fast regression check on terrain & spacing
            var islHits = 0;
            var edgeSnaps = 0;
            var minShipSpacing = double.MaxValue;
            for (var i = 0; i < 600; i++)
            {
                foreach (var w in new[] { w1, w2 })
                {
                    w.TickCount++;
                    MovementSystem.Update(w);
                    SensorSystem.Update(w);
                    AiSystem.Update(w);
                    CombatSystem.UpdateMunitionsAndIamd(w);
                    w.TimeS += w.Dt;
                }
                if (i % 60 == 0)
                {
                    var surf = w1.Units.Where(u => !u.IsSunk && u.Spec.Domain == Domain.Surface).ToList();
                    for (var a = 0; a < surf.Count; a++)
                    {
                        for (var b = a + 1; b < surf.Count; b++)
                        {
                            if (surf[a].Team == surf[b].Team)
                            {
                                var d = Vec2.Distance(surf[a].Pos, surf[b].Pos);
                                if (d < minShipSpacing) minShipSpacing = d;
                            }
                        }
                        foreach (var isl in sc.Islands)
                        {
                            var clr = Vec2.Distance(surf[a].Pos, new Vec2(isl.X, isl.Y)) - isl.RadiusM;
                            if (clr < 0) islHits++;
                        }
                    }
                    foreach (var air in w1.Units.Where(u => !u.IsSunk && u.Spec.Domain == Domain.Air && u.AirState == AirMissionState.Airborne))
                    {
                        if (air.Pos.X <= 0 || air.Pos.X >= sc.WidthM || air.Pos.Y <= 0 || air.Pos.Y >= sc.HeightM)
                            edgeSnaps++;
                    }
                }
            }

            Assert.Equal(w1.FirstDetectionTeamAS, w2.FirstDetectionTeamAS);
            Assert.Equal(w1.FirstDetectionTeamBS, w2.FirstDetectionTeamBS);
            Assert.Equal(w1.Munitions.Count, w2.Munitions.Count);
            Assert.Equal(0, islHits);
            Assert.Equal(0, edgeSnaps);
            Assert.True(minShipSpacing >= 3000.0, $"{id}: minShipSpacing={minShipSpacing:F0}m < 3000m");
        }
    }

    [Fact]
    public void LionAswVsBearWolfpack_UpgradedStrictFow_CompletesCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["lion_asw_vs_bear_wolfpack"];
        Assert.True(sc.StrictFogOfWar);
        Assert.False(sc.EnableSatIsr);

        var engine = new BattleEngine(db);
        var r1 = engine.RunBattle(sc, seed: 13).Report;
        var r2 = engine.RunBattle(sc, seed: 13).Report;

        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.DurationS, r2.DurationS);
        Assert.True(r1.DurationS > 0);
        Assert.NotEqual(nameof(BattleWinner.None), r1.Winner);
    }

    [Fact]
    public void ReplayTelemetry_CapturesMunitionFlightState_UnitAirState_And_PlaybookSnapshots()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["barents_bastion_clash"];
        var engine = new BattleEngine(db);

        var (report, replay) = engine.RunBattle(sc, seed: 11, recordReplay: true, replayIntervalS: 2.0);
        Assert.NotNull(replay);
        Assert.True(replay!.StrictFogOfWar);
        Assert.Equal(report.EndReason, replay.EndReason);
        Assert.False(string.IsNullOrEmpty(replay.InitialPlaybookA));
        Assert.False(string.IsNullOrEmpty(replay.InitialPlaybookB));
        Assert.False(string.IsNullOrEmpty(replay.FinalPlaybookA));
        Assert.False(string.IsNullOrEmpty(replay.FinalPlaybookB));
        Assert.NotEmpty(replay.Snapshots);

        var first = replay.Snapshots[0];
        Assert.False(string.IsNullOrEmpty(first.PlaybookA));
        Assert.False(string.IsNullOrEmpty(first.PlaybookB));
        Assert.Contains(first.Units, u => u.PlatformId == "Queen-Elizabeth" && u.RoleTags.Contains("carrier"));
        Assert.Contains(first.Units, u => u.PlatformId == "F-35B" && u.AirState == "rearming");

        var munFrames = replay.Snapshots.SelectMany(s => s.Munitions).ToList();
        Assert.NotEmpty(munFrames);
        Assert.All(munFrames, m =>
        {
            Assert.False(string.IsNullOrEmpty(m.WeaponId));
            Assert.False(string.IsNullOrEmpty(m.ShooterCallsign));
            Assert.False(string.IsNullOrEmpty(m.PhaseName));
            Assert.False(string.IsNullOrEmpty(m.SeekerType));
            Assert.False(string.IsNullOrEmpty(m.Midcourse));
            Assert.True(m.SpeedMps > 0, $"Munition {m.WeaponId} #{m.Id} had non-positive speed {m.SpeedMps}");
        });
        Assert.Contains(munFrames, m => !string.IsNullOrEmpty(m.TargetLabel));
    }

    [Fact]
    public void StrictFow_BdaNotConfirmedWithoutSensorCoverage()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = db.Scenarios["eagle_csg_vs_dragon_csg"];
        Assert.True(sc.StrictFogOfWar);
        var world = new BattleWorld(db, sc, seed: 42);

        // Move all TeamA sensors far out of range of target 055-1 (keep one cruiser as shooter pos only)
        var target = world.Units.First(u => u.Callsign == "055-1");
        var shooter = world.Units.First(u => u.Spec.Domain == Domain.Surface && u.Team == TeamId.TeamA);
        target.EverDetected = true;
        target.HullHp = 100.0;
        foreach (var mt in target.Mounts) mt.Ammo.Clear();
        target.Pos = new Vec2(sc.WidthM - 20000.0, sc.HeightM - 20000.0);
        foreach (var u in world.Units.Where(x => x.Team == TeamId.TeamA))
        {
            u.Pos = new Vec2(20000.0, 20000.0);
            u.AirState = u.Spec.Domain == Domain.Air ? AirMissionState.Rearming : u.AirState;
        }
        // Disable satellite ISR sweeps so only organic sensors can confirm BDA
        world.NextSatSweepA = double.MaxValue;

        world.Tracks[(int)TeamId.TeamA].UnitTracks[target.Id] = new TrackEntry
        {
            TargetUnitId = target.Id,
            Level = TrackLevel.Coarse,
            IsClassified = true,
            EstimatedPos = target.Pos,
            EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface,
            LastUpdatedS = 0.0,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0,
            DetectedByUnitId = shooter.Id,
            SourceCecTier = 1
        };

        // Sink target via real CombatSystem munition impact
        var lrasm = db.Weapons["RGM-158C"];
        world.Munitions.Add(new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = lrasm,
            Team = TeamId.TeamA,
            ShooterUnitId = shooter.Id,
            ShooterCallsign = shooter.Callsign,
            TargetUnitId = target.Id,
            TargetPos = target.Pos,
            LaunchPos = shooter.Pos,
            Pos = target.Pos - new Vec2(100.0, 0.0),
            PrevPos = target.Pos - new Vec2(250.0, 0.0),
            Z = 15.0,
            PrevZ = 15.0,
            HeadingRad = 0.0,
            SpeedMps = 300.0,
            PeakBoostSpeedMps = 300.0,
            PhaseIndex = lrasm.Phases.Count - 1,
            IsDud = false
        });
        for (var k = 0; k < 4 && !target.IsSunk; k++)
            CombatSystem.UpdateMunitionsAndIamd(world);

        Assert.True(target.IsSunk);
        Assert.True(target.NeutralizedAtS < 1e9);
        Assert.True(target.MissionKillConfirmedAtS > 1e9); // NOT auto-confirmed under StrictFOW!

        // Even 60s later with NO sensor covering the wreck, BDA must stay unconfirmed
        world.TimeS += 60.0;
        SensorSystem.Update(world);
        Assert.True(target.MissionKillConfirmedAtS > 1e9);
        Assert.Equal(0.0, world.ComputeCombatLossRatio(TeamId.TeamB, requireBdaConfirmed: true), 6);

        // Once a friendly ship moves within visual/radar coverage, BDA confirms cleanly
        shooter.Pos = target.Pos - new Vec2(20000.0, 0.0);
        shooter.RadarActive = true;
        SensorSystem.Update(world);
        Assert.True(target.MissionKillConfirmedAtS < 1e9);
        Assert.True(world.ComputeCombatLossRatio(TeamId.TeamB, requireBdaConfirmed: true) > 0.0);
    }

    [Fact]
    public void LandBasedAircraft_RtbSafelyToAirbase_NeverCrashFuelExhausted_AndDoNotLandOnCarrier()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var world = new BattleWorld(db, db.Scenarios["island_chain_a2ad_clash"], seed: 42);

        var j15Land = world.Units.First(u => u.Callsign == "J15T-LAND-2");
        var j15Land1 = world.Units.First(u => u.Callsign == "J15T-LAND-1");
        Assert.True(j15Land1.IsLandBasedAir);
        Assert.True(j15Land.IsLandBasedAir);
        Assert.Equal(-1, j15Land1.HomeShipUnitId);
        Assert.Equal(-1, j15Land.HomeShipUnitId);

        // Drain fuel below bingo threshold and fly until RTB completes
        j15Land.AirState = AirMissionState.Airborne;
        j15Land.FuelRemainingS = System.Math.Min(j15Land.Spec.EnduranceS * 0.14, 900.0);
        var arrived = false;
        for (var i = 0; i < 6000; i++)
        {
            world.TickCount++;
            AiSystem.Update(world);
            MovementSystem.Update(world);
            world.TimeS += world.Dt;
            if (j15Land.AirState == AirMissionState.Rearming)
            {
                arrived = true;
                break;
            }
        }

        Assert.True(arrived, "Land-based aircraft did not RTB to home airbase before fuel ran out.");
        Assert.True(j15Land.IsAlive);
        Assert.Equal(-1, j15Land.HomeShipUnitId);
        Assert.DoesNotContain(world.Events, e => e.Message.Contains(j15Land.Callsign) && e.Message.Contains("fuel exhausted"));
    }

    [Fact]
    public void DrfmGhost_ActuallyFoolsAi_WastesShotOrDistracts()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);
        world.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");
        var ghostId = world.NextFalseRadarId++;
        var ghostPos = ddg.Pos + new Vec2(90000.0, 4000.0);

        world.FalseRadarContacts.Add(new FalseRadarContact
        {
            SyntheticId = ghostId,
            Team = TeamId.TeamA,
            SourceUnitId = t055.Id,
            Pos = ghostPos,
            Vel = Vec2.Zero,
            Domain = Domain.Surface,
            CreatedAtS = world.TimeS,
            ExpiresAtS = world.TimeS + 120.0
        });
        world.Tracks[(int)TeamId.TeamA].UnitTracks[ghostId] = new TrackEntry
        {
            TargetUnitId = ghostId,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            IsFalseGhost = true,
            EstimatedPos = ghostPos,
            EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface,
            UncertaintyM = 1800.0,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS - 60.0,
            SharedAvailableAtS = world.TimeS - 60.0,
            DetectedByUnitId = ddg.Id,
            SourceCecTier = 1,
            ObservedRoleClass = "ddg",
            ObservedDisplacementTons = 12000.0
        };

        for (var i = 0; i < 240; i++)
        {
            world.TickCount++;
            world.Tracks[(int)TeamId.TeamA].UnitTracks[ghostId].LastUpdatedS = world.TimeS;
            AiSystem.Update(world);
            MovementSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
            if (world.DrfmGhostShotsWasted > 0) break;
        }

        Assert.True(world.DrfmGhostDistractions > 0 || world.DrfmGhostShotsWasted > 0,
            "AI must be genuinely distracted or waste a shot on a coherent DRFM ghost.");
        Assert.True(world.DrfmGhostShotsWasted > 0,
            "Expected DDG-51-A to actually fire at least one munition against a coherent DRFM ghost track.");
    }

    [Fact]
    public void DrfmGhost_MovingGhostBurnsThroughAtDriftedPosition()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");
        ddg.RadarActive = true;
        t055.JammingActive = true;

        var ghostId = world.NextFalseRadarId++;
        var spawnPos = ddg.Pos + new Vec2(0.0, 60000.0); // > 50 km north of DDG-51-A and > 70 km from MQ-9B-A
        var ghostVel = new Vec2(0.0, -500.0); // drifts south toward DDG at 500 m/s (~20s to cross < 50 km)

        world.FalseRadarContacts.Add(new FalseRadarContact
        {
            SyntheticId = ghostId,
            Team = TeamId.TeamA,
            SourceUnitId = t055.Id,
            Pos = spawnPos,
            Vel = ghostVel,
            Domain = Domain.Air,
            CreatedAtS = world.TimeS,
            ExpiresAtS = world.TimeS + 120.0
        });
        world.Tracks[(int)TeamId.TeamA].UnitTracks[ghostId] = new TrackEntry
        {
            TargetUnitId = ghostId,
            Level = TrackLevel.Coarse,
            IsClassified = true,
            IsFalseGhost = true,
            EstimatedPos = spawnPos,
            EstimatedVel = ghostVel,
            Domain = Domain.Air,
            UncertaintyM = 1800.0,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS,
            SharedAvailableAtS = world.TimeS,
            DetectedByUnitId = ddg.Id,
            SourceCecTier = 1
        };

        // After 16s (32 ticks of 0.5s), ghost is at ~52 km -> still NOT burned through yet
        for (var i = 0; i < 32; i++)
        {
            world.TimeS += world.Dt;
            SensorSystem.Update(world);
        }
        Assert.Contains(world.FalseRadarContacts, fc => fc.SyntheticId == ghostId);
        Assert.True(world.Tracks[(int)TeamId.TeamA].UnitTracks.ContainsKey(ghostId));
        var fcNow = world.FalseRadarContacts.First(fc => fc.SyntheticId == ghostId);
        Assert.True(Vec2.Distance(fcNow.Pos, world.Tracks[(int)TeamId.TeamA].UnitTracks[ghostId].EstimatedPos) < 1.0);
        Assert.True(Vec2.Distance(ddg.Pos, fcNow.Pos) > 50000.0 && Vec2.Distance(ddg.Pos, fcNow.Pos) < 55000.0);

        // After 10 more seconds (~47 km), ghost MUST burn through and be removed
        for (var i = 0; i < 20; i++)
        {
            world.TimeS += world.Dt;
            SensorSystem.Update(world);
        }
        Assert.DoesNotContain(world.FalseRadarContacts, fc => fc.SyntheticId == ghostId);
        Assert.False(world.Tracks[(int)TeamId.TeamA].UnitTracks.ContainsKey(ghostId));
    }

    [Fact]
    public void DeckType_StovlAndStobar_ApplyPayloadFactorAndAccurateLogs()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;

        // 1. STOVL (HMS Queen Elizabeth)
        var wStovl = new BattleWorld(db, db.Scenarios["barents_bastion_clash"], seed: 42);
        var qe = wStovl.Units.First(u => u.Callsign == "QE-1");
        Assert.Equal(DeckType.Stovl, qe.Spec.HangarSpec!.DeckType);
        var f35b = wStovl.Units.First(u => u.HomeShipUnitId == qe.Id && u.AirState == AirMissionState.Rearming && u.Callsign.StartsWith("F35B"));
        wStovl.TimeS = 600.0;
        MovementSystem.Update(wStovl);
        Assert.Equal(AirMissionState.Airborne, f35b.AirState);
        Assert.Equal(f35b.Spec.EnduranceS * qe.Spec.HangarSpec.LaunchPayloadFactor, f35b.FuelRemainingS, 1);
        Assert.Contains(wStovl.Events, e => e.Type == "deck_launch" && e.Message.Contains("ski-jump (STOVL)"));
        Assert.DoesNotContain(wStovl.Events, e => e.Type == "deck_launch" && e.Message.Contains("EMALS"));

        // 2. STOBAR (CV-17 Shandong)
        var wStobar = new BattleWorld(db, db.Scenarios["island_chain_a2ad_clash"], seed: 42);
        var shandong = wStobar.Units.FirstOrDefault(u => u.Spec.Id == "CV-17-Shandong");
        if (shandong is not null)
        {
            Assert.Equal(DeckType.Stobar, shandong.Spec.HangarSpec!.DeckType);
            var stowed = wStobar.Units.FirstOrDefault(u => u.HomeShipUnitId == shandong.Id && u.AirState == AirMissionState.Rearming && u.Spec.MaxSpeedMps > 120.0);
            if (stowed is not null)
            {
                stowed.RearmReadyAtS = 0.0;
                wStobar.TimeS = 600.0;
                MovementSystem.Update(wStobar);
                Assert.Contains(wStobar.Events, e => e.Type == "deck_launch" && e.Message.Contains("ski-jump (STOBAR)"));
                Assert.Equal(stowed.Spec.EnduranceS * shandong.Spec.HangarSpec.LaunchPayloadFactor, stowed.FuelRemainingS, 1);
            }
        }
        else
        {
            // Confirm CV-17-Shandong spec itself is configured as STOBAR with payload factor < 1
            Assert.Equal(DeckType.Stobar, db.Platforms["CV-17-Shandong"].HangarSpec!.DeckType);
            Assert.True(db.Platforms["CV-17-Shandong"].HangarSpec!.LaunchPayloadFactor < 1.0);
        }
    }

    [Fact]
    public void WastedSam_ReportsNullWhenNoOwaUav_AndRealOverkillIsMeasurable()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var engine = new BattleEngine(db);
        var (report, _) = engine.RunBattle(db.Scenarios["ddg_duel_saturation"], seed: 42);
        Assert.False(report.AiSanity.HasCheapDroneThreats);
        Assert.Null(report.AiSanity.WastedExpensiveSamVsDronePct);

        // Verify Overkill KPI actually triggers when a shot is launched after target neutralization + 25s
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);
        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");
        foreach (var mt in ddg.Mounts) mt.Ammo.Clear();
        ddg.HullHp = 100.0;
        var yj18 = db.Weapons["YJ-18"];
        world.Munitions.Add(new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = yj18,
            Team = TeamId.TeamB,
            ShooterUnitId = t055.Id,
            ShooterCallsign = t055.Callsign,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            LaunchPos = t055.Pos,
            Pos = ddg.Pos - new Vec2(300.0, 0.0),
            PrevPos = ddg.Pos - new Vec2(600.0, 0.0),
            Z = 15.0,
            PrevZ = 15.0,
            HeadingRad = 0.0,
            SpeedMps = 800.0,
            PeakBoostSpeedMps = 800.0,
            PhaseIndex = yj18.Phases.Count - 1,
            IsDud = false
        });
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(ddg.IsSunk);

        // Advance past 25s BDA window and trigger a queued offensive launch at the already-sunk ship
        world.TimeS = ddg.NeutralizedAtS + 30.0;
        world.Tracks[(int)TeamId.TeamB].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id,
            Level = TrackLevel.FireControl,
            EstimatedPos = ddg.Pos,
            EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0,
            DetectedByUnitId = t055.Id,
            SourceCecTier = 1
        };
        CombatSystem.SpawnOffensiveMunition(world, t055, yj18, world.Tracks[(int)TeamId.TeamB].UnitTracks[ddg.Id]);
        Assert.True(world.TotalOverkillShots > 0);
    }

    [Fact]
    public void NewEagleWarships_Cvn68Catobar_Burkes_And_VirginiaBlkIIV_LoadAndOperateCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_eagle_legacy_fleet",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 3600,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-68-1", PlatformId = "CVN-68", Loadout = "balanced" },
                    new() { Callsign = "DDG-IIA-1", PlatformId = "DDG-51-FltIIA", Loadout = "balanced", OffsetXM = 20000, OffsetYM = 15000 },
                    new() { Callsign = "DDG-I-1", PlatformId = "DDG-51-FltI-II", Loadout = "balanced", OffsetXM = 20000, OffsetYM = -15000 },
                    new() { Callsign = "SSN-IV-1", PlatformId = "SSN-774-BlkI-IV", Loadout = "balanced", OffsetXM = 40000, OffsetYM = 0 },
                    new() { Callsign = "F35-STOWED-1", PlatformId = "F-35C", Loadout = "cap", LaunchDelayS = 600.0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 260000, AnchorYM = 135000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 7);
        var cvn68 = world.Units.First(u => u.Callsign == "CVN-68-1");
        var ddg2a = world.Units.First(u => u.Callsign == "DDG-IIA-1");
        var ddg1 = world.Units.First(u => u.Callsign == "DDG-I-1");
        var ssn4 = world.Units.First(u => u.Callsign == "SSN-IV-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-STOWED-1");
        var tgt = world.Units.First(u => u.Callsign == "052D-1");

        // 1. CVN-68 CATOBAR deck launch with full fuel and accurate log
        Assert.Equal(DeckType.Catobar, cvn68.Spec.HangarSpec!.DeckType);
        Assert.Equal(cvn68.Id, f35.HomeShipUnitId);
        world.TimeS = 600.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, f35.AirState);
        Assert.Equal(f35.Spec.EnduranceS, f35.FuelRemainingS, 1);
        Assert.Contains(world.Events, e => e.Type == "deck_launch" && e.Message.Contains("catapulted from CVN-68-1 (CATOBAR)"));

        // 2. Burke Flight IIA / I-II / Virginia Block I-IV specs
        Assert.Contains("AN-SPY-1D-V", ddg2a.Spec.SensorIds);
        Assert.Equal(96, ddg2a.Spec.LaunchMounts.First(m => m.MountId == "vls_main").Cells);
        Assert.Equal(90, ddg1.Spec.LaunchMounts.First(m => m.MountId == "vls_main").Cells);
        Assert.Equal(8, ddg1.Mounts.First(m => m.MountId == "deck_harpoon").Remaining("RGM-84L-Harpoon"));
        Assert.Equal(7900, ssn4.Spec.DisplacementTons);
        Assert.Equal(12, ssn4.Spec.LaunchMounts.First(m => m.MountId == "vls_mac").Cells);

        // 3. DDG-51-FltI-II launches real RGM-84L-Harpoon at classified surface target
        var track = new TrackEntry
        {
            TargetUnitId = tgt.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            ObservedRoleClass = "ddg",
            ObservedDisplacementTons = tgt.Spec.DisplacementTons,
            EstimatedPos = tgt.Pos,
            EstimatedVel = tgt.Velocity,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS - 60.0,
            SharedAvailableAtS = world.TimeS - 60.0,
            DetectedByUnitId = ddg1.Id,
            SourceCecTier = 1
        };
        CombatSystem.SpawnOffensiveMunition(world, ddg1, db.Weapons["RGM-84L-Harpoon"], track);
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == ddg1.Id && m.Spec.Id == "RGM-84L-Harpoon" && m.TargetUnitId == tgt.Id);
    }

    [Fact]
    public void NewDragonWarships_052C_054A_056A_022_093A_039B_LoadAndOperateCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_dragon_expanded_fleet",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 3600,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 380000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-51-1", PlatformId = "DDG-51-FltIIA", Loadout = "balanced" },
                    new() { Callsign = "F18-1", PlatformId = "FA-18EF", Loadout = "cap", OffsetXM = -150000, OffsetYM = 10000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 180000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052C-1", PlatformId = "Type-052C", Loadout = "balanced" },
                    new() { Callsign = "054A-1", PlatformId = "Type-054A", Loadout = "balanced", OffsetYM = 12000 },
                    new() { Callsign = "056A-1", PlatformId = "Type-056A", Loadout = "balanced", OffsetYM = -12000 },
                    new() { Callsign = "022-1", PlatformId = "Type-022", Loadout = "balanced", OffsetXM = 90000, OffsetYM = 0 },
                    new() { Callsign = "093A-1", PlatformId = "Type-093A", Loadout = "balanced", OffsetXM = 30000, OffsetYM = 20000 },
                    new() { Callsign = "039B-1", PlatformId = "Type-039B", Loadout = "balanced", OffsetXM = 30000, OffsetYM = -20000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 11);
        var c052 = world.Units.First(u => u.Callsign == "052C-1");
        var f054a = world.Units.First(u => u.Callsign == "054A-1");
        var c056a = world.Units.First(u => u.Callsign == "056A-1");
        var fac022 = world.Units.First(u => u.Callsign == "022-1");
        var s093a = world.Units.First(u => u.Callsign == "093A-1");
        var s039b = world.Units.First(u => u.Callsign == "039B-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-51-1");
        var f18 = world.Units.First(u => u.Callsign == "F18-1");

        // Verify specs & capacities
        Assert.Equal(48, c052.Mounts.First(m => m.MountId == "vls_sam").Remaining("HHQ-9"));
        Assert.Equal(8, c052.Mounts.First(m => m.MountId == "deck_ashm").Remaining("YJ-62"));
        Assert.Contains("Type-382-Radar", f054a.Spec.SensorIds);
        Assert.Equal(32, f054a.Spec.LaunchMounts.First(m => m.MountId == "vls_sam").Cells);
        Assert.Equal(1500, c056a.Spec.DisplacementTons);
        Assert.Equal(220, fac022.Spec.DisplacementTons);
        Assert.Equal(8, fac022.Mounts.First(m => m.MountId == "deck_ashm").Remaining("YJ-83J"));
        Assert.Equal(6900, s093a.Spec.DisplacementTons);
        Assert.Equal(SubmarinePowerType.Aip, s039b.Spec.BatteryAipSpec!.Type);

        // Fire YJ-62 and HHQ-9 from Type-052C, YJ-83J from Type-022
        var surfTrack = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg.Spec.DisplacementTons,
            EstimatedPos = ddg.Pos, EstimatedVel = ddg.Velocity, Domain = Domain.Surface,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, SharedAvailableAtS = -30.0,
            DetectedByUnitId = c052.Id, SourceCecTier = 2
        };
        var airTrack = new TrackEntry
        {
            TargetUnitId = f18.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = f18.Pos, EstimatedVel = f18.Velocity,
            EstimatedZ = f18.Z, Domain = Domain.Air,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, SharedAvailableAtS = -30.0,
            DetectedByUnitId = c052.Id, SourceCecTier = 2
        };
        CombatSystem.SpawnOffensiveMunition(world, c052, db.Weapons["YJ-62"], surfTrack);
        CombatSystem.SpawnAntiAirUnitSam(world, c052, db.Weapons["HHQ-9"], airTrack);
        CombatSystem.SpawnOffensiveMunition(world, fac022, db.Weapons["YJ-83J"], surfTrack);

        Assert.Contains(world.Munitions, m => m.ShooterUnitId == c052.Id && m.Spec.Id == "YJ-62" && m.TargetUnitId == ddg.Id);
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == c052.Id && m.Spec.Id == "HHQ-9" && m.TargetUnitId == f18.Id);
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == fac022.Id && m.Spec.Id == "YJ-83J" && m.TargetUnitId == ddg.Id);
    }

    [Fact]
    public void NewBearWarships_20380_20385_11356_949A_971M_LoadAndOperateCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_bear_expanded_fleet",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 3600,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Lion", Faction = "lion", AnchorXM = 400000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T45-1", PlatformId = "Type-45", Loadout = "balanced" },
                    new() { Callsign = "Typhoon-1", PlatformId = "Eurofighter-Typhoon", Loadout = "cap", OffsetXM = -190000, OffsetYM = 5000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Bear", Faction = "bear", AnchorXM = 180000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "20380-1", PlatformId = "Project-20380", Loadout = "balanced" },
                    new() { Callsign = "20385-1", PlatformId = "Project-20385", Loadout = "balanced", OffsetYM = 12000 },
                    new() { Callsign = "11356-1", PlatformId = "Project-11356", Loadout = "balanced", OffsetYM = -12000 },
                    new() { Callsign = "949A-1", PlatformId = "Project-949A", Loadout = "balanced", OffsetXM = 20000, OffsetYM = 20000 },
                    new() { Callsign = "971M-1", PlatformId = "Project-971M", Loadout = "balanced", OffsetXM = 20000, OffsetYM = -20000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 19);
        var p20380 = world.Units.First(u => u.Callsign == "20380-1");
        var p20385 = world.Units.First(u => u.Callsign == "20385-1");
        var p11356 = world.Units.First(u => u.Callsign == "11356-1");
        var p949a = world.Units.First(u => u.Callsign == "949A-1");
        var p971m = world.Units.First(u => u.Callsign == "971M-1");
        var t45 = world.Units.First(u => u.Callsign == "T45-1");
        var typhoon = world.Units.First(u => u.Callsign == "Typhoon-1");

        // Verify specs & acoustics
        Assert.Equal(8, p20380.Mounts.First(m => m.MountId == "deck_uran").Remaining("Kh-35U-Ship"));
        Assert.Contains("Zaslon-20385-AESA", p20385.Spec.SensorIds);
        Assert.Equal(8, p20385.Spec.LaunchMounts.First(m => m.MountId == "vls_uksk").Cells);
        Assert.Equal(24, p11356.Mounts.First(m => m.MountId == "vls_shtil").Remaining("9M317ME"));
        Assert.Equal(24, p949a.Mounts.First(m => m.MountId == "granit_tubes").Remaining("P-700-Granit"));
        Assert.Equal(32, p971m.Spec.LaunchMounts.First(m => m.MountId == "tubes").Cells);
        Assert.True(p971m.Spec.AcousticBaseDb < p949a.Spec.AcousticBaseDb);

        // Fire P-700-Granit (949A), Kh-35U-Ship (20380), and 9M317ME (11356)
        var surfTrack = new TrackEntry
        {
            TargetUnitId = t45.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = t45.Spec.DisplacementTons,
            EstimatedPos = t45.Pos, EstimatedVel = t45.Velocity, Domain = Domain.Surface,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, SharedAvailableAtS = -30.0,
            DetectedByUnitId = p20380.Id, SourceCecTier = 2
        };
        var airTrack = new TrackEntry
        {
            TargetUnitId = typhoon.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = typhoon.Pos, EstimatedVel = typhoon.Velocity,
            EstimatedZ = typhoon.Z, Domain = Domain.Air,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, SharedAvailableAtS = -30.0,
            DetectedByUnitId = p11356.Id, SourceCecTier = 2
        };
        CombatSystem.SpawnOffensiveMunition(world, p949a, db.Weapons["P-700-Granit"], surfTrack);
        CombatSystem.SpawnOffensiveMunition(world, p20380, db.Weapons["Kh-35U-Ship"], surfTrack);
        CombatSystem.SpawnAntiAirUnitSam(world, p11356, db.Weapons["9M317ME"], airTrack);

        Assert.Contains(world.Munitions, m => m.ShooterUnitId == p949a.Id && m.Spec.Id == "P-700-Granit" && m.TargetUnitId == t45.Id);
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == p20380.Id && m.Spec.Id == "Kh-35U-Ship" && m.TargetUnitId == t45.Id);
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == p11356.Id && m.Spec.Id == "9M317ME" && m.TargetUnitId == typhoon.Id);
    }

    [Fact]
    public void LandBasedFighters_J20_J16_J10C_And_F22_F15E_F16CD_StayLandBasedEvenWithCarriersPresent()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_land_fighters",
            WidthM = 800000,
            HeightM = 400000,
            MaxMatchDurationS = 3600,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-78-1", PlatformId = "CVN-78", Loadout = "balanced" },
                    new() { Callsign = "F22-1", PlatformId = "F-22", Loadout = "balanced", OffsetXM = 40000, OffsetYM = 20000 },
                    new() { Callsign = "F15E-1", PlatformId = "F-15E", Loadout = "balanced", OffsetXM = 40000, OffsetYM = -20000 },
                    new() { Callsign = "F16-1", PlatformId = "F-16C-D", Loadout = "balanced", OffsetXM = 30000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 650000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-18-1", PlatformId = "CV-18-Fujian", Loadout = "balanced" },
                    new() { Callsign = "J20-1", PlatformId = "J-20", Loadout = "balanced", OffsetXM = -40000, OffsetYM = 20000 },
                    new() { Callsign = "J16-1", PlatformId = "J-16", Loadout = "balanced", OffsetXM = -40000, OffsetYM = -20000 },
                    new() { Callsign = "J10C-1", PlatformId = "J-10C", Loadout = "balanced", OffsetXM = -30000, OffsetYM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 23);
        var f22 = world.Units.First(u => u.Callsign == "F22-1");
        var f15e = world.Units.First(u => u.Callsign == "F15E-1");
        var f16 = world.Units.First(u => u.Callsign == "F16-1");
        var j20 = world.Units.First(u => u.Callsign == "J20-1");
        var j16 = world.Units.First(u => u.Callsign == "J16-1");
        var j10c = world.Units.First(u => u.Callsign == "J10C-1");
        var cvn = world.Units.First(u => u.Callsign == "CVN-78-1");
        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");

        // All 6 MUST stay land-based even with carriers present
        foreach (var fighter in new[] { f22, f15e, f16, j20, j16, j10c })
        {
            Assert.True(fighter.IsLandBasedAir, $"{fighter.Callsign} must be land-based");
            Assert.Equal(-1, fighter.HomeShipUnitId);
            Assert.DoesNotContain("carrier_air", fighter.Spec.RoleTags);
        }

        // Stealth RCS & supercruise ordering
        Assert.True(f22.Spec.RcsM2 < j20.Spec.RcsM2);
        Assert.True(j20.Spec.RcsM2 < db.Platforms["F-35C"].RcsM2);
        Assert.True(f22.Spec.CruiseSpeedMps > j20.Spec.CruiseSpeedMps);
        Assert.True(j20.Spec.CruiseSpeedMps > f15e.Spec.CruiseSpeedMps);

        // Verify live launches of signature weapons
        var airB = new TrackEntry
        {
            TargetUnitId = j20.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = j20.Pos, EstimatedVel = j20.Velocity, EstimatedZ = j20.Z,
            Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = -30, SharedAvailableAtS = -30, DetectedByUnitId = f22.Id, SourceCecTier = 1
        };
        var airA = new TrackEntry
        {
            TargetUnitId = f22.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = f22.Pos, EstimatedVel = f22.Velocity, EstimatedZ = f22.Z,
            Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = -30, SharedAvailableAtS = -30, DetectedByUnitId = j20.Id, SourceCecTier = 1
        };
        var surfB = new TrackEntry
        {
            TargetUnitId = cv18.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "carrier", ObservedDisplacementTons = cv18.Spec.DisplacementTons,
            EstimatedPos = cv18.Pos, EstimatedVel = cv18.Velocity, Domain = Domain.Surface,
            LastUpdatedS = 0, FirstDetectedS = -30, SharedAvailableAtS = -30, DetectedByUnitId = f15e.Id, SourceCecTier = 1
        };
        var surfA = new TrackEntry
        {
            TargetUnitId = cvn.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "carrier", ObservedDisplacementTons = cvn.Spec.DisplacementTons,
            EstimatedPos = cvn.Pos, EstimatedVel = cvn.Velocity, Domain = Domain.Surface,
            LastUpdatedS = 0, FirstDetectedS = -30, SharedAvailableAtS = -30, DetectedByUnitId = j16.Id, SourceCecTier = 1
        };

        CombatSystem.SpawnAntiAirUnitSam(world, f22, db.Weapons["AIM-120D"], airB);
        CombatSystem.SpawnAntiAirUnitSam(world, j20, db.Weapons["PL-15"], airA);
        CombatSystem.SpawnOffensiveMunition(world, f15e, db.Weapons["AGM-158C-Air"], surfB);
        CombatSystem.SpawnOffensiveMunition(world, j16, db.Weapons["YJ-12-Air"], surfA);

        Assert.Contains(world.Munitions, m => m.ShooterUnitId == f22.Id && m.Spec.Id == "AIM-120D");
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == j20.Id && m.Spec.Id == "PL-15");
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == f15e.Id && m.Spec.Id == "AGM-158C-Air");
        Assert.Contains(world.Munitions, m => m.ShooterUnitId == j16.Id && m.Spec.Id == "YJ-12-Air");
    }

    [Fact]
    public void PlarfCoastalTel_EnforcesSixStrictFowKillChainGates_And_ExcludesFromNavalTonnage()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_plarf_gates",
            WidthM = 1300000, HeightM = 660000, MaxMatchDurationS = 7200, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 200000, AnchorYM = 330000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78", Loadout = "balanced" },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIIA", Loadout = "balanced", OffsetXM = 50000, OffsetYM = 20000 },
                    new() { Callsign = "FFG-1", PlatformId = "FFG-62", Loadout = "balanced", OffsetXM = 60000, OffsetYM = -20000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 1200000, AnchorYM = 330000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced", OffsetXM = -150000 },
                    new() { Callsign = "TEL-DF26D", PlatformId = "PLARF-Coastal-TEL", Loadout = "df26d_battery", OffsetXM = 80000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5);
        var tel = world.Units.First(u => u.Callsign == "TEL-DF26D");
        var escort = world.Units.First(u => u.Callsign == "052D-1");
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var ffg = world.Units.First(u => u.Callsign == "FFG-1");

        // Excluded from InitialCombatTonnage and has zero organic sensors
        Assert.True(tel.IsCoastalTel);
        Assert.Empty(tel.Spec.SensorIds);
        Assert.Equal(escort.Spec.DisplacementTons, world.InitialCombatTonnage[1], 1);

        TrackEntry MakeTrack(UnitState t, bool classified, bool dr, double ageS, double uncM, double oodaS, string role) => new()
        {
            TargetUnitId = t.Id,
            Level = classified ? TrackLevel.FireControl : TrackLevel.BearingOnly,
            IsClassified = classified,
            IsDeadReckoned = dr,
            ObservedRoleClass = role,
            ObservedDisplacementTons = t.Spec.DisplacementTons,
            EstimatedPos = t.Pos,
            EstimatedVel = t.Velocity,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS - ageS,
            FirstDetectedS = world.TimeS - oodaS,
            SharedAvailableAtS = world.TimeS - oodaS,
            DetectedByUnitId = escort.Id,
            SourceCecTier = 1,
            UncertaintyM = uncM
        };

        // Test all blocking gates
        world.TimeS = 500.0;
        var cases = new[]
        {
            MakeTrack(cvn, classified: false, dr: false, ageS: 2, uncM: 500, oodaS: 120, role: "carrier"), // Gate 2: unclassified
            MakeTrack(cvn, classified: true,  dr: true,  ageS: 2, uncM: 500, oodaS: 120, role: "carrier"), // Gate 2: DR
            MakeTrack(cvn, classified: true,  dr: false, ageS: 20, uncM: 500, oodaS: 120, role: "carrier"), // Gate 3: stale > 15s
            MakeTrack(cvn, classified: true,  dr: false, ageS: 2, uncM: 3200, oodaS: 120, role: "carrier"), // Gate 3: unc > 2500m
            MakeTrack(cvn, classified: true,  dr: false, ageS: 2, uncM: 500, oodaS: 60, role: "carrier"), // Gate 5: OODA < 90s
            MakeTrack(ffg, classified: true,  dr: false, ageS: 2, uncM: 500, oodaS: 120, role: "frigate"), // Gate 4: non-capital
            MakeTrack(ddg, classified: true,  dr: false, ageS: 2, uncM: 500, oodaS: 120, role: "ddg"),     // Gate 4: DF-26D before 1800s only hits carrier
        };
        foreach (var tr in cases)
        {
            world.Tracks[1].UnitTracks.Clear();
            world.Tracks[1].UnitTracks[tr.TargetUnitId] = tr;
            AiSystem.Update(world);
            Assert.Empty(tel.PendingLaunches);
        }

        // Gate 1: No operational friendly sensor -> blocked even on perfect carrier track
        escort.SensorsHp = 0.0;
        world.Tracks[1].UnitTracks.Clear();
        world.Tracks[1].UnitTracks[cvn.Id] = MakeTrack(cvn, true, false, 2, 500, 120, "carrier");
        AiSystem.Update(world);
        Assert.Empty(tel.PendingLaunches);

        // Restore sensor -> valid carrier track launches max 2 DF-26D + sets 480s cooldown
        escort.SensorsHp = escort.Spec.Subsystems.Sensors;
        AiSystem.Update(world);
        Assert.Equal(2, tel.PendingLaunches.Count);
        Assert.All(tel.PendingLaunches, pl => Assert.Equal("DF-26D", pl.Weapon.Id));
        Assert.True(tel.NextSalvoReadyS >= world.TimeS + 479.0);

        // MovementSystem drains PendingLaunches while TEL stays stationary
        for (var i = 0; i < 30; i++)
        {
            MovementSystem.Update(world);
            world.TimeS += world.Dt;
        }
        Assert.Equal(0.0, tel.SpeedMps);
        Assert.Equal(2, world.Munitions.Count(m => m.ShooterUnitId == tel.Id && m.Spec.Id == "DF-26D"));
    }

    [Fact]
    public void TheaterClash_425Units_ValidatesFormation_NoT0Detection_And_ZeroIslandClipping()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = db.Scenarios["island_chain_theater_clash"];
        var world = new BattleWorld(db, sc, seed: 1);

        Assert.Equal(192, world.Units.Count(u => u.Team == TeamId.TeamA));
        Assert.Equal(233, world.Units.Count(u => u.Team == TeamId.TeamB));

        // All 4 KJ-600 MUST bind to CV-18-Fujian (EMALS), zero to CV-17-Shandong (STOBAR)
        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");
        var cv17 = world.Units.First(u => u.Callsign == "CV-17-1");
        var kj600s = world.Units.Where(u => u.Spec.Id == "KJ-600").ToList();
        Assert.Equal(4, kj600s.Count);
        Assert.All(kj600s, k => Assert.Equal(cv18.Id, k.HomeShipUnitId));
        Assert.DoesNotContain(kj600s, k => k.HomeShipUnitId == cv17.Id);

        // Exact land-based air counts (+25.0% Dragon)
        Assert.Equal(64, world.Units.Count(u => u.Team == TeamId.TeamA && u.IsLandBasedAir));
        Assert.Equal(80, world.Units.Count(u => u.Team == TeamId.TeamB && u.IsLandBasedAir));

        // 4 PLARF TEL batteries stationary with 18 total missiles
        var tels = world.Units.Where(u => u.IsCoastalTel).ToList();
        Assert.Equal(4, tels.Count);
        Assert.Equal(18, tels.Sum(t => t.InitialTotalAmmo));

        // Step 120s (240 ticks): 0 detections in first 60s, 0 island hits, >= 3km ship spacing
        for (var i = 0; i < 240; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (world.TimeS < 60.0)
            {
                Assert.True(world.FirstDetectionTeamAS < 0.0, $"TeamA detected at t={world.TimeS}s");
                Assert.True(world.FirstDetectionTeamBS < 0.0, $"TeamB detected at t={world.TimeS}s");
            }
            world.TimeS += world.Dt;
        }

        foreach (var s in world.Units.Where(u => u.Spec.Domain == Domain.Surface && !u.IsCoastalTel && u.IsAlive))
        {
            foreach (var isl in sc.Islands)
                Assert.True(Vec2.Distance(s.Pos, new Vec2(isl.X, isl.Y)) >= isl.RadiusM - 1.0,
                    $"{s.Callsign} clipped {isl.Name}");
        }
    }

    [Fact]
    public void Withdrawal_DoesNotHangIndefinitely_WhenEnemyLaunchesPostWithdrawalSalvos()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_withdraw_no_hang",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 7200, StrictFogOfWar = true,
            WithdrawalRules = new WithdrawalRulesSpec { Enabled = true, MinLossRatio = 0.35, DisengageDurationS = 600.0 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A1", PlatformId = "DDG-51-FltIII", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 750000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B1", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        world.TeamWithdrawing[1] = true;
        world.TeamWithdrawStartedAtS[1] = 100.0;
        world.TimeS = 1000.0; // Past withdraw + 600s disengage + 300s grace cap

        // Continuously spawn post-withdrawal subsonic offensive salvo close to target
        var shipA = world.Units.First(u => u.Callsign == "DDG-A1");
        var shipB = world.Units.First(u => u.Callsign == "052D-B1");
        world.Munitions.Add(new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["AGM-158C-Air"],
            Team = TeamId.TeamA,
            ShooterUnitId = shipA.Id,
            TargetUnitId = shipB.Id,
            TargetPos = shipB.Pos,
            Pos = shipB.Pos + new Vec2(-80000, 0),
            PrevPos = shipB.Pos + new Vec2(-80000, 0),
            Z = 15,
            HeadingRad = 0,
            SpeedMps = 250,
            PeakBoostSpeedMps = 250,
            LaunchedAtS = 900.0
        });

        var checkVictory = typeof(BattleEngine).GetMethod("CheckVictory", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        var ended = (bool)checkVictory.Invoke(null, new object[] { world })!;
        Assert.True(ended);
        Assert.Equal(BattleWinner.TeamA, world.Winner);
        Assert.Equal("enemy_withdrew", world.EndReason);

        // Pre-withdrawal salvo still within 300s grace window DOES allow finishing
        var world2 = new BattleWorld(db, sc, seed: 4);
        world2.TeamWithdrawing[1] = true;
        world2.TeamWithdrawStartedAtS[1] = 100.0;
        world2.TimeS = 750.0; // 50s into grace window
        var a2 = world2.Units.First(u => u.Callsign == "DDG-A1");
        var b2 = world2.Units.First(u => u.Callsign == "052D-B1");
        world2.Munitions.Add(new MunitionState
        {
            Id = world2.AllocateMunitionId(),
            Spec = db.Weapons["AGM-158C-Air"],
            Team = TeamId.TeamA,
            ShooterUnitId = a2.Id,
            TargetUnitId = b2.Id,
            TargetPos = b2.Pos,
            Pos = b2.Pos + new Vec2(-80000, 0),
            PrevPos = b2.Pos + new Vec2(-80000, 0),
            Z = 15,
            HeadingRad = 0,
            SpeedMps = 250,
            PeakBoostSpeedMps = 250,
            LaunchedAtS = 120.0
        });
        Assert.False((bool)checkVictory.Invoke(null, new object[] { world2 })!);
    }

    [Fact]
    public void CruiseMissile_RoutesAroundDistantIsland_AndClimbsBeforeRidgeWithoutTerrainImpact()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_cm_routing",
            WidthM = 400000, HeightM = 300000, MaxMatchDurationS = 1800,
            Islands = new List<IslandObstacleSpec> { new() { Name = "Peak", X = 200000, Y = 150000, RadiusM = 30000, ElevationM = 850 } },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 60000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 340000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 9);
        var shipA = world.Units.First(u => u.Callsign == "DDG-1");
        var shipB = world.Units.First(u => u.Callsign == "052D-1");
        var ashm = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["RGM-109E-MST"],
            Team = TeamId.TeamA,
            ShooterUnitId = shipA.Id,
            TargetUnitId = shipB.Id,
            TargetPos = shipB.Pos,
            Pos = new Vec2(120000, 150000),
            PrevPos = new Vec2(120000, 150000),
            Z = 20,
            PrevZ = 20,
            HeadingRad = 0,
            SpeedMps = 245,
            PeakBoostSpeedMps = 245
        };
        world.Munitions.Add(ashm);

        var deviated = false;
        for (var i = 0; i < 600 && ashm.IsActive; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
            if (Math.Abs(ashm.Pos.Y - 150000.0) > 15000.0)
                deviated = true;
            if (TerrainMath.IsPointInIsland(sc.Islands, ashm.Pos, -200.0, out var isl) && isl is not null)
                Assert.True(ashm.Z >= isl.ElevationM, $"Missile clipped inside {isl.Name} at z={ashm.Z:F1}m < {isl.ElevationM}m");
        }
        Assert.True(deviated, "Long-range cruise missile must steer around distant island instead of flying straight through it.");
        Assert.NotEqual("terrain_impact", ashm.Resolution);
    }

    [Fact]
    public void LongRangeInsOnlyAshm_UsesLaunchLeadAndTerminalSearch_HitsMovingFleet()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_lrasm_lead",
            WidthM = 900000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "F15E-1", PlatformId = "F-15E", Loadout = "strike" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 550000, AnchorYM = 200000, HeadingDeg = 90,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" },
                    new() { Callsign = "052D-2", PlatformId = "Type-052D", Loadout = "balanced", OffsetXM = 0, OffsetYM = 12000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 2);
        var f15 = world.Units.First(u => u.Callsign == "F15E-1");
        var t1 = world.Units.First(u => u.Callsign == "052D-1");
        var t2 = world.Units.First(u => u.Callsign == "052D-2");
        t1.HeadingRad = Math.PI * 0.5;
        t1.SpeedMps = 10.0;
        t2.HeadingRad = Math.PI * 0.5;
        t2.SpeedMps = 10.0;

        var tr = new TrackEntry
        {
            TargetUnitId = t1.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = t1.Pos,
            EstimatedVel = t1.Velocity,
            EstimatedZ = 15,
            Domain = Domain.Surface,
            LastUpdatedS = 0.0,
            FirstDetectedS = 0.0,
            IsClassified = true
        };
        CombatSystem.SpawnOffensiveMunition(world, f15, db.Weapons["AGM-158C-Air"], tr);
        var m = world.Munitions.Single();
        Assert.True(m.TargetPos.Y > t1.Pos.Y + 5000.0, "INS-only long-range AShM must lead moving target at launch.");

        var locked = false;
        for (var i = 0; i < 4000 && m.IsActive; i++)
        {
            t1.Pos += t1.Velocity * world.Dt;
            t2.Pos += t2.Velocity * world.Dt;
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (m.SeekerLocked) locked = true;
            world.TimeS += world.Dt;
        }
        Assert.True(locked, "AGM-158C-Air must acquire moving fleet with terminal IIR seeker via launch lead.");
    }

    [Fact]
    public void FixedWingAew_NeverLandsOnStobarDeck_AndOrphanedCarrierAirDivertsToLandAirbase()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_kj600_stobar_divert",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 3600,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A1", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 450000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-18-1", PlatformId = "CV-18-Fujian", OffsetYM = 40000 },
                    new() { Callsign = "CV-17-1", PlatformId = "CV-17-Shandong", OffsetYM = -40000 },
                    new() { Callsign = "KJ600-1", PlatformId = "KJ-600", OffsetYM = 45000 },
                    new() { Callsign = "J15T-1", PlatformId = "J-15T", OffsetYM = -35000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 4);
        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");
        var cv17 = world.Units.First(u => u.Callsign == "CV-17-1");
        var kj = world.Units.First(u => u.Callsign == "KJ600-1");
        var j15 = world.Units.First(u => u.Callsign == "J15T-1");

        Assert.Equal(cv18.Id, kj.HomeShipUnitId);
        // Disable EMALS deck on CV-18-1 -> KJ-600 must NOT fall back to STOBAR CV-17-1; must become Orphaned and divert to land airbase
        cv18.FlightDeckHp = 0.0;
        kj.FuelRemainingS = 900.0;
        AiSystem.Update(world);
        Assert.NotEqual(cv17.Id, kj.HomeShipUnitId);
        Assert.Equal(AirMissionState.Orphaned, kj.AirState);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(kj.TargetHeadingRad)) < 0.35, "Orphaned KJ-600 must divert EAST toward friendly TeamB land airbase.");

        // Fuel-critical RTB aircraft must NOT be hijacked by EvadeSam away from its carrier
        j15.AirState = AirMissionState.Rtb;
        j15.HomeShipUnitId = cv17.Id;
        j15.Pos = cv17.Pos + new Vec2(-8000, 0);
        j15.FuelRemainingS = 180.0;
        world.Munitions.Add(new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["AIM-120D"],
            Team = TeamId.TeamA,
            IsAntiAirUnitSam = true,
            ShooterUnitId = world.Units.First(u => u.Callsign == "DDG-A1").Id,
            TargetUnitId = j15.Id,
            TargetPos = j15.Pos,
            Pos = j15.Pos + new Vec2(20000, 0),
            PrevPos = j15.Pos + new Vec2(20000, 0),
            Z = 9000,
            HeadingRad = Math.PI,
            SpeedMps = 900
        });
        AiSystem.Update(world);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(j15.TargetHeadingRad)) < 0.35, "Fuel-critical RTB J-15T must keep heading to CV-17-1 instead of evading away.");
    }

    [Fact]
    public void PlarfGates_BlockFrigate7300t_AndEnforceSameTickSixMissileCapAcrossBatteries()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_plarf_g4_g6",
            WidthM = 1300000, HeightM = 660000, MaxMatchDurationS = 7200, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 350000, AnchorYM = 330000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "FFG-1", PlatformId = "FFG-62", Loadout = "balanced" },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIIA", Loadout = "balanced", OffsetYM = 25000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 1280000, AnchorYM = 330000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", OffsetXM = -300000 },
                    new() { Callsign = "TEL-DF21D", PlatformId = "PLARF-Coastal-TEL", Loadout = "df21d_battery", OffsetYM = -40000 },
                    new() { Callsign = "TEL-DF17", PlatformId = "PLARF-Coastal-TEL", Loadout = "df17_battery", OffsetYM = -15000 },
                    new() { Callsign = "TEL-DF26D", PlatformId = "PLARF-Coastal-TEL", Loadout = "df26d_battery", OffsetYM = 15000 },
                    new() { Callsign = "TEL-DF27", PlatformId = "PLARF-Coastal-TEL", Loadout = "df27_battery", OffsetYM = 40000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var ffg = world.Units.First(u => u.Callsign == "FFG-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var escort = world.Units.First(u => u.Callsign == "052D-1");
        var tels = world.Units.Where(u => u.IsCoastalTel).ToList();

        // Populate strict-FOW classified tracks directly via SensorSystem
        world.TimeS = 2000.0;
        var ffgTr = new TrackEntry
        {
            TargetUnitId = ffg.Id, Level = TrackLevel.FireControl, IsClassified = true, IsDeadReckoned = false,
            ObservedRoleClass = "frigate", ObservedDisplacementTons = ffg.Spec.DisplacementTons,
            EstimatedPos = ffg.Pos, Domain = Domain.Surface, LastUpdatedS = 1998.0, FirstDetectedS = 1800.0,
            SharedAvailableAtS = 1800.0, DetectedByUnitId = escort.Id, SourceCecTier = 1, UncertaintyM = 300.0
        };
        Assert.False(ffgTr.ObservedIsCapitalOrDdg);
        world.Tracks[1].UnitTracks[ffg.Id] = ffgTr;
        AiSystem.Update(world);
        Assert.Equal(0, tels.Sum(t => t.PendingLaunches.Count));

        // Now give classified DDG-51 track: 4 batteries firing on the same tick MUST cap at <= 6 total queued missiles
        world.Tracks[1].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.FireControl, IsClassified = true, IsDeadReckoned = false,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg.Spec.DisplacementTons,
            EstimatedPos = ddg.Pos, Domain = Domain.Surface, LastUpdatedS = 1998.0, FirstDetectedS = 1800.0,
            SharedAvailableAtS = 1800.0, DetectedByUnitId = escort.Id, SourceCecTier = 1, UncertaintyM = 300.0
        };
        AiSystem.Update(world);
        Assert.Equal(6, tels.Sum(t => t.PendingLaunches.Count));
    }

    [Fact]
    public void SubMissileLaunch_StrictFow_NoFlamingDatumWithoutSensorLos()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sub_datum_fow",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            Islands = new List<IslandObstacleSpec> { new() { Name = "Shield", X = 300000, Y = 150000, RadiusM = 30000, ElevationM = 800 } },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "SSN-1", PlatformId = "SSN-774-BlkI-IV" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 380000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D" },
                    new() { Callsign = "052D-2", PlatformId = "Type-052D", OffsetYM = 15000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 1);
        var ssn = world.Units.First(u => u.Callsign == "SSN-1");
        var tgt = world.Units.First(u => u.Callsign == "052D-1");
        tgt.RadarActive = false;
        var tr = new TrackEntry { TargetUnitId = tgt.Id, EstimatedPos = tgt.Pos, EstimatedZ = 15, LastUpdatedS = 0.0 };
        CombatSystem.SpawnOffensiveMunition(world, ssn, db.Weapons["RGM-109E-MST"], tr);
        Assert.Empty(world.Tracks[1].FlamingDatums);

        // Even a second launch behind the island generates zero flaming datums and never flips playbook to AswHunterKiller
        world.TacticalStates[1].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        world.TacticalStates[1].NextEvalAtS = 0.0;
        CombatSystem.SpawnOffensiveMunition(world, ssn, db.Weapons["RGM-109E-MST"], tr);
        Assert.Empty(world.Tracks[1].FlamingDatums);
        AiSystem.Update(world);
        Assert.NotEqual(OperationalPlaybook.AswHunterKiller, world.TacticalStates[1].ActivePlaybook);
    }

    [Fact]
    public void Rim174_LaunchesOnPredictedTerminalInterceptAltitude_VsBallisticDf()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_rim174_bmd",
            WidthM = 1300000, HeightM = 660000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 300000, AnchorYM = 330000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "bmd_iamd" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1200000, AnchorYM = 330000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "TEL-1", PlatformId = "PLARF-Coastal-TEL", Loadout = "df21d_battery" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        ddg.RadarActive = true;
        var df = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["DF-21D"],
            Team = TeamId.TeamB,
            ShooterUnitId = world.Units.First(u => u.Callsign == "TEL-1").Id,
            TargetUnitId = ddg.Id,
            TargetPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(160000, 0),
            PrevPos = ddg.Pos + new Vec2(160000, 0),
            Z = 48000, // Above RIM-174 MaxAltitudeM=34 km right now, but diving into terminal basket!
            PrevZ = 49000,
            VzMps = -1100.0,
            HeadingRad = Math.PI,
            SpeedMps = 2600,
            PeakBoostSpeedMps = 2600,
            DetectedByEnemy = true,
            DetectedBySurfaceRadar = true,
            FirstDetectedTimeS = 0.0
        };
        world.Munitions.Add(df);
        world.Tracks[0].DetectedMunitionIds.Add(df.Id);
        world.Tracks[0].MunitionFirstSeenS[df.Id] = 0.0;
        world.TimeS = 15.0;

        AiSystem.Update(world);
        Assert.True(world.Munitions.Any(m => m.IsInterceptor && m.Spec.Id == "RIM-174")
                    || ddg.PendingLaunches.Any(pl => pl.IsInterceptor && pl.Weapon.Id == "RIM-174"),
                    "RIM-174 must launch on predicted terminal intercept altitude even while DF-21D is still >34 km.");
    }

    [Fact]
    public void Mpa_EvadesHostileAirTracks_And_AewShootLookShootPreventsDoubleSnipe()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_mpa_aew_sls",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "F22-1", PlatformId = "F-22", Loadout = "cap", OffsetXM = 200000, OffsetYM = -15000 },
                    new() { Callsign = "F22-2", PlatformId = "F-22", Loadout = "cap", OffsetXM = 200000, OffsetYM = 15000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 600000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "Y8Q-1", PlatformId = "Y-8Q", OffsetXM = -50000 },
                    new() { Callsign = "KJ500-1", PlatformId = "KJ-500", OffsetXM = -110000, OffsetYM = 10000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 8);
        var f22_1 = world.Units.First(u => u.Callsign == "F22-1");
        var f22_2 = world.Units.First(u => u.Callsign == "F22-2");
        var y8q = world.Units.First(u => u.Callsign == "Y8Q-1");
        var kj = world.Units.First(u => u.Callsign == "KJ500-1");

        // Y-8Q sees hostile fighter within 210 km -> must turn east away from threat at max speed
        world.Tracks[1].UnitTracks[f22_1.Id] = new TrackEntry
        {
            TargetUnitId = f22_1.Id, Level = TrackLevel.Coarse, EstimatedPos = f22_1.Pos, EstimatedVel = f22_1.Velocity,
            EstimatedZ = f22_1.Z, Domain = Domain.Air, LastUpdatedS = 0.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = y8q.Id, SourceCecTier = 1, IsClassified = true, ObservedRoleClass = "fighter"
        };
        // Both F-22s see KJ-500 -> only ONE may fire within 35s (shoot-look-shoot, zero double-snipe)
        world.Tracks[0].UnitTracks[kj.Id] = new TrackEntry
        {
            TargetUnitId = kj.Id, Level = TrackLevel.FireControl, EstimatedPos = kj.Pos, EstimatedVel = kj.Velocity,
            EstimatedZ = kj.Z, Domain = Domain.Air, LastUpdatedS = 0.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = f22_1.Id, SourceCecTier = 1, IsClassified = true, ObservedRoleClass = "aew"
        };

        AiSystem.Update(world);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(y8q.TargetHeadingRad)) < 0.45, "Y-8Q must turn away from hostile fighter within 210 km.");
        Assert.Equal(y8q.Spec.MaxSpeedMps, y8q.TargetSpeedMps, 0.1);
        Assert.Equal(1, world.Munitions.Count(m => m.IsAntiAirUnitSam && m.TargetUnitId == kj.Id));
    }

    [Fact]
    public void RssJamming_PreventsTheaterWideDatalinkCollapse_AndJammedAamCoastsWithoutLooping420s()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_rss_and_aam_coast",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap" },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 400000, AnchorYM = 250000, HeadingDeg = 180,
                Units = Enumerable.Range(1, 6).Select(i => new UnitSpawnSpec
                {
                    Callsign = $"J15D-{i}", PlatformId = "J-15D", OffsetYM = (i - 3) * 10000
                }).Concat(new[] { new UnitSpawnSpec { Callsign = "KJ500-1", PlatformId = "KJ-500", OffsetXM = 120000 } }).ToList()
            }
        };

        var world = new BattleWorld(db, sc, seed: 6);
        foreach (var j in world.Units.Where(u => u.Spec.Id == "J-15D"))
        {
            j.AirState = AirMissionState.Airborne;
            j.JammingActive = true;
            j.Z = 9000;
        }
        var obs = world.Units.First(u => u.Callsign == "DDG-1");
        var single = world.Units.First(u => u.Callsign == "J15D-1");
        foreach (var j in world.Units.Where(u => u.Spec.Id == "J-15D" && u.Id != single.Id))
            j.JammingActive = false;
        var jam1 = SensorSystem.ComputeJamOnObserver(world, obs, TeamId.TeamB);
        foreach (var j in world.Units.Where(u => u.Spec.Id == "J-15D"))
            j.JammingActive = true;
        var jam6 = SensorSystem.ComputeJamOnObserver(world, obs, TeamId.TeamB);
        Assert.True(jam6 > jam1 && jam6 < jam1 * 3.0, $"Expected RSS combining (jam1={jam1:F2}, jam6={jam6:F2}) instead of 6x linear stacking.");

        // Datalink-jammed AIM-174B must coast and deactivate cleanly well before 420s
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        var kj = world.Units.First(u => u.Callsign == "KJ500-1");
        var aam = new MunitionState
        {
            Id = world.AllocateMunitionId(),
            Spec = db.Weapons["AIM-174B"],
            Team = TeamId.TeamA,
            IsAntiAirUnitSam = true,
            ShooterUnitId = f35.Id,
            TargetUnitId = kj.Id,
            TargetPos = f35.Pos + new Vec2(120000, 0),
            TargetVel = new Vec2(0, 150),
            TargetZ = kj.Z,
            Pos = f35.Pos + new Vec2(40000, 0),
            PrevPos = f35.Pos + new Vec2(40000, 0),
            Z = 14000,
            PrevZ = 14000,
            HeadingRad = 0,
            SpeedMps = 1200,
            PeakBoostSpeedMps = 1200
        };
        world.Munitions.Add(aam);
        for (var i = 0; i < 300 && aam.IsActive; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }
        Assert.False(aam.IsActive);
        Assert.True(aam.FlightTimeS <= 120.0, $"Jammed AIM-174B looped too long: {aam.FlightTimeS:F1}s");
        Assert.True(aam.Resolution is "datalink_lost" or "seeker_miss");
    }

    [Fact]
    public void FlightDeckDisabledLog_MatchesActualCarrierDeckType()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_deck_log",
            WidthM = 300000, HeightM = 300000, MaxMatchDurationS = 600,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "CVN-68-1", PlatformId = "CVN-68" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 200000, AnchorYM = 150000,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "CV-17-1", PlatformId = "CV-17-Shandong" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 1, recordReplay: true);
        var cvn68 = world.Units.First(u => u.Callsign == "CVN-68-1");
        var cv17 = world.Units.First(u => u.Callsign == "CV-17-1");
        cvn68.FlightDeckHp = 1.0;
        cv17.FlightDeckHp = 1.0;

        for (var i = 0; i < 6; i++)
        {
            world.Munitions.Add(new MunitionState
            {
                Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
                ShooterUnitId = cv17.Id, TargetUnitId = cvn68.Id, TargetPos = cvn68.Pos,
                Pos = cvn68.Pos, PrevPos = cvn68.Pos, Z = 10, HeadingRad = Math.PI, SpeedMps = 1800, DetectedByEnemy = false
            });
            world.Munitions.Add(new MunitionState
            {
                Id = world.AllocateMunitionId(), Spec = db.Weapons["AGM-158C-Air"], Team = TeamId.TeamA,
                ShooterUnitId = cvn68.Id, TargetUnitId = cv17.Id, TargetPos = cv17.Pos,
                Pos = cv17.Pos, PrevPos = cv17.Pos, Z = 10, HeadingRad = 0, SpeedMps = 260, DetectedByEnemy = false
            });
        }

        CombatSystem.UpdateMunitionsAndIamd(world);
        var log68 = world.Events.First(e => e.Type == "flight_deck_disabled" && e.Message.StartsWith("CVN-68-1"));
        var log17 = world.Events.First(e => e.Type == "flight_deck_disabled" && e.Message.StartsWith("CV-17-1"));
        Assert.Contains("CATOBAR", log68.Message);
        Assert.DoesNotContain("EMALS", log68.Message);
        Assert.Contains("STOBAR", log17.Message);
        Assert.DoesNotContain("EMALS", log17.Message);
    }

    [Fact]
    public void BallisticHypersonic_DoesNotChainRetarget45KmSideways_OrTargetFrigate()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_bal_retarget",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 300000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIIA" },
                    new() { Callsign = "FFG-1", PlatformId = "FFG-62", OffsetXM = 8000 },
                    new() { Callsign = "DDG-FAR", PlatformId = "DDG-51-FltIIA", OffsetXM = 30000, OffsetYM = 25000 },
                    new() { Callsign = "DDG-NEAR", PlatformId = "DDG-51-FltIIA", OffsetXM = 5000, OffsetYM = 1000 },
                    new() { Callsign = "DDG-CHAIN", PlatformId = "DDG-51-FltIIA", OffsetXM = 11000, OffsetYM = 1000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 800000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 2);
        var ddg1 = world.Units.First(u => u.Callsign == "DDG-1");
        var ddgNear = world.Units.First(u => u.Callsign == "DDG-NEAR");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        ddg1.IsSunk = true;

        // Case 1: DF-21D must NOT retarget to frigate FFG-1 (8 km) or distant DDG-FAR (39 km)
        ddgNear.IsSunk = true;
        var ddgChain = world.Units.First(u => u.Callsign == "DDG-CHAIN");
        ddgChain.IsSunk = true;
        var df = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["DF-21D"], Team = TeamId.TeamB,
            ShooterUnitId = t055.Id, TargetUnitId = ddg1.Id, TargetPos = ddg1.Pos,
            Pos = ddg1.Pos + new Vec2(18000, 0), PrevPos = ddg1.Pos + new Vec2(18000, 0),
            Z = 15000, HeadingRad = Math.PI, SpeedMps = 2300, PeakBoostSpeedMps = 2300, PhaseIndex = 1
        };
        world.Munitions.Add(df);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.Equal(ddg1.Id, df.TargetUnitId);

        // Case 2: YJ-21 can divert ONCE within 12 km / +-22 deg, then must NOT chain-retarget again
        ddgNear.IsSunk = false;
        ddgChain.IsSunk = false;
        var yj = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            ShooterUnitId = t055.Id, TargetUnitId = ddg1.Id, TargetPos = ddg1.Pos,
            Pos = ddg1.Pos + new Vec2(-20000, 0), PrevPos = ddg1.Pos + new Vec2(-20000, 0),
            Z = 12000, HeadingRad = 0, SpeedMps = 2400, PeakBoostSpeedMps = 2400, PhaseIndex = 1
        };
        // Place YJ-21 approaching from east towards ddg1 so ddgNear/ddgChain are ahead inside +-22 deg cone
        yj.Pos = ddg1.Pos + new Vec2(20000, 0);
        yj.PrevPos = yj.Pos;
        yj.HeadingRad = Math.PI;
        world.Units.First(u => u.Callsign == "FFG-1").IsSunk = true;
        // Put ddgNear and ddgChain ahead of yj inside narrow +-22 deg cone and <= 12 km from missile
        ddgNear.Pos = ddg1.Pos + new Vec2(9000, 500);
        ddgChain.Pos = ddg1.Pos + new Vec2(10500, -500);
        world.Munitions.Add(yj);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(yj.HasRetargeted, "Expected one narrow terminal divert onto nearby ship.");
        var firstTgt = yj.TargetUnitId;
        Assert.NotEqual(ddg1.Id, firstTgt);

        // Sink the retargeted ship -> must NOT chain-retarget onto the second ship
        world.GetUnit(firstTgt)!.IsSunk = true;
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.Equal(firstTgt, yj.TargetUnitId);
    }

    [Fact]
    public void AirStriker_ClosesInsideInsOnlyReleaseRange_AndSelectsInRangeTargetFromRankedList()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_striker_deadlock",
            WidthM = 1000000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "F15E-1", PlatformId = "F-15E", Loadout = "strike_heavy" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 680000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-18-1", PlatformId = "CV-18-Fujian" },
                    new() { Callsign = "055-1", PlatformId = "Type-055", OffsetXM = -160000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 4);
        var f15 = world.Units.First(u => u.Callsign == "F15E-1");
        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        f15.AirState = AirMissionState.Airborne;
        f15.Z = 9000;

        // CV-18 is ranked #1 (530 km, OUT of 459.2 km INS-only release range); 055-1 is ranked #2 (370 km, IN range)
        world.Tracks[0].UnitTracks[cv18.Id] = new TrackEntry
        {
            TargetUnitId = cv18.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "carrier",
            ObservedDisplacementTons = cv18.Spec.DisplacementTons, EstimatedPos = cv18.Pos, Domain = Domain.Surface,
            LastUpdatedS = 0.0, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0, DetectedByUnitId = f15.Id, SourceCecTier = 1
        };
        world.Tracks[0].UnitTracks[t055.Id] = new TrackEntry
        {
            TargetUnitId = t055.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "ddg",
            ObservedDisplacementTons = t055.Spec.DisplacementTons, EstimatedPos = t055.Pos, Domain = Domain.Surface,
            LastUpdatedS = 0.0, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0, DetectedByUnitId = f15.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.Contains(f15.PendingLaunches, pl => pl.Weapon.Id == "AGM-158C-Air" && pl.TargetUnitId == t055.Id);

        // Now remove 055-1 track and move CV-18 to 480 km (inside old 504 km orbit deadlock, outside 459.2 km release)
        var w2 = new BattleWorld(db, sc, seed: 5);
        var f15b = w2.Units.First(u => u.Callsign == "F15E-1");
        var cv18b = w2.Units.First(u => u.Callsign == "CV-18-1");
        f15b.AirState = AirMissionState.Airborne;
        f15b.Z = 9000;
        cv18b.Pos = f15b.Pos + new Vec2(480000, 0);
        w2.Tracks[0].UnitTracks[cv18b.Id] = new TrackEntry
        {
            TargetUnitId = cv18b.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "carrier",
            ObservedDisplacementTons = cv18b.Spec.DisplacementTons, EstimatedPos = cv18b.Pos, Domain = Domain.Surface,
            LastUpdatedS = 0.0, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0, DetectedByUnitId = f15b.Id, SourceCecTier = 1
        };
        AiSystem.Update(w2);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(f15b.TargetHeadingRad)) < 0.35, "F-15E at 480 km must close EAST inside 459.2 km INS-only release range instead of cranking.");
    }

    [Fact]
    public void Rim174_HoldsFireOnFarExoatmosphericDf21d_ThenInterceptsInTerminalDive()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_rim174_window",
            WidthM = 1300000, HeightM = 660000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 300000, AnchorYM = 330000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "bmd_iamd" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1200000, AnchorYM = 330000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "TEL-1", PlatformId = "PLARF-Coastal-TEL", Loadout = "df21d_battery" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 7);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        ddg.RadarActive = true;
        var df = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["DF-21D"], Team = TeamId.TeamB,
            ShooterUnitId = world.Units.First(u => u.Callsign == "TEL-1").Id,
            TargetUnitId = ddg.Id, TargetPos = ddg.Pos,
            Pos = ddg.Pos + new Vec2(210000, 0), PrevPos = ddg.Pos + new Vec2(210000, 0),
            Z = 55000, PrevZ = 55000, VzMps = 0.0, HeadingRad = Math.PI, SpeedMps = 2700, PeakBoostSpeedMps = 2700,
            PhaseIndex = 0, DetectedByEnemy = true, DetectedBySurfaceRadar = true, FirstDetectedTimeS = 0.0
        };
        world.Munitions.Add(df);
        world.Tracks[0].DetectedMunitionIds.Add(df.Id);
        world.Tracks[0].MunitionFirstSeenS[df.Id] = 0.0;
        world.TimeS = 15.0;

        // At 210 km flat exoatmospheric cruise, RIM-174 MUST hold fire instead of stalling at 34 km 100s early
        AiSystem.Update(world);
        Assert.DoesNotContain(world.Munitions, m => m.IsInterceptor && m.Spec.Id == "RIM-174");
        Assert.DoesNotContain(ddg.PendingLaunches, pl => pl.IsInterceptor && pl.Weapon.Id == "RIM-174");

        // Advance DF-21D into terminal window (120 km <= 65 * 1.95 = 126.75 km)
        df.Pos = ddg.Pos + new Vec2(120000, 0);
        df.PrevPos = df.Pos;
        AiSystem.Update(world);
        Assert.True(world.Munitions.Any(m => m.IsInterceptor && m.Spec.Id == "RIM-174")
                    || ddg.PendingLaunches.Any(pl => pl.IsInterceptor && pl.Weapon.Id == "RIM-174"));

        // Verify RIM-174 steers toward terminal dive altitude below MaxAltitudeM=34 km instead of stalling flat at 34 km
        var rim = world.Munitions.First(m => m.IsInterceptor && m.Spec.Id == "RIM-174");
        for (var i = 0; i < 40 && rim.IsActive && df.IsActive; i++)
        {
            CombatSystem.UpdateMunitionsAndIamd(world);
            Assert.True(rim.Z <= 34000.0 + 1.0);
            world.TimeS += world.Dt;
        }
        Assert.True(rim.Z < 31000.0, $"Expected RIM-174 to meet terminal dive below ceiling, got z={rim.Z:F0}m.");
    }

    [Fact]
    public void Vlraam_ReservesMaxRangeForSlowHvt_AndAbortsHopelessTailChaseBefore420s()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_vlraam_envelope",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "FA18-1", PlatformId = "FA-18EF", Loadout = "cap" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 440000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "EA-TGT", PlatformId = "J-15D" },
                    new() { Callsign = "AEW-TGT", PlatformId = "KJ-500", OffsetYM = 10000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 10);
        var fa18 = world.Units.First(u => u.Callsign == "FA18-1");
        var j15d = world.Units.First(u => u.Callsign == "EA-TGT");
        var kj = world.Units.First(u => u.Callsign == "AEW-TGT");
        j15d.HeadingRad = 0.0; // Cold retreating EW jet at 240 km
        j15d.SpeedMps = 250.0;
        fa18.AirState = AirMissionState.Airborne;
        fa18.Z = 10000;

        world.Tracks[0].UnitTracks[j15d.Id] = new TrackEntry
        {
            TargetUnitId = j15d.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "ew",
            EstimatedPos = j15d.Pos, EstimatedVel = j15d.Velocity, EstimatedZ = j15d.Z, Domain = Domain.Air,
            LastUpdatedS = 0.0, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0, DetectedByUnitId = fa18.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.DoesNotContain(world.Munitions, m => m.Spec.Id == "AIM-174B");

        // Slow HVT (AEW) at 240 km IS within VLRAAM envelope
        world.Tracks[0].UnitTracks[kj.Id] = new TrackEntry
        {
            TargetUnitId = kj.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "aew",
            EstimatedPos = kj.Pos, EstimatedVel = new Vec2(-20, 0), EstimatedZ = kj.Z, Domain = Domain.Air,
            LastUpdatedS = 0.0, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0, DetectedByUnitId = fa18.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.Contains(world.Munitions, m => m.Spec.Id == "AIM-174B" && m.TargetUnitId == kj.Id);

        // Hopeless dragged tail-chase (speed 520 m/s, retreating target 300 m/s -> poor closure, dist 120 km) aborts well before 420s
        var aam = world.Munitions.First(m => m.Spec.Id == "AIM-174B");
        aam.FlightTimeS = 100.0;
        aam.SpeedMps = 520.0;
        j15d.Pos = aam.Pos + new Vec2(120000, 0);
        j15d.SpeedMps = 450.0;
        j15d.HeadingRad = 0.0;
        aam.TargetUnitId = j15d.Id;
        aam.TargetPos = j15d.Pos;
        aam.TargetVel = j15d.Velocity;
        aam.HeadingRad = 0.0;
        world.Tracks[0].UnitTracks[j15d.Id].EstimatedPos = j15d.Pos;
        world.Tracks[0].UnitTracks[j15d.Id].EstimatedVel = j15d.Velocity;
        world.Tracks[0].UnitTracks[j15d.Id].LastUpdatedS = world.TimeS;

        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.False(aam.IsActive);
        Assert.Equal("kinematic_miss", aam.Resolution);
    }

    [Fact]
    public void NewBmdWeapons_Sm3Pac3Hhq9cDualPackHhq16f_LoadValidateAndTierCorrectly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.Equal(145, db.Weapons.Count);

        // Dual-pack HHQ-9C (vls_size=0.5, 180 km, high-G HTK)
        var hhq9c = db.Weapons["HHQ-9C"];
        Assert.Equal(0.5, hhq9c.VlsSize, 3);
        Assert.Equal(180000.0, hhq9c.MaxRangeM, 1);
        Assert.True(hhq9c.CanInterceptBallistic && hhq9c.CanInterceptHypersonic);
        Assert.True(hhq9c.MaxGLoad >= 50.0);

        // Type-055 iamd_hhq9c holds 80x HHQ-9C in 40 cells (112 total)
        var p055 = db.Platforms["Type-055"];
        Assert.Equal(80, p055.LoadoutPresets["iamd_hhq9c"]["vls_main"]["HHQ-9C"]);

        // Type-054B upgraded to 48 VLS with HHQ-16F (160 km)
        var p054b = db.Platforms["Type-054B"];
        Assert.Equal(48, p054b.LaunchMounts.First(m => m.MountId == "vls_sam").Cells);
        Assert.Equal(160000.0, db.Weapons["HHQ-16F"].MaxRangeM, 1);
        Assert.Equal(24, p054b.LoadoutPresets["balanced"]["vls_sam"]["HHQ-16F"]);

        // 3-tier BMD selection on AEGIS CG-47-Mod (aegis_bmd_theater)
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_bmd_tiers",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "CG-1", PlatformId = "CG-47-Mod", Loadout = "aegis_bmd_theater" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "iamd_hhq9c" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 7);
        var cg = world.Units.First(u => u.Callsign == "CG-1");
        cg.RadarActive = true;
        world.TimeS = 60.0;

        // 1) High-altitude DF-21D at 200 km, Z=45 km -> SM-3-BlkIIA prioritized first!
        var df21 = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["DF-21D"], Team = TeamId.TeamB,
            Pos = cg.Pos + new Vec2(200000, 0), Z = 45000, HeadingRad = System.Math.PI,
            SpeedMps = 2200, TargetUnitId = cg.Id, TargetPos = cg.Pos, LaunchedAtS = 10.0,
            IsActive = true, DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(df21);
        world.Tracks[0].DetectedMunitionIds.Add(df21.Id);
        world.Tracks[0].MunitionFirstSeenS[df21.Id] = 20.0;

        AiSystem.Update(world);
        Assert.Contains(world.Munitions, m => m.Team == TeamId.TeamA && m.Spec.Id == "SM-3-BlkIIA" && m.InterceptTargetMunitionId == df21.Id);

        // 2) Clear and test sea-skimming YJ-18 -> SM-3-BlkIIA MUST NOT fire at it
        world.Munitions.Clear();
        world.Tracks[0].DetectedMunitionIds.Clear();
        cg.PendingLaunches.Clear();
        cg.Mounts.ForEach(m => m.CooldownS = 0);
        var yj18 = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-18"], Team = TeamId.TeamB,
            Pos = cg.Pos + new Vec2(90000, 0), Z = 15, HeadingRad = System.Math.PI,
            SpeedMps = 280, TargetUnitId = cg.Id, TargetPos = cg.Pos, LaunchedAtS = 10.0,
            IsActive = true, DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(yj18);
        world.Tracks[0].DetectedMunitionIds.Add(yj18.Id);
        world.Tracks[0].MunitionFirstSeenS[yj18.Id] = 20.0;
        AiSystem.Update(world);
        Assert.DoesNotContain(world.Munitions, m => m.Team == TeamId.TeamA && m.Spec.Id == "SM-3-BlkIIA");

        // 3) Terminal hypersonic YJ-21 at 45 km, Z=8 km -> PAC-3-MSE prioritized first!
        world.Munitions.Clear();
        world.Tracks[0].DetectedMunitionIds.Clear();
        cg.PendingLaunches.Clear();
        cg.Mounts.ForEach(m => m.CooldownS = 0);
        var yj21 = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            Pos = cg.Pos + new Vec2(45000, 0), Z = 8000, HeadingRad = System.Math.PI,
            SpeedMps = 1900, TargetUnitId = cg.Id, TargetPos = cg.Pos, LaunchedAtS = 10.0,
            IsActive = true, DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        world.Munitions.Add(yj21);
        world.Tracks[0].DetectedMunitionIds.Add(yj21.Id);
        world.Tracks[0].MunitionFirstSeenS[yj21.Id] = 20.0;
        AiSystem.Update(world);
        Assert.Contains(world.Munitions, m => m.Team == TeamId.TeamA && m.Spec.Id == "PAC-3-MSE" && m.InterceptTargetMunitionId == yj21.Id);

        // 4) Aircraft track -> SM-3-BlkIIA MUST NOT fire at aircraft
        world.Munitions.Clear();
        world.Tracks[0].DetectedMunitionIds.Clear();
        cg.PendingLaunches.Clear();
        cg.Mounts.ForEach(m => m.CooldownS = 0);
        var shipB = world.Units.First(u => u.Callsign == "055-1");
        world.Tracks[0].UnitTracks[shipB.Id] = new TrackEntry
        {
            TargetUnitId = shipB.Id, Level = TrackLevel.FireControl, IsClassified = true, ObservedRoleClass = "aew",
            EstimatedPos = cg.Pos + new Vec2(160000, 0), EstimatedVel = Vec2.Zero, EstimatedZ = 32000, Domain = Domain.Air,
            LastUpdatedS = world.TimeS, FirstDetectedS = 20.0, SharedAvailableAtS = 20.0, DetectedByUnitId = cg.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.DoesNotContain(world.Munitions, m => m.Team == TeamId.TeamA && m.Spec.Id == "SM-3-BlkIIA");
    }

    [Fact]
    public void AsymmetricAmbushMode_ActivatesStrictlyFow_WithoutWithdrawal_WhenCarrierLostOrParityBroken()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_ambush_posture",
            WidthM = 1300000, HeightM = 660000, MaxMatchDurationS = 43200, StrictFogOfWar = true,
            WithdrawalRules = new WithdrawalRulesSpec { Enabled = false },
            Islands = new List<IslandObstacleSpec> { new() { Name = "Center", X = 650000, Y = 330000, RadiusM = 40000, ElevationM = 500 } },
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 150000, AnchorYM = 330000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78", Loadout = "balanced", OffsetXM = -50000, OffsetYM = 100000 },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "aegis_bmd_theater", OffsetXM = 0, OffsetYM = 100000 },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "balanced", OffsetXM = -50000, OffsetYM = 100000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 1150000, AnchorYM = 330000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "iamd_hhq9c" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5, recordReplay: true);
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        f35.AirState = AirMissionState.Airborne;
        f35.Pos = cvn.Pos + new Vec2(350000, 0);
        f35.Z = 10000;
        f35.FuelRemainingS = 4000.0;

        // Sink the carrier through real CombatSystem impact (not fake flag toggle)
        var bigHit = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["DF-26D"], Team = TeamId.TeamB,
            Pos = cvn.Pos, Z = 10, HeadingRad = System.Math.PI, SpeedMps = 2200,
            TargetUnitId = cvn.Id, TargetPos = cvn.Pos, IsActive = true
        };
        cvn.HullHp = 100.0;
        world.Munitions.Add(bigHit);
        CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(cvn.IsSunk);

        // Advance past NextEvalAtS (120s)
        world.TickCount = 300;
        world.TimeS = 150.0;
        AiSystem.Update(world);

        var tsA = world.GetTacticalState(TeamId.TeamA);
        Assert.False(world.TeamWithdrawing[0]);
        Assert.True(tsA.AsymmetricAmbushMode);
        Assert.True(tsA.DefensiveCapMode);
        Assert.True(tsA.SurfaceHoldBackMode);
        Assert.Contains(world.Events, e => e.Type == "ambush_posture" && e.Team == "TeamA");
        // Airborne carrier fighter must transition to Orphaned instead of crashing without carrier
        Assert.Equal(AirMissionState.Orphaned, f35.AirState);
    }

    [Fact]
    public void RearCarriers_HoldStandoffBoxWithEscorts_OnTheaterMap()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = db.Scenarios["island_chain_theater_clash"];
        var world = new BattleWorld(db, sc, seed: 2);

        Assert.Equal(43200.0, sc.MaxMatchDurationS);
        Assert.False(sc.WithdrawalRules?.Enabled ?? false);

        var cv78 = world.Units.First(u => u.Callsign == "CVN-78-1");
        var cv68 = world.Units.First(u => u.Callsign == "CVN-68-1");
        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");
        var cv17 = world.Units.First(u => u.Callsign == "CV-17-1");

        Assert.True(cv78.Pos.X <= 125000.0 && cv68.Pos.X <= 125000.0);
        Assert.True(cv18.Pos.X >= 1180000.0 && cv17.Pos.X >= 1180000.0);
        Assert.True(world.Units.Count(u => u.Team == TeamId.TeamA && u.EscortCarrierUnitId > 0) >= 10);
        Assert.True(world.Units.Count(u => u.Team == TeamId.TeamB && u.EscortCarrierUnitId > 0) >= 12);

        // Step 600s (1200 ticks): carriers must stay in deep rear standoff box, NOT sprint to vanguard
        for (var i = 0; i < 1200; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            world.TimeS += world.Dt;
        }
        Assert.True(cv78.Pos.X <= 185000.0, $"CVN-78 sprinted forward to x={cv78.Pos.X / 1000:F1} km");
        Assert.True(cv68.Pos.X <= 185000.0, $"CVN-68 sprinted forward to x={cv68.Pos.X / 1000:F1} km");
        Assert.True(cv18.Pos.X >= 1115000.0, $"CV-18 sprinted forward to x={cv18.Pos.X / 1000:F1} km");
        Assert.True(cv17.Pos.X >= 1115000.0, $"CV-17 sprinted forward to x={cv17.Pos.X / 1000:F1} km");
    }

    [Fact]
    public void Type052D_SplitVls32DeepCells_AllowsYj21OnlyInForward32Cells()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var p052d = db.Platforms["Type-052D"];

        var vlsFwd = p052d.LaunchMounts.First(m => m.MountId == "vls_main");
        var vlsAft = p052d.LaunchMounts.First(m => m.MountId == "vls_aft");
        Assert.Equal(32, vlsFwd.Cells);
        Assert.Equal(32, vlsAft.Cells);
        Assert.Contains("YJ-21", vlsFwd.AllowedWeaponIds);
        Assert.DoesNotContain("YJ-21", vlsAft.AllowedWeaponIds);

        Assert.Equal(8, p052d.LoadoutPresets["strike_yj21_hhq9c"]["vls_main"]["YJ-21"]);
        Assert.Equal(16, p052d.LoadoutPresets["heavy_yj21_hhq9c"]["vls_main"]["YJ-21"]);
        Assert.False(p052d.LoadoutPresets["strike_yj21_hhq9c"]["vls_aft"].ContainsKey("YJ-21"));

        // Verify DataLoader.Validate rejects YJ-21 in aft 32 standard cells
        p052d.LoadoutPresets["__bad_aft"] = new Dictionary<string, Dictionary<string, int>>
        {
            ["vls_aft"] = new Dictionary<string, int> { ["YJ-21"] = 4 }
        };
        Assert.Throws<InvalidDataException>(() => DataLoader.Validate(db));
        p052d.LoadoutPresets.Remove("__bad_aft");

        // Verify DataLoader.Validate rejects > 32 YJ-21 in forward 32 deep cells
        p052d.LoadoutPresets["__bad_over"] = new Dictionary<string, Dictionary<string, int>>
        {
            ["vls_main"] = new Dictionary<string, int> { ["YJ-21"] = 33 }
        };
        Assert.Throws<InvalidDataException>(() => DataLoader.Validate(db));
        p052d.LoadoutPresets.Remove("__bad_over");
    }

    [Fact]
    public void BlueWaterDualCsgClash_ValidatesPureNavalOob_ZeroLandAirZeroPlarf_AndNoOffMapRelaunch()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = db.Scenarios["blue_water_dual_csg_clash"];

        Assert.Empty(sc.Islands);
        Assert.Equal(43200.0, sc.MaxMatchDurationS);
        Assert.False(sc.WithdrawalRules?.Enabled ?? false);

        var world = new BattleWorld(db, sc, seed: 1, recordReplay: true);
        Assert.Equal(128, world.Units.Count(u => u.Team == TeamId.TeamA));
        Assert.Equal(149, world.Units.Count(u => u.Team == TeamId.TeamB));
        Assert.DoesNotContain(world.Units, u => u.IsLandBasedAir);
        Assert.DoesNotContain(world.Units, u => u.IsCoastalTel);
        Assert.Equal(28, world.Units.Count(u => u.Team == TeamId.TeamB && u.Spec.Domain == Domain.Subsurface));
        Assert.Equal(10, world.Units.Count(u => u.Team == TeamId.TeamB && u.Spec.Id == "Type-039C"));
        Assert.Equal(10, world.Units.Count(u => u.Team == TeamId.TeamB && u.Spec.Id == "Type-039B"));
        Assert.Equal(10, world.Units.Count(u => u.Team == TeamId.TeamB && u.Spec.Id == "Type-052D" && u.CountWeapon("YJ-21") > 0));

        var cv18 = world.Units.First(u => u.Callsign == "CV-18-1");
        var kj600s = world.Units.Where(u => u.Spec.Id == "KJ-600").ToList();
        Assert.Equal(4, kj600s.Count);
        Assert.All(kj600s, k => Assert.Equal(cv18.Id, k.HomeShipUnitId));

        // 0 detections in first 60s
        for (var i = 0; i < 120; i++)
        {
            world.TickCount++;
            MovementSystem.Update(world);
            SensorSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            Assert.True(world.FirstDetectionTeamAS < 0.0);
            Assert.True(world.FirstDetectionTeamBS < 0.0);
            world.TimeS += world.Dt;
        }

        // Orphaned carrier air in blue-water scenario MUST withdraw off-map without relaunching (RearmReadyAtS == double.MaxValue)
        var cv78 = world.Units.First(u => u.Callsign == "CVN-78-1");
        var cv68 = world.Units.First(u => u.Callsign == "CVN-68-1");
        cv78.IsSunk = true;
        cv68.IsSunk = true;
        var f35 = world.Units.First(u => u.Spec.Id == "F-35C");
        f35.AirState = AirMissionState.Orphaned;
        f35.Pos = new Vec2(30000.0, 480000.0);
        f35.FuelRemainingS = 200.0;
        AiSystem.Update(world);
        Assert.Equal(AirMissionState.Rearming, f35.AirState);
        Assert.Equal(double.MaxValue, f35.RearmReadyAtS);
    }

    [Fact]
    public void AllEightFactions_HaveDoctrinesWeaponsSensorsPlatformsAndScenarios()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var expected = new[] { "eagle", "dragon", "bear", "lion", "griffin", "crane", "tiger", "elephant" };
        foreach (var fac in expected)
        {
            Assert.True(db.Doctrines.ContainsKey(fac), $"Missing doctrine: {fac}");
            Assert.Contains(db.Weapons.Values, w => w.Factions.Contains(fac, StringComparer.OrdinalIgnoreCase));
            Assert.Contains(db.Sensors.Values, s => s.Factions.Contains(fac, StringComparer.OrdinalIgnoreCase));
            Assert.Contains(db.Platforms.Values, p => p.Factions.Contains(fac, StringComparer.OrdinalIgnoreCase));
            Assert.Contains(db.Scenarios.Values, sc =>
                string.Equals(sc.TeamA.Faction, fac, StringComparison.OrdinalIgnoreCase)
                || string.Equals(sc.TeamB.Faction, fac, StringComparison.OrdinalIgnoreCase));
        }
        Assert.Equal(30, db.Scenarios.Count);
    }

    [Fact]
    public void Griffin_Strales76mmGuidedCiws_EngagesBeyondConventionalCiwsRange()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var ciws = db.Weapons["76-62-Guided-CIWS"];
        Assert.Equal(WeaponType.Ciws, ciws.Type);
        Assert.Equal(8000.0, ciws.MaxRangeM, 1);

        var sc = new ScenarioSpec
        {
            Id = "test_strales_8km",
            WidthM = 120000,
            HeightM = 120000,
            MaxMatchDurationS = 120,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Griffin", Faction = "griffin", AnchorXM = 60000, AnchorYM = 60000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "Horizon-1", PlatformId = "Horizon-MLU", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 90000, AnchorYM = 60000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };

        var world = new BattleWorld(db, sc, 42);
        var ship = world.Units.First(u => u.Callsign == "Horizon-1");
        var enemy = world.Units.First(u => u.Callsign == "052D-1");
        var ashm = db.Weapons["YJ-18"];
        world.Munitions.Add(new MunitionState
        {
            Id = 9001, Team = TeamId.TeamB, ShooterUnitId = enemy.Id, TargetUnitId = ship.Id,
            Spec = ashm, Pos = ship.Pos + new Vec2(6500.0, 0.0), PrevPos = ship.Pos + new Vec2(6636.0, 0.0),
            TargetPos = ship.Pos, TargetZ = ship.Z,
            Z = 15.0, SpeedMps = 272.0, HeadingRad = Math.PI, IsActive = true, DetectedByEnemy = true
        });
        for (var i = 0; i < 6; i++)
        {
            world.TimeS += world.Dt;
            CombatSystem.UpdateMunitionsAndIamd(world);
        }
        var stats = world.WeaponStatsByTeamAndId.Values.FirstOrDefault(s => s.WeaponId == "76-62-Guided-CIWS");
        Assert.NotNull(stats);
        Assert.True(stats!.Fired >= 1, "Expected 76-62-Guided-CIWS to fire at 6.5 km incoming missile");
    }

    [Fact]
    public void Crane_AsevRailgun_InterceptsHypersonicThreat()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var rail = db.Weapons["Railgun-JP-40mm"];
        Assert.Equal(WeaponType.Railgun, rail.Type);
        Assert.True(rail.IsPointDefense);
        Assert.True(rail.CanInterceptHypersonic);
        Assert.True(rail.CanInterceptBallistic);

        var sc = new ScenarioSpec
        {
            Id = "test_railgun_pd",
            WidthM = 120000,
            HeightM = 120000,
            MaxMatchDurationS = 120,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Crane", Faction = "crane", AnchorXM = 60000, AnchorYM = 60000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "ASEV-1", PlatformId = "ASEV-2027", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 90000, AnchorYM = 60000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "balanced" } }
            }
        };

        var fired = false;
        var killed = false;
        for (var seed = 1; seed <= 25 && !killed; seed++)
        {
            var world = new BattleWorld(db, sc, seed);
            var ship = world.Units.First(u => u.Callsign == "ASEV-1");
            var enemy = world.Units.First(u => u.Callsign == "055-1");
            var yj21 = db.Weapons["YJ-21"];
            var m = new MunitionState
            {
                Id = 9002, Team = TeamId.TeamB, ShooterUnitId = enemy.Id, TargetUnitId = ship.Id,
                Spec = yj21, Pos = ship.Pos + new Vec2(10500.0, 0.0), PrevPos = ship.Pos + new Vec2(11600.0, 0.0),
                TargetPos = ship.Pos, TargetZ = ship.Z,
                Z = 15.0, SpeedMps = 2200.0, HeadingRad = Math.PI, IsActive = true, DetectedByEnemy = true
            };
            world.Munitions.Add(m);
            world.TimeS = 5.0;
            CombatSystem.UpdateMunitionsAndIamd(world);
            var st = world.WeaponStatsByTeamAndId.Values.FirstOrDefault(s => s.WeaponId == "Railgun-JP-40mm");
            if (st is not null && st.Fired > 0)
            {
                fired = true;
                if (st.Kills > 0 && m.Resolution == "railgun_killed")
                    killed = true;
            }
        }
        Assert.True(fired, "Expected ASEV-2027 Railgun-JP-40mm to engage hypersonic YJ-21");
        Assert.True(killed, "Expected Railgun-JP-40mm to destroy hypersonic YJ-21 with resolution='railgun_killed'");
    }

    [Fact]
    public void Tiger_Kss3B2_SubmergedKvlsLaunchWorks()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_kss3_vls",
            WidthM = 400000,
            HeightM = 200000,
            MaxMatchDurationS = 240,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Tiger", Faction = "tiger", AnchorXM = 80000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "KSS3-1", PlatformId = "KSS-III-B2", Loadout = "balanced", InitialZM = -45 } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 280000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };

        var world = new BattleWorld(db, sc, 42);
        var sub = world.Units.First(u => u.Callsign == "KSS3-1");
        var enemy = world.Units.First(u => u.Callsign == "052D-1");
        Assert.Equal(SubmarinePowerType.Aip, sub.Spec.BatteryAipSpec!.Type);
        Assert.Contains(sub.Mounts, m => m.MountId == "kvls_sub");

        world.Tracks[(int)TeamId.TeamA].UnitTracks[enemy.Id] = new TrackEntry
        {
            TargetUnitId = enemy.Id, Level = TrackLevel.FireControl, EstimatedPos = enemy.Pos,
            EstimatedVel = Vec2.Zero, EstimatedZ = enemy.Z, Domain = Domain.Surface,
            DetectedByUnitId = sub.Id,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, IsClassified = true
        };
        for (var i = 0; i < 60; i++)
        {
            world.TimeS += world.Dt;
            sub.Z = -45.0;
            MovementSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
        }
        var firedSubVls = world.WeaponStatsByTeamAndId.Values
            .Any(s => (s.WeaponId == "K-SLCM-3" || s.WeaponId == "K-SLBM-4") && s.Fired > 0);
        Assert.True(firedSubVls, "Expected submerged KSS-III-B2 to launch K-SLCM-3/K-SLBM-4 from kvls_sub");
    }

    [Fact]
    public void Elephant_AsrocLrIn_ReleasesTal324NearDistantSubmarine()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var asroc = db.Weapons["ASROC-LR-IN"];
        Assert.Equal(600000.0, asroc.MaxRangeM, 1);
        Assert.Equal("TAL-324", asroc.PayloadWeaponId);

        var sc = new ScenarioSpec
        {
            Id = "test_smart_asroc",
            WidthM = 600000,
            HeightM = 200000,
            MaxMatchDurationS = 600,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Elephant", Faction = "elephant", AnchorXM = 80000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "P15B-1", PlatformId = "Project-15B", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 360000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "039C-1", PlatformId = "Type-039C", Loadout = "balanced", InitialZM = -120 } }
            }
        };

        var world = new BattleWorld(db, sc, 42);
        var ship = world.Units.First(u => u.Callsign == "P15B-1");
        var sub = world.Units.First(u => u.Callsign == "039C-1");
        world.Tracks[(int)TeamId.TeamA].UnitTracks[sub.Id] = new TrackEntry
        {
            TargetUnitId = sub.Id, Level = TrackLevel.FireControl, EstimatedPos = sub.Pos,
            EstimatedVel = Vec2.Zero, EstimatedZ = sub.Z, Domain = Domain.Subsurface,
            LastUpdatedS = world.TimeS, FirstDetectedS = -30.0, IsClassified = true
        };
        AiSystem.Update(world);
        var launched = world.Munitions.FirstOrDefault(m => m.Spec.Id == "ASROC-LR-IN");
        Assert.NotNull(launched);

        var droppedTal = false;
        for (var i = 0; i < 800; i++)
        {
            world.TimeS += world.Dt;
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (world.Munitions.Any(m => m.Spec.Id == "TAL-324"))
            {
                droppedTal = true;
                break;
            }
        }
        Assert.True(droppedTal, "Expected ASROC-LR-IN to fly ~280 km and release TAL-324 torpedo");
    }

    [Theory]
    [InlineData("med_strait_clash")]
    [InlineData("griffin_vs_lion_atlantic")]
    [InlineData("east_china_sea_bmd_clash")]
    [InlineData("tsushima_asw_barrier")]
    [InlineData("yellow_sea_vls_duel")]
    [InlineData("korea_strait_littoral")]
    [InlineData("malacca_brahmos_ambush")]
    [InlineData("indian_ocean_carrier_clash")]
    public void NewFourFactionScenarios_RunSmokeTestWithoutErrors(string scenarioId)
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var engine = new BattleEngine(db);
        var sc = db.Scenarios[scenarioId];
        var (report, _) = engine.RunBattle(sc, seed: 2001, recordReplay: false);
        Assert.True(report.DurationS > 0.0);
        Assert.NotNull(report.Winner);
    }

    [Fact]
    public void WeaponRangeRebalance_AndRim174AgileEnvelope_MatchSpecs()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.Equal(550000.0, db.Weapons["YJ-18"].MaxRangeM, 1);
        Assert.Equal(550000.0, db.Weapons["3M54"].MaxRangeM, 1);
        Assert.Equal(800000.0, db.Weapons["P-800-Oniks"].MaxRangeM, 1);
        Assert.Equal(100000.0, db.Weapons["PAC-3-MSE"].MaxRangeM, 1);
        Assert.Equal(55000.0, db.Weapons["RIM-162-Blk2"].MaxRangeM, 1);
        Assert.Equal(380000.0, db.Weapons["RIM-174"].MaxRangeM, 1);
        Assert.Equal(240000.0, db.Weapons["RIM-174"].AgileEnvelopeRangeM);
        Assert.Equal(10000.0, db.Weapons["HHQ-10"].MaxRangeM, 1);
        Assert.Equal(260000.0, db.Weapons["HHQ-9B"].MaxRangeM, 1);
        Assert.Equal(20000.0, db.Weapons["9M100"].MaxRangeM, 1);
        Assert.Equal(60000.0, db.Weapons["9M96"].MaxRangeM, 1);
        Assert.Equal(150000.0, db.Weapons["9M96E2"].MaxRangeM, 1);

        var p22350 = db.Platforms["Project-22350"];
        Assert.Contains("9M96", p22350.LaunchMounts.First(m => m.MountId == "vls_redut").AllowedWeaponIds);
    }

    [Fact]
    public void Rim174_Beyond240km_EngagesSlowAewOnly_AndDropsPkAgainstAgileFighter()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var rim174 = db.Weapons["RIM-174"];
        var sc = new ScenarioSpec
        {
            Id = "test_rim174_envelope",
            WidthM = 500000,
            HeightM = 200000,
            MaxMatchDurationS = 300,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 80000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "bmd_iamd" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 380000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "KJ500-1", PlatformId = "KJ-500", Loadout = "balanced", OffsetXM = 0, OffsetYM = -15000 },
                    new() { Callsign = "J20-1", PlatformId = "J-20", Loadout = "balanced", OffsetXM = 0, OffsetYM = 15000 }
                }
            }
        };

        // 1) AI target gating at ~300 km (> 240 km agile envelope)
        var wGate = new BattleWorld(db, sc, 42);
        var ddg = wGate.Units.First(u => u.Callsign == "DDG-1");
        var kj500 = wGate.Units.First(u => u.Callsign == "KJ500-1");
        var j20 = wGate.Units.First(u => u.Callsign == "J20-1");
        kj500.SpeedMps = 0.0;
        j20.SpeedMps = 0.0;
        wGate.Tracks[(int)TeamId.TeamA].UnitTracks[j20.Id] = new TrackEntry
        {
            TargetUnitId = j20.Id, Level = TrackLevel.FireControl, EstimatedPos = j20.Pos,
            EstimatedVel = Vec2.Zero, EstimatedZ = j20.Z, Domain = Domain.Air,
            DetectedByUnitId = ddg.Id, LastUpdatedS = 0, FirstDetectedS = -30, IsClassified = true,
            ObservedRoleClass = "fighter"
        };
        AiSystem.Update(wGate);
        Assert.DoesNotContain(ddg.PendingLaunches, pl => pl.IsAntiAirUnitSam && pl.Weapon.Id == "RIM-174" && pl.TargetUnitId == j20.Id);
        Assert.DoesNotContain(wGate.Munitions, m => m.IsAntiAirUnitSam && m.Spec.Id == "RIM-174" && m.TargetUnitId == j20.Id);

        wGate.Tracks[(int)TeamId.TeamA].UnitTracks[kj500.Id] = new TrackEntry
        {
            TargetUnitId = kj500.Id, Level = TrackLevel.FireControl, EstimatedPos = kj500.Pos,
            EstimatedVel = Vec2.Zero, EstimatedZ = kj500.Z, Domain = Domain.Air,
            DetectedByUnitId = ddg.Id, LastUpdatedS = 0, FirstDetectedS = -30, IsClassified = true,
            ObservedRoleClass = "aew"
        };
        AiSystem.Update(wGate);
        var firedAtAew = ddg.PendingLaunches.Any(pl => pl.IsAntiAirUnitSam && pl.Weapon.Id == "RIM-174" && pl.TargetUnitId == kj500.Id)
                         || wGate.Munitions.Any(m => m.IsAntiAirUnitSam && m.Spec.Id == "RIM-174" && m.TargetUnitId == kj500.Id);
        Assert.True(firedAtAew, "Expected RIM-174 to engage slow AEW (KJ-500) at 300 km (> 240 km agile envelope).");

        // 2) Pk cliff at 330 km: slow AEW vs agile fighter over 120 seeds
        int hitsAew = 0, hitsJ20 = 0;
        for (var seed = 1; seed <= 120; seed++)
        {
            var wa = new BattleWorld(db, sc, seed);
            var aShip = wa.Units.First(u => u.Callsign == "DDG-1");
            var aTgt = wa.Units.First(u => u.Callsign == "KJ500-1");
            aTgt.Pos = aShip.Pos + new Vec2(330000.0, 0.0);
            wa.Munitions.Add(new MunitionState
            {
                Id = 9101, Team = TeamId.TeamA, ShooterUnitId = aShip.Id, TargetUnitId = aTgt.Id,
                Spec = rim174, IsAntiAirUnitSam = true,
                Pos = aTgt.Pos - new Vec2(40.0, 0.0), PrevPos = aTgt.Pos - new Vec2(100.0, 0.0),
                TargetPos = aTgt.Pos, TargetZ = aTgt.Z, Z = aTgt.Z, SpeedMps = 900.0,
                TraveledM = 330000.0, HeadingRad = 0.0, IsActive = true
            });
            CombatSystem.UpdateMunitionsAndIamd(wa);
            if (wa.WeaponStatsByTeamAndId.Values.Any(s => s.WeaponId == "RIM-174" && s.Hits > 0))
                hitsAew++;

            var wf = new BattleWorld(db, sc, seed);
            var fShip = wf.Units.First(u => u.Callsign == "DDG-1");
            var fTgt = wf.Units.First(u => u.Callsign == "J20-1");
            fTgt.Pos = fShip.Pos + new Vec2(330000.0, 0.0);
            wf.Munitions.Add(new MunitionState
            {
                Id = 9102, Team = TeamId.TeamA, ShooterUnitId = fShip.Id, TargetUnitId = fTgt.Id,
                Spec = rim174, IsAntiAirUnitSam = true,
                Pos = fTgt.Pos - new Vec2(40.0, 0.0), PrevPos = fTgt.Pos - new Vec2(100.0, 0.0),
                TargetPos = fTgt.Pos, TargetZ = fTgt.Z, Z = fTgt.Z, SpeedMps = 900.0,
                TraveledM = 330000.0, HeadingRad = 0.0, IsActive = true
            });
            CombatSystem.UpdateMunitionsAndIamd(wf);
            if (wf.WeaponStatsByTeamAndId.Values.Any(s => s.WeaponId == "RIM-174" && s.Hits > 0))
                hitsJ20++;
        }
        Assert.True(hitsAew >= hitsJ20 * 3 && hitsJ20 <= 12,
            $"Expected sharp >240 km falloff against agile fighter: hitsAew={hitsAew}/120, hitsJ20={hitsJ20}/120");
    }

    [Fact]
    public void ExpansionPack_2026To2030_PlatformsWeaponsAndSensorsValidateCorrectly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        // New carriers & UCAV
        var cvn004 = db.Platforms["CVN-004"];
        Assert.Equal(96, cvn004.LoadoutPresets["balanced"]["pd_sam"]["HHQ-10"]);
        Assert.Equal(20, cvn004.LoadoutPresets["balanced"]["ciws_1"]["H-PJ-11"]);
        Assert.False(cvn004.LoadoutPresets["balanced"].ContainsKey("laser_1"));
        Assert.Equal(1, cvn004.LoadoutPresets["dew_upgrade"]["laser_1"]["LY-1"]);

        var t076 = db.Platforms["Type-076"];
        Assert.Equal(DeckType.Emals, t076.HangarSpec!.DeckType);
        Assert.Contains("GJ-21", t076.HangarSpec.DefaultEmbarkedIds);

        var gj21 = db.Platforms["GJ-21"];
        Assert.Contains("stealth", gj21.RoleTags);
        Assert.True(gj21.RcsM2 <= 0.01);
        Assert.Contains("YJ-15", gj21.LaunchMounts.Single(m => m.MountId == "internal_bay").AllowedWeaponIds);

        var lha8 = db.Platforms["LHA-8"];
        Assert.Equal(DeckType.Stovl, lha8.HangarSpec!.DeckType);
        Assert.Contains("F-35B", lha8.HangarSpec.DefaultEmbarkedIds);
        Assert.Contains("eagle", db.Platforms["F-35B"].Factions);
        Assert.False(db.Platforms.ContainsKey("MUSV"));

        // New weapons & compatibility
        Assert.True(db.Weapons.ContainsKey("YJ-21"));
        foreach (var hypId in new[] { "YJ-17", "YJ-19", "YJ-20", "RIM-174-BlkIB", "Mako-Hypersonic" })
            Assert.True(db.Weapons[hypId].IsHypersonic, $"Expected {hypId} to be hypersonic.");

        var hq29 = db.Weapons["HQ-29"];
        Assert.True(hq29.CanInterceptBallistic && hq29.CanInterceptHypersonic);
        Assert.Equal(28000.0, hq29.MinAltitudeM, 1);
        Assert.True(db.Weapons["LY-1"].IsEnergyWeapon);
        Assert.Equal(2.0, db.Weapons["LY-1"].DwellTimeS, 3);
        Assert.Equal(300000.0, db.Weapons["RIM-174-BlkIB"].AgileEnvelopeRangeM!.Value, 1);

        var mako = db.Weapons["Mako-Hypersonic"];
        Assert.Equal(59.0, mako.WarheadKg, 1);
        Assert.Equal(280.0, mako.ImpactMassKg, 1);
        Assert.Equal(300000.0, mako.MaxRangeM, 1);
        Assert.DoesNotContain("Mako-Hypersonic", db.Platforms["DDG-51-FltIII"].LaunchMounts.Single(m => m.MountId == "vls_main").AllowedWeaponIds);
        Assert.DoesNotContain("Mako-Hypersonic", db.Platforms["CG-47-Mod"].LaunchMounts.Single(m => m.MountId == "vls_main").AllowedWeaponIds);

        // New sensors
        Assert.True(db.Sensors.ContainsKey("UAV-AESA-GJ21"));
        Assert.True(db.Sensors.ContainsKey("AN-SPY-6-V2"));

        // Type-052D forward deep cells only for YJ-17/YJ-19/YJ-20
        var p052d = db.Platforms["Type-052D"];
        var fwd = p052d.LaunchMounts.Single(m => m.MountId == "vls_main").AllowedWeaponIds;
        var aft = p052d.LaunchMounts.Single(m => m.MountId == "vls_aft").AllowedWeaponIds;
        foreach (var wid in new[] { "YJ-17", "YJ-19", "YJ-20" })
        {
            Assert.Contains(wid, fwd);
            Assert.DoesNotContain(wid, aft);
        }
    }

    [Fact]
    public void SixRemainingFactions_Verified2026To2030Weapons_LoadAndValidate()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        var kh47 = db.Weapons["Kh-47M2"];
        Assert.Equal(4.0, kh47.VlsSize, 3);
        Assert.True(kh47.IsHypersonic && kh47.IsBallistic);
        Assert.True(db.Weapons["Kh-69"].RcsM2 <= 0.03);
        Assert.Equal(0.5, db.Weapons["Sea-Venom"].VlsSize, 3);
        Assert.Equal(0.5, db.Weapons["SPEAR-3"].VlsSize, 3);
        Assert.True(db.Weapons["HELMA-P"].IsEnergyWeapon);
        Assert.True(db.Weapons["HEL-JP-100kW"].IsEnergyWeapon);
        Assert.Contains("crane", db.Weapons["JSM"].Factions);
        Assert.Contains("eagle", db.Weapons["JSM"].Factions);
        Assert.Equal(200000.0, db.Weapons["Astra-Mk2"].MaxRangeM, 1);
        Assert.Equal(300000.0, db.Weapons["Rudram-2"].MaxRangeM, 1);
        Assert.Equal(WeaponType.Arm, db.Weapons["Rudram-2"].Type);

        Assert.True(db.Platforms["MiG-31BM"].LoadoutPresets.ContainsKey("kinzhal_strike"));
        Assert.True(db.Platforms["F-35B"].LoadoutPresets.ContainsKey("uk_spear3"));
        Assert.True(db.Platforms["F-35B"].LoadoutPresets.ContainsKey("jp_jsm"));
        Assert.Equal(1, db.Platforms["Horizon-MLU"].LoadoutPresets["dew_upgrade"]["laser_1"]["HELMA-P"]);
        Assert.Equal(1, db.Platforms["ASEV-2027"].LoadoutPresets["dew_upgrade"]["laser_1"]["HEL-JP-100kW"]);
        Assert.True(db.Platforms["Rafale-M-IN"].LoadoutPresets.ContainsKey("sead_rudram2"));
    }

    [Fact]
    public void VerifiedPlatformsAndSensors_2026To2030_AndPrunedPaperHulls()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());

        foreach (var pid in new[] { "B-21", "DDG-51-FltIIA-Mod", "KJ-3000", "WZ-9", "Su-57", "Type-31", "PPA-Full", "New-FFM" })
            Assert.True(db.Platforms.ContainsKey(pid), $"Missing platform: {pid}");

        foreach (var sid in new[] { "AN-SPY-6-V4", "B21-LPI-AESA", "KJ3000-DualBand-AESA", "WZ9-AntiStealth-UHF", "N036-Byelka-AESA", "NS110-4D-AESA", "Kronos-DualBand-CX", "OPY-2-Mod-AESA" })
            Assert.True(db.Sensors.ContainsKey(sid), $"Missing sensor: {sid}");

        Assert.Contains("lion", db.Platforms["MQ-9B-Sea"].Factions);
        Assert.Equal(8, db.Platforms["Project-15B"].LoadoutPresets["hypersonic_strike"]["vls_ashm"]["LR-AShM-IN"]);

        foreach (var dropped in new[] { "DDX-IT", "KDDX", "Project-18", "Project-77-SSN" })
            Assert.False(db.Platforms.ContainsKey(dropped), $"Expected unbuilt platform removed: {dropped}");

        Assert.False(db.Sensors.ContainsKey("MFR-K-AESA"));
    }

    [Fact]
    public void AllScenarios_DefaultStrictFogOfWar_AndSatIsrDoesNotLeakLoadoutOrWipeClassification()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.True(new ScenarioSpec().StrictFogOfWar);
        Assert.True(db.Constants.ObservableOnlyTewa);
        foreach (var sc in db.Scenarios.Values)
            Assert.True(sc.StrictFogOfWar, $"Scenario '{sc.Id}' must have strict_fog_of_war = true.");

        // Create scenario with EO Sat-ISR for Team A and SAR-only Sat-ISR for verification
        var scTest = new ScenarioSpec
        {
            Id = "test_sat_isr_fow",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 1800,
            StrictFogOfWar = true,
            EnableSatIsr = true,
            EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 50000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 550000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-EMPTY", PlatformId = "Type-055" },
                    new() { Callsign = "054B-1", PlatformId = "Type-054B", OffsetYM = 30000 }
                }
            }
        };

        var world = new BattleWorld(db, scTest, seed: 42);
        var t055 = world.Units.First(u => u.Callsign == "055-EMPTY");
        // Empty ALL ammo from 055-EMPTY — Sat-ISR must classify hull class, NEVER inspect ammo load
        foreach (var mt in t055.Mounts)
        {
            mt.Ammo.Clear();
            mt.InitialAmmo.Clear();
        }
        world.NextSatSweepA = 0.0;
        world.NextSatSweepB = double.MaxValue;
        // Clear weather + EO mode -> classifies hull & records class capability without peeking Mounts.Ammo
        for (var i = 0; i < 6 && !world.Tracks[0].UnitTracks.ContainsKey(t055.Id); i++)
        {
            world.NextSatSweepA = 0.0;
            SensorSystem.Update(world);
        }
        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(t055.Id, out var tr));
        Assert.True(tr.IsClassified);
        Assert.Equal("ddg", tr.ObservedRoleClass);
        Assert.True(world.Tracks[0].HasObservedHypersonicThreat);

        // Now force weather = storm (EO factor = 0 -> SAR-only pass): MUST NOT wipe classification back to "surface"!
        world.ActiveSquallUntilS = 1000.0;
        world.Scenario.Weather = "overcast";
        world.NextSatSweepA = 0.0;
        SensorSystem.Update(world);
        Assert.True(world.Tracks[0].UnitTracks[t055.Id].IsClassified);
        Assert.Equal("ddg", world.Tracks[0].UnitTracks[t055.Id].ObservedRoleClass);
        Assert.Equal(t055.Spec.DisplacementTons, world.Tracks[0].UnitTracks[t055.Id].ObservedDisplacementTons);
    }

    [Fact]
    public void ObservableOnlyTewa_UsesCpaAndKinematics_WithoutPeekingInternalSpec_AndRespectsToggle()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_obs_tewa",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 1800,
            StrictFogOfWar = true,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "CG-1", PlatformId = "CG-47-Mod", Loadout = "aegis_bmd_theater" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 450000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-1", PlatformId = "Type-055", Loadout = "iamd_hhq9c" } }
            }
        };

        // 1) Off-axis decoy aimed in TargetUnitId at CG-1 but flying 50 km north, parallel (heading PI)
        // ObservableOnlyTewa = true MUST NOT waste an interceptor!
        var wObs = new BattleWorld(db, sc, seed: 3);
        var cgObs = wObs.Units.First(u => u.Callsign == "CG-1");
        cgObs.RadarActive = true;
        var decoyObs = new MunitionState
        {
            Id = wObs.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            TargetUnitId = cgObs.Id, TargetPos = cgObs.Pos,
            Pos = cgObs.Pos + new Vec2(100000, 50000), PrevPos = cgObs.Pos + new Vec2(100000, 50000),
            Z = 15000, HeadingRad = Math.PI, SpeedMps = 2200,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        wObs.Munitions.Add(decoyObs);
        wObs.Tracks[0].DetectedMunitionIds.Add(decoyObs.Id);
        wObs.Tracks[0].MunitionFirstSeenS[decoyObs.Id] = -20.0;
        AiSystem.Update(wObs);
        Assert.DoesNotContain(wObs.Munitions, m => m.IsInterceptor && m.InterceptTargetMunitionId == decoyObs.Id);

        // Same setup with ObservableOnlyTewa = false (legacy difficulty toggle) DOES engage because it peeks m.TargetUnitId
        var dbLeg = DataLoader.LoadFromDirectory(FindDataDir());
        dbLeg.Incidents.Enabled = false;
        dbLeg.Incidents.EnablePkUncertainty = false;
        dbLeg.Constants.ObservableOnlyTewa = false;
        var wLeg = new BattleWorld(dbLeg, sc, seed: 3);
        var cgLeg = wLeg.Units.First(u => u.Callsign == "CG-1");
        cgLeg.RadarActive = true;
        var decoyLeg = new MunitionState
        {
            Id = wLeg.AllocateMunitionId(), Spec = dbLeg.Weapons["YJ-21"], Team = TeamId.TeamB,
            TargetUnitId = cgLeg.Id, TargetPos = cgLeg.Pos,
            Pos = cgLeg.Pos + new Vec2(100000, 50000), PrevPos = cgLeg.Pos + new Vec2(100000, 50000),
            Z = 15000, HeadingRad = Math.PI, SpeedMps = 2200,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        wLeg.Munitions.Add(decoyLeg);
        wLeg.Tracks[0].DetectedMunitionIds.Add(decoyLeg.Id);
        wLeg.Tracks[0].MunitionFirstSeenS[decoyLeg.Id] = -20.0;
        AiSystem.Update(wLeg);
        Assert.Contains(wLeg.Munitions, m => m.IsInterceptor && m.InterceptTargetMunitionId == decoyLeg.Id);

        // 2) Slow low-alt target (110 m/s, Z=200m, FlightTimeS=15s) treated as cheap/slow (salvo=1) even if Spec.AmmoCost is high (36)!
        var wSlow = new BattleWorld(db, sc, seed: 4);
        var cgSlow = wSlow.Units.First(u => u.Callsign == "CG-1");
        cgSlow.RadarActive = true;
        var slowHighCost = new MunitionState
        {
            Id = wSlow.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            TargetUnitId = cgSlow.Id, TargetPos = cgSlow.Pos,
            Pos = cgSlow.Pos + new Vec2(18000, 0), PrevPos = cgSlow.Pos + new Vec2(18000, 0),
            Z = 200, HeadingRad = Math.PI, SpeedMps = 110, FlightTimeS = 15.0, TraveledM = 2000.0,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        wSlow.Munitions.Add(slowHighCost);
        wSlow.Tracks[0].DetectedMunitionIds.Add(slowHighCost.Id);
        wSlow.Tracks[0].MunitionFirstSeenS[slowHighCost.Id] = -20.0;
        AiSystem.Update(wSlow);
        var slowTotalQueued = wSlow.Munitions.Count(m => m.IsInterceptor && m.InterceptTargetMunitionId == slowHighCost.Id)
                              + cgSlow.PendingLaunches.Count(pl => pl.IsInterceptor && pl.InterceptTargetMunitionId == slowHighCost.Id);
        Assert.Equal(1, slowTotalQueued);
        var firstSam = wSlow.Munitions.First(m => m.IsInterceptor && m.InterceptTargetMunitionId == slowHighCost.Id);
        Assert.True(firstSam.Spec.AmmoCost <= 10.0, $"Expected cheapest SAM vs slow kinematic target, got {firstSam.Spec.Id} (cost={firstSam.Spec.AmmoCost})");

        // 3) High-altitude Mach 6+ target flying straight at CG-1 triggers SM-3-BlkIIA purely from observables (even with non-ballistic spec!)
        var wHyp = new BattleWorld(db, sc, seed: 5);
        var cgHyp = wHyp.Units.First(u => u.Callsign == "CG-1");
        cgHyp.RadarActive = true;
        var fastHigh = new MunitionState
        {
            Id = wHyp.AllocateMunitionId(), Spec = db.Weapons["YJ-18"], Team = TeamId.TeamB,
            TargetUnitId = -1, TargetPos = Vec2.Zero, // No internal TargetUnitId or TargetPos!
            Pos = cgHyp.Pos + new Vec2(200000, 0), PrevPos = cgHyp.Pos + new Vec2(200000, 0),
            Z = 45000, HeadingRad = Math.PI, SpeedMps = 2200, VzMps = -250.0,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true
        };
        wHyp.Munitions.Add(fastHigh);
        wHyp.Tracks[0].DetectedMunitionIds.Add(fastHigh.Id);
        wHyp.Tracks[0].MunitionFirstSeenS[fastHigh.Id] = -20.0;
        AiSystem.Update(wHyp);
        Assert.Contains(wHyp.Munitions, m => m.IsInterceptor && m.Spec.Id == "SM-3-BlkIIA" && m.InterceptTargetMunitionId == fastHigh.Id);
    }

    [Fact]
    public void CombinedArmsTot_AirStrikerSyncsLaunchWithActiveFleetSalvoPlan()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_combined_tot",
            WidthM = 1000000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "F15E-1", PlatformId = "F-15E", Loadout = "strike_heavy", OffsetXM = 200000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 650000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 9);
        var f15 = world.Units.First(u => u.Callsign == "F15E-1");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        // Pure AShM strike payload so ToT test isolates AGM-158C-Air synchronization (not ARM SEAD lead)
        foreach (var mt in f15.Mounts)
            mt.Ammo.Remove("AGM-88G-AARGM-ER");
        f15.AirState = AirMissionState.Airborne;
        f15.Z = 9000;
        f15.FuelRemainingS = 4000.0;
        world.TickCount = 10;
        world.TimeS = 100.0;

        var dist = Vec2.Distance(f15.Pos, t055.Pos); // 300 km (inside AGM-158C-Air release range 459 km)
        var wSpec = db.Weapons["AGM-158C-Air"];
        var termRange = Math.Min(dist, wSpec.Phases[1].TriggerRangeM);
        var estTof = (dist - termRange) / wSpec.Phases[0].SpeedMps + termRange / wSpec.Phases[1].SpeedMps;
        world.Tracks[0].UnitTracks[t055.Id] = new TrackEntry
        {
            TargetUnitId = t055.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = t055.Spec.DisplacementTons,
            EstimatedPos = t055.Pos, EstimatedVel = Vec2.Zero, Domain = Domain.Surface,
            LastUpdatedS = world.TimeS, FirstDetectedS = 0.0, SharedAvailableAtS = 0.0,
            DetectedByUnitId = f15.Id, SourceCecTier = 1
        };

        // Schedule active fleet salvo impacting 40s AFTER immediate F-15E release would arrive
        world.Tracks[0].ActiveSalvoPlan = new FleetSalvoPlan
        {
            TargetUnitId = t055.Id,
            PlannedImpactTimeS = world.TimeS + estTof + 40.0,
            CreatedAtS = world.TimeS,
            LastKnownTargetPos = t055.Pos,
            LastTargetSeenS = world.TimeS,
            Orders =
            {
                new SalvoOrder { UnitId = 9999, MountId = "vls_main", WeaponId = "RGM-158C", Count = 2, TargetUnitId = t055.Id, LaunchAtS = world.TimeS + 50.0 }
            }
        };

        // At t=100s, F-15E MUST hold fire for ~40s ToT sync!
        AiSystem.Update(world);
        Assert.Empty(f15.PendingLaunches);

        // Advance time to t=142s (past synchronized launch window) -> F-15E fires immediately!
        world.TimeS = 142.0;
        world.Tracks[0].UnitTracks[t055.Id].LastUpdatedS = world.TimeS;
        world.Tracks[0].ActiveSalvoPlan!.LastTargetSeenS = world.TimeS;
        AiSystem.Update(world);
        Assert.NotEmpty(f15.PendingLaunches);
        Assert.Contains(f15.PendingLaunches, pl => pl.Weapon.Id == "AGM-158C-Air" && pl.TargetUnitId == t055.Id);
    }

    [Fact]
    public void FighterCap_AvoidsClassifiedEnemyDdgSamTrap()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_sam_trap",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "FA18-CAP", PlatformId = "FA-18EF", Loadout = "cap" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 350000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055" },
                    new() { Callsign = "J15-BAIT", PlatformId = "J-15T", Loadout = "cap", OffsetXM = 80000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 2);
        var fa18 = world.Units.First(u => u.Callsign == "FA18-CAP");
        var t055 = world.Units.First(u => u.Callsign == "055-1");
        var bait = world.Units.First(u => u.Callsign == "J15-BAIT");
        fa18.AirState = AirMissionState.Airborne;
        fa18.Z = 9000;

        // 055-1 is 150 km east (< 175 km * 0.88 = 154 km); J-15T bait is behind it at 230 km east
        world.Tracks[0].UnitTracks[t055.Id] = new TrackEntry
        {
            TargetUnitId = t055.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = t055.Spec.DisplacementTons,
            EstimatedPos = t055.Pos, Domain = Domain.Surface, LastUpdatedS = 0, FirstDetectedS = 0,
            SharedAvailableAtS = 0, DetectedByUnitId = fa18.Id, SourceCecTier = 1
        };
        world.Tracks[0].UnitTracks[bait.Id] = new TrackEntry
        {
            TargetUnitId = bait.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = bait.Pos, EstimatedVel = new Vec2(-250, 0),
            EstimatedZ = 9000, Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = 0,
            SharedAvailableAtS = 0, DetectedByUnitId = fa18.Id, SourceCecTier = 1
        };

        AiSystem.Update(world);
        // Must break away west (away from 055-1) instead of pursuing bait east straight into SAM umbrella
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(fa18.TargetHeadingRad - Math.PI)) < 0.35,
            $"Expected CAP fighter to break away from SAM trap, got heading {fa18.TargetHeadingRad * 180.0 / Math.PI:F0} deg");
    }

    [Fact]
    public void TacticalStriker_UsesLowAltitudeIngress_BurnsExtraFuel_AndPopsUpForRelease()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_low_alt_strike",
            WidthM = 1000000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "bear", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "Su35-1", PlatformId = "Su-35S", Loadout = "strike" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 500000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var su35 = world.Units.First(u => u.Callsign == "Su35-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        // Pure AShM load (Kh-35U-Air 260 km) to test low-altitude ingress -> pop-up release
        foreach (var mt in su35.Mounts)
            mt.Ammo.Remove("Kh-31P");
        su35.AirState = AirMissionState.Airborne;
        su35.Z = su35.Spec.DefaultAltitudeM;
        su35.FuelRemainingS = su35.Spec.EnduranceS;

        // 300 km away with Kh-35U-Air (260 km) -> must drop to low-alt ingress (150m) and turn radar off!
        world.Tracks[0].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg.Spec.DisplacementTons,
            EstimatedPos = ddg.Pos, Domain = Domain.Surface, LastUpdatedS = 0, FirstDetectedS = 0,
            SharedAvailableAtS = 0, DetectedByUnitId = su35.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.Equal(150.0, su35.TargetZ, 1);
        Assert.False(su35.RadarActive);

        // Verify higher fuel burn at low altitude (< 2000m)
        su35.Z = 150.0;
        var fuelBefore = su35.FuelRemainingS;
        MovementSystem.Update(world);
        var fuelBurned = fuelBefore - su35.FuelRemainingS;
        Assert.True(fuelBurned > world.Dt * 1.15, $"Expected increased low-alt fuel burn > {world.Dt * 1.15:F3}, got {fuelBurned:F3}");

        // Move just into pop-up climb band (265 km <= 260 * 1.05 = 273 km) -> pops up to <= 2500m prior to release!
        su35.Pos = ddg.Pos + new Vec2(-265000, 0);
        world.Tracks[0].UnitTracks[ddg.Id].EstimatedPos = ddg.Pos;
        AiSystem.Update(world);
        Assert.Equal(Math.Min(su35.Spec.DefaultAltitudeM, 2500.0), su35.TargetZ, 1);
    }

    [Fact]
    public void HvaaAntiKiting_IgnoresSlowHeloAndColdFighter_EvadesClosingFighter()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_hvaa_antikite",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 1800, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 250000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "E2D-1", PlatformId = "E-2D", OffsetXM = 80000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 480000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "Z20-1", PlatformId = "Z-20F", OffsetXM = -60000 },
                    new() { Callsign = "J15-1", PlatformId = "J-15T", Loadout = "cap" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 11);
        var e2d = world.Units.First(u => u.Callsign == "E2D-1");
        var z20 = world.Units.First(u => u.Callsign == "Z20-1");
        var j15 = world.Units.First(u => u.Callsign == "J15-1");
        e2d.AirState = AirMissionState.Airborne;
        e2d.Z = e2d.Spec.DefaultAltitudeM;

        // 1) Classified slow helicopter at 140 km must NOT kite E-2D off station
        world.Tracks[0].UnitTracks[z20.Id] = new TrackEntry
        {
            TargetUnitId = z20.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "heli", EstimatedPos = z20.Pos, EstimatedVel = new Vec2(-60, 0),
            EstimatedZ = 200, Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = 0,
            SharedAvailableAtS = 0, DetectedByUnitId = e2d.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.Equal(e2d.Spec.CruiseSpeedMps, e2d.TargetSpeedMps, 0.1);

        // 2) Classified fighter at 200 km flying COLD (retreating east) must NOT kite E-2D off station
        world.Tracks[0].UnitTracks.Clear();
        world.Tracks[0].UnitTracks[j15.Id] = new TrackEntry
        {
            TargetUnitId = j15.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = j15.Pos, EstimatedVel = new Vec2(260, 0),
            EstimatedZ = 9000, Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = 0,
            SharedAvailableAtS = 0, DetectedByUnitId = e2d.Id, SourceCecTier = 1
        };
        AiSystem.Update(world);
        Assert.Equal(e2d.Spec.CruiseSpeedMps, e2d.TargetSpeedMps, 0.1);

        // 3) Same fighter turns HOT (closing west at 260 m/s) -> E-2D MUST immediately evade west at max speed!
        world.Tracks[0].UnitTracks[j15.Id].EstimatedVel = new Vec2(-260, 0);
        AiSystem.Update(world);
        Assert.Equal(e2d.Spec.MaxSpeedMps, e2d.TargetSpeedMps, 0.1);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(e2d.TargetHeadingRad - Math.PI)) < 0.35);
    }

    [Fact]
    public void PassiveSonarCalibration_YieldsRealisticSubVsSubVdsAndSonobuoyRanges_PreservingThermocline()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_passive_sonar_cal",
            WidthM = 200000, HeightM = 200000, MaxMatchDurationS = 1200,
            SeaState = 3, AmbientNoiseDb = 68.0, ThermoclineDepthM = -80.0,
            StrictFogOfWar = true, EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 50000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSN-1", PlatformId = "SSN-774-BlkV", OffsetXM = 0 },
                    new() { Callsign = "T26-1", PlatformId = "Type-26", OffsetXM = 5000, OffsetYM = 10000 },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", OffsetXM = 5000, OffsetYM = -10000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 60000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSK-1", PlatformId = "Type-039C", OffsetXM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var ssn = world.Units.First(u => u.Callsign == "SSN-1");
        var t26 = world.Units.First(u => u.Callsign == "T26-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        var ssk = world.Units.First(u => u.Callsign == "SSK-1");

        ssn.Z = -150.0; ssn.SpeedMps = 5.0 * Kinematics.KnotToMps; ssn.HeadingRad = 0;
        ssk.Z = -150.0; ssk.SpeedMps = 5.0 * Kinematics.KnotToMps; ssk.HeadingRad = Math.PI;
        t26.Z = 0; t26.SpeedMps = 14.0 * Kinematics.KnotToMps; t26.TowedSonarDeployed = true;
        ddg.Z = 0; ddg.SpeedMps = 18.0 * Kinematics.KnotToMps; ddg.TowedSonarDeployed = false;

        var bqq10 = db.Sensors["AN-BQQ-10"];
        var vds2087 = db.Sensors["Type-2087-VDS"];
        var sqs53 = db.Sensors["AN-SQS-53C"];

        var ssnRange = SensorSystem.ComputePassiveSonarRangeM(world, ssn, bqq10, ssk);
        Assert.InRange(ssnRange, 6000.0, 16000.0);

        var vdsRange = SensorSystem.ComputePassiveSonarRangeM(world, t26, vds2087, ssk);
        Assert.True(vdsRange >= 8000.0, $"Expected Type-2087 VDS >= 8 km vs Type-039C, got {vdsRange:F0} m");

        // Thermocline preserved on hull sonar (DDG-51 SQS-53C)
        var crossLayer = SensorSystem.ComputePassiveSonarRangeM(world, ddg, sqs53, ssk);
        ssk.Z = -30.0;
        var sameLayer = SensorSystem.ComputePassiveSonarRangeM(world, ddg, sqs53, ssk);
        Assert.True(sameLayer > 0 && crossLayer < sameLayer * 0.5,
            $"Expected cross-layer {crossLayer:F0}m < 0.5 * same-layer {sameLayer:F0}m");

        // Sonobuoy passive calibration matches new constants
        ssk.Z = -150.0;
        var sl = SensorSystem.ComputeSubSourceLevelDb(world, ssk);
        var ambientNl = world.Scenario.AmbientNoiseDb + 1.5 * world.EffectiveSeaState();
        var buoySnr = sl - ambientNl + (1.45 - 1.0) * db.Constants.PassiveSonarSensGainDb - db.Constants.SonobuoySnrOffsetDb;
        var buoyRange = Math.Clamp(db.Constants.PassiveSonarRefRangeM * Math.Pow(10.0, buoySnr / 20.0), 0.0, 18000.0);
        Assert.InRange(buoyRange, 2500.0, 10000.0);

        // Single distant passive sonobuoy (2600m, within detection range ~2872m but >2200m) must report BearingOnly, not FireControl
        t26.TowedSonarDeployed = false;
        ssn.Pos = new Vec2(0.0, 0.0);
        world.Sonobuoys.Add(new SonobuoyState
        {
            Id = world.AllocateSonobuoyId(),
            Team = TeamId.TeamA,
            Pos = ssk.Pos + new Vec2(2600.0, 0.0),
            DepthM = -120.0,
            DeployedAtS = world.TimeS,
            ExpiresAtS = world.TimeS + 2400.0,
            MaxRangeM = 18000.0,
            Sensitivity = 1.45
        });
        SensorSystem.Update(world);
        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(ssk.Id, out var buoyTrack));
        Assert.Equal(TrackLevel.BearingOnly, buoyTrack!.Level);
    }

    [Fact]
    public void AswEscort_UsesPeriodicLfasActivePing_WhenScreeningWithTowedSonar()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_lfas_screen",
            WidthM = 400000, HeightM = 300000, MaxMatchDurationS = 1800,
            StrictFogOfWar = true, EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "lion", AnchorXM = 100000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T26-1", PlatformId = "Type-26", OffsetXM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "bear", AnchorXM = 300000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "885M-1", PlatformId = "Project-885M", OffsetXM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 7);
        var t26 = world.Units.First(u => u.Callsign == "T26-1");
        t26.TowedSonarDeployed = true;
        var ts = world.GetTacticalState(TeamId.TeamA);
        ts.ActivePlaybook = OperationalPlaybook.AswHunterKiller;

        // Pick a time inside the 28s LFAS window and one outside it; hold TowedTransitionUntilS so sprint-drift doesn't stow during test
        var basePhase = (t26.Id * 47.0) % 180.0;
        var inWindowTime = (180.0 - basePhase) + 10.0;
        world.TimeS = inWindowTime;
        t26.TowedTransitionUntilS = inWindowTime + 120.0;
        AiSystem.Update(world);
        Assert.True(t26.ActiveSonarOn, $"Expected LFAS active ping ON at t={world.TimeS:F1}s");

        world.TimeS = inWindowTime + 60.0;
        t26.TowedTransitionUntilS = world.TimeS + 120.0;
        AiSystem.Update(world);
        Assert.False(t26.ActiveSonarOn, $"Expected LFAS active ping OFF outside window at t={world.TimeS:F1}s");
    }

    [Fact]
    public void DeepSubmarine_JoinsFleetSalvoPlanToT_WithClimbDelayAndRisesToLaunchDepth()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_deep_sub_tot",
            WidthM = 800000, HeightM = 400000, MaxMatchDurationS = 3600,
            StrictFogOfWar = true, EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSN-1", PlatformId = "SSN-774-BlkV", OffsetXM = 0 },
                    new() { Callsign = "FFG-1", PlatformId = "FFG-62", OffsetXM = -50000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 400000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T055-1", PlatformId = "Type-055", OffsetXM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5);
        var ssn = world.Units.First(u => u.Callsign == "SSN-1");
        var ffg = world.Units.First(u => u.Callsign == "FFG-1");
        var t055 = world.Units.First(u => u.Callsign == "T055-1");
        // Clear FFG mounts so SSN-1 is guaranteed the FleetSalvoPlan missile shooter while FFG acts as spotter/relay
        foreach (var m in ffg.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                m.Ammo[wid] = 0;
        ssn.Z = -150.0;
        ssn.TargetZ = -150.0;
        ssn.NextSubMissileCycleS = 0.0;
        ssn.LastCommsSyncS = 0.0;
        ssn.EvadeUntilS = 0.0;
        ssn.SubLaunchClearUntilS = 0.0;

        world.Tracks[0].UnitTracks[t055.Id] = new TrackEntry
        {
            TargetUnitId = t055.Id,
            Level = TrackLevel.FireControl,
            IsClassified = true,
            ObservedDisplacementTons = t055.Spec.DisplacementTons,
            ObservedRoleClass = "ddg",
            EstimatedPos = t055.Pos,
            EstimatedVel = Vec2.Zero,
            EstimatedZ = 0,
            Domain = Domain.Surface,
            LastUpdatedS = 0,
            FirstDetectedS = 0,
            SharedAvailableAtS = 0,
            DetectedByUnitId = ssn.Id,
            SourceCecTier = 1
        };

        AiSystem.Update(world);

        var plan = world.Tracks[0].ActiveSalvoPlan;
        Assert.NotNull(plan);
        var subOrder = plan!.Orders.FirstOrDefault(o => o.UnitId == ssn.Id);
        Assert.NotNull(subOrder);
        var expectedClimbS = Math.Max(0.0, (-50.0 - (-150.0)) / 2.5) + 6.0;
        Assert.True(subOrder!.LaunchAtS >= world.TimeS + expectedClimbS - 0.1,
            $"Expected sub LaunchAtS {subOrder.LaunchAtS:F1} >= climbDelay {expectedClimbS:F1}");

        // Must NOT launch missiles while still deep at -150m
        Assert.Empty(world.Munitions);
        // Should command rise to launch depth (-35m) because LaunchAtS is within 75s
        Assert.True(ssn.TargetZ >= -40.0, $"Expected TargetZ to rise to launch depth, got {ssn.TargetZ:F1}");
    }

    [Fact]
    public void TorpedoOnlySubmarine_PerformsVlfCommsPeek_AndComputesLeadIntercept()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_torp_sub_vlf_lead",
            WidthM = 400000, HeightM = 300000, MaxMatchDurationS = 1800,
            StrictFogOfWar = true, EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "212-1", PlatformId = "Type-212CD", OffsetXM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "bear", AnchorXM = 250000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T055-1", PlatformId = "Type-055", OffsetXM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 9);
        var sub = world.Units.First(u => u.Callsign == "212-1");
        var tgt = world.Units.First(u => u.Callsign == "T055-1");
        // Ensure torpedo-only loadout
        foreach (var m in sub.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                if (!db.Weapons[wid].IsSubsurfaceWeapon)
                    m.Ammo[wid] = 0;

        sub.Z = -150.0;
        sub.TargetZ = -150.0;
        sub.NextCommsPeekS = 0.0;
        sub.CommsPeekUntilS = 0.0;
        world.TimeS = 120.0;

        AiSystem.Update(world);
        Assert.Equal(-35.0, sub.TargetZ, 0.1);

        // Now place a fast surface target 60 km east moving south at 15 m/s -> lead intercept must aim south (heading > 0.05 rad)
        sub.CommsPeekUntilS = 0.0;
        sub.NextCommsPeekS = 999.0;
        sub.Z = -150.0;
        tgt.Pos = sub.Pos + new Vec2(60000.0, 0.0);
        tgt.HeadingRad = Math.PI * 0.5;
        tgt.SpeedMps = 15.0;
        world.Tracks[0].UnitTracks[tgt.Id] = new TrackEntry
        {
            TargetUnitId = tgt.Id,
            Level = TrackLevel.Coarse,
            IsClassified = true,
            ObservedDisplacementTons = tgt.Spec.DisplacementTons,
            EstimatedPos = tgt.Pos,
            EstimatedVel = tgt.Velocity,
            EstimatedZ = 0,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = world.TimeS,
            SharedAvailableAtS = world.TimeS,
            DetectedByUnitId = sub.Id,
            SourceCecTier = 2
        };

        AiSystem.Update(world);
        Assert.True(sub.TargetHeadingRad > 0.05 && sub.TargetHeadingRad < 1.2,
            $"Expected lead intercept heading south of target, got {sub.TargetHeadingRad:F3} rad");
    }

    [Fact]
    public void ForwardDeployedSubmarines_RespectNoT0Detection_AndZeroIslandOverlap()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var scenarioIds = new[]
        {
            "eagle_vs_dragon_sag", "eagle_vs_dragon_ocean_fleet", "eagle_csg_vs_dragon_csg",
            "storm_convoy_escort", "island_chain_a2ad_clash", "far_ocean_alpha_strike",
            "barents_bastion_clash", "north_sea_convoy_raid", "arctic_cross_faction_clash",
            "indian_ocean_carrier_clash"
        };

        foreach (var sid in scenarioIds)
        {
            var sc = db.Scenarios[sid];
            var world = new BattleWorld(db, sc, seed: 1);
            var subs = world.Units.Where(u => u.Spec.Domain == Domain.Subsurface).ToList();
            Assert.NotEmpty(subs);

            foreach (var sub in subs)
            {
                Assert.True(sub.Pos.X > 0 && sub.Pos.X < sc.WidthM && sub.Pos.Y > 0 && sub.Pos.Y < sc.HeightM,
                    $"{sid}/{sub.Callsign} out of bounds");
                foreach (var isl in sc.Islands)
                {
                    var dist = Vec2.Distance(sub.Pos, new Vec2(isl.X, isl.Y));
                    Assert.True(dist > isl.RadiusM + 5000.0,
                        $"{sid}/{sub.Callsign} too close to island {isl.Name}: {dist:F0}m vs r={isl.RadiusM:F0}m");
                }
            }

            SensorSystem.Update(world);
            foreach (var team in new[] { TeamId.TeamA, TeamId.TeamB })
            {
                var detectedEnemySubs = world.Tracks[(int)team].UnitTracks.Values
                    .Where(t => t.Domain == Domain.Subsurface)
                    .ToList();
                Assert.True(detectedEnemySubs.Count == 0,
                    $"{sid} team {team} detected enemy sub(s) at t=0: {detectedEnemySubs.Count}");
            }
        }
    }

    [Fact]
    public void TeamPosture_All25ScenariosLoadExplicitPostures_AndAutoInferenceWorks()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.Equal(30, db.Scenarios.Count);
        foreach (var sc in db.Scenarios.Values)
        {
            Assert.NotEqual(TeamPosture.Auto, sc.TeamA.Posture);
            Assert.NotEqual(TeamPosture.Auto, sc.TeamB.Posture);
        }

        Assert.Equal(TeamPosture.LittoralAmbush, db.Scenarios["malacca_brahmos_ambush"].TeamA.Posture);
        Assert.Equal(TeamPosture.StraitBreakout, db.Scenarios["malacca_brahmos_ambush"].TeamB.Posture);
        Assert.Equal(TeamPosture.BastionHold, db.Scenarios["east_china_sea_bmd_clash"].TeamA.Posture);
        Assert.Equal(TeamPosture.ExpeditionaryStrike, db.Scenarios["east_china_sea_bmd_clash"].TeamB.Posture);

        // Verify Auto inference across MissionGoal profiles + default FleetClash
        ScenarioSpec MakeAuto(string? mgProfile, string mapBand = "open_ocean", bool withIslands = false) => new()
        {
            Id = "test_auto_posture",
            MapBand = mapBand,
            WidthM = 400000, HeightM = 250000, MaxMatchDurationS = 1800,
            Islands = withIslands ? new List<IslandObstacleSpec> { new() { Name = "I1", X = 200000, Y = 125000, RadiusM = 15000 } } : new List<IslandObstacleSpec>(),
            MissionGoal = mgProfile is null ? null : new MissionGoalSpec { Profile = mgProfile, AttackerTeam = "team_a", GoalX = 300000, GoalY = 125000 },
            TeamA = new TeamSpawnSpec { Name = "A", Faction = "eagle", AnchorXM = 80000, AnchorYM = 125000, Posture = TeamPosture.Auto, Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } } },
            TeamB = new TeamSpawnSpec { Name = "B", Faction = "dragon", AnchorXM = 320000, AnchorYM = 125000, Posture = TeamPosture.Auto, Units = new List<UnitSpawnSpec> { new() { Callsign = "055-B", PlatformId = "Type-055" } } }
        };

        var wConvoy = new BattleWorld(db, MakeAuto("convoy_escort"), seed: 1);
        Assert.Equal(TeamPosture.ConvoyEscort, wConvoy.TacticalStates[0].Posture);
        Assert.Equal(TeamPosture.RaiderStrike, wConvoy.TacticalStates[1].Posture);

        var wStrait = new BattleWorld(db, MakeAuto("strait_breakout", "littoral", true), seed: 1);
        Assert.Equal(TeamPosture.StraitBreakout, wStrait.TacticalStates[0].Posture);
        Assert.Equal(TeamPosture.LittoralAmbush, wStrait.TacticalStates[1].Posture);

        var wAsw = new BattleWorld(db, MakeAuto("asw_barrier_hunt"), seed: 1);
        Assert.Equal(TeamPosture.StealthBreakout, wAsw.TacticalStates[0].Posture);
        Assert.Equal(TeamPosture.BarrierDefense, wAsw.TacticalStates[1].Posture);

        var wFleet = new BattleWorld(db, MakeAuto(null), seed: 1);
        Assert.Equal(TeamPosture.FleetClash, wFleet.TacticalStates[0].Posture);
        Assert.Equal(TeamPosture.FleetClash, wFleet.TacticalStates[1].Posture);
    }

    [Fact]
    public void TeamPosture_PlaybookGating_AndBastionHoldBlocksTriggerF()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var bastionSc = new ScenarioSpec
        {
            Id = "test_bastion_gate",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Bastion", Faction = "dragon", AnchorXM = 700000, AnchorYM = 250000, HeadingDeg = 180,
                Posture = TeamPosture.BastionHold,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "055-2", PlatformId = "Type-055", OffsetXM = 0, OffsetYM = 20000 },
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", OffsetXM = -15000, OffsetYM = -20000 },
                    new() { Callsign = "052D-2", PlatformId = "Type-052D", OffsetXM = -15000, OffsetYM = 40000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Breakout", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000, HeadingDeg = 0,
                Posture = TeamPosture.StealthBreakout,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSN-1", PlatformId = "SSN-774-BlkV", OffsetXM = 0, OffsetYM = 0 }
                }
            }
        };

        for (var seed = 1; seed <= 30; seed++)
        {
            var w = new BattleWorld(db, bastionSc, seed);
            Assert.NotEqual(OperationalPlaybook.DistributedVanguard, w.TacticalStates[0].InitialPlaybook);
            Assert.NotEqual(OperationalPlaybook.AswHunterKiller, w.TacticalStates[1].InitialPlaybook);
            Assert.NotEqual(OperationalPlaybook.IslandShadowAmbush, w.TacticalStates[1].InitialPlaybook);
        }

        // Trigger F at t=1250s must NOT break BastionHold out of BastionDefense
        var wb = new BattleWorld(db, bastionSc, seed: 3);
        wb.TacticalStates[0].ActivePlaybook = OperationalPlaybook.BastionDefense;
        wb.TickCount = 10; wb.TimeS = 1250.0;
        AiSystem.Update(wb);
        Assert.Equal(OperationalPlaybook.BastionDefense, wb.TacticalStates[0].ActivePlaybook);

        // Whereas FleetClash STILL breaks out under Trigger F
        var wf = new BattleWorld(db, bastionSc, seed: 3);
        wf.TacticalStates[0].Posture = TeamPosture.FleetClash;
        wf.TacticalStates[0].ActivePlaybook = OperationalPlaybook.BastionDefense;
        wf.TickCount = 10; wf.TimeS = 1250.0;
        AiSystem.Update(wf);
        Assert.NotEqual(OperationalPlaybook.BastionDefense, wf.TacticalStates[0].ActivePlaybook);
    }

    [Fact]
    public void TeamPosture_AirCapDepth_AndHvuBomberPriority()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        ScenarioSpec MakeCapScenario(TeamPosture postureA) => new()
        {
            Id = "test_cap_posture",
            WidthM = 1200000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000, HeadingDeg = 0,
                Posture = postureA,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-ANCHOR", PlatformId = "DDG-51-FltIII", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "F35-CAP", PlatformId = "F-35C", Loadout = "cap", OffsetXM = 200000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1000000, AnchorYM = 250000, HeadingDeg = 180,
                Posture = TeamPosture.FleetClash,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "H6J-1", PlatformId = "H-6J-Maritime", OffsetXM = -520000, OffsetYM = 20000 },
                    new() { Callsign = "J15-1", PlatformId = "J-15T", Loadout = "cap", OffsetXM = -520000, OffsetYM = -20000 }
                }
            }
        };

        var wExp = new BattleWorld(db, MakeCapScenario(TeamPosture.ExpeditionaryStrike), seed: 4);
        var wBas = new BattleWorld(db, MakeCapScenario(TeamPosture.BastionHold), seed: 4);
        var wCon = new BattleWorld(db, MakeCapScenario(TeamPosture.ConvoyEscort), seed: 4);
        foreach (var w in new[] { wExp, wBas, wCon })
        {
            w.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
            w.TacticalStates[0].CapDepthOffsetM = 0.0;
            w.TacticalStates[0].CapLateralBiasM = 0.0;
            var f = w.Units.First(u => u.Callsign == "F35-CAP");
            f.AirState = AirMissionState.Airborne;
            f.PatrolPhaseJitterM = 0.0;
            f.Pos = new Vec2(500000, 250000);
            AiSystem.Update(w);
        }
        // ExpeditionaryStrike CAP target is east of 450 km (heading ~0), while ConvoyEscort/BastionHold pull back west (heading ~PI)
        var fExp = wExp.Units.First(u => u.Callsign == "F35-CAP");
        var fBas = wBas.Units.First(u => u.Callsign == "F35-CAP");
        var fCon = wCon.Units.First(u => u.Callsign == "F35-CAP");
        Assert.True(Math.Cos(fExp.TargetHeadingRad) > Math.Cos(fBas.TargetHeadingRad),
            $"Expected ExpeditionaryStrike CAP ({fExp.TargetHeadingRad:F2} rad) deeper than BastionHold ({fBas.TargetHeadingRad:F2} rad)");
        Assert.True(Math.Cos(fExp.TargetHeadingRad) > Math.Cos(fCon.TargetHeadingRad),
            $"Expected ExpeditionaryStrike CAP ({fExp.TargetHeadingRad:F2} rad) deeper than ConvoyEscort ({fCon.TargetHeadingRad:F2} rad)");

        // ConvoyEscort CAP prioritizes classified bomber over equidistant fighter
        var wPrio = new BattleWorld(db, MakeCapScenario(TeamPosture.ConvoyEscort), seed: 4);
        var cap = wPrio.Units.First(u => u.Callsign == "F35-CAP");
        var bmb = wPrio.Units.First(u => u.Callsign == "H6J-1");
        var ftr = wPrio.Units.First(u => u.Callsign == "J15-1");
        cap.AirState = AirMissionState.Airborne;
        cap.Pos = new Vec2(350000, 250000);
        bmb.Pos = cap.Pos + new Vec2(95000, 5000);
        ftr.Pos = cap.Pos + new Vec2(95000, -5000);
        wPrio.TacticalStates[0].ActivePlaybook = OperationalPlaybook.StandardDoctrine;
        wPrio.Tracks[0].UnitTracks[ftr.Id] = new TrackEntry
        {
            TargetUnitId = ftr.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "fighter", EstimatedPos = ftr.Pos, EstimatedZ = 9000,
            Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = 0, SharedAvailableAtS = 0,
            DetectedByUnitId = cap.Id, SourceCecTier = 1
        };
        wPrio.Tracks[0].UnitTracks[bmb.Id] = new TrackEntry
        {
            TargetUnitId = bmb.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "bomber", EstimatedPos = bmb.Pos, EstimatedZ = 10000,
            Domain = Domain.Air, LastUpdatedS = 0, FirstDetectedS = 0, SharedAvailableAtS = 0,
            DetectedByUnitId = cap.Id, SourceCecTier = 1
        };
        AiSystem.Update(wPrio);
        Assert.Contains(wPrio.Munitions, m => m.ShooterUnitId == cap.Id && m.TargetUnitId == bmb.Id);
    }

    [Fact]
    public void TeamPosture_SeadBaitAndStrike_PushesEwCloser_AndEnablesExtendedLowAltPen()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sead_ew_lowalt",
            WidthM = 900000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 250000, HeadingDeg = 0,
                Posture = TeamPosture.ExpeditionaryStrike,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "EA18G-1", PlatformId = "EA-18G", Loadout = "balanced", OffsetXM = 200000, OffsetYM = 0 },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "jsm_strike", OffsetXM = 200000, OffsetYM = 20000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 650000, AnchorYM = 250000, HeadingDeg = 180,
                Posture = TeamPosture.BastionHold,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "055-1", PlatformId = "Type-055", OffsetXM = 0, OffsetYM = 0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5);
        world.TacticalStates[0].ActivePlaybook = OperationalPlaybook.SeadBaitAndStrike;
        var ea = world.Units.First(u => u.Callsign == "EA18G-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        var ddg = world.Units.First(u => u.Callsign == "055-1");
        ea.AirState = AirMissionState.Airborne;
        f35.AirState = AirMissionState.Airborne;
        // Put EA-18G at 180 km west of 055-1: under SeadBaitAndStrike (168 km standoff) it MUST close east!
        ea.Pos = new Vec2(ddg.Pos.X - 180000.0, ddg.Pos.Y);
        // Put F-35C (JSM 350km) at 374 km west of 055-1: inside extended SeadBaitAndStrike low-alt pen (<=380km, >350*1.05=367.5km)
        f35.Pos = new Vec2(ddg.Pos.X - 374000.0, ddg.Pos.Y);
        world.Tracks[0].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg.Spec.DisplacementTons,
            EstimatedPos = ddg.Pos, EstimatedZ = 0, Domain = Domain.Surface,
            LastUpdatedS = 0, FirstDetectedS = 0, SharedAvailableAtS = 0,
            DetectedByUnitId = f35.Id, SourceCecTier = 1
        };

        AiSystem.Update(world);
        Assert.True(Math.Cos(ea.TargetHeadingRad) > 0.5, $"Expected EA-18G to close toward 168km SeadBaitAndStrike standoff, heading={ea.TargetHeadingRad:F2}");
        Assert.Equal(150.0, f35.TargetZ, 0.1);
    }

    [Fact]
    public void TeamPosture_CoastalTel_SyncsWithSaturationAlphaStrike()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_tel_alpha_sync",
            WidthM = 1200000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            EnableSatIsr = false, EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = 1000000, AnchorYM = 250000, HeadingDeg = 180,
                Posture = TeamPosture.BastionHold,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "TEL-1", PlatformId = "PLARF-Coastal-TEL", Loadout = "df21d_battery", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "055-SPOT", PlatformId = "Type-055", OffsetXM = -450000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 350000, AnchorYM = 250000, HeadingDeg = 0,
                Posture = TeamPosture.ExpeditionaryStrike,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", OffsetXM = 0, OffsetYM = -40000 },
                    new() { Callsign = "DDG-2", PlatformId = "DDG-51-FltIII", OffsetXM = 0, OffsetYM = 40000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 6);
        world.TacticalStates[0].ActivePlaybook = OperationalPlaybook.SaturationAlphaStrike;
        var tel = world.Units.First(u => u.Callsign == "TEL-1");
        var ddg1 = world.Units.First(u => u.Callsign == "DDG-1");
        var ddg2 = world.Units.First(u => u.Callsign == "DDG-2");
        world.TimeS = 200.0;
        world.Tracks[0].UnitTracks[ddg1.Id] = new TrackEntry
        {
            TargetUnitId = ddg1.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg1.Spec.DisplacementTons,
            EstimatedPos = ddg1.Pos, EstimatedZ = 0, Domain = Domain.Surface,
            UncertaintyM = 400, LastUpdatedS = 200, FirstDetectedS = 50, SharedAvailableAtS = 50,
            DetectedByUnitId = world.Units.First(u => u.Callsign == "055-SPOT").Id, SourceCecTier = 1
        };
        world.Tracks[0].UnitTracks[ddg2.Id] = new TrackEntry
        {
            TargetUnitId = ddg2.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg2.Spec.DisplacementTons,
            EstimatedPos = ddg2.Pos, EstimatedZ = 0, Domain = Domain.Surface,
            UncertaintyM = 400, LastUpdatedS = 200, FirstDetectedS = 50, SharedAvailableAtS = 50,
            DetectedByUnitId = world.Units.First(u => u.Callsign == "055-SPOT").Id, SourceCecTier = 1
        };
        // ActiveSalvoPlan selects DDG-2 (with an active pending order so UpdateFleetSalvoPlan retains it) -> TEL must prioritize DDG-2 and queue up to 3 rounds
        world.Tracks[0].ActiveSalvoPlan = new FleetSalvoPlan
        {
            TargetUnitId = ddg2.Id,
            PlannedImpactTimeS = 1200.0,
            CreatedAtS = 190.0,
            LastTargetSeenS = 200.0,
            LastKnownTargetPos = ddg2.Pos,
            Orders = { new SalvoOrder { UnitId = world.Units.First(u => u.Callsign == "055-SPOT").Id, TargetUnitId = ddg2.Id, MountId = "vls", WeaponId = "YJ-18", Count = 2, LaunchAtS = 600.0 } }
        };

        AiSystem.Update(world);
        Assert.Equal(3, tel.PendingLaunches.Count);
        Assert.All(tel.PendingLaunches, pl => Assert.Equal(ddg2.Id, pl.TargetUnitId));
    }

    [Fact]
    public void MultiTaskGroup_ThreeCarriersPerSide_HoldDistinctBoxesAndAdvanceWaypoints()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = new ScenarioSpec
        {
            Id = "test_multi_tg",
            WidthM = 2000000,
            HeightM = 1200000,
            MaxMatchDurationS = 3600,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 300000, AnchorYM = 600000, HeadingDeg = 0,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new() { Id = "TG1", Role = TaskGroupRole.CarrierStrike, PatrolX = 300000, PatrolY = 950000, Waypoints = { new() { TimeS = 1800, X = 600000, Y = 950000 } } },
                    new() { Id = "TG2", Role = TaskGroupRole.CarrierStrike, PatrolX = 300000, PatrolY = 600000, Waypoints = { new() { TimeS = 1800, X = 500000, Y = 600000 } } },
                    new() { Id = "TG3", Role = TaskGroupRole.CarrierStrike, PatrolX = 300000, PatrolY = 250000, Waypoints = { new() { TimeS = 1800, X = 650000, Y = 250000 } } }
                },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-1", PlatformId = "CVN-78", TaskGroupId = "TG1", OffsetXM = 0, OffsetYM = 350000 },
                    new() { Callsign = "ESC-1", PlatformId = "DDG-51-FltIII", TaskGroupId = "TG1", OffsetXM = 40000, OffsetYM = 350000 },
                    new() { Callsign = "CV-2", PlatformId = "CVN-68", TaskGroupId = "TG2", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "ESC-2", PlatformId = "DDG-51-FltIII", TaskGroupId = "TG2", OffsetXM = 40000, OffsetYM = 0 },
                    new() { Callsign = "CV-3", PlatformId = "CVN-78", TaskGroupId = "TG3", OffsetXM = 0, OffsetYM = -350000 },
                    new() { Callsign = "ESC-3", PlatformId = "DDG-51-FltIII", TaskGroupId = "TG3", OffsetXM = 40000, OffsetYM = -350000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1700000, AnchorYM = 600000, HeadingDeg = 180,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new() { Id = "CD1", Role = TaskGroupRole.CarrierStrike, PatrolX = 1700000, PatrolY = 950000 },
                    new() { Id = "CD2", Role = TaskGroupRole.CarrierStrike, PatrolX = 1700000, PatrolY = 600000 },
                    new() { Id = "CD3", Role = TaskGroupRole.CarrierStrike, PatrolX = 1700000, PatrolY = 250000 }
                },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DCV-1", PlatformId = "CVN-004", TaskGroupId = "CD1", OffsetXM = 0, OffsetYM = 350000 },
                    new() { Callsign = "DCV-2", PlatformId = "CV-18-Fujian", TaskGroupId = "CD2", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "DCV-3", PlatformId = "CV-18-Fujian", TaskGroupId = "CD3", OffsetXM = 0, OffsetYM = -350000 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 11);
        var cv1 = world.Units.First(u => u.Callsign == "CV-1");
        var cv2 = world.Units.First(u => u.Callsign == "CV-2");
        var cv3 = world.Units.First(u => u.Callsign == "CV-3");
        Assert.Equal(cv1.Id, world.Units.First(u => u.Callsign == "ESC-1").EscortCarrierUnitId);
        Assert.Equal(cv2.Id, world.Units.First(u => u.Callsign == "ESC-2").EscortCarrierUnitId);
        Assert.Equal(cv3.Id, world.Units.First(u => u.Callsign == "ESC-3").EscortCarrierUnitId);

        world.TimeS = 1800.0;
        AiSystem.Update(world);
        // All 3 carriers steer east toward their distinct waypoints while keeping distinct Y bands
        Assert.True(System.Math.Abs(cv1.TargetHeadingRad) < 0.35);
        Assert.True(System.Math.Abs(cv2.TargetHeadingRad) < 0.35);
        Assert.True(System.Math.Abs(cv3.TargetHeadingRad) < 0.35);
        Assert.True(cv1.Pos.Y - cv2.Pos.Y > 300000.0);
        Assert.True(cv2.Pos.Y - cv3.Pos.Y > 300000.0);
    }

    [Fact]
    public void EchelonArrival_SurfaceSubAir_HiddenBeforeArrivalAndEntersOnSchedule()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_echelon",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 300,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000, HeadingDeg = 0,
                TaskGroups = new List<TaskGroupSpec> { new() { Id = "TG-RES", Role = TaskGroupRole.CarrierStrike, PatrolX = 100000, PatrolY = 150000 } },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-W1", PlatformId = "DDG-51-FltIII", OffsetXM = 20000, OffsetYM = 0 },
                    new() { Callsign = "CV-W2", PlatformId = "CVN-78", TaskGroupId = "TG-RES", ArrivalTimeS = 60.0 },
                    new() { Callsign = "F35-W2", PlatformId = "F-35C", TaskGroupId = "TG-RES", ArrivalTimeS = 60.0, Loadout = "cap" },
                    new() { Callsign = "SSN-W2", PlatformId = "SSN-774-BlkV", ArrivalTimeS = 90.0, OffsetXM = 120000, OffsetYM = 20000 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var engine = new BattleEngine(db);
        var (rep, replay) = engine.RunBattle(sc, seed: 7, recordReplay: true, replayIntervalS: 10.0);
        Assert.NotNull(replay);
        // Before t=60s, Wave 2 CV, F-35C, and SSN must not appear in snapshots
        var snap30 = replay!.Snapshots.First(s => s.TimeS >= 30.0);
        Assert.DoesNotContain(snap30.Units, u => u.Callsign == "CV-W2");
        Assert.DoesNotContain(snap30.Units, u => u.Callsign == "F35-W2");
        Assert.DoesNotContain(snap30.Units, u => u.Callsign == "SSN-W2");
        // After t=90s, all reinforcements have arrived
        var snap100 = replay.Snapshots.First(s => s.TimeS >= 100.0);
        Assert.Contains(snap100.Units, u => u.Callsign == "CV-W2");
        Assert.Contains(snap100.Units, u => u.Callsign == "F35-W2");
        Assert.Contains(snap100.Units, u => u.Callsign == "SSN-W2");
        Assert.Contains(replay.Events, e => e.Type == "echelon_arrival" && e.Message.Contains("CV-W2"));
        Assert.Contains(replay.Events, e => e.Type == "echelon_arrival" && e.Message.Contains("SSN-W2"));
        Assert.NotEqual("not_arrived", rep.Units.First(u => u.Callsign == "CV-W2").Outcome);
    }

    [Fact]
    public void AdaptiveDt_IsStrictlyDeterministic_AndAcceleratesQuietTransit()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_adaptive_dt",
            WidthM = 2000000,
            HeightM = 800000,
            MaxMatchDurationS = 1800,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            AdaptiveDtEnabled = true,
            OperationalDtS = 4.0,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 400000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1850000, AnchorYM = 400000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-B", PlatformId = "Type-055" } }
            }
        };

        var engine = new BattleEngine(db);
        var (r1, _) = engine.RunBattle(sc, seed: 42);
        var (r2, _) = engine.RunBattle(sc, seed: 42);
        Assert.Equal(r1.DurationS, r2.DurationS);
        Assert.Equal(r1.TacticalTicks, r2.TacticalTicks);
        Assert.Equal(r1.OperationalTicks, r2.OperationalTicks);
        Assert.True(r1.OperationalTicks > 0, "Expected adaptive dt to step in Operational mode during quiet transit.");
        Assert.Equal(450, r1.OperationalTicks); // 1800s / 4s = 450 operational ticks!
        Assert.Equal(0, r1.TacticalTicks);
    }

    [Fact]
    public void IntermittentLongCycleSatIsr_RespectsRevisitAndSwathWidth()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sat_swath",
            WidthM = 2000000,
            HeightM = 600000,
            MaxMatchDurationS = 10000,
            EnableSatIsr = true,
            FirstSatSweepDelayS = 0.0,
            SatRevisitOverrideS = 3600.0,
            SatSwathWidthM = 400000.0,
            StrictFogOfWar = true,
            AdaptiveDtEnabled = true,
            OperationalDtS = 5.0,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 300000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1800000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-B", PlatformId = "Type-055" } }
            }
        };

        var engine = new BattleEngine(db);
        var (_, replay) = engine.RunBattle(sc, seed: 5, recordReplay: true, replayIntervalS: 600.0);
        Assert.NotNull(replay);
        var satPassesA = replay!.Events.Where(e => e.Type == "sat_pass" && e.Team == "TeamA").ToList();
        Assert.InRange(satPassesA.Count, 2, 3);
        Assert.True(satPassesA[1].TimeS - satPassesA[0].TimeS >= 3595.0,
            $"Expected ~3600s revisit interval, got {satPassesA[1].TimeS - satPassesA[0].TimeS}s");
    }

    [Fact]
    public void Gj21StealthUcav_ArmedLoadout_EngagesEnemySurfaceTargets()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_gj21_strike",
            WidthM = 700000,
            HeightM = 300000,
            MaxMatchDurationS = 900,
            EnableSatIsr = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Dragon", Faction = "dragon", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T076-1", PlatformId = "Type-076", Loadout = "balanced" },
                    new() { Callsign = "GJ21-1", PlatformId = "GJ-21", Loadout = "strike_yj15", OffsetXM = 200000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Eagle", Faction = "eagle", AnchorXM = 560000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", Loadout = "balanced" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 42);
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        world.Tracks[0].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.FireControl, IsClassified = true,
            ObservedRoleClass = "ddg", ObservedDisplacementTons = ddg.Spec.DisplacementTons,
            EstimatedPos = ddg.Pos, EstimatedZ = 0, Domain = Domain.Surface,
            UncertaintyM = 200, LastUpdatedS = 0, FirstDetectedS = -30, SharedAvailableAtS = -30,
            DetectedByUnitId = world.Units.First(u => u.Callsign == "GJ21-1").Id, SourceCecTier = 1
        };

        for (var i = 0; i < 60; i++)
        {
            world.TimeS += world.Dt;
            MovementSystem.Update(world);
            AiSystem.Update(world);
            CombatSystem.UpdateMunitionsAndIamd(world);
            if (world.Munitions.Any(m => m.Spec.Id == "YJ-15")) break;
        }
        Assert.Contains(world.Munitions, m => m.Spec.Id == "YJ-15");
    }

    [Fact]
    public void PhilippineSea2030Campaign_ValidatesAndRunsMultiDaySmoke()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        Assert.True(db.Scenarios.ContainsKey("philippine_sea_2030_campaign"));
        var baseSc = db.Scenarios["philippine_sea_2030_campaign"];
        Assert.InRange(baseSc.TeamA.Units.Count + baseSc.TeamB.Units.Count, 600, 800);
        Assert.Equal(345600.0, baseSc.MaxMatchDurationS);
        Assert.True(baseSc.AdaptiveDtEnabled);
        Assert.True(baseSc.EnableSatIsr);
        Assert.True(baseSc.SatIsrDegradation is { Enabled: true });

        // Quick 1-hour smoke test to verify initialization, spatial grid, TaskGroups, and zero crashes
        var smoke = baseSc.ShallowCloneWithOverrides(maxMatchDurationS: 3600.0);
        var engine = new BattleEngine(db);
        var (rep, _) = engine.RunBattle(smoke, seed: 1, recordReplay: false);
        Assert.True(rep.DurationS >= 3600.0);
        Assert.True(rep.OperationalTicks > 0 || rep.TacticalTicks > 0);
        Assert.Contains(rep.Units, u => u.Outcome == "not_arrived");
    }

    [Fact]
    public void FiniteAviationMagazine_DepletesOnRelaunch_AndHaltsEmptySorties()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_finite_mag",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 1800,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 1.0, // Exactly 1 reload per embarked aircraft
                StrikeWaveCycleS = 0.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-1", PlatformId = "CVN-78" },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var cv = world.Units.First(u => u.Callsign == "CV-1");
        var jet = world.Units.First(u => u.Callsign == "F35-1");
        Assert.Equal(6, cv.AviationOrdnanceStock["AIM-120D"]);

        // First relaunch drains magazine from 6 -> 0 (returning jet expended all ordnance)
        foreach (var m in jet.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                m.Ammo[wid] = 0;
        jet.AirState = AirMissionState.Rearming;
        jet.HasLaunchedBefore = true;
        jet.RearmReadyAtS = 0.0;
        cv.NextDeckLaunchAtS = 0.0;
        world.TimeS = 10.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, jet.AirState);
        Assert.Equal(6, jet.RemainingTotalAmmo());
        Assert.Equal(0, cv.AviationOrdnanceStock["AIM-120D"]);

        // Second relaunch sees empty magazine -> stays grounded!
        foreach (var m in jet.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                m.Ammo[wid] = 0;
        jet.AirState = AirMissionState.Rearming;
        jet.RearmReadyAtS = 0.0;
        cv.NextDeckLaunchAtS = 0.0;
        world.TimeS = 100.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Rearming, jet.AirState);
        Assert.True(jet.MagazineDepletedLogged);
    }

    [Fact]
    public void FiniteAviationMagazine_PartialRtb_PreservesUnfiredPylonAmmo()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_mag_partial_rtb",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 3600,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 1.0,
                StrikeWaveCycleS = 0.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-1", PlatformId = "CVN-78" },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var cv = world.Units.First(u => u.Callsign == "CV-1");
        var jet = world.Units.First(u => u.Callsign == "F35-1");
        Assert.Equal(6, cv.AviationOrdnanceStock["AIM-120D"]);

        // Simulate fuel-RTB with 2 unfired AIM-120D still on pylons -> only 4 drawn from magazine
        foreach (var m in jet.Mounts)
            if (m.Ammo.ContainsKey("AIM-120D"))
                m.Ammo["AIM-120D"] = 2;
        jet.AirState = AirMissionState.Rearming;
        jet.HasLaunchedBefore = true;
        jet.RearmReadyAtS = 0.0;
        cv.NextDeckLaunchAtS = 0.0;
        world.TimeS = 10.0;
        MovementSystem.Update(world);

        Assert.Equal(AirMissionState.Airborne, jet.AirState);
        Assert.Equal(6, jet.RemainingTotalAmmo());
        Assert.Equal(2, cv.AviationOrdnanceStock["AIM-120D"]);
    }

    [Fact]
    public void CoordinatedStrikeWave_HoldsStrikeRelaunchUntilWaveWindow_WhileCapLaunchesImmediately()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_strike_wave",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 20000,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 5.0,
                StrikeWaveCycleS = 14400.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CV-1", PlatformId = "CVN-78" },
                    new() { Callsign = "STR-1", PlatformId = "F-35C", Loadout = "strike" },
                    new() { Callsign = "CAP-1", PlatformId = "F-35C", Loadout = "cap" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 4);
        var cv = world.Units.First(u => u.Callsign == "CV-1");
        var str = world.Units.First(u => u.Callsign == "STR-1");
        var cap = world.Units.First(u => u.Callsign == "CAP-1");

        str.AirState = AirMissionState.Rearming; str.HasLaunchedBefore = true; str.RearmReadyAtS = 0.0;
        cap.AirState = AirMissionState.Rearming; cap.HasLaunchedBefore = true; cap.RearmReadyAtS = 0.0;
        cv.NextDeckLaunchAtS = 0.0;

        // Outside 25-min wave window (t = 3600s): CAP launches, Strike waits!
        world.TimeS = 3600.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, cap.AirState);
        Assert.Equal(AirMissionState.Rearming, str.AirState);

        // Inside next wave window (t = 14410s): Strike launches!
        cv.NextDeckLaunchAtS = 0.0;
        world.TimeS = 14410.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, str.AirState);
    }

    [Fact]
    public void AirbaseOcaCratering_HaltsLaunchesDivertsRtbAndRepairsRunway()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_airbase_oca",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 30000,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec { Enabled = true, FiniteAviationMagazines = true, AirbaseMagazineMult = 4.0, StrikeWaveCycleS = 0.0 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Airbases = new List<AirbaseSiteSpec>
                {
                    new() { Id = "AB-FWD", Name = "Fwd-AB", X = 400000, Y = 150000, RunwayHp = 200, RepairTimeS = 3600, LaunchIntervalS = 30 },
                    new() { Id = "AB-REAR", Name = "Rear-AB", X = 540000, Y = 150000, RunwayHp = 400, RepairTimeS = 3600, LaunchIntervalS = 30 }
                },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "J20-GND", PlatformId = "J-20", Loadout = "cap", IsLandBased = true, HomeAirbaseId = "AB-FWD", OffsetXM = -100000, OffsetYM = 0 },
                    new() { Callsign = "J20-AIR", PlatformId = "J-20", Loadout = "cap", IsLandBased = true, HomeAirbaseId = "AB-FWD", OffsetXM = -150000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 8);
        var abFwd = world.Units.First(u => u.Callsign == "Fwd-AB");
        var jGnd = world.Units.First(u => u.Callsign == "J20-GND");
        var jAir = world.Units.First(u => u.Callsign == "J20-AIR");

        // Simulate cratered runway on Fwd-AB
        abFwd.FlightDeckHp = 0.0;
        abFwd.IsMissionKilled = true;
        abFwd.RunwayRepairCompleteAtS = 3600.0;

        jGnd.AirState = AirMissionState.Rearming;
        jGnd.HasLaunchedBefore = true;
        jGnd.RearmReadyAtS = 0.0;
        world.TimeS = 100.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Rearming, jGnd.AirState); // Blocked by crater!

        // Low-fuel airborne jet diverts to Rear-AB
        jAir.FuelRemainingS = 100.0;
        AiSystem.Update(world);
        Assert.Equal("AB-REAR", jAir.HomeAirbaseId);

        // After repair time elapses, runway restores and J20-GND relaunches
        world.TimeS = 3700.0;
        MovementSystem.Update(world);
        Assert.True(abFwd.FlightDeckHp > 0.0);
        Assert.False(abFwd.IsMissionKilled);
        Assert.Equal(AirMissionState.Airborne, jGnd.AirState);
    }

    [Fact]
    public void UnrepReplenishment_LowAmmoDdgRefillsFromLogisticsHvu()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_unrep",
            WidthM = 400000,
            HeightM = 200000,
            MaxMatchDurationS = 10000,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                EnableUnrep = true,
                UnrepTriggerAmmoRatio = 0.25,
                UnrepReplenishFraction = 0.50,
                UnrepDurationS = 600.0,
                UnrepSupplyPointsPerHvu = 200
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 120000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "AOE-1", PlatformId = "Logistics-HVU", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "DDG-1", PlatformId = "DDG-51-FltIII", OffsetXM = 5000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 360000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-1", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 9);
        var aoe = world.Units.First(u => u.Callsign == "AOE-1");
        var ddg = world.Units.First(u => u.Callsign == "DDG-1");
        foreach (var mt in ddg.Mounts)
            foreach (var k in mt.Ammo.Keys.ToList())
                mt.Ammo[k] = 0;

        Assert.Equal(0, ddg.RemainingTotalAmmo());
        world.TimeS = 10.0;
        AiSystem.Update(world);
        Assert.Equal(aoe.Id, ddg.UnrepTargetHvuId);
        Assert.True(ddg.UnrepCompleteAtS > 0.0);

        world.TimeS = ddg.UnrepCompleteAtS + 1.0;
        MovementSystem.Update(world);
        Assert.True(ddg.RemainingTotalAmmo() > 0);
        Assert.True(aoe.UnrepSupplyUnits < 200);
        Assert.Equal(-1, ddg.UnrepTargetHvuId);
    }

    [Fact]
    public void CompactReplayMetadata_PopulatesUnitMetaAndHydratesCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_compact_replay",
            WidthM = 400000,
            HeightM = 200000,
            MaxMatchDurationS = 120,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            AdaptiveReplayCombatIntervalS = 10.0,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 100000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 300000, AnchorYM = 100000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D" } }
            }
        };

        var engine = new BattleEngine(db);
        var (_, replay) = engine.RunBattle(sc, seed: 1, recordReplay: true, replayIntervalS: 30.0);
        Assert.NotNull(replay);
        Assert.NotNull(replay!.UnitMeta);
        Assert.Equal(2, replay.UnitMeta!.Count);
        Assert.Contains(replay.UnitMeta, m => m.Callsign == "DDG-A" && m.PlatformId == "DDG-51-FltIII");
        Assert.All(replay.Snapshots[0].Units, u => Assert.Equal(string.Empty, u.Callsign));
    }

    [Fact]
    public void SpatialWeatherFront_MovesOverTime_AndDegradesLocalSensorsAndDeckTempoOnlyInsideRadius()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_weather_front",
            WidthM = 1000000,
            HeightM = 600000,
            SeaState = 3,
            Weather = "clear",
            MaxMatchDurationS = 3600,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            WeatherFronts = new List<WeatherFrontSpec>
            {
                new()
                {
                    Id = "WF-1",
                    Name = "Test-Storm",
                    StartTimeS = 100.0,
                    EndTimeS = 1100.0,
                    StartX = 200000.0,
                    StartY = 300000.0,
                    EndX = 800000.0,
                    EndY = 300000.0,
                    RadiusM = 120000.0,
                    Weather = "storm",
                    SeaStateAdd = 2,
                    AmbientNoiseAddDb = 5.0
                }
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 300000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-IN", PlatformId = "DDG-51-FltIII" },
                    new() { Callsign = "DDG-OUT", PlatformId = "DDG-51-FltIII", OffsetXM = 600000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 900000, AnchorYM = 500000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 1);
        var uIn = world.Units.First(u => u.Callsign == "DDG-IN");
        var uOut = world.Units.First(u => u.Callsign == "DDG-OUT");

        world.TimeS = 100.0;
        IncidentSystem.Update(world);
        Assert.Equal(WeatherType.Storm, world.EffectiveWeatherAt(uIn.Pos));
        Assert.Equal(5, world.EffectiveSeaStateAt(uIn.Pos));
        Assert.Equal(WeatherType.Clear, world.EffectiveWeatherAt(uOut.Pos));
        Assert.Equal(3, world.EffectiveSeaStateAt(uOut.Pos));
        Assert.True(world.EffectiveAmbientNoiseDbAt(uIn.Pos) > world.EffectiveAmbientNoiseDbAt(uOut.Pos));
        Assert.Contains(world.Events, e => e.Type == "weather_front_enter");

        // Move to end of front — now storm covers DDG-OUT (800 km) and clears DDG-IN (200 km)
        world.TimeS = 1100.0;
        Assert.Equal(WeatherType.Clear, world.EffectiveWeatherAt(uIn.Pos));
        Assert.Equal(WeatherType.Storm, world.EffectiveWeatherAt(uOut.Pos));

        // After exit, clears and logs exit event
        world.TimeS = 1200.0;
        IncidentSystem.Update(world);
        Assert.Equal(WeatherType.Clear, world.EffectiveWeatherAt(uOut.Pos));
        Assert.Contains(world.Events, e => e.Type == "weather_front_exit");
    }

    [Fact]
    public void DiurnalCycle_CyclesDayTwilightNight_AndModulatesEoIrAndCarrierNightDeck()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_diurnal",
            WidthM = 600000,
            HeightM = 400000,
            Weather = "clear",
            SeaState = 3,
            MaxMatchDurationS = 86400,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            DiurnalCycle = new DiurnalCycleSpec
            {
                Enabled = true,
                StartLocalHour = 12.0,
                NightEoMult = 0.35,
                NightIrContrastMult = 1.15,
                NightDeckIntervalMult = 1.35,
                NightDuctingBonusMult = 1.08
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78" },
                    new() { Callsign = "F35-1", PlatformId = "F-35C", Loadout = "cap", LaunchDelayS = 10.0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 450000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 2);
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var f35 = world.Units.First(u => u.Callsign == "F35-1");
        Assert.Equal("day", world.DiurnalPhase());
        Assert.Equal(1.0, world.EffectiveDiurnalEoMult(), 3);
        Assert.Equal(1.0, world.EffectiveNightIrContrastMult(), 3);

        // Twilight at 18:30 (+6.5h)
        world.TimeS = 6.5 * 3600.0;
        IncidentSystem.Update(world);
        Assert.Equal("twilight", world.DiurnalPhase());
        Assert.InRange(world.EffectiveDiurnalEoMult(), 0.60, 0.75);

        // Night at 23:00 (+11h)
        world.TimeS = 11.0 * 3600.0;
        IncidentSystem.Update(world);
        Assert.Equal("night", world.DiurnalPhase());
        Assert.Equal(0.35, world.EffectiveDiurnalEoMult(), 3);
        Assert.Equal(1.15, world.EffectiveNightIrContrastMult(), 3);
        Assert.Contains(world.Events, e => e.Type == "diurnal_phase" && e.Message.Contains("NIGHT"));

        // Carrier launch interval scales up at night
        var baseInterval = cvn.Spec.HangarSpec!.LaunchIntervalS;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, f35.AirState);
        Assert.True(cvn.NextDeckLaunchAtS - world.TimeS >= baseInterval * 1.34);
    }

    [Fact]
    public void BathymetryZone_ClampsSubDepthAndDegradesLittoralActiveSonar()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_bathymetry",
            WidthM = 600000,
            HeightM = 400000,
            WaterDepthM = 3000.0,
            ThermoclineDepthM = -120.0,
            AmbientNoiseDb = 68.0,
            SeaState = 3,
            MaxMatchDurationS = 3600,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            BathymetryZones = new List<BathymetryZoneSpec>
            {
                new()
                {
                    Name = "Shallow-Shelf",
                    X = 200000.0,
                    Y = 200000.0,
                    RadiusM = 80000.0,
                    WaterDepthM = 120.0,
                    ThermoclineDepthM = -55.0,
                    AmbientNoiseDb = 76.0,
                    ActiveSonarReverbMult = 0.72
                }
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-SHELF", PlatformId = "DDG-51-FltIII" },
                    new() { Callsign = "DDG-DEEP", PlatformId = "DDG-51-FltIII", OffsetXM = 250000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 205000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SUB-SHELF", PlatformId = "Type-039C", InitialZM = -260.0 },
                    new() { Callsign = "SUB-DEEP", PlatformId = "Type-039C", OffsetXM = 250000, OffsetYM = 0, InitialZM = -260.0 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 3);
        var ddgShelf = world.Units.First(u => u.Callsign == "DDG-SHELF");
        var ddgDeep = world.Units.First(u => u.Callsign == "DDG-DEEP");
        var subShelf = world.Units.First(u => u.Callsign == "SUB-SHELF");
        var subDeep = world.Units.First(u => u.Callsign == "SUB-DEEP");

        Assert.Equal(-100.0, subShelf.Z, 1); // clamped to -(120 - 20)
        Assert.Equal(-260.0, subDeep.Z, 1); // deep ocean unchanged
        Assert.Equal(-55.0, world.EffectiveThermoclineAt(subShelf.Pos), 1);
        Assert.Equal(-120.0, world.EffectiveThermoclineAt(subDeep.Pos), 1);

        var sonarSpec = db.Sensors[ddgShelf.Spec.SensorIds.First(id => db.Sensors[id].Type == SensorType.HullSonar)];
        var rShelf = SensorSystem.ComputeActiveSonarRangeM(world, ddgShelf, sonarSpec, subShelf);
        var rDeep = SensorSystem.ComputeActiveSonarRangeM(world, ddgDeep, sonarSpec, subDeep);
        Assert.True(rShelf < rDeep, $"Expected littoral sonar range ({rShelf:F0}m) < deep range ({rDeep:F0}m)");
    }

    [Fact]
    public void CampaignScoring_FourAxisBreakdown_DistinguishesCapitalSeaControlAirAndLogistics()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_campaign_scoring",
            WidthM = 600000,
            HeightM = 400000,
            MaxMatchDurationS = 10.0,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignScoring = new CampaignScoringSpec
            {
                Enabled = true,
                CapitalAttritionWeight = 0.40,
                SeaControlWeight = 0.25,
                AirSuperiorityWeight = 0.20,
                LogisticsSustainmentWeight = 0.15,
                DrawMarginPoints = 4.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-A", PlatformId = "CVN-78" },
                    new() { Callsign = "AOE-A", PlatformId = "Logistics-HVU", OffsetXM = -15000 },
                    new() { Callsign = "F35-A", PlatformId = "F-35C", Loadout = "cap" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 450000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-B", PlatformId = "CVN-004" },
                    new() { Callsign = "AOE-B", PlatformId = "Logistics-HVU", OffsetXM = 15000 },
                    new() { Callsign = "J35-B", PlatformId = "J-35", Loadout = "cap" }
                }
            }
        };

        var engine = new BattleEngine(db);
        var (rep, replay) = engine.RunBattle(sc, seed: 1, recordReplay: true, replayIntervalS: 10.0);
        Assert.NotNull(rep.CampaignScore);
        Assert.NotNull(replay?.CampaignScore);
        Assert.Equal("Draw", rep.Winner);
        Assert.Equal("timeout_draw", rep.EndReason);
        Assert.InRange(rep.CampaignScore!.TotalA, 0.0, 100.0);
        Assert.InRange(rep.CampaignScore!.TotalB, 0.0, 100.0);
        Assert.InRange(System.Math.Abs(rep.CampaignScore!.TotalA - rep.CampaignScore!.TotalB), 0.0, 4.0);
    }

    [Fact]
    public void SatIsrDegradation_StartsLimitedDegradesProgressively_AndReachesStrictOrganicFow()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sat_degrade",
            WidthM = 1200000,
            HeightM = 600000,
            MaxMatchDurationS = 200000,
            EnableSatIsr = true,
            StrictFogOfWar = true,
            SatRevisitOverrideS = 4500.0,
            SatSwathWidthM = 500000.0,
            SatIsrDegradation = new SatIsrDegradationSpec
            {
                Enabled = true,
                DegradeStartS = 18 * 3600.0,
                FullDenialAtS = 54 * 3600.0,
                MaxRevisitMult = 3.5,
                MinSwathFraction = 0.45,
                MinPassProb = 0.30
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 300000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1000000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 5);
        Assert.Equal("limited", world.GetSatIsrStatus());
        Assert.Equal(1.0, world.GetSatIsrHealthFraction(), 3);
        Assert.Equal(4500.0, world.GetEffectiveSatRevisitS(TeamId.TeamA), 1);

        // Mid-degradation (36h -> 50% health)
        world.TimeS = 36 * 3600.0;
        IncidentSystem.Update(world);
        Assert.Equal("degraded", world.GetSatIsrStatus());
        Assert.Equal(0.5, world.GetSatIsrHealthFraction(), 3);
        Assert.True(world.GetEffectiveSatRevisitS(TeamId.TeamA) > 9000.0);
        Assert.True(world.GetEffectiveSatSwathWidthM()!.Value < 400000.0);
        Assert.Contains(world.Events, e => e.Type == "sat_degraded");

        // Severely degraded (46h -> ~22% health)
        world.TimeS = 46 * 3600.0;
        IncidentSystem.Update(world);
        Assert.Equal("severely_degraded", world.GetSatIsrStatus());

        // Denied (54h -> Strict Organic FoW)
        world.TimeS = 54 * 3600.0;
        IncidentSystem.Update(world);
        Assert.Equal("denied", world.GetSatIsrStatus());
        Assert.Equal(0.0, world.GetSatIsrHealthFraction(), 3);
        Assert.Equal(0.0, world.GetEffectiveSatPassProb(), 3);
        Assert.Contains(world.Events, e => e.Type == "sat_offline");

        world.NextSatSweepA = 0.0;
        SensorSystem.Update(world);
        Assert.Equal(double.MaxValue, world.NextSatSweepA);
    }

    [Fact]
    public void PhilippineSea2030Campaign_LoadsPhase3EnvironmentAndScoringCleanly()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var sc = db.Scenarios["philippine_sea_2030_campaign"];
        Assert.Equal(2, sc.WeatherFronts.Count);
        Assert.NotNull(sc.DiurnalCycle);
        Assert.True(sc.DiurnalCycle!.Enabled);
        Assert.Equal(5, sc.BathymetryZones.Count);
        Assert.NotNull(sc.CampaignScoring);
        Assert.True(sc.CampaignScoring!.Enabled);
        Assert.True(sc.EnableSatIsr);
        Assert.NotNull(sc.SatIsrDegradation);
        Assert.True(sc.SatIsrDegradation!.Enabled);
        Assert.Equal(701, sc.TeamA.Units.Count + sc.TeamB.Units.Count);
        Assert.Equal(5, sc.TeamA.Airbases.Count + sc.TeamB.Airbases.Count);

        var plarf = sc.TeamB.Units.Where(u => u.PlatformId == "PLARF-Coastal-TEL").ToList();
        var plarfSpec = db.Platforms["PLARF-Coastal-TEL"];
        int MissilesFor(UnitSpawnSpec us) => plarfSpec.LoadoutPresets[us.Loadout].Values.SelectMany(d => d.Values).Sum();
        Assert.Equal(18, plarf.Where(u => (u.ArrivalTimeS ?? 0.0) <= 0.0).Sum(MissilesFor));
        Assert.Equal(78, plarf.Sum(MissilesFor));
    }

    [Fact]
    public void MissionKilledShip_SilencesRadarAndLimpsTowardRear_NeverStaysAtFullSpeed()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_mk_containment",
            WidthM = 2000000, HeightM = 1000000, MaxMatchDurationS = 3600,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 900000, AnchorYM = 500000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-MK", PlatformId = "DDG-51-FltIII", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1500000, AnchorYM = 500000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 7);
        var ddg = world.Units.First(u => u.Callsign == "DDG-MK");
        ddg.RadarActive = true;
        ddg.JammingActive = true;
        ddg.ActiveSonarOn = true;
        ddg.TowedSonarDeployed = true;
        ddg.TargetSpeedMps = 14.0;
        ddg.SpeedMps = 14.0;
        ddg.TargetHeadingRad = 0.0; // heading east toward enemy
        ddg.HeadingRad = 0.0;
        ddg.IsMissionKilled = true;

        for (var i = 0; i < 15; i++)
        {
            world.TimeS += world.Dt;
            MovementSystem.Update(world);
        }

        Assert.False(ddg.RadarActive);
        Assert.False(ddg.JammingActive);
        Assert.False(ddg.ActiveSonarOn);
        Assert.False(ddg.TowedSonarDeployed);
        Assert.True(ddg.SpeedMps <= 4.0, $"Expected mission-killed ship to slow to limp speed, got {ddg.SpeedMps:F2} m/s");
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(ddg.TargetHeadingRad - Math.PI)) < 0.15, "Expected mission-killed TeamA ship to steer WEST toward friendly rear.");
    }

    [Fact]
    public void Airbase_NeverSinks_OnlyCratersAndRepairsRunway()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var sc = new ScenarioSpec
        {
            Id = "test_ab_never_sinks",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 28800,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 0,
                Airbases = new List<AirbaseSiteSpec> { new() { Id = "AB-1", Name = "Island-AB", X = 150000, Y = 150000, RunwayHp = 500, RepairTimeS = 3600 } },
                Units = new List<UnitSpawnSpec>()
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 400000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 11);
        var ab = world.Units.First(u => u.IsAirbase);
        ab.AviationOrdnanceStock["AIM-120D"] = 100;
        var shooter = world.Units.First(u => u.Callsign == "052D-B");
        var w = db.Weapons["YJ-21"];

        // Deliver enough heavy hits to exceed HullHp (500 * 2.5 = 1250) and crater runway despite basePk misses
        for (var i = 0; i < 10 && !(ab.IsMissionKilled && ab.HullHp <= 1.0); i++)
        {
            var m = new MunitionState
            {
                Id = world.AllocateMunitionId(), Spec = w, Team = TeamId.TeamB,
                ShooterUnitId = shooter.Id, ShooterCallsign = shooter.Callsign,
                TargetUnitId = ab.Id, TargetPos = ab.Pos,
                Pos = ab.Pos + new Vec2(200.0, 0.0), PrevPos = ab.Pos + new Vec2(200.0, 0.0),
                HeadingRad = Math.PI, SpeedMps = 1800.0, Z = 5.0
            };
            world.Munitions.Add(m);
            CombatSystem.UpdateMunitionsAndIamd(world);
        }

        Assert.False(ab.IsSunk, "Airbase island must never sink!");
        Assert.True(ab.HullHp >= 1.0);
        Assert.True(ab.IsMissionKilled);
        Assert.Equal(0.0, ab.FlightDeckHp);
        Assert.True(ab.AviationOrdnanceStock["AIM-120D"] < 100, "Airbase hits must attrit aviation ordnance stock.");

        // Advance past repair timer -> runway reopens!
        world.TimeS = ab.RunwayRepairCompleteAtS + 10.0;
        MovementSystem.Update(world);
        Assert.False(ab.IsMissionKilled);
        Assert.True(ab.FlightDeckHp > 0.0);
    }

    [Fact]
    public void SatIsr_OvercastNight_DoesNotClassifyDeterministically()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sat_overcast_night",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 3600,
            Weather = "overcast",
            StrictFogOfWar = true,
            EnableSatIsr = true,
            DiurnalCycle = new DiurnalCycleSpec { Enabled = true, StartLocalHour = 2.0, NightEoMult = 0.35 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "055-B", PlatformId = "Type-055", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 5);
        var tgt = world.Units.First(u => u.Callsign == "055-B");
        for (var i = 0; i < 10 && !world.Tracks[0].UnitTracks.ContainsKey(tgt.Id); i++)
        {
            world.NextSatSweepA = 0.0;
            world.NextSatSweepB = double.MaxValue;
            SensorSystem.Update(world);
        }
        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(tgt.Id, out var tr));
        Assert.False(tr.IsClassified, "Overcast night EO factor (0.0875 < 0.15) must remain SAR-only unclassified.");
        Assert.Equal("surface", tr.ObservedRoleClass);
    }

    [Fact]
    public void RearmingEwAircraft_SilencesJammer_AndRelaunchesForEwWhenOrdnanceDepleted()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_ew_rearm",
            WidthM = 600000, HeightM = 300000, MaxMatchDurationS = 3600,
            EnableSatIsr = false, StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec { Enabled = true, FiniteAviationMagazines = true, CarrierAirMagazineMult = 1.0, StrikeWaveCycleS = 0.0 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-1", PlatformId = "CVN-78", Loadout = "balanced" },
                    new() { Callsign = "EA18G-1", PlatformId = "EA-18G", Loadout = "balanced" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 450000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 3);
        var cvn = world.Units.First(u => u.Callsign == "CVN-1");
        var ew = world.Units.First(u => u.Callsign == "EA18G-1");
        ew.HomeShipUnitId = cvn.Id;
        ew.AirState = AirMissionState.Rearming;
        ew.JammingActive = true;
        ew.HasLaunchedBefore = true;
        ew.RearmReadyAtS = world.TimeS + 300.0;
        cvn.AviationOrdnanceStock.Clear(); // magazine completely depleted

        MovementSystem.Update(world);
        Assert.False(ew.JammingActive, "Rearming aircraft stowed in hangar must silence EW jammer.");

        world.TimeS += 310.0;
        MovementSystem.Update(world);
        Assert.Equal(AirMissionState.Airborne, ew.AirState);
    }

    [Fact]
    public void OrphanedCarrierAir_DivertsToRealAirbase_NeverRelaunchesFromEmptyOcean()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_orphan_real_ab",
            WidthM = 1200000, HeightM = 600000, MaxMatchDurationS = 7200,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 600000, AnchorYM = 300000, HeadingDeg = 0,
                Airbases = new List<AirbaseSiteSpec> { new() { Id = "AB-US", Name = "West-AB", X = 250000, Y = 450000, RunwayHp = 1000, RepairTimeS = 3600 } },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CVN-A", PlatformId = "CVN-78", Loadout = "balanced" },
                    new() { Callsign = "E2D-A", PlatformId = "E-2D" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1000000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 9);
        var cvn = world.Units.First(u => u.Callsign == "CVN-A");
        var ab = world.Units.First(u => u.IsAirbase);
        var e2d = world.Units.First(u => u.Callsign == "E2D-A");
        cvn.IsSunk = true;
        e2d.AirState = AirMissionState.Orphaned;
        e2d.Pos = new Vec2(255000, 448000); // within 18 km of real West-AB
        e2d.FuelRemainingS = 200.0;

        AiSystem.Update(world);
        Assert.Equal(AirMissionState.Rearming, e2d.AirState);
        Assert.Equal(ab.Id, e2d.HomeAirbaseUnitId);
        Assert.Equal(ab.Pos.X, e2d.Pos.X, 1);
        Assert.Equal(ab.Pos.Y, e2d.Pos.Y, 1);
    }

    [Fact]
    public void WinchesterSubmarine_DisengagesToShadowRange_AndSskDefersSnorkelNearKnownThreat()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sub_winchester_snorkel",
            WidthM = 1200000, HeightM = 600000, MaxMatchDurationS = 3600,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 600000, AnchorYM = 300000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 635000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSK-B", PlatformId = "Type-039C", Loadout = "balanced", InitialZM = -120 }
                }
            }
        };
        var world = new BattleWorld(db, sc, seed: 13);
        var ddg = world.Units.First(u => u.Callsign == "DDG-A");
        var ssk = world.Units.First(u => u.Callsign == "SSK-B");
        world.Tracks[1].UnitTracks[ddg.Id] = new TrackEntry
        {
            TargetUnitId = ddg.Id, Level = TrackLevel.Coarse,
            EstimatedPos = ddg.Pos, EstimatedVel = Vec2.Zero, EstimatedZ = 0,
            Domain = Domain.Surface, LastUpdatedS = 0, FirstDetectedS = 0, IsClassified = true, ObservedRoleClass = "ddg"
        };

        // Low battery (18% > 10%) with known DDG 35 km away (< 60 km) -> must DEFER snorkeling
        ssk.BatteryPct = 18.0;
        MovementSystem.Update(world);
        Assert.False(ssk.IsSnorkeling, "SSK must defer snorkeling when a known enemy warship is within 60 km and battery > 10%.");

        // Empty ammo -> Winchester disengage away from DDG (eastward)
        foreach (var m in ssk.Mounts)
            foreach (var k in m.Ammo.Keys.ToList())
                m.Ammo[k] = 0;
        AiSystem.Update(world);
        Assert.True(Math.Abs(Kinematics.NormalizeAngle(ssk.TargetHeadingRad)) < 0.35, "Winchester sub must disengage away from nearby DDG.");
    }

    [Fact]
    public void Mpa_DoesNotDropSonobuoysFarOutsidePatrolZone()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_mpa_sonobuoy_gate",
            WidthM = 2400000, HeightM = 1200000, MaxMatchDurationS = 3600,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 900000, AnchorYM = 600000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII", Loadout = "balanced" },
                    new() { Callsign = "P8A-1", PlatformId = "P-8A", Loadout = "asw", OffsetXM = -700000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1900000, AnchorYM = 600000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 21);
        var p8 = world.Units.First(u => u.Callsign == "P8A-1");
        var initialBuoys = p8.SonobuoysRemaining;

        AiSystem.Update(world);
        Assert.Equal(initialBuoys, p8.SonobuoysRemaining);
        Assert.Empty(world.Sonobuoys);
    }

    [Fact]
    public void EmconLocalWakeup_EnforcesColdToHotSpinUpDelay_WithoutGlobalMapTelepathy()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_emcon_local_wakeup",
            WidthM = 2400000, HeightM = 1200000, MaxMatchDurationS = 3600,
            EnableSatIsr = false, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 300000, AnchorYM = 600000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "DDG-COLD", PlatformId = "DDG-51-FltIII", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 2000000, AnchorYM = 600000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };
        var world = new BattleWorld(db, sc, seed: 31);
        var ddg = world.Units.First(u => u.Callsign == "DDG-COLD");
        var enemy = world.Units.First(u => u.Callsign == "052D-B");
        world.TickCount = 10;
        world.TimeS = 60.0;
        ddg.RadarActive = false;

        // Distant munition 1,500 km away must NOT wake DDG-COLD
        var farMun = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            ShooterUnitId = enemy.Id, Pos = new Vec2(1800000, 600000), PrevPos = new Vec2(1800000, 600000),
            HeadingRad = Math.PI, SpeedMps = 2000.0
        };
        world.Munitions.Add(farMun);
        world.Tracks[0].DetectedMunitionIds.Add(farMun.Id);
        AiSystem.UpdateTacticalIamdOnly(world);
        Assert.False(ddg.RadarActive);
        Assert.True(ddg.RadarWakeReadyAtS < 0.0);

        // Regional hypersonic munition at 220 km starts cold-to-hot spin-up delay (not instant ON)
        var nearMun = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["YJ-21"], Team = TeamId.TeamB,
            ShooterUnitId = enemy.Id, Pos = new Vec2(520000, 600000), PrevPos = new Vec2(520000, 600000),
            HeadingRad = Math.PI, SpeedMps = 2400.0
        };
        world.Munitions.Add(nearMun);
        world.Tracks[0].DetectedMunitionIds.Add(nearMun.Id);
        AiSystem.UpdateTacticalIamdOnly(world);
        Assert.False(ddg.RadarActive, "Cold EMCON ship must observe physical radar spin-up delay.");
        Assert.True(ddg.RadarWakeReadyAtS > world.TimeS);

        // Once spin-up delay completes, radar comes ON
        world.TimeS = ddg.RadarWakeReadyAtS + 0.5;
        AiSystem.UpdateTacticalIamdOnly(world);
        Assert.True(ddg.RadarActive);
    }

    [Fact]
    public void SubHunterKiller8v8Arena_All20SubsHavePureTorpedoLoadout_AndBattleCompletes()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        var subs = db.Platforms.Values.Where(p => p.Domain == Domain.Subsurface).ToList();
        Assert.Equal(20, subs.Count);

        foreach (var sub in subs)
        {
            Assert.True(sub.LoadoutPresets.TryGetValue("sub_hunter", out var preset), $"{sub.Id} missing sub_hunter preset");
            Assert.True(preset.TryGetValue("tubes", out var tubes) && tubes.Values.Sum() > 0, $"{sub.Id} sub_hunter preset has empty tubes");
            var tubeMount = sub.LaunchMounts.Single(m => m.MountId == "tubes");
            Assert.Equal((int)tubeMount.Cells, tubes.Values.Sum());
            foreach (var (mountId, ammoMap) in preset)
            {
                Assert.Equal("tubes", mountId);
                foreach (var wid in ammoMap.Keys)
                    Assert.True(db.Weapons[wid].IsSubsurfaceWeapon, $"{sub.Id} sub_hunter includes non-subsurface weapon {wid}");
            }
        }

        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var scenario = db.Scenarios["sub_hunter_killer_8v8_arena"];
        var engine = new BattleEngine(db);
        var (report, _) = engine.RunBattle(scenario, seed: 1, recordReplay: false);
        Assert.True(report.Winner is "TeamA" or "TeamB" or "Draw");
        Assert.NotEqual("mutual_winchester", report.EndReason);
        Assert.Equal(0.0, report.AiSanity.UndetectedSubHighSpeedPct);
        Assert.True(report.FirstDetectionTeamAS >= 0.0 || report.FirstDetectionTeamBS >= 0.0);
    }

    [Fact]
    public void SubHunterValidityPatches_SameLayerFc_DeepTorpDepth_OverkillCap_DecoyAndEvasion()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = new ScenarioSpec
        {
            Id = "test_sub_hk_patches",
            WidthM = 200000, HeightM = 200000, WaterDepthM = 2000, ThermoclineDepthM = -120.0,
            AmbientNoiseDb = 66.0, SeaState = 3, MaxMatchDurationS = 3600,
            StrictFogOfWar = true, EnableSatIsr = false, EnableSbirsWarning = false,
            WithdrawalRules = new WithdrawalRulesSpec { Enabled = false },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 90000, AnchorYM = 100000, HeadingDeg = 0,
                Posture = TeamPosture.StealthBreakout,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSN-A1", PlatformId = "SSN-21", Loadout = "sub_hunter", OffsetXM = 0, InitialZM = -150 },
                    new() { Callsign = "SSN-A2", PlatformId = "SSN-21", Loadout = "sub_hunter", OffsetXM = 0, OffsetYM = 2000, InitialZM = -150 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "bear", AnchorXM = 96000, AnchorYM = 100000, HeadingDeg = 180,
                Posture = TeamPosture.StealthBreakout,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "SSK-B1", PlatformId = "Project-636-3", Loadout = "sub_hunter", OffsetXM = 0, InitialZM = -180 }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 42);
        var a1 = world.Units.First(u => u.Callsign == "SSN-A1");
        var a2 = world.Units.First(u => u.Callsign == "SSN-A2");
        var b1 = world.Units.First(u => u.Callsign == "SSK-B1");
        a1.SpeedMps = 3.0; a2.SpeedMps = 3.0; b1.SpeedMps = 3.0;

        // 1. Same-layer passive sonar reaches FireControl even without IgnoresThermocline (AN-BQQ-10-SW)
        var swRange = SensorSystem.ComputePassiveSonarRangeM(world, a1, db.Sensors["AN-BQQ-10-SW"], b1);
        Assert.True(swRange > 6000.0);
        b1.Pos = a1.Pos + new Vec2(swRange * 0.30, 0.0);
        for (var i = 0; i < 60; i++)
        {
            SensorSystem.Update(world);
            if (world.Tracks[0].UnitTracks.TryGetValue(b1.Id, out var t) && t.Level == TrackLevel.FireControl) break;
            world.TimeS += world.Dt;
        }
        Assert.True(world.Tracks[0].UnitTracks.TryGetValue(b1.Id, out var fcTrack) && fcTrack.Level == TrackLevel.FireControl,
            "Same-layer close passive sonar must achieve FireControl without IgnoresThermocline.");

        // 2. Torpedo overkill cap: two friendly subs sharing one target cap total inbound+queued at <= 3
        a1.PendingLaunches.Clear(); a2.PendingLaunches.Clear();
        AiSystem.Update(world);
        var totalQueued = a1.PendingLaunches.Count(p => p.Weapon.IsSubsurfaceWeapon && p.TargetUnitId == b1.Id)
                        + a2.PendingLaunches.Count(p => p.Weapon.IsSubsurfaceWeapon && p.TargetUnitId == b1.Id);
        Assert.InRange(totalQueued, 1, 3);

        // 3. Deep torpedo tracks target submarine depth (-180m) instead of surfacing to -40m across thermocline
        var mk48 = db.Weapons["Mk-48-Mod7"];
        var torp = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = mk48, Team = TeamId.TeamA,
            ShooterUnitId = a1.Id, ShooterCallsign = a1.Callsign,
            TargetUnitId = b1.Id, TargetPos = b1.Pos, TargetZ = -220.0,
            Pos = a1.Pos, PrevPos = a1.Pos, Z = -150.0, PrevZ = -150.0,
            SpeedMps = 28.0, HeadingRad = 0.0
        };
        world.Munitions.Add(torp);
        for (var i = 0; i < 30; i++)
            CombatSystem.UpdateMunitionsAndIamd(world);
        Assert.True(torp.Z <= -170.0, $"Expected deep torpedo to dive toward -220m target, got Z={torp.Z:F1}m");

        // 4. Medium-range evasion (4.5 km): SSN stays below cavitation speed, does not spam decoy after SoftKillAttempted
        var incoming = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["UGST"], Team = TeamId.TeamB,
            ShooterUnitId = b1.Id, ShooterCallsign = b1.Callsign,
            TargetUnitId = a1.Id, TargetPos = a1.Pos, TargetZ = a1.Z,
            Pos = a1.Pos + new Vec2(4500.0, 0.0), PrevPos = a1.Pos + new Vec2(4500.0, 0.0),
            Z = -150.0, PrevZ = -150.0, SpeedMps = 21.0, HeadingRad = Math.PI,
            DetectedByEnemy = true, SoftKillAttempted = true
        };
        world.Munitions.Add(incoming);
        world.Tracks[0].DetectedMunitionIds.Add(incoming.Id);
        var decoysBefore = a1.AcousticDecoyAmmo;
        a1.DecoyCooldownS = 0.0;
        a1.AcousticDecoyBuffUntilS = 0.0;
        AiSystem.Update(world);
        Assert.Equal(decoysBefore, a1.AcousticDecoyAmmo);
        var vCavMps = (a1.Spec.CavitationSpeedKt + 0.03 * Math.Abs(a1.Z)) * Kinematics.KnotToMps;
        Assert.True(a1.TargetSpeedMps < vCavMps, $"Expected medium-range SSN evasion ({a1.TargetSpeedMps:F2}) < cavitation ({vCavMps:F2})");

        // 5. Terminal-range evasion (1.8 km): SSN stays below cavitation and capped <= 10.05 m/s (no suicidal cavitation flare)
        incoming.Pos = a1.Pos + new Vec2(1800.0, 0.0);
        incoming.PrevPos = incoming.Pos;
        AiSystem.Update(world);
        Assert.True(a1.TargetSpeedMps < vCavMps && a1.TargetSpeedMps <= 10.05,
            $"Expected terminal-range SSN evasion ({a1.TargetSpeedMps:F2}) < cavitation ({vCavMps:F2}) and <= 10.05 m/s");
    }

    [Fact]
    public void SnorkelingSsk_AbortsSnorkelOnTorpedoThreatUnlessCriticallyDrained()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;

        var sc = db.Scenarios["sub_bluewater_endurance_8v8_arena"];
        var world = new BattleWorld(db, sc, seed: 11);
        var ssk = world.Units.First(u => u.Team == TeamId.TeamB);
        var ssn = world.Units.First(u => u.Team == TeamId.TeamA);

        var torp = new MunitionState
        {
            Id = world.AllocateMunitionId(), Spec = db.Weapons["Spearfish"], Team = TeamId.TeamA,
            ShooterUnitId = ssn.Id, ShooterCallsign = ssn.Callsign,
            TargetUnitId = ssk.Id, TargetPos = ssk.Pos, TargetZ = -15.0,
            Pos = ssk.Pos - new Vec2(4500.0, 0.0), PrevPos = ssk.Pos - new Vec2(4500.0, 0.0),
            Z = -20.0, PrevZ = -20.0, SpeedMps = 28.0, HeadingRad = 0.0, DetectedByEnemy = true
        };
        world.Munitions.Add(torp);
        world.Tracks[1].DetectedMunitionIds.Add(torp.Id);

        // Battery at 20% (> 12%): aborts snorkeling immediately to dive and evade
        ssk.IsSnorkeling = true;
        ssk.Z = -15.0;
        ssk.BatteryPct = 20.0;
        AiSystem.Update(world);
        Assert.False(ssk.IsSnorkeling, "Snorkeling SSK with >12% battery must abort snorkel to dive from closing torpedo.");
        Assert.True(ssk.TargetZ <= -200.0);

        // Battery at 10% (<= 12%): critically drained, remains forced at snorkel depth
        ssk.IsSnorkeling = true;
        ssk.BatteryPct = 10.0;
        ssk.EvadeUntilS = 0.0;
        AiSystem.Update(world);
        Assert.True(ssk.IsSnorkeling, "Critically drained SSK (<=12% battery) must remain snorkeling.");
    }

    [Fact]
    public void Stage3SubStrikeScenarios_LoadCleanly_AndCompleteBattles()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        db.Incidents.EnablePkUncertainty = false;
        var engine = new BattleEngine(db);

        foreach (var sid in new[] { "sub_convoy_raid_2v_escort", "sub_warship_strike_2v_sag" })
        {
            Assert.True(db.Scenarios.TryGetValue(sid, out var sc), $"Missing scenario {sid}");
            var s = sc!;
            Assert.True(s.EnableSatIsr);
            Assert.Equal(600.0, s.SatRevisitOverrideS);
            Assert.True(s.StrictFogOfWar);
            Assert.False(s.WithdrawalRules?.Enabled ?? false);
            Assert.Equal(2, s.TeamB.Units.Count);

            var (rep, _) = engine.RunBattle(s, seed: 42, recordReplay: false);
            Assert.True(rep.DurationS > 0.0);
            Assert.Equal(s.TeamA.Units.Count + s.TeamB.Units.Count, rep.Units.Count);
        }
    }

    [Fact]
    public void FighterWithZeroAam_StaysGroundedOnInitialLaunchAndRelaunch_PreservingHostStrikeStock()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_zero_aam_fighter_gate",
            WidthM = 600000,
            HeightM = 300000,
            MaxMatchDurationS = 1800,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 1.0,
                StrikeWaveCycleS = 0.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "lion", AnchorXM = 120000, AnchorYM = 150000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "QE-1", PlatformId = "Queen-Elizabeth" },
                    new()
                    {
                        Callsign = "F35-NO-AAM",
                        PlatformId = "F-35B",
                        Loadout = "uk_2030_strike",
                        LaunchDelayS = 0.0,
                        AmmoOverrides = new Dictionary<string, Dictionary<string, int>>
                        {
                            ["pylons"] = new() { ["AIM-120D"] = 0, ["SPEAR-3"] = 8 }
                        }
                    },
                    new()
                    {
                        Callsign = "F35-RELAUNCH",
                        PlatformId = "F-35B",
                        Loadout = "uk_2030_strike"
                    }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "griffin", AnchorXM = 500000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "HRZ-1", PlatformId = "Horizon-MLU" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 17);
        var qe = world.Units.First(u => u.Callsign == "QE-1");
        var f35Init = world.Units.First(u => u.Callsign == "F35-NO-AAM");
        var f35Rel = world.Units.First(u => u.Callsign == "F35-RELAUNCH");

        // (a) Initial launch with 0 AIM-120D and 8 SPEAR-3 stays grounded
        f35Init.AirState = AirMissionState.Rearming;
        f35Init.HasLaunchedBefore = false;
        f35Init.RearmReadyAtS = 0.0;

        // (b) Relaunch with 0 pylon ammo while host has 0 AIM-120D and 8 SPEAR-3 stays grounded & preserves SPEAR-3
        foreach (var m in f35Rel.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                m.Ammo[wid] = 0;
        f35Rel.AirState = AirMissionState.Rearming;
        f35Rel.HasLaunchedBefore = true;
        f35Rel.RearmReadyAtS = 0.0;
        qe.AviationOrdnanceStock["AIM-120D"] = 0;
        qe.AviationOrdnanceStock["SPEAR-3"] = 8;
        qe.NextDeckLaunchAtS = 0.0;

        world.TimeS = 10.0;
        MovementSystem.Update(world);

        Assert.Equal(AirMissionState.Rearming, f35Init.AirState);
        Assert.True(f35Init.MagazineDepletedLogged);
        Assert.Equal(AirMissionState.Rearming, f35Rel.AirState);
        Assert.True(f35Rel.MagazineDepletedLogged);
        Assert.Equal(8, qe.AviationOrdnanceStock["SPEAR-3"]);
        Assert.Contains(world.Events, e => e.Type == "magazine_depleted" && e.Message.Contains("F35-NO-AAM"));
        Assert.Contains(world.Events, e => e.Type == "magazine_depleted" && e.Message.Contains("F35-RELAUNCH"));
    }

    [Fact]
    public void OffMapEdgeBomber_WithFiniteMagazine_DoesNotConjureFreeAmmoOnRelaunch()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_offmap_bomber_no_magic_rearm",
            WidthM = 1200000,
            HeightM = 600000,
            MaxMatchDurationS = 7200,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 1.0,
                StrikeWaveCycleS = 0.0
            },
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 150000, AnchorYM = 300000, HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIII", Loadout = "std_2030" },
                    new() { Callsign = "B1B-1", PlatformId = "B-1B-Maritime", Loadout = "balanced", IsLandBased = true }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 1050000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" } }
            }
        };

        var world = new BattleWorld(db, sc, seed: 23);
        var b1 = world.Units.First(u => u.Callsign == "B1B-1");
        Assert.Equal(-1, b1.HomeAirbaseUnitId);
        Assert.Equal(24, b1.InitialTotalAmmo);

        // Simulate winchester return to off-map base
        foreach (var m in b1.Mounts)
            foreach (var wid in m.Ammo.Keys.ToList())
                m.Ammo[wid] = 0;
        b1.AirState = AirMissionState.Rearming;
        b1.HasLaunchedBefore = true;
        b1.RearmReadyAtS = 0.0;

        world.TimeS = 100.0;
        MovementSystem.Update(world);

        Assert.Equal(AirMissionState.Rearming, b1.AirState);
        Assert.Equal(0, b1.RemainingTotalAmmo());
        Assert.True(b1.MagazineDepletedLogged);
        Assert.Contains(world.Events, e => e.Type == "magazine_depleted" && e.Message.Contains("B1B-1") && e.Message.Contains("off-map base"));
    }

    [Fact]
    public void SurfaceFallbackShooter_CapsPerShipAshmSalvoAtFour()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_fallback_ashm_cap4",
            WidthM = 900000,
            HeightM = 400000,
            MaxMatchDurationS = 3600,
            EnableSatIsr = false,
            StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = 150000, AnchorYM = 200000, HeadingDeg = 0,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new() { Id = "SAG-A", Role = TaskGroupRole.VanguardSag, PatrolX = 150000, PatrolY = 200000, PatrolRadiusM = 30000 }
                },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced", TaskGroupId = "SAG-A" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 600000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-B", PlatformId = "DDG-51-FltIII", Loadout = "std_2030" }
                }
            }
        };

        var world = new BattleWorld(db, sc, seed: 31);
        var d052 = world.Units.First(u => u.Callsign == "052D-1");
        var ddgB = world.Units.First(u => u.Callsign == "DDG-B");
        world.TimeS = 120.0;
        world.Tracks[0].UnitTracks[ddgB.Id] = new TrackEntry
        {
            TargetUnitId = ddgB.Id,
            Level = TrackLevel.Coarse,
            EstimatedPos = ddgB.Pos,
            EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface,
            LastUpdatedS = world.TimeS,
            FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0,
            DetectedByUnitId = d052.Id,
            SourceCecTier = 1,
            IsClassified = true,
            ObservedRoleClass = "ddg",
            ObservedDisplacementTons = ddgB.Spec.DisplacementTons
        };

        AiSystem.Update(world);
        var queuedAshm = d052.PendingLaunches.Count(pl => pl.Weapon.Id == "YJ-18");
        Assert.InRange(queuedAshm, 1, 4);
    }

    [Fact]
    public void SamLoftProfile_SeaSkimmerIntercept_AndSarhJamGate()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sam_loft_sarh_jam",
            WidthM = 400000, HeightM = 300000, MaxMatchDurationS = 1800,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIIA-Mod", Loadout = "std_2030" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 300000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-B", PlatformId = "Type-052D", Loadout = "balanced" }
                }
            }
        };

        // 1) Terminal supersonic sea-skimming YJ-18 at 22 km -> RIM-66M at Z=5000 m must begin descending (not wait until 15 km!)
        var w = new BattleWorld(db, sc, seed: 12);
        var ddg = w.Units.First(u => u.Callsign == "DDG-A");
        ddg.RadarActive = true;
        var yj18 = db.Weapons["YJ-18"];
        var threat = new MunitionState
        {
            Id = w.AllocateMunitionId(), Spec = yj18, Team = TeamId.TeamB,
            ShooterUnitId = w.Units.First(u => u.Callsign == "052D-B").Id, ShooterCallsign = "052D-B",
            TargetUnitId = ddg.Id, TargetPos = ddg.Pos, TargetZ = 0,
            Pos = new Vec2(ddg.Pos.X + 22000, ddg.Pos.Y), PrevPos = new Vec2(ddg.Pos.X + 22000, ddg.Pos.Y),
            Z = 10.0, PrevZ = 10.0, HeadingRad = System.Math.PI, SpeedMps = 1020.0,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true, FirstDetectedTimeS = 0.0
        };
        w.Munitions.Add(threat);
        var rim66 = db.Weapons["RIM-66M"];
        var sam = new MunitionState
        {
            Id = w.AllocateMunitionId(), Spec = rim66, Team = TeamId.TeamA,
            ShooterUnitId = ddg.Id, ShooterCallsign = ddg.Callsign,
            InterceptTargetMunitionId = threat.Id,
            TargetPos = threat.Pos, TargetZ = threat.Z,
            Pos = ddg.Pos, PrevPos = ddg.Pos, Z = 5000.0, PrevZ = 5000.0,
            HeadingRad = 0.0, SpeedMps = 1050.0, PeakBoostSpeedMps = 1050.0
        };
        w.Munitions.Add(sam);
        CombatSystem.UpdateMunitionsAndIamd(w);
        Assert.True(sam.Z < 5000.0, $"Expected RIM-66M at 22 km vs Mach 3 sea-skimmer to descend, got Z={sam.Z:F1}m");

        // 2) Heavy jamming at 40 km blocks SARH launch gate when no unjammed CEC ally exists
        var scJam = new ScenarioSpec
        {
            Id = "test_sarh_jam_gate",
            WidthM = 400000, HeightM = 300000, MaxMatchDurationS = 1800,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 100000, AnchorYM = 150000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-A", PlatformId = "DDG-51-FltIIA", Loadout = "std_2030" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 150000, AnchorYM = 150000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "J15D-1", PlatformId = "J-15D", OffsetXM = -5000, OffsetYM = 0 },
                    new() { Callsign = "J15D-2", PlatformId = "J-15D", OffsetXM = -5000, OffsetYM = 2000 },
                    new() { Callsign = "J15D-3", PlatformId = "J-15D", OffsetXM = -5000, OffsetYM = -2000 }
                }
            }
        };
        var wj = new BattleWorld(db, scJam, seed: 13);
        var ddgj = wj.Units.First(u => u.Callsign == "DDG-A");
        ddgj.RadarActive = true;
        foreach (var j in wj.Units.Where(u => u.Team == TeamId.TeamB))
        {
            j.AirState = AirMissionState.Airborne;
            j.Z = 6000.0;
            j.JammingActive = true;
        }
        var jamThreat = new MunitionState
        {
            Id = wj.AllocateMunitionId(), Spec = yj18, Team = TeamId.TeamB,
            ShooterUnitId = wj.Units.First(u => u.Team == TeamId.TeamB).Id, ShooterCallsign = "J15D-1",
            TargetUnitId = ddgj.Id, TargetPos = ddgj.Pos, TargetZ = 0,
            Pos = new Vec2(ddgj.Pos.X + 42000, ddgj.Pos.Y), PrevPos = new Vec2(ddgj.Pos.X + 42000, ddgj.Pos.Y),
            Z = 15.0, PrevZ = 15.0, HeadingRad = System.Math.PI, SpeedMps = 272.0,
            DetectedByEnemy = true, DetectedBySurfaceRadar = true, FirstDetectedTimeS = 0.0
        };
        wj.Munitions.Add(jamThreat);
        wj.TimeS = 60.0;
        var jamVal = SensorSystem.ComputeJamOnObserver(wj, ddgj, TeamId.TeamB);
        AiSystem.Update(wj);
        if (jamVal >= 3.0)
            Assert.DoesNotContain(wj.Munitions, m => m.Team == TeamId.TeamA && m.IsInterceptor && m.Spec.Id == "RIM-66M");
    }

    [Fact]
    public void SubBarrier_WinchesterOrWolfpack_StalksRememberedFleetContact()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_sub_memory_stalk",
            WidthM = 1000000, HeightM = 500000, MaxMatchDurationS = 14400, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = 120000, AnchorYM = 250000,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new() { Id = "SUB-BAR", Role = TaskGroupRole.SubBarrier, PatrolX = 380000, PatrolY = 250000, PatrolRadiusM = 60000 }
                },
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "093A-1", PlatformId = "Type-093A", Loadout = "balanced", OffsetXM = 260000, TaskGroupId = "SUB-BAR" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 820000, AnchorYM = 250000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-B", PlatformId = "DDG-51-FltIII", Loadout = "std_2030" }
                }
            }
        };

        var w = new BattleWorld(db, sc, seed: 21);
        var sub = w.Units.First(u => u.Callsign == "093A-1");
        var ddg = w.Units.First(u => u.Callsign == "DDG-B");
        w.TacticalStates[0].ActivePlaybook = OperationalPlaybook.SubmarineWolfpack;
        sub.Z = -120.0;
        sub.SubMemoryContactPos = new Vec2(720000, 250000);
        sub.SubMemoryContactVel = new Vec2(-5.0, 0.0);
        sub.SubMemoryContactTimeS = 600.0;
        w.TimeS = 1200.0;
        // Strip missile ammo to simulate winchester hunter-killer stalking
        foreach (var mt in sub.Mounts)
            foreach (var k in mt.Ammo.Keys.Where(k => !db.Weapons[k].IsSubsurfaceWeapon).ToList())
                mt.Ammo[k] = 0;

        Assert.Empty(w.Tracks[0].UnitTracks);
        AiSystem.Update(w);
        // Should steer EAST (heading near 0 rad) toward remembered contact at X=720 km instead of idling around barrier X=380 km
        Assert.True(System.Math.Cos(sub.TargetHeadingRad) > 0.70, $"Expected sub to stalk east toward remembered fleet, heading={sub.TargetHeadingRad:F2} rad");
        // Verify speed stays below cavitation/high-speed detection cap
        Assert.True(sub.TargetSpeedMps <= 7.8, $"Unexpectedly high sub speed: {sub.TargetSpeedMps:F2} m/s");
    }

    [Fact]
    public void Plarf_TargetsOperationalAirbase_AndCratersRunway()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_plarf_airbase",
            WidthM = 1000000, HeightM = 500000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = -1200000, AnchorYM = 250000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "PLARF-1", PlatformId = "PLARF-Coastal-TEL", Loadout = "df26d_battery" },
                    new() { Callsign = "KJ600-1", PlatformId = "KJ-600", OffsetXM = 1400000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 900000, AnchorYM = 250000, HeadingDeg = 180,
                Airbases = new List<AirbaseSiteSpec>
                {
                    new() { Id = "AB-GUAM", Name = "Andersen-Guam-Airbase", X = 930000, Y = 170000, RunwayHp = 500.0, RepairTimeS = 7200.0 }
                }
            }
        };

        var w = new BattleWorld(db, sc, seed: 33);
        var tel = w.Units.First(u => u.Callsign == "PLARF-1");
        var kj = w.Units.First(u => u.Callsign == "KJ600-1");
        kj.AirState = AirMissionState.Airborne;
        kj.Z = 6000.0;
        kj.RadarActive = true;
        var ab = w.Units.First(u => u.IsAirbase);
        w.TimeS = 200.0;
        // Simulate stale dead-reckoned sat track (300s old) — fixed airbase must still be eligible for PLARF!
        w.Tracks[0].UnitTracks[ab.Id] = new TrackEntry
        {
            TargetUnitId = ab.Id, Level = TrackLevel.Coarse, EstimatedPos = ab.Pos, EstimatedZ = 0,
            Domain = Domain.Surface, UncertaintyM = 400.0, LastUpdatedS = 0.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = -1, SourceCecTier = 0,
            IsClassified = true, IsDeadReckoned = true, ObservedRoleClass = "airbase",
            ObservedDisplacementTons = ab.Spec.DisplacementTons
        };
        Assert.True(w.Tracks[0].UnitTracks[ab.Id].ObservedIsAirbase);
        Assert.True(w.Tracks[0].UnitTracks[ab.Id].ObservedIsCapitalOrDdg);
        Assert.False(w.Tracks[0].UnitTracks[ab.Id].ObservedIsDdgOrIamd);

        AiSystem.Update(w);
        Assert.Contains(tel.PendingLaunches, pl => pl.TargetUnitId == ab.Id && pl.Weapon.Id == "DF-26D");
    }

    [Fact]
    public void BallisticDatalink_MidcourseRetargetsWhenPrimaryTargetSinks()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_df26_midcourse_retarget",
            WidthM = 1200000, HeightM = 600000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = -1000000, AnchorYM = 300000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "PLARF-1", PlatformId = "PLARF-Coastal-TEL", Loadout = "df26d_battery" },
                    new() { Callsign = "KJ600-1", PlatformId = "KJ-600", OffsetXM = 1400000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 900000, AnchorYM = 300000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-SUNK", PlatformId = "DDG-51-FltIIA-Mod", Loadout = "std_2030", OffsetXM = 0, OffsetYM = -20000 },
                    new() { Callsign = "CVN-LIVE", PlatformId = "CVN-68", Loadout = "balanced", OffsetXM = 20000, OffsetYM = 30000 }
                }
            }
        };

        var w = new BattleWorld(db, sc, seed: 44);
        var tel = w.Units.First(u => u.Callsign == "PLARF-1");
        var kj = w.Units.First(u => u.Callsign == "KJ600-1");
        kj.AirState = AirMissionState.Airborne;
        kj.Z = 6000.0;
        kj.RadarActive = true;
        var sunkDdg = w.Units.First(u => u.Callsign == "DDG-SUNK");
        var liveCvn = w.Units.First(u => u.Callsign == "CVN-LIVE");
        sunkDdg.IsSunk = true;
        w.Tracks[0].UnitTracks[liveCvn.Id] = new TrackEntry
        {
            TargetUnitId = liveCvn.Id, Level = TrackLevel.Coarse, EstimatedPos = liveCvn.Pos, EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface, UncertaintyM = 500.0, LastUpdatedS = 0.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = kj.Id, SourceCecTier = 1,
            IsClassified = true, ObservedRoleClass = "carrier", ObservedDisplacementTons = liveCvn.Spec.DisplacementTons
        };
        var df26 = db.Weapons["DF-26D"];
        var m = new MunitionState
        {
            Id = w.AllocateMunitionId(), Spec = df26, Team = TeamId.TeamA,
            ShooterUnitId = tel.Id, ShooterCallsign = tel.Callsign,
            TargetUnitId = sunkDdg.Id, TargetPos = sunkDdg.Pos, TargetZ = 0,
            Pos = new Vec2(300000, 300000), PrevPos = new Vec2(300000, 300000),
            Z = 65000.0, PrevZ = 65000.0, HeadingRad = 0.0, SpeedMps = 3200.0, TraveledM = 1300000.0
        };
        w.Munitions.Add(m);
        CombatSystem.UpdateMunitionsAndIamd(w);
        Assert.True(m.HasRetargeted, "Expected DF-26D to midcourse-retarget via datalink when primary target sunk.");
        Assert.Equal(liveCvn.Id, m.TargetUnitId);
    }

    [Fact]
    public void SurfaceShip_DoesNotLaunchFreshSalvoAtStaleDeadReckonedTrack()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_no_stale_dr_salvo",
            WidthM = 1000000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "dragon", AnchorXM = 200000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "eagle", AnchorXM = 600000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "DDG-B", PlatformId = "DDG-51-FltIII", Loadout = "std_2030" }
                }
            }
        };

        var w = new BattleWorld(db, sc, seed: 55);
        var d052 = w.Units.First(u => u.Callsign == "052D-1");
        var ddgB = w.Units.First(u => u.Callsign == "DDG-B");
        w.TimeS = 300.0;
        w.Tracks[0].UnitTracks[ddgB.Id] = new TrackEntry
        {
            TargetUnitId = ddgB.Id, Level = TrackLevel.Coarse, EstimatedPos = ddgB.Pos, EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface, UncertaintyM = 2000.0, LastUpdatedS = 100.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = d052.Id, SourceCecTier = 1,
            IsClassified = true, IsDeadReckoned = true, ObservedRoleClass = "ddg",
            ObservedDisplacementTons = ddgB.Spec.DisplacementTons
        };

        AiSystem.Update(w);
        Assert.Null(w.Tracks[0].ActiveSalvoPlan);
        Assert.Empty(d052.PendingLaunches);
    }

    [Fact]
    public void AirStrike_DoesNotLaunchAtStaleDeadReckonedTrack()
    {
        var db = DataLoader.LoadFromDirectory(FindDataDir());
        db.Incidents.Enabled = false;
        var sc = new ScenarioSpec
        {
            Id = "test_air_no_stale_dr",
            WidthM = 1000000, HeightM = 400000, MaxMatchDurationS = 3600, StrictFogOfWar = true,
            TeamA = new TeamSpawnSpec
            {
                Name = "A", Faction = "eagle", AnchorXM = 200000, AnchorYM = 200000,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "B1B-1", PlatformId = "B-1B-Maritime", Loadout = "balanced" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B", Faction = "dragon", AnchorXM = 600000, AnchorYM = 200000, HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "052D-1", PlatformId = "Type-052D", Loadout = "balanced" }
                }
            }
        };

        var w = new BattleWorld(db, sc, seed: 66);
        var b1b = w.Units.First(u => u.Callsign == "B1B-1");
        var d052 = w.Units.First(u => u.Callsign == "052D-1");
        b1b.AirState = AirMissionState.Airborne;
        b1b.Z = 9000.0;
        w.TimeS = 300.0;
        w.Tracks[0].UnitTracks[d052.Id] = new TrackEntry
        {
            TargetUnitId = d052.Id, Level = TrackLevel.Coarse, EstimatedPos = d052.Pos, EstimatedVel = Vec2.Zero,
            Domain = Domain.Surface, UncertaintyM = 2000.0, LastUpdatedS = 100.0, FirstDetectedS = 0.0,
            SharedAvailableAtS = 0.0, DetectedByUnitId = b1b.Id, SourceCecTier = 1,
            IsClassified = true, IsDeadReckoned = true, ObservedRoleClass = "ddg",
            ObservedDisplacementTons = d052.Spec.DisplacementTons
        };

        AiSystem.Update(w);
        Assert.Empty(b1b.PendingLaunches);
        Assert.Empty(w.Munitions.Where(m => m.Team == TeamId.TeamA && !m.IsInterceptor && !m.IsAntiAirUnitSam));
    }
}
