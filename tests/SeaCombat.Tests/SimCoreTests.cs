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
        Assert.Equal(4, db.Doctrines.Count);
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

        foreach (var sc in db.Scenarios.Values)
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
            EstimatedPos = enemyUsv.Pos, Domain = Domain.Surface, LastUpdatedS = 0
        };
        world.Tracks[0].UnitTracks[enemyDdg.Id] = new TrackEntry
        {
            TargetUnitId = enemyDdg.Id, Level = TrackLevel.FireControl,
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
        Assert.InRange(m1.SoftKillPkMult, 0.78, 0.82); // Chaff only (0.80), NOT chaff * activeRF (0.44)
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
            uavF.Pos = ddgF.Pos + new Vec2(235000, 0);
            uavF.HeadingRad = Math.PI;
            var sFar = new MunitionState
            {
                Id = wf.AllocateMunitionId(), Spec = db.Weapons["RIM-174"], Team = TeamId.TeamA,
                ShooterUnitId = ddgF.Id, TargetUnitId = uavF.Id, IsAntiAirUnitSam = true,
                Pos = uavF.Pos, PrevPos = uavF.Pos, Z = uavF.Z, PrevZ = uavF.Z,
                SpeedMps = 450, TraveledM = 235000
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
        var world = new BattleWorld(db, db.Scenarios["ddg_duel_saturation"], seed: 42);

        var ddg = world.Units.First(u => u.Callsign == "DDG-51-A");
        var t055 = world.Units.First(u => u.Callsign == "055-B");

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

        ddg.IsSunk = true;
        ddg.MissionKillConfirmedAtS = 25.0;
        world.TimeS = 26.0;

        SensorSystem.Update(world);
        AiSystem.Update(world);

        Assert.False(world.Tracks[(int)TeamId.TeamB].UnitTracks.ContainsKey(ddg.Id));
        Assert.Null(world.Tracks[(int)TeamId.TeamB].ActiveSalvoPlan);
        Assert.Empty(t055.PendingLaunches);
    }
}
