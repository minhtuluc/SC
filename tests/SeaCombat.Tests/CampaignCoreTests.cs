using SeaCombat.CampaignCore;
using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.Tests;

public class CampaignCoreTests
{
    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "data", "weapons.json")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate SeaCombat repo root.");
    }

    private static (SimDatabase Db, CampaignDefinitionSpec Spec) LoadChainA()
    {
        var root = FindRepoRoot();
        var db = DataLoader.LoadFromDirectory(Path.Combine(root, "data"));
        var spec = CampaignEngine.LoadAndValidate(Path.Combine(root, "data", "campaigns", "chain_a_griffin_vs_lion.json"), db);
        return (db, spec);
    }

    [Fact]
    public void CampaignSpec_LoadsAndValidatesAgainstSimDatabase()
    {
        var (db, spec) = LoadChainA();
        Assert.Equal("chain_a_griffin_vs_lion", spec.Id);
        Assert.Equal(5, spec.Nodes.Count);
        Assert.Equal(0, spec.StartNodeIndex);
        Assert.All(spec.Nodes, n => Assert.NotEqual("asw_barrier_hunt", n.MissionProfile));
        Assert.True(spec.TeamA.InitialShips.Count >= 8);
        Assert.True(spec.TeamB.InitialShips.Count >= 6);
        Assert.True(db.Platforms.ContainsKey("CVN-91"));
        Assert.True(db.Platforms.ContainsKey("Queen-Elizabeth"));
    }

    [Fact]
    public void BattleEngine_HydratesInitialDamageAndPartialAmmo_WithoutFalseTimeoutScore()
    {
        var (db, _) = LoadChainA();
        var scenario = new ScenarioSpec
        {
            Id = "test_hydration_no_fake_score",
            WidthM = 600000,
            HeightM = 300000,
            WaterDepthM = 2000,
            ThermoclineDepthM = -100,
            MaxMatchDurationS = 30.0,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            StrictFogOfWar = true,
            CampaignScoring = new CampaignScoringSpec { Enabled = true, DrawMarginPoints = 2.0 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A",
                Faction = "griffin",
                AnchorXM = 60000,
                AnchorYM = 150000,
                HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new()
                    {
                        Callsign = "HRZ-DAM",
                        PlatformId = "Horizon-MLU",
                        Loadout = "balanced",
                        InitialHullPct = 55.0,
                        InitialSensorsPct = 60.0,
                        AmmoOverrides = new Dictionary<string, Dictionary<string, int>>
                        {
                            ["vls_sylver"] = new() { ["Aster-30-B1NT"] = 4, ["SAM-15-EC"] = 2 },
                            ["deck_ashm"] = new() { ["AShM-IT-Mk2E"] = 2 }
                        }
                    }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B",
                Faction = "lion",
                AnchorXM = 540000,
                AnchorYM = 150000,
                HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T45-FULL", PlatformId = "Type-45", Loadout = "balanced" }
                }
            }
        };

        var engine = new BattleEngine(db);
        var report = engine.RunBattle(scenario, seed: 99).Report;
        var hrz = report.Units.Single(u => u.Callsign == "HRZ-DAM");
        Assert.InRange(hrz.HullPct, 54.0, 56.0);
        Assert.InRange(hrz.SensorsPct, 59.0, 61.0);
        Assert.Equal(4, hrz.RemainingAmmoByMount["vls_sylver"]["Aster-30-B1NT"]);
        Assert.Equal(2, hrz.RemainingAmmoByMount["vls_sylver"]["SAM-15-EC"]);
        Assert.Equal(2, hrz.RemainingAmmoByMount["deck_ashm"]["AShM-IT-Mk2E"]);
        // TeamB should NOT receive fake capital attrition score for TeamA's pre-battle damage!
        Assert.NotNull(report.CampaignScore);
        Assert.Equal(0.0, report.CampaignScore!.CapitalB);
    }

    [Fact]
    public void CampaignEngine_NeverSpawnsUnitsInsideIslands_AcrossAllFiveNodes()
    {
        var (db, spec) = LoadChainA();
        foreach (var node in spec.Nodes)
        {
            var world = new CampaignWorldState
            {
                Spec = spec,
                Seed = 7,
                CurrentTurn = node.NodeIndex == 0 ? 1 : 2,
                CurrentNodeIndex = node.NodeIndex,
                TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
                TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
            };
            var ctx = CampaignForceComposer.ComposeBattle(db, world, node, useOpeningBattle: false, battleSeed: 700 + node.NodeIndex);
            foreach (var team in new[] { ctx.Scenario.TeamA, ctx.Scenario.TeamB })
            {
                foreach (var u in team.Units)
                {
                    if (!string.IsNullOrEmpty(u.HomeAirbaseId)) continue;
                    var pos = new Vec2(team.AnchorXM + u.OffsetXM, team.AnchorYM + u.OffsetYM);
                    Assert.InRange(pos.X, 10000.0, ctx.Scenario.WidthM - 10000.0);
                    Assert.InRange(pos.Y, 10000.0, ctx.Scenario.HeightM - 10000.0);
                    foreach (var isl in ctx.Scenario.Islands)
                    {
                        var dist = Vec2.Distance(pos, new Vec2(isl.X, isl.Y));
                        Assert.True(dist >= isl.RadiusM + 10000.0, $"Node {node.NodeIndex}: {u.Callsign} spawned too close to island {isl.Name} ({dist:F0}m < {isl.RadiusM + 10000.0:F0}m)");
                    }
                }
            }
        }
    }

    [Fact]
    public void CampaignEngine_RespectsDeckAndAirbaseCompatibility()
    {
        var (db, spec) = LoadChainA();
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 11,
            CurrentTurn = 2,
            CurrentNodeIndex = 0,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };
        // Sink CVN-91 so Griffin must rely on LHD-Trieste (STOVL) — no Rafale-M or E-2D allowed!
        world.TeamA.Ships.Single(s => s.PlatformId == "CVN-91").Status = ShipStatus.Sunk;
        var ctx0 = CampaignForceComposer.ComposeBattle(db, world, spec.Nodes.Single(n => n.NodeIndex == 0), useOpeningBattle: false, battleSeed: 123);
        Assert.DoesNotContain(ctx0.Scenario.TeamA.Units, u => u.PlatformId == "Rafale-M");
        Assert.DoesNotContain(ctx0.Scenario.TeamA.Units, u => u.PlatformId == "E-2D");
        Assert.Contains(ctx0.Scenario.TeamA.Units, u => u.PlatformId == "F-35B");
        // Lion at open-ocean node 0 has no airbase -> no E-7 or Typhoon allowed!
        Assert.DoesNotContain(ctx0.Scenario.TeamB.Units, u => u.PlatformId == "E-7-Wedgetail");
        Assert.DoesNotContain(ctx0.Scenario.TeamB.Units, u => u.PlatformId == "Eurofighter-Typhoon");

        // Crater Lion's airbases at node +2 -> 0 Typhoons or E-7s may launch!
        var n2 = spec.Nodes.Single(n => n.NodeIndex == 2);
        foreach (var ab in n2.TeamBCaps.Airbases)
            world.TeamB.AirbasesByKey[$"2:{ab.Id}"] = new PersistentAirbase { NodeIndex = 2, AirbaseId = ab.Id, Name = ab.Name, RunwayIntegrityPct = 10.0 };
        var ctx2 = CampaignForceComposer.ComposeBattle(db, world, n2, useOpeningBattle: false, battleSeed: 456);
        Assert.DoesNotContain(ctx2.Scenario.TeamB.Units, u => u.PlatformId == "E-7-Wedgetail");
        Assert.DoesNotContain(ctx2.Scenario.TeamB.Units, u => u.PlatformId == "Eurofighter-Typhoon");
    }

    [Fact]
    public void CampaignEngine_IsDeterministic_AndConservesOrdnance()
    {
        var (db, spec) = LoadChainA();
        spec.MaxTurns = 4; // Keep unit test fast while exercising multi-turn aftermath, repairs, and Turn 2+ composer
        var engine = new CampaignEngine(db);

        var r1 = engine.RunCampaign(spec, seed: 2027);
        var r2 = engine.RunCampaign(spec, seed: 2027);

        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.VictoryType, r2.VictoryType);
        Assert.Equal(r1.TurnsPlayed, r2.TurnsPlayed);
        Assert.Equal(r1.FinalNodeIndex, r2.FinalNodeIndex);
        Assert.Equal(r1.TotalSunkShipsA, r2.TotalSunkShipsA);
        Assert.Equal(r1.TotalSunkShipsB, r2.TotalSunkShipsB);
        Assert.Equal(0, r1.TotalAmmoConservationError);
        Assert.All(r1.RemainingStockA.Values, v => Assert.True(v >= 0));
        Assert.All(r1.RemainingStockB.Values, v => Assert.True(v >= 0));
    }

    [Fact]
    public void CampaignEngine_TriggersOperationalYield_WhenBelowMinimumShips()
    {
        var (db, spec) = LoadChainA();
        spec.MaxTurns = 3;
        spec.TeamA.InitialShips = new List<CampaignShipGroupSpec>
        {
            new() { PlatformId = "FREMM-EVO", Count = 2, CallsignPrefix = "FRM", ReadyOnTurn = 1 }
        };
        spec.TeamA.SurgeQueue.Clear();
        spec.TeamA.PipelineQueue.Clear();
        spec.TeamA.ExportRequisitionShips.Clear();
        var engine = new CampaignEngine(db);
        var outcome = engine.RunCampaign(spec, seed: 5);
        Assert.Equal("TeamB", outcome.Winner);
        Assert.Equal("DecisivePush", outcome.VictoryType);
        Assert.True(outcome.TotalOperationalYields >= 2);
        Assert.Equal(0, outcome.TotalBattlesFought);
    }

    [Fact]
    public void CampaignEngine_ExcludesTankerFromCombatLoss_AndBindsCarrierEscorts()
    {
        var (db, spec) = LoadChainA();
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 19,
            CurrentTurn = 1,
            CurrentNodeIndex = 0,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };
        var ctx = CampaignForceComposer.ComposeBattle(db, world, spec.Nodes.Single(n => n.NodeIndex == 0), useOpeningBattle: true, battleSeed: 1900);
        var bw = new BattleWorld(db, ctx.Scenario, seed: 1900);

        // Tankers must NOT inflate InitialCombatTonnage or ComputeCombatLossRatio on non-convoy missions
        var brf = bw.Units.First(u => u.Team == TeamId.TeamA && u.Spec.IsConvoy);
        brf.IsMissionKilled = true;
        brf.HullHp = brf.Spec.HullHp * 0.7;
        Assert.Equal(0.0, bw.ComputeCombatLossRatio(TeamId.TeamA, requireBdaConfirmed: false), precision: 6);

        // Escorts must be bound to their carrier via CSG TaskGroup
        var cvA = bw.Units.First(u => u.Team == TeamId.TeamA && u.Spec.IsCarrier);
        var escortsBound = bw.Units.Count(u => u.Team == TeamId.TeamA && u.EscortCarrierUnitId == cvA.Id);
        Assert.True(escortsBound >= 3, $"Expected >=3 bound carrier escorts, got {escortsBound}");
        Assert.Equal(TaskGroupRole.UnrepLogistics, bw.GetTaskGroup(TeamId.TeamA, brf.TaskGroupId)?.Role);
    }

    [Fact]
    public void CampaignEngine_FullSeed7Run_HasZeroAmmoConservationError()
    {
        var (db, spec) = LoadChainA();
        var engine = new CampaignEngine(db);
        var outcome = engine.RunCampaign(spec, seed: 7);
        Assert.Equal(0, outcome.TotalAmmoConservationError);
        Assert.All(outcome.Turns, t =>
        {
            Assert.Equal(0, t.AmmoConservationErrorA);
            Assert.Equal(0, t.AmmoConservationErrorB);
        });
    }

    [Fact]
    public void CampaignEngine_Enforces2030IocCaps_NoPreIocWeaponsOrMagicDew()
    {
        var (db, spec) = LoadChainA();
        var forbiddenWeapons = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "FC-ASW", "FC-ASW-Air", "Tomahawk-BlkV-UK", "AGM-158C-Air", "MdCN-N", "SCALP-N-Air", "VL-MSAM-FR"
        };

        void AssertUnitsCompliant(TeamSpawnSpec team, string label)
        {
            foreach (var u in team.Units)
            {
                if (u.AmmoOverrides is null) continue;
                foreach (var mountAmmo in u.AmmoOverrides.Values)
                {
                    foreach (var (wid, cnt) in mountAmmo)
                    {
                        if (cnt <= 0) continue;
                        Assert.False(forbiddenWeapons.Contains(wid), $"{label}: {u.Callsign} ({u.PlatformId}) loaded forbidden Q1/2030 weapon {wid} x{cnt}.");
                        if (string.Equals(u.PlatformId, "F-35B", StringComparison.OrdinalIgnoreCase))
                            Assert.NotEqual("Meteor", wid);
                        if (string.Equals(u.PlatformId, "Type-45", StringComparison.OrdinalIgnoreCase)
                            && !u.Callsign.StartsWith("T45-DF", StringComparison.OrdinalIgnoreCase))
                            Assert.NotEqual("HEL-UK-50kW", wid);
                        if (string.Equals(u.PlatformId, "FREMM-EVO", StringComparison.OrdinalIgnoreCase)
                            && !u.Callsign.StartsWith("EVO", StringComparison.OrdinalIgnoreCase))
                            Assert.NotEqual("HELMA-P", wid);
                        if (string.Equals(u.PlatformId, "Horizon-MLU", StringComparison.OrdinalIgnoreCase)
                            && !u.Callsign.StartsWith("HRZ-MLU", StringComparison.OrdinalIgnoreCase))
                            Assert.NotEqual("HELMA-P", wid);
                    }
                }
            }
        }

        // Opening battle at Node 0
        var openWorld = new CampaignWorldState
        {
            Spec = spec,
            Seed = 31,
            CurrentTurn = 1,
            CurrentNodeIndex = 0,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };
        var openCtx = CampaignForceComposer.ComposeBattle(db, openWorld, spec.Nodes.Single(n => n.NodeIndex == 0), useOpeningBattle: true, battleSeed: 3100);
        AssertUnitsCompliant(openCtx.Scenario.TeamA, "Opening-A");
        AssertUnitsCompliant(openCtx.Scenario.TeamB, "Opening-B");

        // Adaptive battles across all 5 nodes
        foreach (var node in spec.Nodes)
        {
            var world = new CampaignWorldState
            {
                Spec = spec,
                Seed = 37,
                CurrentTurn = 2,
                CurrentNodeIndex = node.NodeIndex,
                TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
                TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
            };
            var ctx = CampaignForceComposer.ComposeBattle(db, world, node, useOpeningBattle: false, battleSeed: 3700 + node.NodeIndex);
            AssertUnitsCompliant(ctx.Scenario.TeamA, $"Adaptive-N{node.NodeIndex}-A");
            AssertUnitsCompliant(ctx.Scenario.TeamB, $"Adaptive-N{node.NodeIndex}-B");
        }
    }

    [Fact]
    public void AiSystem_EngagesInRangeEscort_WhenHigherRankedCarrierIsOutOfRange()
    {
        var (db, _) = LoadChainA();
        var scenario = new ScenarioSpec
        {
            Id = "test_out_of_range_salvo_fallback",
            WidthM = 520000,
            HeightM = 300000,
            WaterDepthM = 2000,
            ThermoclineDepthM = -100,
            MaxMatchDurationS = 300.0,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            StrictFogOfWar = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "Griffin",
                Faction = "griffin",
                AnchorXM = 100000,
                AnchorYM = 150000,
                HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "CDG-91", PlatformId = "CVN-91", Loadout = "dew_upgrade", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "FRM-FWD", PlatformId = "FREMM-EVO", Loadout = "std_2030", OffsetXM = 145000, OffsetYM = 0 }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "Lion",
                Faction = "lion",
                AnchorXM = 380000,
                AnchorYM = 150000,
                HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "T45-1", PlatformId = "Type-45", Loadout = "no_dew", OffsetXM = 0, OffsetYM = 0 },
                    new() { Callsign = "CRW-1", PlatformId = "Merlin-Crowsnest", Loadout = "balanced", OffsetXM = -50000, OffsetYM = 0 }
                }
            }
        };

        var engine = new BattleEngine(db);
        var result = engine.RunBattle(scenario, seed: 42);
        var nsmStats = result.Report.WeaponsTeamB.FirstOrDefault(w => w.WeaponId == "RGM-184A");
        Assert.NotNull(nsmStats);
        Assert.True(nsmStats!.Fired > 0, "Expected Lion Type-45 to fire RGM-184A at the in-range FREMM-EVO (135 km) instead of locking onto the out-of-range CVN-91 (280 km).");
    }

    [Fact]
    public void CampaignScoring_ObjectiveShare_ScalesProportionallyWithMatchDuration()
    {
        var (db, _) = LoadChainA();
        var scenario = new ScenarioSpec
        {
            Id = "test_obj_share_proportional",
            WidthM = 500000,
            HeightM = 300000,
            WaterDepthM = 2000,
            ThermoclineDepthM = -100,
            MaxMatchDurationS = 3600.0,
            OperationalDtS = 4.0,
            AdaptiveDtEnabled = true,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            StrictFogOfWar = true,
            ObjectiveZone = new ObjectiveZoneSpec { X = 250000, Y = 150000, RadiusM = 50000, PointsPerS = 0.5 },
            CampaignScoring = new CampaignScoringSpec { Enabled = true, DrawMarginPoints = 3.5 },
            TeamA = new TeamSpawnSpec
            {
                Name = "A",
                Faction = "griffin",
                AnchorXM = 198000,
                AnchorYM = 150000,
                HeadingDeg = 0,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "HVU-A", PlatformId = "Logistics-HVU", Loadout = "balanced" }
                }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B",
                Faction = "lion",
                AnchorXM = 296000,
                AnchorYM = 150000,
                HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = "HVU-B", PlatformId = "Logistics-HVU", Loadout = "balanced" }
                }
            }
        };

        var engine = new BattleEngine(db);
        var report = engine.RunBattle(scenario, seed: 1).Report;
        Assert.NotNull(report.CampaignScore);
        // Brief uncontested lead (~220s out of 3600s) must NOT award 100% vs 0% objShare (+50 SeaControl swing)
        var seaDiff = report.CampaignScore!.SeaControlB - report.CampaignScore.SeaControlA;
        Assert.InRange(seaDiff, 0.1, 20.0);
    }

    [Fact]
    public void CampaignForceComposer_GroundsFightersWithZeroAamStock_AndRefundsStrikeOrdnance()
    {
        var (db, spec) = LoadChainA();
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 99,
            CurrentTurn = 6,
            CurrentNodeIndex = 2,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };

        // Deplete Lion's AIM-120D completely while keeping SPEAR-3, SPEAR-EW-ARM, and Meteor stocked
        world.TeamB.OrdnanceStock["AIM-120D"] = 0;
        world.TeamB.OrdnanceStock["SPEAR-3"] = 40;
        world.TeamB.OrdnanceStock["SPEAR-EW-ARM"] = 20;
        world.TeamB.OrdnanceStock["Meteor"] = 200;

        var node2 = spec.Nodes.Single(n => n.NodeIndex == 2);
        var ctx = CampaignForceComposer.ComposeBattle(db, world, node2, useOpeningBattle: false, battleSeed: 9906);

        // Zero-AAM F-35B sorties must be grounded (not spawned or tracked in AirPlatformByCallsignB)
        Assert.DoesNotContain(ctx.Scenario.TeamB.Units, u => u.PlatformId == "F-35B");
        Assert.DoesNotContain(ctx.AirPlatformByCallsignB.Values, pid => pid == "F-35B");

        // Meteor-armed Eurofighter-Typhoon sorties still deploy normally at Node +2
        Assert.Contains(ctx.Scenario.TeamB.Units, u => u.PlatformId == "Eurofighter-Typhoon");

        // Grounding note must be emitted for F-35B
        Assert.Contains(ctx.Notes, n => n.Contains("Grounded", StringComparison.OrdinalIgnoreCase) && n.Contains("F-35B", StringComparison.OrdinalIgnoreCase));

        // Verify ammo conservation: initial stock minus remaining stock == loadedAmmoB (no leaked strike ordnance)
        var spearConsumedByStock = 40 - world.TeamB.OrdnanceStock["SPEAR-3"];
        Assert.Equal(spearConsumedByStock, ctx.LoadedAmmoB.GetValueOrDefault("SPEAR-3"));
        var seadConsumedByStock = 20 - world.TeamB.OrdnanceStock["SPEAR-EW-ARM"];
        Assert.Equal(seadConsumedByStock, ctx.LoadedAmmoB.GetValueOrDefault("SPEAR-EW-ARM"));
        Assert.Equal(0, ctx.LoadedAmmoB.GetValueOrDefault("AIM-120D"));
    }

    private static (SimDatabase Db, CampaignDefinitionSpec Spec) LoadChainB()
    {
        var root = FindRepoRoot();
        var db = DataLoader.LoadFromDirectory(Path.Combine(root, "data"));
        db.Incidents.Enabled = false;
        var spec = CampaignEngine.LoadAndValidate(Path.Combine(root, "data", "campaigns", "chain_b_dragon_vs_eagle.json"), db);
        return (db, spec);
    }

    [Fact]
    public void CampaignB_Enforces2030IocCaps_NuclearDocks_DeckCompat_AndPlarfStandoff()
    {
        var (db, spec) = LoadChainB();

        // Verify nuclear drydock classification (Dragon SSNs/SSGNs yes, CV-18/CV-17/Type-076/LHA-8 NO)
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["Type-095"]));
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["Type-093B"]));
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["Type-093A"]));
        Assert.False(CampaignEngine.RequiresNuclearDrydock(db.Platforms["CV-18-Fujian"]));
        Assert.False(CampaignEngine.RequiresNuclearDrydock(db.Platforms["CV-17-Shandong"]));
        Assert.False(CampaignEngine.RequiresNuclearDrydock(db.Platforms["Type-076"]));
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["CVN-78"]));
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["SSN-774-BlkV"]));
        Assert.False(CampaignEngine.RequiresNuclearDrydock(db.Platforms["LHA-8"]));

        // Opening battle at Node 0
        var openWorld = new CampaignWorldState
        {
            Spec = spec,
            Seed = 101,
            CurrentTurn = 1,
            CurrentNodeIndex = 0,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };
        var node0 = spec.Nodes.Single(n => n.NodeIndex == 0);
        var openCtx = CampaignForceComposer.ComposeBattle(db, openWorld, node0, useOpeningBattle: true, battleSeed: 10100);
        Assert.True(openCtx.Scenario.EnableSatIsr);
        Assert.True(openCtx.Scenario.EnableSbirsWarning);
        Assert.NotNull(openCtx.Scenario.SatIsrDegradation);
        Assert.True(openCtx.Scenario.SatIsrDegradation!.Enabled);

        // PLARF batteries spawn off-map at true 1100 km standoff on Node 0
        var plarf0 = openCtx.Scenario.TeamA.Units.Where(u => u.PlatformId == "PLARF-Coastal-TEL").ToList();
        Assert.Equal(4, plarf0.Count);
        Assert.All(plarf0, p => Assert.True(openCtx.Scenario.TeamA.AnchorXM + p.OffsetXM < -1000000.0));

        // Dual-CSG escorts bind to BOTH carriers on both sides
        var bw0 = new BattleWorld(db, openCtx.Scenario, seed: 10100);
        foreach (var team in new[] { TeamId.TeamA, TeamId.TeamB })
        {
            var cvs = bw0.Units.Where(u => u.Team == team && u.Spec.IsCarrier).ToList();
            Assert.Equal(2, cvs.Count);
            foreach (var cv in cvs)
            {
                var esc = bw0.Units.Count(u => u.Team == team && u.EscortCarrierUnitId == cv.Id);
                Assert.True(esc >= 2, $"{team} {cv.Callsign} expected >=2 bound escorts, got {esc}");
            }
        }

        // Verify zero un-IOC weapons across all 5 adaptive nodes
        var forbiddenEagle = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "RGM-158C", "PAC-3-MSE", "Mako-Hypersonic" };
        foreach (var node in spec.Nodes)
        {
            var w = new CampaignWorldState
            {
                Spec = spec,
                Seed = 102,
                CurrentTurn = 2,
                CurrentNodeIndex = node.NodeIndex,
                TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
                TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
            };
            var ctx = CampaignForceComposer.ComposeBattle(db, w, node, useOpeningBattle: false, battleSeed: 1020 + node.NodeIndex);
            foreach (var u in ctx.Scenario.TeamB.Units)
            {
                Assert.DoesNotContain(u.PlatformId, new[] { "FFG-62", "SSGN-726" });
                if (u.AmmoOverrides is null) continue;
                foreach (var mm in u.AmmoOverrides.Values)
                    foreach (var (wid, cnt) in mm)
                        if (cnt > 0) Assert.False(forbiddenEagle.Contains(wid), $"Node {node.NodeIndex}: {u.Callsign} loaded un-IOC {wid}");
            }
            if (node.NodeIndex == -2)
            {
                var p2 = ctx.Scenario.TeamA.Units.Where(u => u.PlatformId == "PLARF-Coastal-TEL").ToList();
                Assert.NotEmpty(p2);
                Assert.All(p2, p => Assert.True(ctx.Scenario.TeamA.AnchorXM + p.OffsetXM > 0.0));
            }
            else if (node.NodeIndex >= 0)
            {
                // Coastal corvettes/FACs/USVs/AIP SSKs must NOT deploy to Central Philippine Sea / Mariana / Guam!
                Assert.DoesNotContain(ctx.Scenario.TeamA.Units, u => u.PlatformId is "Type-056A" or "Type-022" or "USV-CN-Armed" or "Type-039B" or "Type-039C");
            }
        }
    }

    [Fact]
    public void CampaignB_ShortMultiTurnRun_IsDeterministic_AndHasZeroAmmoConservationError()
    {
        var (db, spec) = LoadChainB();
        spec.MaxTurns = 3;
        var engine = new CampaignEngine(db);

        var r1 = engine.RunCampaign(spec, seed: 2030);
        var r2 = engine.RunCampaign(spec, seed: 2030);

        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.TurnsPlayed, r2.TurnsPlayed);
        Assert.Equal(r1.FinalNodeIndex, r2.FinalNodeIndex);
        Assert.Equal(r1.TotalSunkShipsA, r2.TotalSunkShipsA);
        Assert.Equal(r1.TotalSunkShipsB, r2.TotalSunkShipsB);
        Assert.Equal(0, r1.TotalAmmoConservationError);
        Assert.All(r1.RemainingStockA.Values, v => Assert.True(v >= 0));
        Assert.All(r1.RemainingStockB.Values, v => Assert.True(v >= 0));
    }

    private static (SimDatabase Db, CampaignDefinitionSpec Spec) LoadChainBCoalition()
    {
        var root = FindRepoRoot();
        var db = DataLoader.LoadFromDirectory(Path.Combine(root, "data"));
        db.Incidents.Enabled = false;
        var spec = CampaignEngine.LoadAndValidate(Path.Combine(root, "data", "campaigns", "chain_b_coalition_2030.json"), db);
        return (db, spec);
    }

    [Fact]
    public void ChainBCoalition_ValidatesCleanly_AndRespectsAllyNodeCapsAndQ12030Presets()
    {
        var (db, spec) = LoadChainBCoalition();
        Assert.Equal("chain_b_coalition_2030", spec.Id);
        Assert.Equal(202, spec.TeamA.InitialShips.Concat(spec.TeamA.SurgeQueue).Concat(spec.TeamA.PipelineQueue).Sum(g => g.Count));
        Assert.Equal(121, spec.TeamB.InitialShips.Concat(spec.TeamB.SurgeQueue).Concat(spec.TeamB.PipelineQueue).Sum(g => g.Count));
        Assert.Equal(14, spec.TeamA.InitialShips.Concat(spec.TeamA.SurgeQueue).Concat(spec.TeamA.PipelineQueue).Where(g => g.AllyFaction == "bear").Sum(g => g.Count));
        Assert.Equal(30, spec.TeamB.InitialShips.Concat(spec.TeamB.SurgeQueue).Concat(spec.TeamB.PipelineQueue).Where(g => g.AllyFaction == "crane").Sum(g => g.Count));
        Assert.DoesNotContain(spec.TeamA.InitialShips, g => g.PlatformId is "Project-1164" or "Project-11442M");

        var forbiddenCrane = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Railgun-JP-40mm", "HVGP-N", "HEL-JP-100kW" };
        foreach (var node in spec.Nodes)
        {
            var world = new CampaignWorldState
            {
                Spec = spec,
                Seed = 2031,
                CurrentTurn = 2,
                CurrentNodeIndex = node.NodeIndex,
                TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
                TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
            };
            var ctx = CampaignForceComposer.ComposeBattle(db, world, node, useOpeningBattle: false, battleSeed: 20310 + node.NodeIndex);

            // Check zero un-IOC Crane weapons on ASEV-2027 / DDG-179
            foreach (var u in ctx.Scenario.TeamB.Units)
            {
                if (u.PlatformId is not ("ASEV-2027" or "DDG-179") || u.AmmoOverrides is null) continue;
                foreach (var mm in u.AmmoOverrides.Values)
                    foreach (var (wid, cnt) in mm)
                        if (cnt > 0) Assert.False(forbiddenCrane.Contains(wid), $"Node {node.NodeIndex}: {u.Callsign} loaded {wid}");
            }

            // Check per-node ally caps honored
            var bearShips = ctx.ShipByCallsignA.Values.Where(s => s.AllyFaction == "bear").ToList();
            var craneShips = ctx.ShipByCallsignB.Values.Where(s => s.AllyFaction == "crane").ToList();
            Assert.True(bearShips.Count(s => !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu) <= (node.TeamACaps.MaxAllySurfaceCombatants ?? int.MaxValue));
            Assert.True(bearShips.Count(s => s.IsSubmarine) <= (node.TeamACaps.MaxAllySubmarines ?? int.MaxValue));
            Assert.True(craneShips.Count(s => s.IsCarrier) <= (node.TeamBCaps.MaxAllyCarriers ?? int.MaxValue));
            Assert.True(craneShips.Count(s => !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu) <= (node.TeamBCaps.MaxAllySurfaceCombatants ?? int.MaxValue));
            Assert.True(craneShips.Count(s => s.IsSubmarine) <= (node.TeamBCaps.MaxAllySubmarines ?? int.MaxValue));

            // Littoral Bear gates
            if (node.NodeIndex >= 0)
                Assert.DoesNotContain(ctx.Scenario.TeamA.Units, u => u.PlatformId == "Project-636-3");
            if (node.NodeIndex >= 1)
                Assert.DoesNotContain(ctx.Scenario.TeamA.Units, u => u.PlatformId is "Project-20385" or "Project-20380" or "Project-22800");

            // Okinawa airbase present at Node -1
            if (node.NodeIndex == -1)
                Assert.Contains(ctx.Scenario.TeamB.Airbases, ab => ab.Id == "AB-JP-OKINAWA");
        }
    }

    [Fact]
    public void ChainBCoalition_LocalConventionalDrydock_ZeroTransitForConventional_NuclearStillAway()
    {
        var (db, spec) = LoadChainBCoalition();
        spec.MaxTurns = 1;
        // Disable damage on non-tested units via deterministic direct unit test using Reconcile via 1-turn battle OR inspect CampaignEngine repair rules
        var engine = new CampaignEngine(db);
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 55,
            CurrentTurn = 2,
            CurrentNodeIndex = 0,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB)
        };

        // Run a tiny synthetic battle at Node 0 where Eagle conventional DDG and nuclear CVN both suffer Tier-2 hull damage
        var ddg = world.TeamB.Ships.First(s => s.PlatformId == "DDG-51-FltIIA-Mod");
        var cvn = world.TeamB.Ships.First(s => s.PlatformId == "CVN-78");
        var scenario = new ScenarioSpec
        {
            Id = "test_local_dock",
            WidthM = 600000,
            HeightM = 300000,
            WaterDepthM = 3000,
            ThermoclineDepthM = -100,
            MaxMatchDurationS = 10.0,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            TeamA = new TeamSpawnSpec
            {
                Name = "A",
                Faction = "dragon",
                AnchorXM = 100000,
                AnchorYM = 150000,
                HeadingDeg = 0,
                Units = new List<UnitSpawnSpec> { new() { Callsign = "D052", PlatformId = "Type-052D", Loadout = "balanced" } }
            },
            TeamB = new TeamSpawnSpec
            {
                Name = "B",
                Faction = "eagle",
                AnchorXM = 500000,
                AnchorYM = 150000,
                HeadingDeg = 180,
                Units = new List<UnitSpawnSpec>
                {
                    new() { Callsign = ddg.Callsign, PlatformId = ddg.PlatformId, Loadout = "std_2030", InitialHullPct = 55.0 },
                    new() { Callsign = cvn.Callsign, PlatformId = cvn.PlatformId, Loadout = "balanced", InitialHullPct = 55.0, OffsetYM = 30000 }
                }
            }
        };
        var report = new BattleEngine(db).RunBattle(scenario, seed: 55).Report;

        var reconcileMethod = typeof(CampaignEngine).GetMethod("ReconcileTeamAftermath", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var mapB = new Dictionary<string, PersistentShip>(StringComparer.OrdinalIgnoreCase) { [ddg.Callsign] = ddg, [cvn.Callsign] = cvn };
        reconcileMethod.Invoke(engine, new object[] { spec, world.TeamB, TeamId.TeamB, 0, 2, report, mapB, new Dictionary<string, string>(), new Dictionary<string, int>(), false, true, 0, new List<string>() });

        Assert.True(ddg.UsesLocalDrydock);
        Assert.Equal(0, ddg.TransitTurnsRemaining);
        Assert.Equal(ShipStatus.InDrydock, ddg.Status);

        Assert.False(cvn.UsesLocalDrydock);
        Assert.Equal(2, cvn.TransitTurnsRemaining);
        Assert.Equal(ShipStatus.QueuedDrydock, cvn.Status);
    }

    [Fact]
    public void ChainBCoalition_AllyAttritionCap_HaltsAllySurgeAndThrottlesDeployments()
    {
        var (db, spec) = LoadChainBCoalition();
        var teamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB);
        // Add Crane surge ship scheduled for turn 5 and compute InitialAllyShipCount
        var surgeDdg = new PersistentShip
        {
            ShipId = "TeamB-MAYA-S-1",
            Callsign = "MAYA-S-1",
            PlatformId = "DDG-179",
            AllyFaction = "crane",
            IsAawEscort = true,
            HullValueWeight = db.Platforms["DDG-179"].HullHp,
            Status = ShipStatus.InSurge,
            ReadyOnTurn = 5
        };
        teamB.Ships.Add(surgeDdg);
        teamB.InitialAllyShipCount = teamB.Ships.Count(s => s.AllyFaction == "crane" && !s.IsLogisticsHvu && s.Status is ShipStatus.Ready or ShipStatus.InSurge);

        // Sink >= 55% of Crane committed combat ships
        var craneCombat = teamB.Ships.Where(s => s.AllyFaction == "crane" && !s.IsLogisticsHvu && s.Status == ShipStatus.Ready).ToList();
        var sinkCount = (int)Math.Ceiling(teamB.InitialAllyShipCount * 0.56);
        foreach (var s in craneCombat.Take(sinkCount))
            s.Status = ShipStatus.Sunk;

        // Tick interlude -> turn 5; AllyAttritionCapReached must trigger and halt MAYA-S-1 release
        var tickMethod = typeof(CampaignEngine).GetMethod("TickFactionInterlude", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        tickMethod.Invoke(null, new object[] { spec, teamB, 4, 5, 0, false, -2, 2 });

        Assert.True(teamB.AllyAttritionCapReached);
        Assert.Equal(ShipStatus.InSurge, surgeDdg.Status);

        // Compose Node -1 battle -> Crane deployments must be throttled (0 CV, <=1 surf, <=1 sub, 0 HVU)
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 77,
            CurrentTurn = 5,
            CurrentNodeIndex = -1,
            TeamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA),
            TeamB = teamB
        };
        var ctx = CampaignForceComposer.ComposeBattle(db, world, spec.Nodes.Single(n => n.NodeIndex == -1), useOpeningBattle: false, battleSeed: 7705);
        var deployedCrane = ctx.ShipByCallsignB.Values.Where(s => s.AllyFaction == "crane").ToList();
        Assert.Equal(0, deployedCrane.Count(s => s.IsCarrier));
        Assert.True(deployedCrane.Count(s => !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu) <= 1);
        Assert.True(deployedCrane.Count(s => s.IsSubmarine) <= 1);
        Assert.Equal(0, deployedCrane.Count(s => s.IsLogisticsHvu));
        Assert.Contains(ctx.Notes, n => n.Contains("Ally attrition cap reached", StringComparison.OrdinalIgnoreCase));
    }

    private static (SimDatabase Db, CampaignDefinitionSpec Spec) LoadChainBCoalitionLongWar()
    {
        var root = FindRepoRoot();
        var db = DataLoader.LoadFromDirectory(Path.Combine(root, "data"));
        db.Incidents.Enabled = false;
        var spec = CampaignEngine.LoadAndValidate(Path.Combine(root, "data", "campaigns", "chain_b_coalition_2030_longwar.json"), db);
        return (db, spec);
    }

    [Fact]
    public void ChainBCoalitionLongWar_ValidatesCleanly_AndIntegratesThreePhaseCalendarProduction()
    {
        var (db, spec) = LoadChainBCoalitionLongWar();
        Assert.Equal("chain_b_coalition_2030_longwar", spec.Id);
        Assert.True(spec.UseCalendarDays);
        Assert.Equal(900, spec.MaxCampaignDays);
        Assert.Equal(30, spec.InterludeDaysQuiet);
        Assert.Equal(45, spec.InterludeDaysStandard);
        Assert.Equal(60, spec.InterludeDaysMajor);
        Assert.Equal(75, spec.InterludeDaysExhausting);

        // Exact Day-1 / Surge / Pipeline totals
        Assert.Equal(182, spec.TeamA.InitialShips.Sum(g => g.Count));
        Assert.Equal(16, spec.TeamA.SurgeQueue.Sum(g => g.Count));
        Assert.Equal(58, spec.TeamA.PipelineQueue.Sum(g => g.Count));
        Assert.Equal(256, spec.TeamA.InitialShips.Concat(spec.TeamA.SurgeQueue).Concat(spec.TeamA.PipelineQueue).Sum(g => g.Count));

        Assert.Equal(98, spec.TeamB.InitialShips.Sum(g => g.Count));
        Assert.Equal(22, spec.TeamB.SurgeQueue.Sum(g => g.Count));
        Assert.Equal(20, spec.TeamB.PipelineQueue.Sum(g => g.Count));
        Assert.Equal(140, spec.TeamB.InitialShips.Concat(spec.TeamB.SurgeQueue).Concat(spec.TeamB.PipelineQueue).Sum(g => g.Count));

        // RGM-184A present for FFG-62/63
        Assert.Equal(64, spec.TeamB.InitialOrdnanceStock.GetValueOrDefault("RGM-184A"));
        Assert.Contains(spec.TeamB.OrdnanceProduction, op => op.WeaponId == "RGM-184A" && op.Phase1Per30Days == 4 && op.Phase2Per30Days == 7 && op.Phase3Per30Days == 10);

        // Verify CVN-004 nuclear drydock requirement
        Assert.True(CampaignEngine.RequiresNuclearDrydock(db.Platforms["CVN-004"]));

        // Verify continuous 3-phase monthly rate integration across P1/P2/P3 boundaries (91, 271)
        var integrate = typeof(CampaignEngine).GetMethod("IntegrateMonthlyRate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        // [75, 120): 16 days in P1 [75,91) + 29 days in P2 [91,120)
        var span12 = (double)integrate.Invoke(null, new object[] { 75, 120, 91, 271, 30.0, 60.0, 90.0 })!;
        Assert.Equal((16 * 30.0 + 29 * 60.0) / 30.0, span12, precision: 6);
        // [1, 301): 90 days in P1 [1,91) + 180 days in P2 [91,271) + 30 days in P3 [271,301)
        var span123 = (double)integrate.Invoke(null, new object[] { 1, 301, 91, 271, 30.0, 60.0, 90.0 })!;
        Assert.Equal((90 * 30.0 + 180 * 60.0 + 30 * 90.0) / 30.0, span123, precision: 6);
    }

    [Fact]
    public void ChainBCoalitionLongWar_DynamicInterlude_DayBasedRepairs_AndCv004PipelineDelivery()
    {
        var (db, spec) = LoadChainBCoalitionLongWar();
        var computeInterlude = typeof(CampaignEngine).GetMethod("ComputeInterludeDays", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        Assert.Equal(30, (int)computeInterlude.Invoke(null, new object[] { spec, false, 0, 0, 0, 0.0 })!);
        Assert.Equal(30, (int)computeInterlude.Invoke(null, new object[] { spec, true, 1, 2, 0, 12000.0 })!);
        Assert.Equal(45, (int)computeInterlude.Invoke(null, new object[] { spec, true, 2, 3, 0, 18000.0 })!);
        Assert.Equal(60, (int)computeInterlude.Invoke(null, new object[] { spec, true, 5, 6, 0, 20000.0 })!);
        Assert.Equal(60, (int)computeInterlude.Invoke(null, new object[] { spec, true, 1, 1, 1, 15000.0 })!);
        Assert.Equal(75, (int)computeInterlude.Invoke(null, new object[] { spec, true, 8, 8, 0, 20000.0 })!);
        Assert.Equal(75, (int)computeInterlude.Invoke(null, new object[] { spec, true, 2, 2, 3, 18000.0 })!);
        Assert.Equal(75, (int)computeInterlude.Invoke(null, new object[] { spec, true, 0, 1, 0, 36000.0 })!);

        var tickCalendar = typeof(CampaignEngine).GetMethod("TickFactionInterludeCalendar", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

        // TeamA: test transit carry-over repair + CVN-004 delivery at Day 480
        var teamA = BuildMinimalFactionState(db, spec.TeamA, TeamId.TeamA);
        var transShip = teamA.Ships.First(s => s.PlatformId == "Type-052D");
        transShip.Status = ShipStatus.QueuedDrydock;
        transShip.TransitDaysRemaining = 20.0;
        transShip.RepairDaysRemaining = 50.0;
        var cvn004 = new PersistentShip
        {
            ShipId = "TeamA-CVN004",
            Callsign = "CVN004",
            PlatformId = "CVN-004",
            IsCarrier = true,
            IsCapital = true,
            RequiresNuclearDock = true,
            HullValueWeight = db.Platforms["CVN-004"].HullHp * 3.0,
            Status = ShipStatus.InPipeline,
            ReadyOnDay = 480
        };
        teamA.Ships.Add(cvn004);

        // Tick [440, 485) => deltaDays = 45: transShip uses 20d transit, carries 25d into drydock => 25.0 remaining; CVN-004 arrives
        tickCalendar.Invoke(null, new object[] { spec, teamA, 10, 440, 485, 45, 0, true, -2, 2 });
        Assert.Equal(0.0, transShip.TransitDaysRemaining, precision: 6);
        Assert.Equal(ShipStatus.InDrydock, transShip.Status);
        Assert.Equal(25.0, transShip.RepairDaysRemaining, precision: 6);
        Assert.Equal(ShipStatus.Ready, cvn004.Status);

        // TeamB: test FFG-62 delivery at Day 120 and CVN-80 delivery at Day 420
        var teamB = BuildMinimalFactionState(db, spec.TeamB, TeamId.TeamB);
        var ffg1 = new PersistentShip
        {
            ShipId = "TeamB-FFG1",
            Callsign = "FFG1",
            PlatformId = "FFG-62",
            IsAawEscort = true,
            IsAswEscort = true,
            HullValueWeight = db.Platforms["FFG-62"].HullHp,
            Status = ShipStatus.InPipeline,
            ReadyOnDay = 120
        };
        var cvn80 = new PersistentShip
        {
            ShipId = "TeamB-CVN80",
            Callsign = "CVN80",
            PlatformId = "CVN-78",
            IsCarrier = true,
            IsCapital = true,
            RequiresNuclearDock = true,
            HullValueWeight = db.Platforms["CVN-78"].HullHp * 3.0,
            Status = ShipStatus.InPipeline,
            ReadyOnDay = 420
        };
        teamB.Ships.Add(ffg1);
        teamB.Ships.Add(cvn80);

        tickCalendar.Invoke(null, new object[] { spec, teamB, 4, 100, 145, 45, 0, false, -2, 2 });
        Assert.Equal(ShipStatus.Ready, ffg1.Status);
        Assert.Equal(ShipStatus.InPipeline, cvn80.Status);

        tickCalendar.Invoke(null, new object[] { spec, teamB, 9, 390, 435, 45, 0, false, -2, 2 });
        Assert.Equal(ShipStatus.Ready, cvn80.Status);

        // Verify CampaignForceComposer composes CVN-004 airwing and FFG-62 adaptive loadout cleanly
        // Temporarily sideline excess TeamB surface escorts so FFG1 (lower hull weight than DDG/CG) is guaranteed a surface slot
        var keptEscorts = 0;
        foreach (var s in teamB.Ships.Where(s => s != ffg1 && !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu && s.Status == ShipStatus.Ready))
        {
            if (keptEscorts < 2) { keptEscorts++; continue; }
            s.Status = ShipStatus.InDrydock;
        }
        var world = new CampaignWorldState
        {
            Spec = spec,
            Seed = 2035,
            CurrentTurn = 10,
            CurrentDay = 485,
            CurrentNodeIndex = 0,
            TeamA = teamA,
            TeamB = teamB
        };
        var ctx = CampaignForceComposer.ComposeBattle(db, world, spec.Nodes.Single(n => n.NodeIndex == 0), useOpeningBattle: false, battleSeed: 20350);
        var cvn004Spawn = ctx.Scenario.TeamA.Units.Single(u => u.PlatformId == "CVN-004");
        Assert.Contains(ctx.Scenario.TeamA.Units, u => u.IsLandBased != true && u.TaskGroupId == cvn004Spawn.TaskGroupId && u.PlatformId == "J-35");
        Assert.Contains(ctx.Scenario.TeamA.Units, u => u.IsLandBased != true && u.TaskGroupId == cvn004Spawn.TaskGroupId && u.PlatformId == "KJ-600");
        Assert.Contains(ctx.Scenario.TeamA.Units, u => u.IsLandBased != true && u.TaskGroupId == cvn004Spawn.TaskGroupId && u.PlatformId == "GJ-21");
        var ffgSpawn = ctx.Scenario.TeamB.Units.FirstOrDefault(u => u.Callsign == "FFG1");
        Assert.NotNull(ffgSpawn);
        Assert.True(ffgSpawn!.Loadout is "balanced" or "escort_sam");
        Assert.True(ffgSpawn.AmmoOverrides is not null && ffgSpawn.AmmoOverrides.Values.Any(mm => mm.GetValueOrDefault("RGM-184A") > 0));
    }

    [Fact]
    public void ChainBCoalitionLongWar_ShortRun_ZeroAmmoError_AndDeterministic()
    {
        var (db, spec) = LoadChainBCoalitionLongWar();
        spec.MaxTurns = 3;
        var engine = new CampaignEngine(db);

        var r1 = engine.RunCampaign(spec, seed: 2030);
        var r2 = engine.RunCampaign(spec, seed: 2030);

        Assert.Equal(r1.Winner, r2.Winner);
        Assert.Equal(r1.TurnsPlayed, r2.TurnsPlayed);
        Assert.Equal(r1.TotalDaysElapsed, r2.TotalDaysElapsed);
        Assert.Equal(r1.TotalSunkShipsA, r2.TotalSunkShipsA);
        Assert.Equal(r1.TotalSunkShipsB, r2.TotalSunkShipsB);
        Assert.Equal(0, r1.TotalAmmoConservationError);
        Assert.True(r1.TotalDaysElapsed >= 60);
        Assert.All(r1.RemainingStockA.Values, v => Assert.True(v >= 0));
        Assert.All(r1.RemainingStockB.Values, v => Assert.True(v >= 0));
    }

    private static CampaignFactionState BuildMinimalFactionState(SimDatabase db, CampaignFactionSpec fSpec, TeamId team)
    {
        var st = new CampaignFactionState { Team = team, Name = fSpec.Name, Faction = fSpec.Faction, Spec = fSpec };
        var id = 1;
        foreach (var g in fSpec.InitialShips)
        {
            var p = db.Platforms[g.PlatformId];
            for (var i = 1; i <= g.Count; i++)
            {
                st.Ships.Add(new PersistentShip
                {
                    ShipId = $"{team}-{id++}",
                    Callsign = $"{g.CallsignPrefix ?? g.PlatformId}-{i}",
                    PlatformId = p.Id,
                    AllyFaction = g.AllyFaction,
                    RequiresNuclearDock = CampaignEngine.RequiresNuclearDrydock(p),
                    IsCarrier = p.IsCarrier,
                    IsCapital = p.IsCarrier,
                    IsLogisticsHvu = p.IsConvoy,
                    IsSubmarine = p.Domain == Domain.Subsurface,
                    IsSsk = p.Domain == Domain.Subsurface && p.BatteryAipSpec?.Type != SubmarinePowerType.Nuclear,
                    IsAawEscort = p.IsDdgOrIamd,
                    IsAswEscort = p.IsAsw,
                    HullValueWeight = p.HullHp,
                    Status = ShipStatus.Ready
                });
            }
        }
        foreach (var (k, v) in fSpec.InitialAirframes) st.AirframesAvailable[k] = v;
        foreach (var (k, v) in fSpec.InitialOrdnanceStock) st.OrdnanceStock[k] = v;
        return st;
    }
}
