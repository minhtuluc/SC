using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;
using SeaCombat.SimCore.State;

namespace SeaCombat.CampaignCore;

public static class CampaignForceComposer
{
    public const double IslandClearanceMarginM = 12000.0;

    public static ComposedBattleContext ComposeBattle(
        SimDatabase db,
        CampaignWorldState world,
        CampaignNodeSpec node,
        bool useOpeningBattle,
        int battleSeed)
    {
        var rng = new SeededRng(battleSeed ^ 0x5A3C9E17);
        var scenario = BuildBaseScenario(world.Spec, node, battleSeed);

        var ctx = new ComposedBattleContext { Scenario = scenario };
        var untrackedA = new HashSet<string>(world.TeamA.Spec.UntrackedUtilityWeapons, StringComparer.OrdinalIgnoreCase);
        var untrackedB = new HashSet<string>(world.TeamB.Spec.UntrackedUtilityWeapons, StringComparer.OrdinalIgnoreCase);

        if (useOpeningBattle && node.NodeIndex == world.Spec.OpeningBattle.NodeIndex)
        {
            ctx.Notes.Add("Turn 1: Hand-crafted Opening Battle Task Forces deployed at center node.");
            ComposeOpeningSide(db, world.TeamA, node.TeamACaps, node, scenario, isTeamA: true, world.Spec.OpeningBattle.TeamA, untrackedA, ctx.ShipByCallsignA, ctx.AirPlatformByCallsignA, ctx.LoadedAmmoA, ctx.Notes);
            ComposeOpeningSide(db, world.TeamB, node.TeamBCaps, node, scenario, isTeamA: false, world.Spec.OpeningBattle.TeamB, untrackedB, ctx.ShipByCallsignB, ctx.AirPlatformByCallsignB, ctx.LoadedAmmoB, ctx.Notes);
        }
        else
        {
            ComposeAdaptiveSide(db, world.TeamA, node.TeamACaps, node, scenario, isTeamA: true, untrackedA, ctx.ShipByCallsignA, ctx.AirPlatformByCallsignA, ctx.LoadedAmmoA, ctx.Notes, rng);
            ComposeAdaptiveSide(db, world.TeamB, node.TeamBCaps, node, scenario, isTeamA: false, untrackedB, ctx.ShipByCallsignB, ctx.AirPlatformByCallsignB, ctx.LoadedAmmoB, ctx.Notes, rng);
        }

        // Apply mission profile attacker side cleanly
        if (string.Equals(node.MissionProfile, "strait_breakout", StringComparison.OrdinalIgnoreCase))
        {
            var atkSide = node.AttackerSide;
            if (string.IsNullOrWhiteSpace(atkSide))
            {
                // Whoever is pushing into enemy territory attacks the strait
                atkSide = node.NodeIndex >= 0 ? "team_a" : "team_b";
            }
            var isAtkA = string.Equals(atkSide, "team_a", StringComparison.OrdinalIgnoreCase);
            scenario.MissionGoal = new MissionGoalSpec
            {
                Profile = "strait_breakout",
                AttackerTeam = isAtkA ? "team_a" : "team_b",
                GoalX = isAtkA ? node.WidthM - 65000.0 : 65000.0,
                GoalY = node.HeightM * 0.5,
                GoalRadiusM = 48000.0,
                RequiredSurvivalRatio = 0.50
            };
        }

        // Safe-guard: verify every non-airbase unit spawn position clears all islands & stays inside map bounds
        EnforceSafeSpawns(scenario, scenario.TeamA);
        EnforceSafeSpawns(scenario, scenario.TeamB);

        return ctx;
    }

