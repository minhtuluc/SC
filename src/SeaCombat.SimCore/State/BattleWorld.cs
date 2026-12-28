using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.MathUtils;

namespace SeaCombat.SimCore.State;

public sealed class BattleWorld
{
    public SimDatabase Db { get; }
    public ScenarioSpec Scenario { get; }
    public SeededRng Rng { get; }
    public int Seed { get; }
    public double Dt { get; }
    public double TimeS { get; set; }
    public int TickCount { get; set; }
    public bool RecordReplay { get; }

    public List<UnitState> Units { get; } = new();
    public List<MunitionState> Munitions { get; } = new();
    public List<SonobuoyState> Sonobuoys { get; } = new();
    public FactionTrackTable[] Tracks { get; }
    public List<SimEvent> Events { get; } = new();
    public Dictionary<string, WeaponStats> WeaponStatsByTeamAndId { get; } = new(StringComparer.OrdinalIgnoreCase);

    public BattleWinner Winner { get; set; } = BattleWinner.None;
    public string EndReason { get; set; } = string.Empty;
    public double FirstDetectionTeamAS { get; set; } = -1.0;
    public double FirstDetectionTeamBS { get; set; } = -1.0;
    public double ObjectiveScoreA { get; set; }
    public double ObjectiveScoreB { get; set; }
    public double NextSatSweepA { get; set; }
    public double NextSatSweepB { get; set; }