    public static bool CanTeamFight(SimDatabase db, CampaignFactionState faction, CampaignNodeSpec node, bool isTeamA)
    {
        var rules = node.TeamACaps; // node caps checked against faction min combat threshold via caller
        _ = rules;
        var readyCombat = faction.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu);
        if (readyCombat < 1) return false;
        return true;
    }

    public static bool MeetsBattleMinimum(
        CampaignDefinitionSpec spec,
        CampaignFactionState faction,
        out string reason)
    {
        var anti = spec.AntiStalemate;
        var readyCombat = faction.Ships.Count(s => s.Status == ShipStatus.Ready && !s.IsLogisticsHvu);
        if (readyCombat < anti.MinReadyCombatShipsForBattle)
        {
            reason = $"only {readyCombat}/{anti.MinReadyCombatShipsForBattle} ready combat ships";
            return false;
        }

        var ammoFrac = ComputeStrategicAmmoFraction(faction);
        if (ammoFrac < anti.MinAmmoFractionForBattle)
        {
            reason = $"strategic ammo at {ammoFrac * 100.0:F1}% (< {anti.MinAmmoFractionForBattle * 100.0:F0}%)";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    public static double ComputeStrategicAmmoFraction(CampaignFactionState faction)
    {
        var initSum = 0;
        var curSum = 0;
        foreach (var op in faction.Spec.OrdnanceProduction)
        {
            if (!op.IsStrategic) continue;
            var initVal = faction.Spec.InitialOrdnanceStock.GetValueOrDefault(op.WeaponId);
            if (initVal <= 0) continue;
            initSum += initVal;
            curSum += Math.Max(0, faction.OrdnanceStock.GetValueOrDefault(op.WeaponId));
        }
        return initSum > 0 ? (double)curSum / initSum : 1.0;
    }

    private static ScenarioSpec BuildBaseScenario(CampaignDefinitionSpec spec, CampaignNodeSpec node, int battleSeed)
    {
        var scenario = new ScenarioSpec
        {
            Id = $"{spec.Id}_node_{node.NodeIndex}",
            Description = $"{spec.Name} — {node.Name} (node {node.NodeIndex}, seed {battleSeed})",
            MapBand = node.MapBand,
            WidthM = node.WidthM,
            HeightM = node.HeightM,
            WaterDepthM = node.WaterDepthM,
            ThermoclineDepthM = node.ThermoclineDepthM,
            AmbientNoiseDb = node.AmbientNoiseDb,
            SeaState = node.SeaState,
            Weather = node.Weather,
            MaxMatchDurationS = node.MaxMatchDurationS,
            EnableSatIsr = node.EnableSatIsr,
            EnableSbirsWarning = node.EnableSbirsWarning,
            SatRevisitOverrideS = node.SatRevisitOverrideS,
            SatSwathWidthM = node.SatSwathWidthM,
            SatIsrDegradation = node.SatIsrDegradation is null
                ? null
                : new SatIsrDegradationSpec
                {
                    Enabled = node.SatIsrDegradation.Enabled,
                    DegradeStartS = node.SatIsrDegradation.DegradeStartS,
                    FullDenialAtS = node.SatIsrDegradation.FullDenialAtS,
                    MaxRevisitMult = node.SatIsrDegradation.MaxRevisitMult,
                    MinSwathFraction = node.SatIsrDegradation.MinSwathFraction,
                    MinPassProb = node.SatIsrDegradation.MinPassProb
                },
            StrictFogOfWar = true,
            AdaptiveDtEnabled = true,
            OperationalDtS = 4.0,
            AdaptiveReplayCombatIntervalS = 20.0,
            ObjectiveZone = new ObjectiveZoneSpec
            {
                X = node.WidthM * 0.5,
                Y = node.HeightM * 0.5,
                RadiusM = node.ObjectiveRadiusM,
                PointsPerS = 0.5
            },
            Islands = node.Islands.Select(i => new IslandObstacleSpec
            {
                Name = i.Name,
                X = i.X,
                Y = i.Y,
                RadiusM = i.RadiusM,
                ElevationM = i.ElevationM
            }).ToList(),
            WeatherFronts = node.WeatherFronts.Select(w => new WeatherFrontSpec
            {
                Id = w.Id,
                Name = w.Name,
                StartTimeS = w.StartTimeS,
                EndTimeS = w.EndTimeS,
                StartX = w.StartX,
                StartY = w.StartY,
                EndX = w.EndX,
                EndY = w.EndY,
                RadiusM = w.RadiusM,
                Weather = w.Weather,
                SeaStateAdd = w.SeaStateAdd,
                AmbientNoiseAddDb = w.AmbientNoiseAddDb
            }).ToList(),
            BathymetryZones = node.BathymetryZones.Select(b => new BathymetryZoneSpec
            {
                Name = b.Name,
                X = b.X,
                Y = b.Y,
                RadiusM = b.RadiusM,
                WaterDepthM = b.WaterDepthM,
                ThermoclineDepthM = b.ThermoclineDepthM,
                AmbientNoiseDb = b.AmbientNoiseDb,
                ActiveSonarReverbMult = b.ActiveSonarReverbMult
            }).ToList(),
            DiurnalCycle = new DiurnalCycleSpec
            {
                Enabled = true,
                StartLocalHour = 6.0 + (Math.Abs(battleSeed) % 12)
            },
            // Keep finite aviation magazines ON; disable abstract point-based mid-battle VLS UNREP so ammo is 100% conserved.
            // Logistics-HVU still drives campaign SupplyBonusPerHvu distance supply and CampaignScoring logistics pillar.
            CampaignLogistics = new CampaignLogisticsSpec
            {
                Enabled = true,
                FiniteAviationMagazines = true,
                CarrierAirMagazineMult = 1.0,
                AirbaseMagazineMult = 1.0,
                StrikeWaveCycleS = 10800.0,
                EnableUnrep = false
            },
            CampaignScoring = new CampaignScoringSpec
            {
                Enabled = true,
                CapitalAttritionWeight = 0.40,
                SeaControlWeight = 0.25,
                AirSuperiorityWeight = 0.20,
                LogisticsSustainmentWeight = 0.15,
                DrawMarginPoints = spec.AntiStalemate.DrawMarginPoints
            },
            WithdrawalRules = (node.TeamACaps.MaxCarriers >= 2 || node.TeamBCaps.MaxCarriers >= 2)
                ? new WithdrawalRulesSpec
                {
                    Enabled = true,
                    MinLossRatio = 0.55,
                    MinLossGap = 0.28,
                    CollapseLossRatio = 0.75,
                    WinchesterLossRatio = 0.35,
                    DisengageDurationS = 600.0
                }
                : new WithdrawalRulesSpec
                {
                    Enabled = true,
                    MinLossRatio = 0.40,
                    MinLossGap = 0.22,
                    CollapseLossRatio = 0.60,
                    WinchesterLossRatio = 0.28,
                    DisengageDurationS = 360.0
                },
            TeamA = new TeamSpawnSpec
            {
                Name = spec.TeamA.Name,
                Faction = spec.TeamA.Faction,
                AnchorXM = Math.Min(105000.0, node.WidthM * 0.16),
                AnchorYM = node.HeightM * 0.5,
                HeadingDeg = 0.0,
                Posture = ResolveTeamPosture(node, isTeamA: true),
                TaskGroups = BuildTeamTaskGroups(node, node.TeamACaps, isTeamA: true)
            },
            TeamB = new TeamSpawnSpec
            {
                Name = spec.TeamB.Name,
                Faction = spec.TeamB.Faction,
                AnchorXM = Math.Max(node.WidthM - 105000.0, node.WidthM * 0.84),
                AnchorYM = node.HeightM * 0.5,
                HeadingDeg = 180.0,
                Posture = ResolveTeamPosture(node, isTeamA: false),
                TaskGroups = BuildTeamTaskGroups(node, node.TeamBCaps, isTeamA: false)
            }
        };

        return scenario;
    }

    private static List<TaskGroupSpec> BuildTeamTaskGroups(CampaignNodeSpec node, NodeSideCapsSpec caps, bool isTeamA)
    {
        var list = new List<TaskGroupSpec>();
        var p = isTeamA ? "A" : "B";
        if (caps.MaxCarriers >= 2)
        {
            var sepY = Math.Min(90000.0, node.HeightM * 0.16);
            list.Add(BuildCsgTaskGroup($"CSG-{p}1", node, isTeamA, yOffsetM: -sepY));
            list.Add(BuildCsgTaskGroup($"CSG-{p}2", node, isTeamA, yOffsetM: sepY));
        }
        else
        {
            list.Add(BuildCsgTaskGroup($"CSG-{p}", node, isTeamA, yOffsetM: 0.0));
        }

        list.Add(BuildSagTaskGroup($"SAG-{p}", node, isTeamA));

        if (node.SubBarrierMinFracA.HasValue || node.SubBarrierMinFracB.HasValue)
        {
            var minF = isTeamA ? (node.SubBarrierMinFracA ?? 0.36) : (node.SubBarrierMinFracB ?? 0.58);
            var maxF = isTeamA ? (node.SubBarrierMaxFracA ?? 0.42) : (node.SubBarrierMaxFracB ?? 0.64);
            var centerX = node.WidthM * ((minF + maxF) * 0.5);
            list.Add(new TaskGroupSpec
            {
                Id = $"SUB-{p}",
                Role = TaskGroupRole.SubBarrier,
                PatrolX = centerX,
                PatrolY = node.HeightM * 0.5,
                PatrolRadiusM = Math.Min(120000.0, node.HeightM * 0.28),
                EscortRingRadiusM = 20000.0
            });
        }

        list.Add(new TaskGroupSpec
        {
            Id = $"UNREP-{p}",
            Role = TaskGroupRole.UnrepLogistics,
            PatrolX = isTeamA ? 35000.0 : node.WidthM - 35000.0,
            PatrolY = node.HeightM * 0.5,
            PatrolRadiusM = 30000.0,
            EscortRingRadiusM = 20000.0
        });
        return list;
    }

    private static TaskGroupSpec BuildCsgTaskGroup(string id, CampaignNodeSpec node, bool isTeamA, double yOffsetM)
    {
        var posture = ResolveTeamPosture(node, isTeamA);
        var centerY = Math.Clamp(node.HeightM * 0.5 + yOffsetM, 60000.0, Math.Max(60000.0, node.HeightM - 60000.0));
        var w = node.WidthM;
        var targetFrac = posture switch
        {
            TeamPosture.BastionHold => 0.25,
            TeamPosture.LittoralAmbush => 0.25,
            _ => 0.30
        };
        var startX = isTeamA ? w * 0.15 : w * 0.85;
        var midX = isTeamA ? w * (0.15 + (targetFrac - 0.15) * 0.55) : w * (1.0 - (0.15 + (targetFrac - 0.15) * 0.55));
        var endX = isTeamA ? w * targetFrac : w * (1.0 - targetFrac);

        return new TaskGroupSpec
        {
            Id = id,
            Role = TaskGroupRole.CarrierStrike,
            PatrolX = endX,
            PatrolY = centerY,
            PatrolRadiusM = 35000.0,
            EscortRingRadiusM = 30000.0,
            Waypoints = new List<TaskGroupWaypointSpec>
            {
                new() { TimeS = 0.0, X = startX, Y = centerY },
                new() { TimeS = 3600.0, X = midX, Y = centerY },
                new() { TimeS = 7200.0, X = endX, Y = centerY }
            }
        };
    }

    private static TaskGroupSpec BuildSagTaskGroup(string id, CampaignNodeSpec node, bool isTeamA)
    {
        var posture = ResolveTeamPosture(node, isTeamA);
        var centerY = node.HeightM * 0.5;
        var w = node.WidthM;
        var targetFrac = posture switch
        {
            TeamPosture.BastionHold => 0.43,
            TeamPosture.LittoralAmbush => 0.43,
            TeamPosture.StraitBreakout => 0.46,
            TeamPosture.ExpeditionaryStrike => 0.46,
            _ => 0.45
        };
        var startX = isTeamA ? Math.Min(110000.0, w * 0.20) : Math.Max(w - 110000.0, w * 0.80);
        var midX = isTeamA ? w * 0.36 : w * 0.64;
        var endX = isTeamA ? w * targetFrac : w * (1.0 - targetFrac);

        return new TaskGroupSpec
        {
            Id = id,
            Role = TaskGroupRole.VanguardSag,
            PatrolX = endX,
            PatrolY = centerY,
            PatrolRadiusM = 30000.0,
            EscortRingRadiusM = 24000.0,
            Waypoints = new List<TaskGroupWaypointSpec>
            {
                new() { TimeS = 0.0, X = startX, Y = centerY },
                new() { TimeS = 3600.0, X = midX, Y = centerY },
                new() { TimeS = 7200.0, X = endX, Y = centerY }
            }
        };
    }

    private static TeamPosture ResolveTeamPosture(CampaignNodeSpec node, bool isTeamA)
    {
        if (string.Equals(node.MissionProfile, "strait_breakout", StringComparison.OrdinalIgnoreCase))
        {
            var atkSide = string.IsNullOrWhiteSpace(node.AttackerSide) ? (node.NodeIndex >= 0 ? "team_a" : "team_b") : node.AttackerSide;
            var isAtk = isTeamA
                ? string.Equals(atkSide, "team_a", StringComparison.OrdinalIgnoreCase)
                : string.Equals(atkSide, "team_b", StringComparison.OrdinalIgnoreCase);
            return isAtk ? TeamPosture.StraitBreakout : TeamPosture.LittoralAmbush;
        }
        if (node.NodeIndex <= -2) return isTeamA ? TeamPosture.BastionHold : TeamPosture.ExpeditionaryStrike;
        if (node.NodeIndex >= 2) return isTeamA ? TeamPosture.ExpeditionaryStrike : TeamPosture.BastionHold;
        return TeamPosture.FleetClash;
    }

    private static void ComposeOpeningSide(
        SimDatabase db,
        CampaignFactionState faction,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        ScenarioSpec scenario,
        bool isTeamA,
        List<OpeningUnitEntrySpec> roster,
        HashSet<string> untracked,
        Dictionary<string, PersistentShip> shipByCallsign,
        Dictionary<string, string> airByCallsign,
        Dictionary<string, int> loadedAmmo,
        List<string> notes)
    {
        var spawnTeam = isTeamA ? scenario.TeamA : scenario.TeamB;
        var dir = isTeamA ? 1.0 : -1.0;

        // Spawn airbases if any
        var abEntries = BuildAirbases(faction, caps, node, spawnTeam, notes);

        var usedShipIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var airCounter = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var draftUnits = new List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)>();

        var carrierList = new List<UnitSpawnSpec>();
        var surfEscortIdx = 0;
        var subIdx = 0;
        var airIdx = 0;

        foreach (var entry in roster)
        {
            if (!db.Platforms.TryGetValue(entry.PlatformId, out var pSpec))
                throw new InvalidDataException($"Opening unit platform '{entry.PlatformId}' not found in SimDatabase.");

            if (pSpec.Domain is Domain.Surface or Domain.Subsurface)
            {
                var ship = entry.PlatformId switch
                {
                    "Type-45" => faction.Ships
                        .Where(s => s.Status == ShipStatus.Ready
                                    && string.Equals(s.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                                    && !usedShipIds.Contains(s.ShipId))
                        .OrderByDescending(s => s.Callsign.StartsWith("T45-DF", StringComparison.OrdinalIgnoreCase) == string.Equals(entry.Loadout, "balanced", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(s => s.HullPct)
                        .FirstOrDefault(),
                    "Horizon-MLU" => faction.Ships
                        .Where(s => s.Status == ShipStatus.Ready
                                    && string.Equals(s.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                                    && !usedShipIds.Contains(s.ShipId))
                        .OrderByDescending(s => s.Callsign.StartsWith("HRZ-MLU", StringComparison.OrdinalIgnoreCase) == string.Equals(entry.Loadout, "mlu_2030", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(s => s.HullPct)
                        .FirstOrDefault(),
                    "FREMM-EVO" => faction.Ships
                        .Where(s => s.Status == ShipStatus.Ready
                                    && string.Equals(s.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                                    && !usedShipIds.Contains(s.ShipId))
                        .OrderByDescending(s => s.Callsign.StartsWith("EVO", StringComparison.OrdinalIgnoreCase) == string.Equals(entry.Loadout, "evo_2030", StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(s => s.HullPct)
                        .FirstOrDefault(),
                    "Type-055" => faction.Ships
                        .Where(s => s.Status == ShipStatus.Ready
                                    && string.Equals(s.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                                    && !usedShipIds.Contains(s.ShipId))
                        .OrderByDescending(s => s.Callsign.StartsWith("055B2", StringComparison.OrdinalIgnoreCase) == entry.Loadout is "parade_2025_strike" or "bmd_hq29")
                        .ThenByDescending(s => s.HullPct)
                        .FirstOrDefault(),
                    _ => faction.Ships
                        .Where(s => s.Status == ShipStatus.Ready
                                    && string.Equals(s.PlatformId, entry.PlatformId, StringComparison.OrdinalIgnoreCase)
                                    && !usedShipIds.Contains(s.ShipId))
                        .OrderByDescending(s => s.HullPct)
                        .FirstOrDefault()
                };

                if (ship is null)
                {
                    notes.Add($"[{faction.Name}] Opening slot '{entry.PlatformId}' skipped — no ready ship available.");
                    continue;
                }
                usedShipIds.Add(ship.ShipId);

                var (ox, oy) = ComputeShipOffset(pSpec, dir, ref surfEscortIdx, ref subIdx, node.HeightM);
                var us = new UnitSpawnSpec
                {
                    Callsign = ship.Callsign,
                    PlatformId = pSpec.Id,
                    Loadout = pSpec.LoadoutPresets.ContainsKey(entry.Loadout) ? entry.Loadout : "balanced",
                    TaskGroupId = pSpec.IsConvoy ? (isTeamA ? "UNREP-A" : "UNREP-B") : (pSpec.Domain == Domain.Surface ? (isTeamA ? "CSG-A" : "CSG-B") : null),
                    OffsetXM = ox,
                    OffsetYM = oy,
                    InitialHullPct = ship.HullPct,
                    InitialSensorsPct = ship.SensorsPct,
                    InitialWeaponsPct = ship.WeaponsPct,
                    InitialPropulsionPct = ship.PropulsionPct,
                    InitialFlightDeckPct = ship.FlightDeckPct,
                    ArrivalTimeS = entry.ArrivalTimeS
                };
                if (pSpec.IsCarrier) carrierList.Add(us);
                shipByCallsign[ship.Callsign] = ship;
                draftUnits.Add((us, pSpec, ship, false, pSpec.IsCarrier ? us.Callsign : null));
            }
            else
            {
                var avail = faction.AirframesAvailable.GetValueOrDefault(entry.PlatformId);
                if (avail <= 0)
                {
                    notes.Add($"[{faction.Name}] Opening air '{entry.PlatformId}' skipped — no airframe available.");
                    continue;
                }
                var idx = airCounter.GetValueOrDefault(entry.PlatformId) + 1;
                airCounter[entry.PlatformId] = idx;
                var cs = $"{ShortAirTag(pSpec.Id)}-{(isTeamA ? "A" : "B")}{idx}";
                var (ox, oy) = ComputeAirOffset(pSpec, dir, entry.IsLandBased, ref airIdx, node, spawnTeam, abEntries);
                var us = new UnitSpawnSpec
                {
                    Callsign = cs,
                    PlatformId = pSpec.Id,
                    Loadout = pSpec.LoadoutPresets.ContainsKey(entry.Loadout) ? entry.Loadout : (pSpec.LoadoutPresets.Keys.FirstOrDefault() ?? "balanced"),
                    TaskGroupId = entry.IsLandBased ? null : (isTeamA ? "CSG-A" : "CSG-B"),
                    OffsetXM = ox,
                    OffsetYM = oy,
                    IsLandBased = entry.IsLandBased,
                    HomeAirbaseId = entry.HomeAirbaseId,
                    HomeBaseXM = isTeamA ? 20000.0 : node.WidthM - 20000.0,
                    HomeBaseYM = node.HeightM * 0.5,
                    LaunchDelayS = entry.LaunchDelayS,
                    ArrivalTimeS = entry.ArrivalTimeS
                };
                airByCallsign[cs] = pSpec.Id;
                draftUnits.Add((us, pSpec, null, true, null));
            }
        }

        // Add shore/mainland PLARF coastal TEL batteries (physical standoff distance respected)
        AddPlarfBatteries(db, caps, node, spawnTeam, isTeamA, draftUnits);

        // Split surface combatants cleanly into single/dual CSG close-in screens + VanguardSag + forward SubBarrier
        AssignSurfaceTaskGroups(draftUnits, isTeamA, dir, caps, node, spawnTeam);

        // Align carrier-based aircraft to their compatible carrier task group and coordinates
        AlignCarrierAirToHosts(draftUnits);

        // Bind aircraft hosts cleanly for exact aviation reserve budgeting
        var hostByAirCallsign = AssignAviationHosts(draftUnits, abEntries, spawnTeam);

        // Compute distance supply factor based on deployed Logistics-HVUs
        var hvuCount = draftUnits.Count(d => d.Ship?.IsLogisticsHvu == true);
        var effSupply = Math.Min(1.0, caps.BaseSupplyFactor + hvuCount * caps.SupplyBonusPerHvu);

        // Hydrate exact ammo & aviation reserves with 100% stock conservation
        AllocateAndDeductOrdnance(db, faction, caps, untracked, effSupply, draftUnits, abEntries, hostByAirCallsign, airByCallsign, loadedAmmo, notes);

        foreach (var d in draftUnits)
            spawnTeam.Units.Add(d.Spawn);
    }

    private static void ComposeAdaptiveSide(
        SimDatabase db,
        CampaignFactionState faction,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        ScenarioSpec scenario,
        bool isTeamA,
        HashSet<string> untracked,
        Dictionary<string, PersistentShip> shipByCallsign,
        Dictionary<string, string> airByCallsign,
        Dictionary<string, int> loadedAmmo,
        List<string> notes,
        SeededRng rng)
    {
        var spawnTeam = isTeamA ? scenario.TeamA : scenario.TeamB;
        var dir = isTeamA ? 1.0 : -1.0;
        var isHomeBastion = (isTeamA && node.NodeIndex <= -2) || (!isTeamA && node.NodeIndex >= 2);
        var isAwayFromHome = (isTeamA && node.NodeIndex >= 1) || (!isTeamA && node.NodeIndex <= -1);

        var abEntries = BuildAirbases(faction, caps, node, spawnTeam, notes);
        var selectedShips = SelectAdaptiveShips(faction, caps, node, isHomeBastion, isAwayFromHome, notes);

        // Build draft unit specs
        var draftUnits = new List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)>();
        var surfEscortIdx = 0;
        var subIdx = 0;
        var airIdx = 0;
        var p8JsmUsed = 0;
        var spearSeadUsed = 0;
        var spearStrikeUsed = 0;
        var fremmStdIdx = 0;

        foreach (var ship in selectedShips)
        {
            var pSpec = db.Platforms[ship.PlatformId];
            var preset = ChooseAdaptiveLoadout(faction, pSpec, ship, node, isHomeBastion, isAwayFromHome, isTeamA, ref p8JsmUsed, ref spearSeadUsed, ref spearStrikeUsed, ref fremmStdIdx);
            var (ox, oy) = ComputeShipOffset(pSpec, dir, ref surfEscortIdx, ref subIdx, node.HeightM);
            var us = new UnitSpawnSpec
            {
                Callsign = ship.Callsign,
                PlatformId = pSpec.Id,
                Loadout = preset,
                TaskGroupId = pSpec.IsConvoy ? (isTeamA ? "UNREP-A" : "UNREP-B") : (pSpec.Domain == Domain.Surface ? (isTeamA ? "CSG-A" : "CSG-B") : null),
                OffsetXM = ox,
                OffsetYM = oy,
                InitialHullPct = ship.HullPct,
                InitialSensorsPct = ship.SensorsPct,
                InitialWeaponsPct = ship.WeaponsPct,
                InitialPropulsionPct = ship.PropulsionPct,
                InitialFlightDeckPct = ship.FlightDeckPct
            };
            shipByCallsign[ship.Callsign] = ship;
            draftUnits.Add((us, pSpec, ship, false, pSpec.IsCarrier ? us.Callsign : null));
        }

        // Compose aircraft strictly respecting deck-type compatibility, airbase runway integrity & remaining airframe pool
        var airAllocated = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int TakeAir(string platformId, int want)
        {
            var totalPool = faction.AirframesAvailable.GetValueOrDefault(platformId);
            var already = airAllocated.GetValueOrDefault(platformId);
            var take = Math.Max(0, Math.Min(want, totalPool - already));
            if (take > 0) airAllocated[platformId] = already + take;
            return take;
        }

        void AddAirUnit(string platformId, bool isLandBased, string? homeAbId, double? launchDelayS, string? preferredPreset = null, double? arrivalTimeS = null)
        {
            if (!db.Platforms.TryGetValue(platformId, out var aSpec)) return;
            var countSame = draftUnits.Count(x => x.IsAir && string.Equals(x.Spec.Id, platformId, StringComparison.OrdinalIgnoreCase)) + 1;
            var cs = $"{ShortAirTag(aSpec.Id)}-{(isTeamA ? "A" : "B")}{countSame}";
            var preset = preferredPreset is not null && aSpec.LoadoutPresets.ContainsKey(preferredPreset)
                ? preferredPreset
                : ChooseAdaptiveLoadout(faction, aSpec, null, node, isHomeBastion, isAwayFromHome, isTeamA, ref p8JsmUsed, ref spearSeadUsed, ref spearStrikeUsed, ref fremmStdIdx);
            var (ox, oy) = ComputeAirOffset(aSpec, dir, isLandBased, ref airIdx, node, spawnTeam, abEntries);
            var us = new UnitSpawnSpec
            {
                Callsign = cs,
                PlatformId = aSpec.Id,
                Loadout = preset,
                TaskGroupId = isLandBased ? null : (isTeamA ? "CSG-A" : "CSG-B"),
                OffsetXM = ox,
                OffsetYM = oy,
                IsLandBased = isLandBased,
                HomeAirbaseId = homeAbId,
                HomeBaseXM = isTeamA ? 20000.0 : node.WidthM - 20000.0,
                HomeBaseYM = node.HeightM * 0.5,
                LaunchDelayS = launchDelayS,
                ArrivalTimeS = arrivalTimeS
            };
            airByCallsign[cs] = aSpec.Id;
            draftUnits.Add((us, aSpec, null, true, null));
        }

        // 1) Carrier embarked air groups (STRICT deck compatibility)
        var deployedCarriers = draftUnits.Where(d => !d.IsAir && d.Spec.IsCarrier).ToList();
        var carrierIdxByTg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void AddCarrierAir(string platformId, string hostCvCallsign, string hostTgId, double? launchDelayS, string? preferredPreset = null)
        {
            var before = draftUnits.Count;
            AddAirUnit(platformId, false, null, launchDelayS, preferredPreset);
            if (draftUnits.Count > before)
            {
                var added = draftUnits[^1].Spawn;
                added.TaskGroupId = hostTgId;
                var cvRef = deployedCarriers.FirstOrDefault(c => string.Equals(c.Spawn.Callsign, hostCvCallsign, StringComparison.OrdinalIgnoreCase));
                if (cvRef.Spawn is not null)
                {
                    added.OffsetXM = cvRef.Spawn.OffsetXM;
                    added.OffsetYM = cvRef.Spawn.OffsetYM;
                }
            }
        }

        // Assign each carrier its target TaskGroupId upfront when dual-CSG is active
        for (var cIdx = 0; cIdx < deployedCarriers.Count; cIdx++)
        {
            var tgId = deployedCarriers.Count >= 2
                ? $"CSG-{(isTeamA ? "A" : "B")}{(cIdx == 0 ? "1" : "2")}"
                : (isTeamA ? "CSG-A" : "CSG-B");
            deployedCarriers[cIdx].Spawn.TaskGroupId = tgId;
            carrierIdxByTg[deployedCarriers[cIdx].Spawn.Callsign] = cIdx;
        }

        foreach (var cv in deployedCarriers)
        {
            var cvCs = cv.Spawn.Callsign;
            var cvTg = cv.Spawn.TaskGroupId ?? (isTeamA ? "CSG-A" : "CSG-B");
            var deck = cv.Spec.HangarSpec?.DeckType ?? DeckType.Stovl;
            var isCatobar = deck is DeckType.Catobar or DeckType.Emals;
            if (string.Equals(cv.Spec.Id, "CVN-004", StringComparison.OrdinalIgnoreCase))
            {
                var j35Take = TakeAir("J-35", 5);
                for (var i = 0; i < j35Take; i++)
                    AddCarrierAir("J-35", cvCs, cvTg, 180.0 + i * 70.0, i < 2 ? "cap" : (faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 2 ? "strike_yj15" : "balanced"));
                var j15Take = TakeAir("J-15T", 4);
                for (var i = 0; i < j15Take; i++)
                    AddCarrierAir("J-15T", cvCs, cvTg, 360.0 + i * 110.0, i < 2 ? "cap" : null);
                var ewTake = TakeAir("J-15D", 1);
                for (var i = 0; i < ewTake; i++)
                    AddCarrierAir("J-15D", cvCs, cvTg, 240.0, "balanced");
                var aewTake = TakeAir("KJ-600", 1);
                for (var i = 0; i < aewTake; i++)
                    AddCarrierAir("KJ-600", cvCs, cvTg, 120.0, "balanced");
                var gjTake = TakeAir("GJ-21", 2);
                for (var i = 0; i < gjTake; i++)
                    AddCarrierAir("GJ-21", cvCs, cvTg, 300.0 + i * 90.0, i == 0 ? "sead" : (faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 2 ? "strike_yj15" : "balanced"));
                var helTake = TakeAir("Z-20F", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("Z-20F", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "CV-18-Fujian", StringComparison.OrdinalIgnoreCase))
            {
                var j35Take = TakeAir("J-35", 4);
                for (var i = 0; i < j35Take; i++)
                    AddCarrierAir("J-35", cvCs, cvTg, 180.0 + i * 75.0, i < 2 ? "cap" : "balanced");
                var j15Take = TakeAir("J-15T", 4);
                for (var i = 0; i < j15Take; i++)
                    AddCarrierAir("J-15T", cvCs, cvTg, 360.0 + i * 120.0, i < 2 ? "cap" : null);
                var ewTake = TakeAir("J-15D", 1);
                for (var i = 0; i < ewTake; i++)
                    AddCarrierAir("J-15D", cvCs, cvTg, 240.0, "balanced");
                var aewTake = TakeAir("KJ-600", 1);
                for (var i = 0; i < aewTake; i++)
                    AddCarrierAir("KJ-600", cvCs, cvTg, 120.0, "balanced");
                var helTake = TakeAir("Z-20F", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("Z-20F", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "CV-17-Shandong", StringComparison.OrdinalIgnoreCase))
            {
                // STOBAR: NO KJ-600, NO J-35
                var j15Take = TakeAir("J-15T", 5);
                for (var i = 0; i < j15Take; i++)
                    AddCarrierAir("J-15T", cvCs, cvTg, 180.0 + i * 90.0, i < 3 ? "cap" : null);
                var ewTake = TakeAir("J-15D", 1);
                for (var i = 0; i < ewTake; i++)
                    AddCarrierAir("J-15D", cvCs, cvTg, 240.0, "balanced");
                var helTake = TakeAir("Z-20F", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("Z-20F", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "Type-076", StringComparison.OrdinalIgnoreCase))
            {
                // EMALS UCAV carrier: GJ-21 + Z-20F only
                var gjTake = TakeAir("GJ-21", 4);
                for (var i = 0; i < gjTake; i++)
                    AddCarrierAir("GJ-21", cvCs, cvTg, 240.0 + i * 90.0, i == 0 ? "stealth_isr" : (i == 1 ? "sead" : (faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 2 ? "strike_yj15" : "balanced")));
                var helTake = TakeAir("Z-20F", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("Z-20F", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "CVN-78", StringComparison.OrdinalIgnoreCase) || string.Equals(cv.Spec.Id, "CVN-68", StringComparison.OrdinalIgnoreCase))
            {
                var f35Take = TakeAir("F-35C", 4);
                for (var i = 0; i < f35Take; i++)
                    AddCarrierAir("F-35C", cvCs, cvTg, 180.0 + i * 75.0, i < 2 ? null : "balanced");
                var f18Take = TakeAir("FA-18EF", 4);
                for (var i = 0; i < f18Take; i++)
                    AddCarrierAir("FA-18EF", cvCs, cvTg, 360.0 + i * 120.0, i < 2 ? "cap" : null);
                var ewTake = TakeAir("EA-18G", 1);
                for (var i = 0; i < ewTake; i++)
                    AddCarrierAir("EA-18G", cvCs, cvTg, 240.0, "balanced");
                var e2Take = TakeAir("E-2D", 1);
                for (var i = 0; i < e2Take; i++)
                    AddCarrierAir("E-2D", cvCs, cvTg, 120.0, "balanced");
                var helTake = TakeAir("MH-60R", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("MH-60R", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "LHA-8", StringComparison.OrdinalIgnoreCase))
            {
                // STOVL Lightning Carrier: F-35B + MH-60R only
                var f35bTake = TakeAir("F-35B", 4);
                for (var i = 0; i < f35bTake; i++)
                    AddCarrierAir("F-35B", cvCs, cvTg, 180.0 + i * 90.0, i < 2 ? "us_cap" : (faction.OrdnanceStock.GetValueOrDefault("AGM-88G-AARGM-ER") >= 2 ? "us_balanced" : "us_cap"));
                var helTake = TakeAir("MH-60R", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("MH-60R", cvCs, cvTg, null, "balanced");
            }
            else if (string.Equals(cv.Spec.Id, "DDH-183-Mod", StringComparison.OrdinalIgnoreCase))
            {
                // JMSDF Izumo/Kaga STOVL: F-35B (us_cap / jp_jsm) + SH-60L
                var f35bTake = TakeAir("F-35B", 4);
                for (var i = 0; i < f35bTake; i++)
                    AddCarrierAir("F-35B", cvCs, cvTg, 180.0 + i * 90.0, i < 2 ? "us_cap" : (faction.OrdnanceStock.GetValueOrDefault("JSM") >= 2 ? "jp_jsm" : "us_cap"));
                var helTake = TakeAir("SH-60L", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("SH-60L", cvCs, cvTg, null, "balanced");
            }
            else if (isCatobar && string.Equals(faction.Faction, "griffin", StringComparison.OrdinalIgnoreCase))
            {
                // CVN-91: Rafale-M + E-2D + NH90-NFH (Q1/2030: CAP + AM39-B2M Exocet strike, NO pre-IOC/LACM anti-ship)
                var hasExocetAir = faction.OrdnanceStock.GetValueOrDefault("AM39-B2M") >= 2;
                var rafTake = TakeAir("Rafale-M", 4);
                for (var i = 0; i < rafTake; i++)
                    AddCarrierAir("Rafale-M", cvCs, cvTg, i < 2 ? 180.0 + i * 60.0 : 360.0 + (i - 2) * 180.0, i < 2 ? "cap" : (hasExocetAir ? "balanced" : "cap"));
                var e2Take = TakeAir("E-2D", 1);
                for (var i = 0; i < e2Take; i++)
                    AddCarrierAir("E-2D", cvCs, cvTg, 120.0, "balanced");
                var helTake = TakeAir("NH90-NFH", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("NH90-NFH", cvCs, cvTg, null, node.FavorsAsw ? "balanced" : (i == 0 ? "balanced" : "anti_surface"));
            }
            else if (string.Equals(faction.Faction, "griffin", StringComparison.OrdinalIgnoreCase))
            {
                // LHD-Trieste (STOVL): F-35B (AIM-120D us_cap in Q1/2030) + NH90-NFH ONLY
                var f35Take = TakeAir("F-35B", 3);
                for (var i = 0; i < f35Take; i++)
                    AddCarrierAir("F-35B", cvCs, cvTg, i < 2 ? 180.0 + i * 60.0 : 360.0, "us_cap");
                var helTake = TakeAir("NH90-NFH", 1);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("NH90-NFH", cvCs, cvTg, null, "balanced");
            }
            else
            {
                // Queen-Elizabeth (STOVL): F-35B (AIM-120D us_cap + limited SPEAR-3/EW) + Merlin-Crowsnest + AW101-ASW
                var f35Take = TakeAir("F-35B", 4);
                for (var i = 0; i < f35Take; i++)
                    AddCarrierAir("F-35B", cvCs, cvTg, i < 2 ? 180.0 + i * 60.0 : 360.0 + (i - 2) * 180.0, i < 2 ? "us_cap" : null);
                var aewTake = TakeAir("Merlin-Crowsnest", 1);
                for (var i = 0; i < aewTake; i++)
                    AddCarrierAir("Merlin-Crowsnest", cvCs, cvTg, 120.0, "balanced");
                var helTake = TakeAir("AW101-ASW", 2);
                for (var i = 0; i < helTake; i++)
                    AddCarrierAir("AW101-ASW", cvCs, cvTg, null, "balanced");
            }
        }

        // 2) Surface-ship ASW helicopters (if fewer than 2–3 embarked already)
        var deployedHeliCapable = draftUnits.Count(d => !d.IsAir && d.Spec.Domain == Domain.Surface && !d.Spec.IsCarrier && !d.Spec.IsConvoy);
        var currentHelis = draftUnits.Count(d => d.IsAir && d.Spec.IsHeli && !d.Spec.IsAew);
        var targetHelis = Math.Min(deployedHeliCapable, node.FavorsAsw ? 3 : 2);
        if (currentHelis < targetHelis)
        {
            var heliPid = faction.Faction.ToLowerInvariant() switch
            {
                "griffin" => "NH90-NFH",
                "dragon" => "Z-20F",
                "eagle" => "MH-60R",
                _ => "AW101-ASW"
            };
            var need = TakeAir(heliPid, targetHelis - currentHelis);
            for (var i = 0; i < need; i++)
                AddAirUnit(heliPid, false, null, null, "balanced");
        }

        // 3) Land-based airbase squadrons (scaled strictly by persistent RunwayIntegrityPct)
        if (abEntries.Count > 0 && caps.LandAirCaps.Count > 0)
        {
            var openBases = abEntries
                .Where(a => a.Persistent.RunwayIntegrityPct >= 30.0)
                .OrderByDescending(a => a.Persistent.RunwayIntegrityPct)
                .ToList();

            if (openBases.Count == 0)
            {
                notes.Add($"[{faction.Name}] All node airbases cratered (<30% runway) — 0 fixed-wing land sorties!");
            }
            else
            {
                var avgIntegrity = openBases.Average(a => a.Persistent.RunwayIntegrityPct);
                var slotScale = avgIntegrity >= 70.0 ? 1.0 : 0.5;
                var abCursor = 0;
                foreach (var (pid, capMax) in caps.LandAirCaps)
                {
                    if (!db.Platforms.ContainsKey(pid)) continue;
                    if (!caps.AllowLittoralAssets && string.Equals(pid, "J-10C", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var effCap = (int)Math.Floor(capMax * slotScale);
                    if (slotScale < 1.0 && capMax > 0 && effCap == 0 && db.Platforms[pid].IsAew)
                        effCap = 0; // severely damaged runway stops AEW
                    var take = TakeAir(pid, effCap);
                    var aSpecLand = db.Platforms[pid];
                    var hasExocetLand = faction.OrdnanceStock.GetValueOrDefault("AM39-B2M") >= 2;
                    for (var i = 0; i < take; i++)
                    {
                        var ab = openBases[abCursor++ % openBases.Count];
                        double? delay = aSpecLand.IsAew
                            ? 120.0
                            : (aSpecLand.IsFighter
                                ? (i < 2 ? 180.0 + i * 90.0 : 480.0 + (i - 2) * 240.0)
                                : ((aSpecLand.IsMpa || aSpecLand.IsIsr) ? 180.0 + i * 120.0 : null));
                        string? landPreset = pid switch
                        {
                            "Rafale-M" => i < Math.Max(1, take / 2) ? "cap" : (hasExocetLand ? "balanced" : "cap"),
                            "Eurofighter-Typhoon" => i < Math.Max(1, take / 2) ? "cap" : null,
                            "F-35B" when string.Equals(ab.Site.Id, "AB-JP-OKINAWA", StringComparison.OrdinalIgnoreCase) || string.Equals(faction.Spec.AllyFaction, "crane", StringComparison.OrdinalIgnoreCase)
                                => (i < Math.Max(1, take / 2) || faction.OrdnanceStock.GetValueOrDefault("JSM") < 2) ? "us_cap" : "jp_jsm",
                            _ => null
                        };
                        AddAirUnit(pid, true, ab.Site.Id, delay, landPreset);
                    }
                }
            }
        }
        else if (node.AllowEdgeMpa)
        {
            // No local airbase — allow capped edge-of-map MPA/ISR sorties if airframes remain
            var edgeIdx = 0;
            foreach (var (pid, capMax) in caps.LandAirCaps)
            {
                if (!db.Platforms.TryGetValue(pid, out var aSpec)) continue;
                var isLongRangeIsrOrMpa = aSpec.IsMpa || aSpec.IsIsr;
                if (!isLongRangeIsrOrMpa) continue; // fighters & AEW CANNOT fly from non-existent local bases
                var take = TakeAir(pid, capMax);
                for (var i = 0; i < take; i++)
                    AddAirUnit(pid, true, null, null, null, arrivalTimeS: 600.0 + (edgeIdx++) * 300.0);
            }
        }

        // 3b) Long-range edge bombers (H-6J, B-1B, B-21, Tu-22M3M) and standoff long-range strike/interceptors (MiG-31BM, F-2A-Maritime)
        if (caps.EdgeBomberCaps.Count > 0)
        {
            var bIdx = 0;
            foreach (var (pid, capMax) in caps.EdgeBomberCaps)
            {
                if (!db.Platforms.TryGetValue(pid, out var bSpec)) continue;
                var allowEdge = bSpec.IsBomber
                                || string.Equals(pid, "MiG-31BM", StringComparison.OrdinalIgnoreCase)
                                || string.Equals(pid, "F-2A-Maritime", StringComparison.OrdinalIgnoreCase);
                if (!allowEdge) continue;
                var take = TakeAir(pid, capMax);
                for (var i = 0; i < take; i++)
                    AddAirUnit(pid, true, null, null, null, arrivalTimeS: 2400.0 + (bIdx++) * 450.0);
            }
        }

        // Strict sanity check: never spawn E-7 or Eurofighter-Typhoon at sea without an airbase!
        draftUnits.RemoveAll(d =>
            d.IsAir
            && (string.Equals(d.Spec.Id, "E-7-Wedgetail", StringComparison.OrdinalIgnoreCase)
                || string.Equals(d.Spec.Id, "Eurofighter-Typhoon", StringComparison.OrdinalIgnoreCase))
            && string.IsNullOrEmpty(d.Spawn.HomeAirbaseId));

        // Add shore/mainland PLARF coastal TEL batteries (physical standoff distance respected)
        AddPlarfBatteries(db, caps, node, spawnTeam, isTeamA, draftUnits);

        // 4) Split surface combatants into single/dual CSG close-in screens + VanguardSag + forward SubBarrier
        AssignSurfaceTaskGroups(draftUnits, isTeamA, dir, caps, node, spawnTeam);

        // Align carrier-based aircraft to their exact assigned carrier position & TaskGroupId
        AlignCarrierAirToHosts(draftUnits);

        // 5) Bind hosts & allocate exact ordnance from CampaignStock (0 magic ammo!)
        var hostByAirCallsign = AssignAviationHosts(draftUnits, abEntries, spawnTeam);
        var hvuCount = draftUnits.Count(d => d.Ship?.IsLogisticsHvu == true);
        var effSupply = Math.Min(1.0, caps.BaseSupplyFactor + hvuCount * caps.SupplyBonusPerHvu);

        AllocateAndDeductOrdnance(db, faction, caps, untracked, effSupply, draftUnits, abEntries, hostByAirCallsign, airByCallsign, loadedAmmo, notes);

        foreach (var d in draftUnits)
            spawnTeam.Units.Add(d.Spawn);

        _ = rng;
    }

    private static void AddPlarfBatteries(
        SimDatabase db,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        TeamSpawnSpec spawnTeam,
        bool isTeamA,
        List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)> draftUnits)
    {
        if (caps.PlarfBatteries.Count == 0 || !db.Platforms.TryGetValue("PLARF-Coastal-TEL", out var telSpec))
            return;

        var totalBatteries = caps.PlarfBatteries.Sum(b => Math.Max(0, b.Count));
        if (totalBatteries == 0) return;

        var idx = 0;
        var spanY = Math.Min(node.HeightM * 0.56, 320000.0);
        foreach (var entry in caps.PlarfBatteries)
        {
            var preset = telSpec.LoadoutPresets.ContainsKey(entry.Loadout) ? entry.Loadout : "df21d_battery";
            for (var i = 0; i < entry.Count; i++)
            {
                var frac = totalBatteries > 1 ? ((double)idx / (totalBatteries - 1) - 0.5) : 0.0;
                var absY = Math.Clamp(node.HeightM * 0.5 + frac * spanY, 45000.0, node.HeightM - 45000.0);
                var absX = entry.StandoffDistanceM <= 0.0
                    ? (isTeamA ? 22000.0 : node.WidthM - 22000.0)
                    : (isTeamA ? -entry.StandoffDistanceM : node.WidthM + entry.StandoffDistanceM);
                idx++;
                var tag = preset.Replace("_battery", string.Empty, StringComparison.OrdinalIgnoreCase).ToUpperInvariant();
                var us = new UnitSpawnSpec
                {
                    Callsign = $"PLARF-{tag}-{idx}",
                    PlatformId = telSpec.Id,
                    Loadout = preset,
                    OffsetXM = absX - spawnTeam.AnchorXM,
                    OffsetYM = absY - spawnTeam.AnchorYM
                };
                draftUnits.Add((us, telSpec, null, false, null));
            }
        }
    }

    private static void AlignCarrierAirToHosts(
        List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)> draftUnits)
    {
        var carriers = draftUnits.Where(d => !d.IsAir && d.Spec.IsCarrier).ToList();
        if (carriers.Count == 0) return;

        var loadByCarrier = carriers.ToDictionary(c => c.Spawn.Callsign, _ => 0, StringComparer.OrdinalIgnoreCase);
        // Count already-explicitly-assigned aircraft first (from adaptive composer)
        foreach (var d in draftUnits.Where(x => x.IsAir && x.Spawn.IsLandBased != true && x.Spec.IsCarrierAir))
        {
            if (!string.IsNullOrEmpty(d.Spawn.TaskGroupId) && d.Spawn.TaskGroupId.Length >= 6)
            {
                var explicitHost = carriers.FirstOrDefault(cv => string.Equals(cv.Spawn.TaskGroupId, d.Spawn.TaskGroupId, StringComparison.OrdinalIgnoreCase));
                if (explicitHost.Spawn is not null)
                    loadByCarrier[explicitHost.Spawn.Callsign]++;
            }
        }

        foreach (var d in draftUnits.Where(x => x.IsAir && x.Spawn.IsLandBased != true && x.Spec.IsCarrierAir))
        {
            var compatible = carriers
                .Where(cv => cv.Spec.HangarSpec?.DefaultEmbarkedIds?.Contains(d.Spec.Id, StringComparer.OrdinalIgnoreCase) == true)
                .ToList();
            if (compatible.Count == 0)
            {
                var isFixedWingAew = d.Spec.IsAew && d.Spec.MaxSpeedMps > 120.0;
                compatible = isFixedWingAew
                    ? carriers.Where(cv => cv.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals).ToList()
                    : carriers;
            }
            if (compatible.Count == 0) continue;

            // Keep explicit adaptive host match when valid (CSG-A1 / CSG-A2 / CSG-B1 / CSG-B2)
            var explicitMatch = compatible.FirstOrDefault(cv =>
                !string.IsNullOrEmpty(d.Spawn.TaskGroupId)
                && string.Equals(cv.Spawn.TaskGroupId, d.Spawn.TaskGroupId, StringComparison.OrdinalIgnoreCase));
            var host = explicitMatch.Spawn is not null
                ? explicitMatch
                : compatible.OrderBy(cv => loadByCarrier[cv.Spawn.Callsign]).First();

            if (explicitMatch.Spawn is null)
                loadByCarrier[host.Spawn.Callsign]++;
            d.Spawn.TaskGroupId = host.Spawn.TaskGroupId;
            d.Spawn.OffsetXM = host.Spawn.OffsetXM;
            d.Spawn.OffsetYM = host.Spawn.OffsetYM;
        }
    }

    private static void AssignSurfaceTaskGroups(
        List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)> draftUnits,
        bool isTeamA,
        double dir,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        TeamSpawnSpec spawnTeam)
    {
        var p = isTeamA ? "A" : "B";
        var sagId = $"SAG-{p}";
        var carriers = draftUnits.Where(d => !d.IsAir && d.Spec.IsCarrier).ToList();
        var combatants = draftUnits
            .Where(d => !d.IsAir && d.Spec.Domain == Domain.Surface && !d.Spec.IsCarrier && !d.Spec.IsConvoy && !string.Equals(d.Spec.Id, "PLARF-Coastal-TEL", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Position submarines along forward SubBarrier picket band on wide WestPac theater maps
        var subs = draftUnits.Where(d => !d.IsAir && d.Spec.Domain == Domain.Subsurface).ToList();
        if (subs.Count > 0 && (node.SubBarrierMinFracA.HasValue || node.SubBarrierMinFracB.HasValue))
        {
            var minF = isTeamA ? (node.SubBarrierMinFracA ?? 0.36) : (node.SubBarrierMinFracB ?? 0.58);
            var maxF = isTeamA ? (node.SubBarrierMaxFracA ?? 0.42) : (node.SubBarrierMaxFracB ?? 0.64);
            var spanY = Math.Min(node.HeightM * 0.62, 360000.0);
            for (var si = 0; si < subs.Count; si++)
            {
                var fy = subs.Count > 1 ? ((double)si / (subs.Count - 1) - 0.5) : 0.0;
                var fx = subs.Count > 1 ? minF + (maxF - minF) * (si % 2 == 0 ? 0.3 : 0.75) : (minF + maxF) * 0.5;
                var absX = node.WidthM * fx;
                var absY = Math.Clamp(node.HeightM * 0.5 + fy * spanY, 45000.0, node.HeightM - 45000.0);
                subs[si].Spawn.TaskGroupId = $"SUB-{p}";
                subs[si].Spawn.OffsetXM = absX - spawnTeam.AnchorXM;
                subs[si].Spawn.OffsetYM = absY - spawnTeam.AnchorYM;
            }
        }

        if (carriers.Count == 0)
        {
            foreach (var c in combatants)
            {
                c.Spawn.TaskGroupId = sagId;
                c.Spawn.OffsetXM += 35000.0 * dir;
            }
            return;
        }

        if (carriers.Count >= 2 && caps.MaxCarriers >= 2)
        {
            var sepY = Math.Min(90000.0, node.HeightM * 0.16);
            var csg1Id = $"CSG-{p}1";
            var csg2Id = $"CSG-{p}2";
            var cv1 = carriers[0].Spawn;
            var cv2 = carriers[1].Spawn;
            cv1.TaskGroupId = csg1Id;
            cv1.OffsetXM = -24000.0 * dir;
            cv1.OffsetYM = -sepY;
            cv2.TaskGroupId = csg2Id;
            cv2.OffsetXM = -28000.0 * dir;
            cv2.OffsetYM = sepY;

            // Bind 2–3 dedicated escorts (AAW + ASW/GP) around EACH carrier
            var assigned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var aawPool = combatants.Where(c => c.Spec.IsDdgOrIamd).ToList();
            var otherPool = combatants.Where(c => !c.Spec.IsDdgOrIamd).OrderByDescending(c => c.Spec.IsAsw ? 2 : 1).ToList();

            var ringOffsets = new[] { (20000.0, 0.0), (4000.0, -24000.0), (4000.0, 24000.0) };
            for (var ci = 0; ci < 2; ci++)
            {
                var targetCv = ci == 0 ? cv1 : cv2;
                var tgId = ci == 0 ? csg1Id : csg2Id;
                var localCount = 0;

                var aawPick = aawPool.FirstOrDefault(c => !assigned.Contains(c.Spawn.Callsign));
                if (aawPick.Spawn is not null)
                {
                    assigned.Add(aawPick.Spawn.Callsign);
                    var (rx, ry) = ringOffsets[localCount++];
                    aawPick.Spawn.TaskGroupId = tgId;
                    aawPick.Spawn.OffsetXM = targetCv.OffsetXM + rx * dir;
                    aawPick.Spawn.OffsetYM = targetCv.OffsetYM + ry;
                }

                foreach (var esc in otherPool.Concat(aawPool).Where(c => !assigned.Contains(c.Spawn.Callsign)))
                {
                    if (localCount >= 3) break;
                    assigned.Add(esc.Spawn.Callsign);
                    var (rx, ry) = ringOffsets[localCount++];
                    esc.Spawn.TaskGroupId = tgId;
                    esc.Spawn.OffsetXM = targetCv.OffsetXM + rx * dir;
                    esc.Spawn.OffsetYM = targetCv.OffsetYM + ry;
                }
            }

            // Push remaining surface combatants forward into VanguardSag
            var sagIdx = 0;
            var sagY = new[] { 0.0, -34000.0, 34000.0, -68000.0, 68000.0, -18000.0, 18000.0 };
            foreach (var c in combatants.Where(c => !assigned.Contains(c.Spawn.Callsign)))
            {
                c.Spawn.TaskGroupId = sagId;
                c.Spawn.OffsetXM = (55000.0 + (sagIdx / 3) * 18000.0) * dir;
                c.Spawn.OffsetYM = sagY[sagIdx % sagY.Length];
                sagIdx++;
            }
            return;
        }

        // Single-CSG path (exact Chain A behavior)
        var csgId = caps.MaxCarriers >= 2 ? $"CSG-{p}1" : $"CSG-{p}";
        carriers[0].Spawn.TaskGroupId = csgId;
        var screen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var singleAaw = combatants.FirstOrDefault(c => c.Spec.IsDdgOrIamd);
        if (singleAaw.Spawn is not null)
            screen.Add(singleAaw.Spawn.Callsign);

        foreach (var c in combatants.Where(c => !screen.Contains(c.Spawn.Callsign))
                     .OrderByDescending(c => c.Spec.IsAsw ? 2 : (c.Spec.IsDdgOrIamd ? 0 : 1)))
        {
            if (screen.Count >= 3) break;
            screen.Add(c.Spawn.Callsign);
        }

        foreach (var c in combatants)
        {
            if (screen.Contains(c.Spawn.Callsign))
            {
                c.Spawn.TaskGroupId = csgId;
            }
            else
            {
                c.Spawn.TaskGroupId = sagId;
                c.Spawn.OffsetXM += 35000.0 * dir;
            }
        }
    }

    private static List<PersistentShip> SelectAdaptiveShips(
        CampaignFactionState faction,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        bool isHomeBastion,
        bool isAwayFromHome,
        List<string> notes)
    {
        var chosen = new List<PersistentShip>();
        var ready = faction.Ships.Where(s => s.Status == ShipStatus.Ready).ToList();

        // Priority score: healthy >=85% first, then lightly damaged 65-84%
        static int HealthTier(PersistentShip s) =>
            (s.HullPct >= 85.0 && s.SensorsPct >= 75.0 && s.WeaponsPct >= 75.0 && s.PropulsionPct >= 75.0) ? 0 : 1;

        bool IsHealthyEscort(PersistentShip s) =>
            !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu && HealthTier(s) == 0;

        // Per-node ally caps (coalition mode) + political attrition cap throttling
        var maxAllyCv = caps.MaxAllyCarriers ?? int.MaxValue;
        var maxAllySurf = caps.MaxAllySurfaceCombatants ?? int.MaxValue;
        var maxAllySub = caps.MaxAllySubmarines ?? int.MaxValue;
        var maxAllyHvu = caps.MaxAllyLogisticsHvu ?? int.MaxValue;
        if (faction.AllyAttritionCapReached)
        {
            maxAllyCv = 0;
            maxAllySurf = Math.Min(1, maxAllySurf);
            maxAllySub = Math.Min(1, maxAllySub);
            maxAllyHvu = 0;
            notes.Add($"[{faction.Name}] Ally attrition cap reached — throttling {faction.Spec.AllyFaction ?? "ally"} deployments to token defense.");
        }

        // 1) Surface escorts / combatants (keep coastal-only assets off blue-water nodes)
        var surfaceCandidates = ready
            .Where(s => !s.IsCarrier && !s.IsSubmarine && !s.IsLogisticsHvu
                        && (caps.AllowLittoralAssets || s.PlatformId is not ("Type-056A" or "Type-022" or "USV-CN-Armed" or "Project-22800" or "Project-20380"))
                        && (node.NodeIndex <= 0 || s.PlatformId is not "Project-20385"))
            .OrderBy(HealthTier)
            .ThenByDescending(s => (node.FavorsAsw && s.IsAswEscort ? 20 : 0) + (s.IsAawEscort ? 15 : 0) + (node.FavorsStrike && s.PlatformId is "FREMM-EVO" or "PPA-Full" or "Type-26" or "Type-055" or "DDG-1000-CPS" or "ASEV-2027" or "Project-22350" ? 8 : 0))
            .ThenByDescending(s => s.HullValueWeight)
            .ThenBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var escortsPicked = new List<PersistentShip>();
        var allySurfPicked = 0;
        foreach (var sc in surfaceCandidates)
        {
            if (escortsPicked.Count >= caps.MaxSurfaceCombatants) break;
            if (!string.IsNullOrEmpty(sc.AllyFaction))
            {
                if (allySurfPicked >= maxAllySurf) continue;
                allySurfPicked++;
            }
            escortsPicked.Add(sc);
        }
        chosen.AddRange(escortsPicked);

        // 2) Carriers with Escort Gate (unless home bastion last stand)
        static int CarrierPriority(string pid) => pid switch
        {
            "CVN-004" => 6,
            "CVN-78" => 5,
            "CV-18-Fujian" => 5,
            "CVN-68" => 4,
            "CV-17-Shandong" => 3,
            "CVN-91" => 3,
            "Type-076" => 2,
            "LHA-8" => 2,
            "DDH-183-Mod" => 2,
            _ => 1
        };

        var carrierCandidates = ready
            .Where(s => s.IsCarrier)
            .OrderBy(HealthTier)
            .ThenByDescending(s => CarrierPriority(s.PlatformId))
            .ThenBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var healthyEscortsCount = escortsPicked.Count(s => IsHealthyEscort(s));
        var allyCvPicked = 0;
        foreach (var cv in carrierCandidates)
        {
            if (chosen.Count(s => s.IsCarrier) >= caps.MaxCarriers) break;
            if (!string.IsNullOrEmpty(cv.AllyFaction) && allyCvPicked >= maxAllyCv) continue;

            var compatibleAirCount = CountCompatibleCarrierAirframes(faction, cv.PlatformId);
            var minEscorts = isHomeBastion ? 1 : 2;
            var minAir = isHomeBastion ? 2 : 4;

            if (healthyEscortsCount < minEscorts || compatibleAirCount < minAir)
            {
                notes.Add($"[{faction.Name}] Escort/Air Gate held back {cv.Callsign} (healthyEscorts={healthyEscortsCount}, compatAir={compatibleAirCount}).");
                continue;
            }
            if (cv.FlightDeckPct < 50.0 && !isHomeBastion)
            {
                notes.Add($"[{faction.Name}] Damaged flight deck ({cv.FlightDeckPct:F0}%) held back {cv.Callsign}.");
                continue;
            }
            if (!string.IsNullOrEmpty(cv.AllyFaction)) allyCvPicked++;
            chosen.Add(cv);
        }

        // 3) Submarines (prefer SSK on shallow nodes, SSN on deep/away nodes; keep Yuan AIP / Kilo off deep open-ocean nodes)
        var subCandidates = ready
            .Where(s => s.IsSubmarine
                        && (caps.AllowLittoralAssets || node.PreferSsk || node.WaterDepthM < 2000.0 || s.PlatformId is not ("Type-039B" or "Type-039C"))
                        && (node.NodeIndex <= -1 || s.PlatformId is not "Project-636-3"))
            .OrderBy(HealthTier)
            .ThenByDescending(s => node.PreferSsk ? (s.IsSsk ? 2 : 1) : (s.IsSsk ? 1 : 2))
            .ThenBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var allySubPicked = 0;
        var subsPicked = 0;
        foreach (var sb in subCandidates)
        {
            if (subsPicked >= caps.MaxSubmarines) break;
            if (!string.IsNullOrEmpty(sb.AllyFaction))
            {
                if (allySubPicked >= maxAllySub) continue;
                allySubPicked++;
            }
            chosen.Add(sb);
            subsPicked++;
        }

        // 4) Logistics-HVUs (prioritized when away from home or center node)
        var hvuWant = isHomeBastion ? 0 : Math.Min(caps.MaxLogisticsHvu, isAwayFromHome ? caps.MaxLogisticsHvu : 1);
        if (hvuWant > 0)
        {
            var hvus = ready
                .Where(s => s.IsLogisticsHvu)
                .OrderBy(HealthTier)
                .ThenBy(s => s.Callsign, StringComparer.OrdinalIgnoreCase)
                .ToList();
            var allyHvuPicked = 0;
            var hvuPicked = 0;
            foreach (var hv in hvus)
            {
                if (hvuPicked >= hvuWant) break;
                if (!string.IsNullOrEmpty(hv.AllyFaction))
                {
                    if (allyHvuPicked >= maxAllyHvu) continue;
                    allyHvuPicked++;
                }
                chosen.Add(hv);
                hvuPicked++;
            }
        }

        return chosen;
    }

    private static int CountCompatibleCarrierAirframes(CampaignFactionState faction, string carrierPlatformId)
    {
        if (string.Equals(carrierPlatformId, "CVN-91", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("Rafale-M") + faction.AirframesAvailable.GetValueOrDefault("E-2D");
        if (string.Equals(carrierPlatformId, "LHD-Trieste", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("F-35B");
        if (string.Equals(carrierPlatformId, "Queen-Elizabeth", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("F-35B") + faction.AirframesAvailable.GetValueOrDefault("Merlin-Crowsnest");
        if (string.Equals(carrierPlatformId, "CVN-004", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("J-35") + faction.AirframesAvailable.GetValueOrDefault("J-15T") + faction.AirframesAvailable.GetValueOrDefault("KJ-600") + faction.AirframesAvailable.GetValueOrDefault("GJ-21");
        if (string.Equals(carrierPlatformId, "CV-18-Fujian", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("J-35") + faction.AirframesAvailable.GetValueOrDefault("J-15T") + faction.AirframesAvailable.GetValueOrDefault("KJ-600");
        if (string.Equals(carrierPlatformId, "CV-17-Shandong", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("J-15T") + faction.AirframesAvailable.GetValueOrDefault("J-15D");
        if (string.Equals(carrierPlatformId, "Type-076", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("GJ-21") + faction.AirframesAvailable.GetValueOrDefault("Z-20F");
        if (string.Equals(carrierPlatformId, "CVN-78", StringComparison.OrdinalIgnoreCase) || string.Equals(carrierPlatformId, "CVN-68", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("F-35C") + faction.AirframesAvailable.GetValueOrDefault("FA-18EF") + faction.AirframesAvailable.GetValueOrDefault("E-2D");
        if (string.Equals(carrierPlatformId, "LHA-8", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("F-35B") + faction.AirframesAvailable.GetValueOrDefault("MH-60R");
        if (string.Equals(carrierPlatformId, "DDH-183-Mod", StringComparison.OrdinalIgnoreCase))
            return faction.AirframesAvailable.GetValueOrDefault("F-35B") + faction.AirframesAvailable.GetValueOrDefault("SH-60L");
        return 0;
    }

    private static string ChooseAdaptiveLoadout(
        CampaignFactionState faction,
        PlatformSpec pSpec,
        PersistentShip? ship,
        CampaignNodeSpec node,
        bool isHomeBastion,
        bool isAwayFromHome,
        bool isTeamA,
        ref int p8JsmUsed,
        ref int spearSeadUsed,
        ref int spearStrikeUsed,
        ref int fremmStdIdx)
    {
        if (pSpec.LoadoutPresets.Count == 0) return "balanced";
        _ = isHomeBastion;
        _ = isAwayFromHome;
        _ = isTeamA;

        switch (pSpec.Id)
        {
            case "CVN-91":
                // France tested/fitted HELMA-P on Charles de Gaulle
                return pSpec.LoadoutPresets.ContainsKey("dew_upgrade") ? "dew_upgrade" : "balanced";

            case "Type-45":
                // Only true DragonFire-fitted UK hulls (T45-DF) get HEL-UK-50kW; NO pre-2030 UK B1NT or FC-ASW
                if (ship is not null && ship.Callsign.StartsWith("T45-DF", StringComparison.OrdinalIgnoreCase))
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("no_dew") ? "no_dew" : "balanced";

            case "Type-26":
                // Q1/2030: NO FC-ASW (pre-IOC) and NO anti-ship Tomahawk-BlkV-UK (UK buys LACM Block V/Vb only)
                return "balanced";

            case "Horizon-MLU":
                if (ship is not null
                    && ship.Callsign.StartsWith("HRZ-MLU", StringComparison.OrdinalIgnoreCase)
                    && faction.OrdnanceStock.GetValueOrDefault("Aster-30-B1NT") >= 16
                    && faction.OrdnanceStock.GetValueOrDefault("AShM-IT-Mk2E") >= 8
                    && pSpec.LoadoutPresets.ContainsKey("mlu_2030"))
                    return "mlu_2030";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "FREMM-EVO":
                if (ship is not null
                    && ship.Callsign.StartsWith("EVO", StringComparison.OrdinalIgnoreCase)
                    && faction.OrdnanceStock.GetValueOrDefault("Aster-30-B1NT") >= 16
                    && faction.OrdnanceStock.GetValueOrDefault("AShM-IT-Mk2E") >= 4
                    && pSpec.LoadoutPresets.ContainsKey("evo_2030"))
                    return "evo_2030";
                if (node.FavorsAsw || (fremmStdIdx++ % 2 == 1))
                    return pSpec.LoadoutPresets.ContainsKey("std_asw_2030") ? "std_asw_2030" : "balanced";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "FDI":
                return pSpec.LoadoutPresets.ContainsKey("fdi_2030") ? "fdi_2030" : "balanced";

            case "PPA-Full":
                if (ship is not null
                    && ship.Callsign.StartsWith("PPA-F", StringComparison.OrdinalIgnoreCase)
                    && faction.OrdnanceStock.GetValueOrDefault("AShM-IT-Mk2E") >= 8
                    && faction.OrdnanceStock.GetValueOrDefault("Aster-30-B1NT") >= 8)
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "Astute-Class":
                // Q1/2030: Tomahawk is land-attack only -> Spearfish-only anti-ship/ASW load
                return pSpec.LoadoutPresets.ContainsKey("sub_hunter") ? "sub_hunter" : "balanced";

            case "SSN-Suffren":
                // Q1/2030: MdCN-N is land-attack only -> sub_hunter or MM40-B3C SM39/asuw_2030
                if (node.FavorsAsw && pSpec.LoadoutPresets.ContainsKey("sub_hunter"))
                    return "sub_hunter";
                return pSpec.LoadoutPresets.ContainsKey("asuw_2030") ? "asuw_2030" : "sub_hunter";

            case "P-8A":
                if (string.Equals(faction.Faction, "eagle", StringComparison.OrdinalIgnoreCase))
                {
                    if (p8JsmUsed < 1
                        && faction.OrdnanceStock.GetValueOrDefault("AGM-158C-Air") >= 80
                        && pSpec.LoadoutPresets.ContainsKey("balanced"))
                    {
                        p8JsmUsed++;
                        return "balanced";
                    }
                    return pSpec.LoadoutPresets.ContainsKey("asw") ? "asw" : "balanced";
                }
                // Q1/2030: NO LRASM for EU/UK; max 1 DE/NO JSM-equipped sortie per battle when stock allows
                if (p8JsmUsed < 1
                    && faction.OrdnanceStock.GetValueOrDefault("JSM") >= 2
                    && pSpec.LoadoutPresets.ContainsKey("eu_jsm_2030"))
                {
                    p8JsmUsed++;
                    return "eu_jsm_2030";
                }
                return pSpec.LoadoutPresets.ContainsKey("asw") ? "asw" : "balanced";

            case "DDG-51-FltIII":
            case "DDG-51-FltIIA-Mod":
            case "DDG-51-FltIIA":
            case "CG-47-Mod":
                // Q1/2030 Eagle: NO un-IOC VLS RGM-158C or PAC-3-MSE; rotate BMD umbrella + std_2030 + strike_2030
                if ((fremmStdIdx++ % 2 == 0)
                    && faction.OrdnanceStock.GetValueOrDefault("SM-3-BlkIIA") >= 8
                    && pSpec.LoadoutPresets.ContainsKey("bmd_2030"))
                    return "bmd_2030";
                if (node.FavorsStrike
                    && faction.OrdnanceStock.GetValueOrDefault("RGM-109E-MST") >= 40
                    && pSpec.LoadoutPresets.ContainsKey("strike_2030"))
                    return "strike_2030";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "DDG-1000-CPS":
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "FFG-62":
                return !node.FavorsAsw && pSpec.LoadoutPresets.ContainsKey("escort_sam") ? "escort_sam" : "balanced";

            case "ASEV-2027":
                if (faction.OrdnanceStock.GetValueOrDefault("SM-3-BlkIIA") >= 24 && pSpec.LoadoutPresets.ContainsKey("bmd_2030"))
                    return "bmd_2030";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "DDG-179":
                if ((fremmStdIdx++ % 2 == 0)
                    && faction.OrdnanceStock.GetValueOrDefault("SM-3-BlkIIA") >= 16
                    && pSpec.LoadoutPresets.ContainsKey("bmd_2030"))
                    return "bmd_2030";
                return pSpec.LoadoutPresets.ContainsKey("std_2030") ? "std_2030" : "balanced";

            case "F-2A-Maritime":
                return faction.OrdnanceStock.GetValueOrDefault("ASM-3A") >= 4
                    ? "balanced"
                    : (pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced");

            case "Project-885M":
                if (faction.OrdnanceStock.GetValueOrDefault("3M22") >= 16 && pSpec.LoadoutPresets.ContainsKey("zircon_wolfpack"))
                    return "zircon_wolfpack";
                return faction.OrdnanceStock.GetValueOrDefault("3M22") >= 6
                    ? "balanced"
                    : (pSpec.LoadoutPresets.ContainsKey("sub_hunter") ? "sub_hunter" : "balanced");

            case "Project-949A":
                if ((faction.OrdnanceStock.GetValueOrDefault("P-800-Oniks") >= 12 || faction.OrdnanceStock.GetValueOrDefault("3M54") >= 12)
                    && pSpec.LoadoutPresets.ContainsKey("antey_modernized"))
                    return "antey_modernized";
                return faction.OrdnanceStock.GetValueOrDefault("P-700-Granit") >= 12
                    ? "balanced"
                    : (pSpec.LoadoutPresets.ContainsKey("sub_hunter") ? "sub_hunter" : "balanced");

            case "Project-22350":
                if (faction.OrdnanceStock.GetValueOrDefault("3M22") >= 8 && pSpec.LoadoutPresets.ContainsKey("zircon_alpha"))
                    return "zircon_alpha";
                return node.FavorsAsw && pSpec.LoadoutPresets.ContainsKey("asw_escort") ? "asw_escort" : "balanced";

            case "Project-20385":
                return faction.OrdnanceStock.GetValueOrDefault("3M22") >= 4 && pSpec.LoadoutPresets.ContainsKey("zircon_strike")
                    ? "zircon_strike"
                    : "balanced";

            case "Tu-22M3M":
                if (faction.OrdnanceStock.GetValueOrDefault("Kh-32") >= 3 && pSpec.LoadoutPresets.ContainsKey("kh32_alpha"))
                    return "kh32_alpha";
                return faction.OrdnanceStock.GetValueOrDefault("Kh-35U-Air") >= 6 && pSpec.LoadoutPresets.ContainsKey("kh35_swarm")
                    ? "kh35_swarm"
                    : "balanced";

            case "MiG-31BM":
                if (spearStrikeUsed < 1
                    && faction.OrdnanceStock.GetValueOrDefault("Kh-47M2") >= 1
                    && pSpec.LoadoutPresets.ContainsKey("kinzhal_strike"))
                {
                    spearStrikeUsed++;
                    return "kinzhal_strike";
                }
                return pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced";

            case "Su-35S":
                if (spearSeadUsed < 1 && faction.OrdnanceStock.GetValueOrDefault("Kh-31P") >= 4 && pSpec.LoadoutPresets.ContainsKey("sead"))
                {
                    spearSeadUsed++;
                    return "sead";
                }
                return faction.OrdnanceStock.GetValueOrDefault("Kh-35U-Air") >= 4 && pSpec.LoadoutPresets.ContainsKey("strike")
                    ? "strike"
                    : (pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced");

            case "Su-57":
                if (spearStrikeUsed < 1 && faction.OrdnanceStock.GetValueOrDefault("Kh-69") >= 4 && pSpec.LoadoutPresets.ContainsKey("stealth_strike"))
                {
                    spearStrikeUsed++;
                    return "stealth_strike";
                }
                return pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced";

            case "Type-055":
                if (ship is not null && ship.Callsign.StartsWith("055B2", StringComparison.OrdinalIgnoreCase))
                {
                    if ((fremmStdIdx++ % 2 == 0)
                        && faction.OrdnanceStock.GetValueOrDefault("HQ-29") >= 16
                        && faction.OrdnanceStock.GetValueOrDefault("YJ-20") >= 16
                        && pSpec.LoadoutPresets.ContainsKey("bmd_hq29"))
                        return "bmd_hq29";
                    if (faction.OrdnanceStock.GetValueOrDefault("YJ-20") >= 16
                        && faction.OrdnanceStock.GetValueOrDefault("YJ-17") >= 8
                        && pSpec.LoadoutPresets.ContainsKey("parade_2025_strike"))
                        return "parade_2025_strike";
                }
                if ((fremmStdIdx++ % 2 == 0)
                    && faction.OrdnanceStock.GetValueOrDefault("HHQ-9C") >= 60
                    && pSpec.LoadoutPresets.ContainsKey("iamd_hhq9c"))
                    return "iamd_hhq9c";
                return faction.OrdnanceStock.GetValueOrDefault("YJ-21") >= 24 && pSpec.LoadoutPresets.ContainsKey("hypersonic_strike")
                    ? "hypersonic_strike"
                    : "balanced";

            case "Type-052D":
                if ((fremmStdIdx % 3 == 0)
                    && faction.OrdnanceStock.GetValueOrDefault("YJ-21") >= 8
                    && faction.OrdnanceStock.GetValueOrDefault("HHQ-9C") >= 40
                    && pSpec.LoadoutPresets.ContainsKey("strike_yj21_hhq9c"))
                {
                    fremmStdIdx++;
                    return "strike_yj21_hhq9c";
                }
                if ((fremmStdIdx++ % 2 == 0)
                    && faction.OrdnanceStock.GetValueOrDefault("HHQ-9C") >= 40
                    && pSpec.LoadoutPresets.ContainsKey("iamd_hhq9c"))
                    return "iamd_hhq9c";
                return faction.OrdnanceStock.GetValueOrDefault("HHQ-9C") >= 32 && pSpec.LoadoutPresets.ContainsKey("balanced_hhq9c")
                    ? "balanced_hhq9c"
                    : "balanced";

            case "Type-054B":
                if (!node.FavorsAsw
                    && faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 8
                    && pSpec.LoadoutPresets.ContainsKey("strike_yj15"))
                    return "strike_yj15";
                return node.FavorsAsw && pSpec.LoadoutPresets.ContainsKey("asw_escort") ? "asw_escort" : "balanced";

            case "Type-093B":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-19") >= 6)
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("sub_hunter") ? "sub_hunter" : "balanced";

            case "Type-095":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-21") >= 8)
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("sub_hunter") ? "sub_hunter" : "balanced";

            case "F-35C":
                if (spearStrikeUsed < 1
                    && faction.OrdnanceStock.GetValueOrDefault("AGM-158C-Air") >= 8
                    && faction.OrdnanceStock.GetValueOrDefault("AGM-88G-AARGM-ER") >= 4
                    && pSpec.LoadoutPresets.ContainsKey("strike"))
                {
                    spearStrikeUsed++;
                    return "strike";
                }
                return faction.OrdnanceStock.GetValueOrDefault("AIM-260") >= 6 && pSpec.LoadoutPresets.ContainsKey("future_2028_cap")
                    ? "future_2028_cap"
                    : (pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced");

            case "FA-18EF":
                if (spearSeadUsed < 1 && faction.OrdnanceStock.GetValueOrDefault("AGM-88G-AARGM-ER") >= 4 && pSpec.LoadoutPresets.ContainsKey("sead"))
                {
                    spearSeadUsed++;
                    return "sead";
                }
                if (spearStrikeUsed < 2 && faction.OrdnanceStock.GetValueOrDefault("AGM-158C-Air") >= 8 && pSpec.LoadoutPresets.ContainsKey("heavy_lrasm"))
                {
                    spearStrikeUsed++;
                    return "heavy_lrasm";
                }
                return faction.OrdnanceStock.GetValueOrDefault("AIM-174B") >= 4 && pSpec.LoadoutPresets.ContainsKey("cap")
                    ? "cap"
                    : "balanced";

            case "F-22":
                return faction.OrdnanceStock.GetValueOrDefault("AIM-260") >= 6 && pSpec.LoadoutPresets.ContainsKey("future_2028_cap")
                    ? "future_2028_cap"
                    : "cap";

            case "F-15E":
                if (faction.OrdnanceStock.GetValueOrDefault("AGM-158C-Air") >= 12 && pSpec.LoadoutPresets.ContainsKey("strike_heavy"))
                    return "strike_heavy";
                return faction.OrdnanceStock.GetValueOrDefault("AGM-88G-AARGM-ER") >= 6 && pSpec.LoadoutPresets.ContainsKey("sead")
                    ? "sead"
                    : "cap";

            case "F-16C-D":
                return faction.OrdnanceStock.GetValueOrDefault("AGM-88G-AARGM-ER") >= 4 && pSpec.LoadoutPresets.ContainsKey("sead")
                    ? "sead"
                    : "cap";

            case "B-1B-Maritime":
            case "B-21":
                return faction.OrdnanceStock.GetValueOrDefault("AGM-158C-3") >= 24 && pSpec.LoadoutPresets.ContainsKey("lrasm_er")
                    ? "lrasm_er"
                    : "balanced";

            case "J-35":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 4 && pSpec.LoadoutPresets.ContainsKey("strike_yj15"))
                    return "strike_yj15";
                return pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced";

            case "J-15T":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-12-Air") >= 8 && pSpec.LoadoutPresets.ContainsKey("heavy_yj12"))
                    return "heavy_yj12";
                return faction.OrdnanceStock.GetValueOrDefault("PL-17") >= 4 && pSpec.LoadoutPresets.ContainsKey("cap")
                    ? "cap"
                    : "balanced";

            case "J-20":
                return faction.OrdnanceStock.GetValueOrDefault("PL-17") >= 4 && pSpec.LoadoutPresets.ContainsKey("hvaa_hunter")
                    ? "hvaa_hunter"
                    : "cap";

            case "J-16":
                if (spearSeadUsed < 1 && faction.OrdnanceStock.GetValueOrDefault("YJ-91-ARM") >= 4 && pSpec.LoadoutPresets.ContainsKey("sead"))
                {
                    spearSeadUsed++;
                    return "sead";
                }
                return faction.OrdnanceStock.GetValueOrDefault("YJ-12-Air") >= 8 && pSpec.LoadoutPresets.ContainsKey("strike")
                    ? "strike"
                    : "cap";

            case "J-10C":
                return faction.OrdnanceStock.GetValueOrDefault("YJ-91-ARM") >= 2 ? "balanced" : "cap";

            case "H-6J-Maritime":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-21-Air") >= 4 && pSpec.LoadoutPresets.ContainsKey("balanced"))
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("supersonic") ? "supersonic" : "balanced";

            case "GJ-21":
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-15") >= 2 && pSpec.LoadoutPresets.ContainsKey("strike_yj15"))
                    return "strike_yj15";
                if (faction.OrdnanceStock.GetValueOrDefault("YJ-91-ARM") >= 2 && pSpec.LoadoutPresets.ContainsKey("sead"))
                    return "sead";
                return pSpec.LoadoutPresets.ContainsKey("balanced") ? "balanced" : "stealth_isr";

            case "F-35B":
                // Q1/2030: Meteor not yet IOC on F-35B -> AIM-120D baseline; Griffin stays pure us_cap; Crane uses jp_jsm / us_cap
                if (string.Equals(faction.Faction, "griffin", StringComparison.OrdinalIgnoreCase))
                    return pSpec.LoadoutPresets.ContainsKey("us_cap") ? "us_cap" : "balanced";
                if (string.Equals(faction.Spec.AllyFaction, "crane", StringComparison.OrdinalIgnoreCase))
                    return faction.OrdnanceStock.GetValueOrDefault("JSM") >= 4 && pSpec.LoadoutPresets.ContainsKey("jp_jsm")
                        ? "jp_jsm"
                        : (pSpec.LoadoutPresets.ContainsKey("us_cap") ? "us_cap" : "balanced");
                if (faction.OrdnanceStock.GetValueOrDefault("AIM-120D") <= 0)
                    return pSpec.LoadoutPresets.ContainsKey("us_cap") ? "us_cap" : "balanced";
                if (spearSeadUsed < 1
                    && faction.OrdnanceStock.GetValueOrDefault("SPEAR-EW-ARM") >= 2
                    && faction.OrdnanceStock.GetValueOrDefault("SPEAR-3") >= 4
                    && pSpec.LoadoutPresets.ContainsKey("uk_2030_sead"))
                {
                    spearSeadUsed++;
                    return "uk_2030_sead";
                }
                if (spearStrikeUsed < 2
                    && faction.OrdnanceStock.GetValueOrDefault("SPEAR-3") >= 8
                    && pSpec.LoadoutPresets.ContainsKey("uk_2030_strike"))
                {
                    spearStrikeUsed++;
                    return "uk_2030_strike";
                }
                return pSpec.LoadoutPresets.ContainsKey("us_cap") ? "us_cap" : "balanced";

            case "Eurofighter-Typhoon":
                // Q1/2030: NO FC-ASW-Air (pre-IOC) -> limited SEAD/SPEAR-3 else Meteor CAP
                if (spearSeadUsed < 1
                    && faction.OrdnanceStock.GetValueOrDefault("SPEAR-EW-ARM") >= 4
                    && pSpec.LoadoutPresets.ContainsKey("sead"))
                {
                    spearSeadUsed++;
                    return "sead";
                }
                if (spearStrikeUsed < 2
                    && faction.OrdnanceStock.GetValueOrDefault("SPEAR-3") >= 8
                    && pSpec.LoadoutPresets.ContainsKey("spear3_saturation"))
                {
                    spearStrikeUsed++;
                    return "spear3_saturation";
                }
                return pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced";

            case "Rafale-M":
                // Q1/2030: NO SCALP-N-Air anti-ship -> AM39-B2M Exocet balanced or Meteor/MICA-NG CAP
                if (faction.OrdnanceStock.GetValueOrDefault("AM39-B2M") >= 2)
                    return "balanced";
                return pSpec.LoadoutPresets.ContainsKey("cap") ? "cap" : "balanced";

            default:
                return pSpec.LoadoutPresets.ContainsKey("balanced")
                    ? "balanced"
                    : pSpec.LoadoutPresets.Keys.First();
        }
    }

    private static List<(AirbaseSiteSpec Site, PersistentAirbase Persistent)> BuildAirbases(
        CampaignFactionState faction,
        NodeSideCapsSpec caps,
        CampaignNodeSpec node,
        TeamSpawnSpec spawnTeam,
        List<string> notes)
    {
        var result = new List<(AirbaseSiteSpec, PersistentAirbase)>();
        foreach (var abSpec in caps.Airbases)
        {
            var key = $"{node.NodeIndex}:{abSpec.Id}";
            if (!faction.AirbasesByKey.TryGetValue(key, out var pAb))
            {
                pAb = new PersistentAirbase
                {
                    NodeIndex = node.NodeIndex,
                    AirbaseId = abSpec.Id,
                    Name = abSpec.Name,
                    RunwayIntegrityPct = 100.0
                };
                faction.AirbasesByKey[key] = pAb;
            }
            var clone = new AirbaseSiteSpec
            {
                Id = abSpec.Id,
                Name = abSpec.Name,
                X = abSpec.X,
                Y = abSpec.Y,
                RunwayHp = abSpec.RunwayHp,
                RepairTimeS = abSpec.RepairTimeS,
                LaunchIntervalS = pAb.RunwayIntegrityPct < 70.0 ? abSpec.LaunchIntervalS * 1.6 : abSpec.LaunchIntervalS,
                IsForwardIsland = abSpec.IsForwardIsland,
                InitialRunwayHpPct = pAb.RunwayIntegrityPct,
                AviationOrdnanceOverrides = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            };
            spawnTeam.Airbases.Add(clone);
            result.Add((clone, pAb));
            if (pAb.RunwayIntegrityPct < 99.0)
                notes.Add($"[{faction.Name}] Airbase {abSpec.Name} enters battle at {pAb.RunwayIntegrityPct:F0}% runway integrity.");
        }
        return result;
    }

    private static Dictionary<string, (bool IsAirbase, string HostKey)> AssignAviationHosts(
        List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)> draftUnits,
        List<(AirbaseSiteSpec Site, PersistentAirbase Persistent)> abEntries,
        TeamSpawnSpec spawnTeam)
    {
        var map = new Dictionary<string, (bool, string)>(StringComparer.OrdinalIgnoreCase);
        var carriers = draftUnits.Where(d => !d.IsAir && d.Spec.IsCarrier).ToList();
        var abLookup = abEntries.ToDictionary(a => a.Site.Id, StringComparer.OrdinalIgnoreCase);

        foreach (var d in draftUnits.Where(x => x.IsAir))
        {
            var isCarrierTag = d.Spec.IsCarrierAir;
            var isFixedWingAew = d.Spec.IsAew && d.Spec.MaxSpeedMps > 120.0;
            if (d.Spawn.IsLandBased == true)
            {
                if (!string.IsNullOrEmpty(d.Spawn.HomeAirbaseId) && abLookup.ContainsKey(d.Spawn.HomeAirbaseId))
                    map[d.Spawn.Callsign] = (true, d.Spawn.HomeAirbaseId);
            }
            else if (isCarrierTag && carriers.Count > 0)
            {
                var compatible = carriers
                    .Where(cv => cv.Spec.HangarSpec?.DefaultEmbarkedIds?.Contains(d.Spec.Id, StringComparer.OrdinalIgnoreCase) == true)
                    .ToList();
                if (compatible.Count == 0)
                {
                    compatible = isFixedWingAew
                        ? carriers.Where(cv => cv.Spec.HangarSpec?.DeckType is DeckType.Catobar or DeckType.Emals).ToList()
                        : carriers;
                }
                if (compatible.Count > 0)
                {
                    var tgMatch = compatible.FirstOrDefault(cv =>
                        !string.IsNullOrEmpty(d.Spawn.TaskGroupId)
                        && string.Equals(cv.Spawn.TaskGroupId, d.Spawn.TaskGroupId, StringComparison.OrdinalIgnoreCase));
                    var best = tgMatch.Spawn is not null
                        ? tgMatch
                        : compatible
                            .OrderBy(cv => Vec2.Distance(
                                new Vec2(spawnTeam.AnchorXM + cv.Spawn.OffsetXM, spawnTeam.AnchorYM + cv.Spawn.OffsetYM),
                                new Vec2(spawnTeam.AnchorXM + d.Spawn.OffsetXM, spawnTeam.AnchorYM + d.Spawn.OffsetYM)))
                            .First();
                    map[d.Spawn.Callsign] = (false, best.Spawn.Callsign);
                }
            }
        }
        return map;
    }

    private static void AllocateAndDeductOrdnance(
        SimDatabase db,
        CampaignFactionState faction,
        NodeSideCapsSpec caps,
        HashSet<string> untracked,
        double effSupply,
        List<(UnitSpawnSpec Spawn, PlatformSpec Spec, PersistentShip? Ship, bool IsAir, string? HostId)> draftUnits,
        List<(AirbaseSiteSpec Site, PersistentAirbase Persistent)> abEntries,
        Dictionary<string, (bool IsAirbase, string HostKey)> hostByAirCallsign,
        Dictionary<string, string> airByCallsign,
        Dictionary<string, int> loadedAmmo,
        List<string> notes)
    {
        var tracked = new HashSet<string>(faction.Spec.InitialOrdnanceStock.Keys, StringComparer.OrdinalIgnoreCase);

        bool IsTracked(string wid) => tracked.Contains(wid) && !untracked.Contains(wid);

        // Pass 1: gather desired per-unit mount loads (direct ammo on ships, subs, aircraft)
        var demandsByWeapon = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var unitMountDesired = new List<(UnitSpawnSpec Spawn, string MountId, string WeaponId, int Desired, bool Track)>();

        foreach (var d in draftUnits)
        {
            d.Spec.LoadoutPresets.TryGetValue(d.Spawn.Loadout, out var preset);
            if (preset is null) continue;
            var overrides = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var mSpec in d.Spec.LaunchMounts)
            {
                if (!preset.TryGetValue(mSpec.MountId, out var ammoMap))
                {
                    overrides[mSpec.MountId] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                    continue;
                }
                overrides[mSpec.MountId] = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var (wid, presetQty) in ammoMap)
                {
                    if (!db.Weapons.ContainsKey(wid)) continue;
                    if (!IsTracked(wid))
                    {
                        overrides[mSpec.MountId][wid] = presetQty;
                        continue;
                    }
                    // Aircraft carry full sortie loadout up to stock; surface/sub magazines scale with distance supply
                    var scale = d.IsAir ? 1.0 : effSupply;
                    var desired = Math.Max(0, (int)Math.Floor(presetQty * scale));
                    if (presetQty > 0 && desired == 0 && scale > 0.0) desired = 1;
                    unitMountDesired.Add((d.Spawn, mSpec.MountId, wid, desired, true));
                    demandsByWeapon[wid] = demandsByWeapon.GetValueOrDefault(wid) + desired;
                }
            }
            d.Spawn.AmmoOverrides = overrides;
        }

        // Pass 2: proportionally ration tracked weapons from Campaign OrdnanceStock
        var remainingDemandByWeapon = new Dictionary<string, int>(demandsByWeapon, StringComparer.OrdinalIgnoreCase);
        var availAtStart = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var wid in demandsByWeapon.Keys)
            availAtStart[wid] = Math.Max(0, faction.OrdnanceStock.GetValueOrDefault(wid));

        var shortageNoted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var req in unitMountDesired)
        {
            var wid = req.WeaponId;
            var stockNow = Math.Max(0, faction.OrdnanceStock.GetValueOrDefault(wid));
            var remDemand = remainingDemandByWeapon.GetValueOrDefault(wid);
            int grant;
            if (remDemand <= 0 || stockNow <= 0)
            {
                grant = 0;
            }
            else if (stockNow >= remDemand)
            {
                grant = req.Desired;
            }
            else
            {
                var share = (int)Math.Floor((double)req.Desired * availAtStart[wid] / Math.Max(1, demandsByWeapon[wid]));
                grant = Math.Min(req.Desired, Math.Min(stockNow, Math.Max(0, share)));
                if (grant == 0 && stockNow > 0 && req.Desired > 0) grant = 1;
            }
            remainingDemandByWeapon[wid] = Math.Max(0, remDemand - req.Desired);
            if (grant < req.Desired && shortageNoted.Add(wid))
                notes.Add($"[{faction.Name}] Ordnance rationed: {wid} stock={availAtStart[wid]} < demand={demandsByWeapon[wid]}.");

            if (grant > 0)
            {
                req.Spawn.AmmoOverrides![req.MountId][wid] = grant;
                faction.OrdnanceStock[wid] = stockNow - grant;
                loadedAmmo[wid] = loadedAmmo.GetValueOrDefault(wid) + grant;
            }
        }

        // Ground fighters that ended up with zero air-to-air missiles after rationing, refunding any strike ordnance
        bool HasAnyLoadedAam(UnitSpawnSpec spawn) =>
            spawn.AmmoOverrides is not null && spawn.AmmoOverrides.Values.Any(ammoMap =>
                ammoMap.Any(kv => kv.Value > 0 && db.Weapons.TryGetValue(kv.Key, out var ws) && ws.Type == WeaponType.Aam));

        var groundedFighters = draftUnits
            .Where(d => d.IsAir && d.Spec.IsFighter && !HasAnyLoadedAam(d.Spawn))
            .ToList();

        if (groundedFighters.Count > 0)
        {
            var groundedCallsigns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var gf in groundedFighters)
            {
                if (gf.Spawn.AmmoOverrides is not null)
                {
                    foreach (var ammoMap in gf.Spawn.AmmoOverrides.Values)
                    {
                        foreach (var (wid, qty) in ammoMap)
                        {
                            if (qty <= 0 || !IsTracked(wid)) continue;
                            faction.OrdnanceStock[wid] = faction.OrdnanceStock.GetValueOrDefault(wid) + qty;
                            loadedAmmo[wid] = Math.Max(0, loadedAmmo.GetValueOrDefault(wid) - qty);
                        }
                    }
                }
                groundedCallsigns.Add(gf.Spawn.Callsign);
                airByCallsign.Remove(gf.Spawn.Callsign);
                hostByAirCallsign.Remove(gf.Spawn.Callsign);
            }
            draftUnits.RemoveAll(d => groundedCallsigns.Contains(d.Spawn.Callsign));
            foreach (var grp in groundedFighters.GroupBy(g => g.Spec.Id, StringComparer.OrdinalIgnoreCase))
                notes.Add($"[{faction.Name}] Grounded {grp.Count()} {grp.Key} sorties — 0 AAM available in ordnance stock.");
        }

        // Remove PLARF coastal TEL batteries that ended up with 0 missiles loaded after rationing
        bool HasAnyLoadedWeapon(UnitSpawnSpec spawn) =>
            spawn.AmmoOverrides is not null && spawn.AmmoOverrides.Values.Any(ammoMap => ammoMap.Values.Any(v => v > 0));
        var emptyTels = draftUnits
            .Where(d => string.Equals(d.Spec.Id, "PLARF-Coastal-TEL", StringComparison.OrdinalIgnoreCase) && !HasAnyLoadedWeapon(d.Spawn))
            .ToList();
        if (emptyTels.Count > 0)
        {
            var emptyTelCs = new HashSet<string>(emptyTels.Select(t => t.Spawn.Callsign), StringComparer.OrdinalIgnoreCase);
            draftUnits.RemoveAll(d => emptyTelCs.Contains(d.Spawn.Callsign));
            notes.Add($"[{faction.Name}] Stood down {emptyTels.Count} PLARF battery(ies) — 0 missiles remaining in stock.");
        }

        // Pass 3: populate carrier & airbase aviation reserve magazines strictly from remaining OrdnanceStock
        var hostCarrierLookup = draftUnits
            .Where(d => !d.IsAir && d.Spec.IsCarrier)
            .ToDictionary(d => d.Spawn.Callsign, d => d.Spawn, StringComparer.OrdinalIgnoreCase);
        // Always initialize explicit (possibly empty) override maps so BattleWorld never auto-generates magic reserves
        foreach (var cvSpawn in hostCarrierLookup.Values)
            cvSpawn.AviationOrdnanceOverrides ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var hostAirbaseLookup = abEntries
            .ToDictionary(a => a.Site.Id, a => a.Site, StringComparer.OrdinalIgnoreCase);
        foreach (var abEntry in hostAirbaseLookup.Values)
            abEntry.AviationOrdnanceOverrides ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var d in draftUnits.Where(x => x.IsAir))
        {
            if (!hostByAirCallsign.TryGetValue(d.Spawn.Callsign, out var hostRef)) continue;
            if (d.Spawn.AmmoOverrides is null) continue;

            var reserveMult = hostRef.IsAirbase ? caps.AirbaseMagazineMult : caps.CarrierAirMagazineMult;
            var hostStock = hostRef.IsAirbase
                ? (hostAirbaseLookup.TryGetValue(hostRef.HostKey, out var ab) ? (ab.AviationOrdnanceOverrides ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)) : null)
                : (hostCarrierLookup.TryGetValue(hostRef.HostKey, out var cv) ? (cv.AviationOrdnanceOverrides ??= new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)) : null);
            if (hostStock is null) continue;

            foreach (var ammoMap in d.Spawn.AmmoOverrides.Values)
            {
                foreach (var (wid, loadedOnJet) in ammoMap)
                {
                    if (loadedOnJet <= 0) continue;
                    var wantExtra = Math.Max(0, (int)Math.Floor(loadedOnJet * Math.Max(0.0, reserveMult - 1.0)));
                    if (wantExtra <= 0) continue;
                    if (!IsTracked(wid))
                    {
                        hostStock[wid] = hostStock.GetValueOrDefault(wid) + wantExtra;
                        continue;
                    }
                    var avail = Math.Max(0, faction.OrdnanceStock.GetValueOrDefault(wid));
                    var grantExtra = Math.Min(wantExtra, avail);
                    if (grantExtra > 0)
                    {
                        hostStock[wid] = hostStock.GetValueOrDefault(wid) + grantExtra;
                        faction.OrdnanceStock[wid] = avail - grantExtra;
                        loadedAmmo[wid] = loadedAmmo.GetValueOrDefault(wid) + grantExtra;
                    }
                }
            }
        }
    }

    private static (double Ox, double Oy) ComputeShipOffset(PlatformSpec pSpec, double dir, ref int surfEscortIdx, ref int subIdx, double mapH)
    {
        if (pSpec.IsCarrier)
            return (-28000.0 * dir, surfEscortIdx == 0 ? 0.0 : -14000.0);

        if (pSpec.IsConvoy)
            return (-72000.0 * dir, 18000.0);

        if (pSpec.Domain == Domain.Subsurface)
        {
            var i = subIdx++;
            var laneOffsets = new[] { 0.0, -64000.0, 64000.0, -96000.0, 96000.0 };
            var oy = laneOffsets[i % laneOffsets.Length];
            oy = Math.Clamp(oy, -(mapH * 0.36), mapH * 0.36);
            var ox = (65000.0 + (i / 3) * 20000.0) * dir;
            return (ox, oy);
        }

        // Surface combatants arrayed in protective arc ahead of carrier
        var e = surfEscortIdx++;
        var ringY = new[] { 0.0, -28000.0, 28000.0, -56000.0, 56000.0, -18000.0, 18000.0, -42000.0, 42000.0 };
        var ringX = new[] { 18000.0, 6000.0, 6000.0, -8000.0, -8000.0, 28000.0, 28000.0, 16000.0, 16000.0 };
        var oyS = ringY[e % ringY.Length];
        var oxS = ringX[e % ringX.Length] * dir;
        return (oxS, oyS);
    }

    private static (double Ox, double Oy) ComputeAirOffset(
        PlatformSpec aSpec,
        double dir,
        bool isLandBased,
        ref int airIdx,
        CampaignNodeSpec node,
        TeamSpawnSpec spawnTeam,
        List<(AirbaseSiteSpec Site, PersistentAirbase Persistent)> abEntries)
    {
        var i = airIdx++;
        if (isLandBased)
        {
            var ab = abEntries.Count > 0 ? abEntries[i % abEntries.Count].Site : null;
            if (ab is not null)
                return (ab.X - spawnTeam.AnchorXM, ab.Y - spawnTeam.AnchorYM);

            // Edge-of-map MPA / ISR patrol entry point
            var edgeX = dir > 0 ? 35000.0 : node.WidthM - 35000.0;
            var edgeY = node.HeightM * 0.5 + (i % 3 - 1) * 42000.0;
            return (edgeX - spawnTeam.AnchorXM, edgeY - spawnTeam.AnchorYM);
        }

        if (aSpec.IsAew)
            return (-24000.0 * dir, (i % 2 == 0 ? 18000.0 : -18000.0));
        if (aSpec.IsHeli)
            return (26000.0 * dir, (i % 2 == 0 ? -30000.0 : 30000.0));
        return (12000.0 * dir, (i % 3 - 1) * 28000.0);
    }

    private static void EnforceSafeSpawns(ScenarioSpec scenario, TeamSpawnSpec team)
    {
        var minX = 16000.0;
        var maxX = scenario.WidthM - 16000.0;
        var minY = 20000.0;
        var maxY = scenario.HeightM - 20000.0;

        foreach (var u in team.Units)
        {
            // Preserve true physical standoff coordinates for shore/mainland PLARF coastal TEL batteries
            if (string.Equals(u.PlatformId, "PLARF-Coastal-TEL", StringComparison.OrdinalIgnoreCase))
                continue;

            // Keep airbase-bound parked aircraft at their airbase coordinates (airbases are authored on land/safe sites)
            if (!string.IsNullOrEmpty(u.HomeAirbaseId))
            {
                var absX = Math.Clamp(team.AnchorXM + u.OffsetXM, minX, maxX);
                var absY = Math.Clamp(team.AnchorYM + u.OffsetYM, minY, maxY);
                u.OffsetXM = absX - team.AnchorXM;
                u.OffsetYM = absY - team.AnchorYM;
                continue;
            }

            var pos = new Vec2(
                Math.Clamp(team.AnchorXM + u.OffsetXM, minX, maxX),
                Math.Clamp(team.AnchorYM + u.OffsetYM, minY, maxY));

            for (var iter = 0; iter < 8; iter++)
            {
                var collided = false;
                foreach (var isl in scenario.Islands)
                {
                    var minClear = isl.RadiusM + IslandClearanceMarginM;
                    var dx = pos.X - isl.X;
                    var dy = pos.Y - isl.Y;
                    var d = Math.Sqrt(dx * dx + dy * dy);
                    if (d < minClear)
                    {
                        collided = true;
                        var pushDir = d > 1.0
                            ? new Vec2(dx / d, dy / d)
                            : new Vec2(team.HeadingDeg == 0.0 ? -1.0 : 1.0, 0.35).Normalized();
                        var target = new Vec2(isl.X + pushDir.X * (minClear + 2000.0), isl.Y + pushDir.Y * (minClear + 2000.0));
                        pos = new Vec2(Math.Clamp(target.X, minX, maxX), Math.Clamp(target.Y, minY, maxY));
                    }
                }
                if (!collided) break;
            }

            u.OffsetXM = pos.X - team.AnchorXM;
            u.OffsetYM = pos.Y - team.AnchorYM;
        }
    }

    private static string ShortAirTag(string platformId) => platformId switch
    {
        "Rafale-M" => "RAF",
        "F-35B" => "F35B",
        "F-35C" => "F35C",
        "FA-18EF" => "F18",
        "EA-18G" => "EA18",
        "E-2D" => "E2D",
        "MH-60R" => "MH60",
        "F-22" => "F22",
        "F-15E" => "F15E",
        "F-16C-D" => "F16",
        "B-1B-Maritime" => "B1B",
        "B-21" => "B21",
        "MQ-4C" => "MQ4C",
        "J-35" => "J35",
        "J-15T" => "J15T",
        "J-15D" => "J15D",
        "KJ-600" => "KJ600",
        "GJ-21" => "GJ21",
        "Z-20F" => "Z20F",
        "J-20" => "J20",
        "J-16" => "J16",
        "J-10C" => "J10C",
        "H-6J-Maritime" => "H6J",
        "KJ-500" => "KJ500",
        "KJ-3000" => "KJ3K",
        "Y-8Q" => "Y8Q",
        "WZ-7-ISR" => "WZ7",
        "WZ-9" => "WZ9",
        "ATL2-MPA" => "ATL2",
        "NH90-NFH" => "NH90",
        "VSR700-ISR" => "VSR",
        "Eurofighter-Typhoon" => "TYP",
        "E-7-Wedgetail" => "E7",
        "Merlin-Crowsnest" => "CRW",
        "P-8A" => "P8A",
        "AW101-ASW" => "AW101",
        "MQ-9B-Sea" => "MQ9B",
        "F-2A-Maritime" => "F2A",
        "P-1-MPA" => "P1",
        "SH-60L" => "SH60",
        "Tu-22M3M" => "TU22",
        "MiG-31BM" => "M31",
        "Su-35S" => "SU35",
        "Su-57" => "SU57",
        "Tu-142M" => "TU142",
        "Il-22PP" => "IL22",
        "Ka-27M" => "KA27",
        "Orion-ISR" => "ORION",
        _ => platformId.Length <= 5 ? platformId : platformId[..5]
    };
}