    // Dynamic environmental & operational incident state
    public double ActiveDuctingUntilS { get; set; }
    public double ActiveSquallUntilS { get; set; }
    public double CecBlackoutTeamAUntilS { get; set; }
    public double CecBlackoutTeamBUntilS { get; set; }
    public bool DuctingRolled { get; set; }
    public bool SquallRolled { get; set; }
    public bool BiologicsRolled { get; set; }
    public bool CecBlackoutRolled { get; set; }
    public double NextDuctingTriggerS { get; set; } = -1;
    public double NextSquallTriggerS { get; set; } = -1;
    public double NextBiologicsTriggerS { get; set; } = -1;
    public double NextCecBlackoutTriggerS { get; set; } = -1;
    public List<FalseSonarContact> FalseContacts { get; } = new();
    public Dictionary<string, double> BattleWeaponPkShift { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> IncidentCounts { get; } = new(StringComparer.OrdinalIgnoreCase);

    // AI Sanity KPI counters
    public int TotalSalvoShotsVsValidTarget { get; set; }
    public int TotalOverkillShots { get; set; }
    public int TotalExpensiveSamVsCheapDrone { get; set; }
    public int TotalSamShots { get; set; }

    private int _nextUnitId = 1;
    private int _nextMunitionId = 1;
    private int _nextSonobuoyId = 1;

    public BattleWorld(SimDatabase db, ScenarioSpec scenario, int seed, bool recordReplay = false)
    {
        Db = db;
        Scenario = scenario;
        Seed = seed;
        Rng = new SeededRng(seed);
        Dt = db.Constants.TickDtS;
        RecordReplay = recordReplay;
        Tracks = new[]
        {
            new FactionTrackTable { Team = TeamId.TeamA },
            new FactionTrackTable { Team = TeamId.TeamB }
        };

        NextSatSweepA = GetDoctrine(TeamId.TeamA).SatRevisitS * 0.45;
        NextSatSweepB = GetDoctrine(TeamId.TeamB).SatRevisitS * 0.45;

        // Pre-sample per-battle epistemic Pk uncertainty per weapon (shared reality bias per weapon family)
        if (db.Incidents.Enabled && db.Incidents.EnablePkUncertainty)
        {
            foreach (var w in db.Weapons.Values)
            {
                if (w.PkUncertainty > 0.0)
                {
                    var shift = System.Math.Clamp(Rng.NextGaussian(0.0, w.PkUncertainty), -0.22, 0.22);
                    BattleWeaponPkShift[w.Id] = shift;
                }
            }
        }

        // Pre-roll match-level environmental & network incident windows deterministically
        if (db.Incidents.Enabled)
        {
            var inc = db.Incidents;
            var span = System.Math.Max(600.0, scenario.MaxMatchDurationS * 0.65);
            if (Rng.Chance(inc.EvaporationDuctProbPerMatch))
                NextDuctingTriggerS = Rng.NextRange(60.0, span);
            if (Rng.Chance(inc.SquallFrontProbPerMatch))
                NextSquallTriggerS = Rng.NextRange(120.0, span);
            if (Rng.Chance(inc.BiologicsFalseContactProbPerMatch))
                NextBiologicsTriggerS = Rng.NextRange(90.0, span);
            if (Rng.Chance(inc.CecBlackoutProbPerMatch))
                NextCecBlackoutTriggerS = Rng.NextRange(150.0, span);
        }

        SpawnTeam(TeamId.TeamA, scenario.TeamA);
        SpawnTeam(TeamId.TeamB, scenario.TeamB);
    }

    public int AllocateMunitionId() => _nextMunitionId++;

    public int AllocateSonobuoyId() => _nextSonobuoyId++;

    public void RecordIncident(string key, TeamId? team, string message)
    {
        IncidentCounts[key] = IncidentCounts.GetValueOrDefault(key) + 1;
        LogEvent("incident", team, $"[INCIDENT:{key}] {message}");
    }

    public double GetBattlePkShift(string weaponId) =>
        BattleWeaponPkShift.TryGetValue(weaponId, out var s) ? s : 0.0;

    public int EffectiveSeaState() =>
        System.Math.Min(6, Scenario.SeaState + (TimeS < ActiveSquallUntilS ? Db.Incidents.SquallSeaStateAdd : 0));

    public WeatherType EffectiveWeather()
    {
        var baseW = GetWeather();
        if (TimeS >= ActiveSquallUntilS) return baseW;
        return baseW == WeatherType.Clear ? WeatherType.Overcast : WeatherType.Storm;
    }

    public bool IsCecBlackout(TeamId team) =>
        team == TeamId.TeamA ? TimeS < CecBlackoutTeamAUntilS : TimeS < CecBlackoutTeamBUntilS;

    public int EffectiveCecTier(UnitState u)
    {
        var tier = u.Spec.CecTier;
        if (IsCecBlackout(u.Team)) tier = System.Math.Min(3, tier + 1);
        if (TimeS < u.CicDisruptedUntilS) tier = System.Math.Min(3, tier + 1);
        return tier;
    }

    public DoctrineSpec GetDoctrine(TeamId team)
    {
        var faction = team == TeamId.TeamA ? Scenario.TeamA.Faction : Scenario.TeamB.Faction;
        return Db.Doctrines[faction];
    }

    public WeatherType GetWeather() => Scenario.Weather.ToLowerInvariant() switch
    {
        "overcast" => WeatherType.Overcast,
        "storm" => WeatherType.Storm,
        _ => WeatherType.Clear
    };

    public UnitState? GetUnit(int id) => Units.FirstOrDefault(u => u.Id == id);

    public MunitionState? GetMunition(int id) => Munitions.FirstOrDefault(m => m.Id == id);

    public WeaponStats GetOrCreateWeaponStats(TeamId team, WeaponSpec spec)
    {
        var key = $"{team}|{spec.Id}";
        if (!WeaponStatsByTeamAndId.TryGetValue(key, out var st))
        {
            st = new WeaponStats { WeaponId = spec.Id, Type = spec.Type.ToString().ToLowerInvariant() };
            WeaponStatsByTeamAndId[key] = st;
        }
        return st;
    }

    public void LogEvent(string type, TeamId? team, string message)
    {
        if (!RecordReplay && type is "detect" or "soft_kill")
            return;
        Events.Add(new SimEvent
        {
            TimeS = System.Math.Round(TimeS, 1),
            Type = type,
            Team = team?.ToString() ?? "SYS",
            Message = message
        });
    }

    public void RegisterSubFlamingDatum(TeamId victimTeam, Vec2 pos, int suspectUnitId, double jitterM = 2200.0)
    {
        var table = Tracks[(int)victimTeam];
        var angle = Rng.NextDouble() * 2.0 * System.Math.PI;
        var dist = Rng.NextDouble() * jitterM;
        var noisyPos = new Vec2(
            System.Math.Clamp(pos.X + System.Math.Cos(angle) * dist, 1000.0, Scenario.WidthM - 1000.0),
            System.Math.Clamp(pos.Y + System.Math.Sin(angle) * dist, 1000.0, Scenario.HeightM - 1000.0));

        if (table.FlamingDatums.Any(d => d.SuspectUnitId == suspectUnitId && TimeS - d.TimeS < 30.0 && Vec2.Distance(d.Pos, noisyPos) < 5000.0))
            return;

        table.FlamingDatums.Add(new SubLaunchDatum
        {
            Pos = noisyPos,
            TimeS = TimeS,
            SuspectUnitId = suspectUnitId
        });
        LogEvent("sub_datum", victimTeam, $"Flaming datum detected near ({noisyPos.X / 1000.0:F0}, {noisyPos.Y / 1000.0:F0}) km");
    }

    private void SpawnTeam(TeamId team, TeamSpawnSpec spawn)
    {
        var headingRad = spawn.HeadingDeg * System.Math.PI / 180.0;
        foreach (var us in spawn.Units)
        {
            var spec = Db.Platforms[us.PlatformId];
            var sensors = spec.SensorIds.Select(id => Db.Sensors[id]).ToList();
            var maxChannels = sensors.Sum(s => s.FireControlChannels);
            var maxRadar = sensors.Where(s => s.Type == SensorType.ActiveRadar).Select(s => s.MaxRangeM).DefaultIfEmpty(0).Max();
            var hasTowed = sensors.Any(s => s.Type == SensorType.TowedSonar);

            var initZ = us.InitialZM ?? spec.DefaultAltitudeM;
            if (spec.Domain == Domain.Subsurface)
                initZ = System.Math.Max(initZ, -(Scenario.WaterDepthM - 20.0));

            var unit = new UnitState
            {
                Id = _nextUnitId++,
                Callsign = us.Callsign,
                Team = team,
                Faction = spawn.Faction,
                Spec = spec,
                Pos = new Vec2(spawn.AnchorXM + us.OffsetXM, spawn.AnchorYM + us.OffsetYM),
                Z = initZ,
                TargetZ = initZ,
                HeadingRad = headingRad,
                TargetHeadingRad = headingRad,
                SpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                TargetSpeedMps = spec.Domain == Domain.Subsurface ? System.Math.Min(spec.CruiseSpeedMps, 3.0) : spec.CruiseSpeedMps,
                HullHp = spec.HullHp,
                SensorsHp = spec.Subsystems.Sensors,
                WeaponsHp = spec.Subsystems.Weapons,
                PropulsionHp = spec.Subsystems.Propulsion,
                FlightDeckHp = spec.Subsystems.FlightDeck,
                Sensors = sensors,
                RadarActive = spec.Domain == Domain.Air && maxRadar > 0, // Air/UAV scouts keep radar active by default
                TowedSonarDeployed = hasTowed && spec.Domain == Domain.Surface && spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase) && GetDoctrine(team).AswCaution >= 0.65,
                MaxFireControlChannels = System.Math.Max(maxChannels, spec.Domain == Domain.Surface ? 2 : 1),
                MaxRadarRangeM = maxRadar,
                ChaffIrAmmo = spec.DecoysEw.ChaffIrAmmo,
                ActiveRfDecoyAmmo = spec.DecoysEw.ActiveRfDecoyAmmo,
                AcousticDecoyAmmo = spec.DecoysEw.AcousticDecoyAmmo,
                BatteryPct = 100.0,
                AipRemainingS = spec.BatteryAipSpec?.AipEnduranceS ?? 0.0,
                FuelRemainingS = spec.EnduranceS,
                SonobuoysRemaining = spec.SonobuoyCapacity > 0
                    ? spec.SonobuoyCapacity
                    : (spec.Domain == Domain.Air && spec.RoleTags.Contains("asw", StringComparer.OrdinalIgnoreCase) ? 16 : 0)
            };

            // Load presets
            if (spec.LoadoutPresets.TryGetValue(us.Loadout, out var preset))
            {
                foreach (var mSpec in spec.LaunchMounts)
                {
                    var rt = new MountRuntimeState
                    {
                        MountId = mSpec.MountId,
                        MountClass = mSpec.MountClass
                    };
                    if (preset.TryGetValue(mSpec.MountId, out var ammoMap))
                    {
                        foreach (var (wid, count) in ammoMap)
                        {
                            rt.Ammo[wid] = count;
                            rt.InitialAmmo[wid] = count;
                        }
                    }
                    unit.Mounts.Add(rt);
                }
            }
            unit.InitialTotalAmmo = unit.RemainingTotalAmmo();
            if (spec.Domain == Domain.Subsurface && unit.Mounts.Any(m => m.InitialAmmo.Keys.Any(wid => !Db.Weapons[wid].IsSubsurfaceWeapon)))
            {
                unit.NextCommsPeekS = 90.0 + (unit.Id % 4) * 35.0;
            }
            Units.Add(unit);
        }

        // Assign HomeShipUnitId for helicopters to nearest friendly non-USV surface ship
        var teamShips = Units.Where(u => u.Team == team && u.Spec.Domain == Domain.Surface
                                         && !u.Spec.RoleTags.Contains("usv", StringComparer.OrdinalIgnoreCase)).ToList();
        if (teamShips.Count > 0)
        {
            foreach (var heli in Units.Where(u => u.Team == team && u.Spec.Domain == Domain.Air
                                                  && u.Spec.RoleTags.Contains("heli", StringComparer.OrdinalIgnoreCase)))
            {
                heli.HomeShipUnitId = teamShips.OrderBy(s => Vec2.Distance(s.Pos, heli.Pos)).First().Id;
            }
        }
    }
}
