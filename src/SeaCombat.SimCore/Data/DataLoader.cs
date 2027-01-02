using System.Text.Json;
using System.Text.Json.Serialization;

namespace SeaCombat.SimCore.Data;

public sealed class SimDatabase
{
    public SimConstants Constants { get; init; } = new();
    public IncidentConfig Incidents { get; init; } = new();
    public Dictionary<string, WeaponSpec> Weapons { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, SensorSpec> Sensors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, PlatformSpec> Platforms { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, DoctrineSpec> Doctrines { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ScenarioSpec> Scenarios { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class DataLoader
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static SimDatabase LoadFromDirectory(string dataDir)
    {
        if (!Directory.Exists(dataDir))
            throw new DirectoryNotFoundException($"Data directory not found: {dataDir}");

        var constants = File.Exists(Path.Combine(dataDir, "sim_constants.json"))
            ? LoadSingle<SimConstants>(Path.Combine(dataDir, "sim_constants.json"))
            : new SimConstants();

        var incidents = File.Exists(Path.Combine(dataDir, "incidents.json"))
            ? LoadSingle<IncidentConfig>(Path.Combine(dataDir, "incidents.json"))
            : new IncidentConfig();

        var weapons = LoadList<WeaponSpec>(Path.Combine(dataDir, "weapons.json"));
        var sensors = LoadList<SensorSpec>(Path.Combine(dataDir, "sensors.json"));
        var platforms = LoadList<PlatformSpec>(Path.Combine(dataDir, "platforms.json"));
        var doctrines = LoadList<DoctrineSpec>(Path.Combine(dataDir, "doctrines.json"));
        var scenarios = LoadList<ScenarioSpec>(Path.Combine(dataDir, "scenarios.json"));

        var db = new SimDatabase
        {
            Constants = constants,
            Incidents = incidents,
            Weapons = ToUniqueDict(weapons, w => w.Id, "weapon"),
            Sensors = ToUniqueDict(sensors, s => s.Id, "sensor"),
            Platforms = ToUniqueDict(platforms, p => p.Id, "platform"),
            Doctrines = ToUniqueDict(doctrines, d => d.Faction, "doctrine"),
            Scenarios = ToUniqueDict(scenarios, sc => sc.Id, "scenario")
        };

        Validate(db);
        return db;
    }

    private static T LoadSingle<T>(string path)
    {
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<T>(json, JsonOptions)
               ?? throw new InvalidDataException($"Failed to deserialize {path}");
    }

    private static List<T> LoadList<T>(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Required data file missing: {path}");
        var json = File.ReadAllText(path);
        return JsonSerializer.Deserialize<List<T>>(json, JsonOptions)
               ?? throw new InvalidDataException($"Failed to deserialize list from {path}");
    }

    private static Dictionary<string, T> ToUniqueDict<T>(List<T> items, Func<T, string> keySelector, string label)
    {
        var dict = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            var key = keySelector(item);
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidDataException($"Empty ID encountered in {label} data.");
            if (!dict.TryAdd(key, item))
                throw new InvalidDataException($"Duplicate {label} ID: '{key}'.");
        }
        return dict;
    }

    public static void Validate(SimDatabase db)
    {
        var errors = new List<string>();

        foreach (var w in db.Weapons.Values)
        {
            if (w.Phases.Count == 0 && !w.IsEnergyWeapon && w.Type != State.WeaponType.Ciws && w.Type != State.WeaponType.Railgun)
                errors.Add($"Weapon '{w.Id}': must define at least one phase.");
            if (w.VlsSize <= 0)
                errors.Add($"Weapon '{w.Id}': vls_size must be > 0.");
            if (w.PayloadWeaponId is not null && !db.Weapons.ContainsKey(w.PayloadWeaponId))
                errors.Add($"Weapon '{w.Id}': payload_weapon_id '{w.PayloadWeaponId}' not found.");
            if (w.Reliability is < 0.0 or > 1.0)
                errors.Add($"Weapon '{w.Id}': reliability must be in [0, 1].");
            if (w.PkUncertainty is < 0.0 or > 0.5)
                errors.Add($"Weapon '{w.Id}': pk_uncertainty must be in [0, 0.5].");
            if (w.MaxGLoad < 0.0)
                errors.Add($"Weapon '{w.Id}': max_g_load must be >= 0.");
            if (w.BoostTimeS < 0.0)
                errors.Add($"Weapon '{w.Id}': boost_time_s must be >= 0.");
            if (w.DragCoeff < 0.0)
                errors.Add($"Weapon '{w.Id}': drag_coeff must be >= 0.");
            if (w.EccmResistance is < 0.0 or > 1.0)
                errors.Add($"Weapon '{w.Id}': eccm_resistance must be in [0, 1].");
            if (w.DatalinkJamResistance is < 0.0 or > 1.0)
                errors.Add($"Weapon '{w.Id}': datalink_jam_resistance must be in [0, 1].");
        }

        foreach (var s in db.Sensors.Values)
        {
            if (s.LpiFactor is <= 0.0 or > 1.5)
                errors.Add($"Sensor '{s.Id}': lpi_factor must be in (0, 1.5].");
        }

        foreach (var p in db.Platforms.Values)
        {
            foreach (var sid in p.SensorIds)
            {
                if (!db.Sensors.ContainsKey(sid))
                    errors.Add($"Platform '{p.Id}': sensor_id '{sid}' not found.");
            }

            var mountMap = new Dictionary<string, LaunchMountSpec>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in p.LaunchMounts)
            {
                if (!mountMap.TryAdd(m.MountId, m))
                    errors.Add($"Platform '{p.Id}': duplicate mount_id '{m.MountId}'.");

                foreach (var wid in m.AllowedWeaponIds)
                {
                    if (!db.Weapons.ContainsKey(wid))
                        errors.Add($"Platform '{p.Id}' mount '{m.MountId}': weapon '{wid}' not found.");
                }
            }

            foreach (var (presetName, mountDict) in p.LoadoutPresets)
            {
                foreach (var (mountId, ammoDict) in mountDict)
                {
                    if (!mountMap.TryGetValue(mountId, out var mount))
                    {
                        errors.Add($"Platform '{p.Id}' preset '{presetName}': mount '{mountId}' not found.");
                        continue;
                    }

                    var usedCells = 0.0;
                    foreach (var (wid, count) in ammoDict)
                    {
                        if (!db.Weapons.TryGetValue(wid, out var w))
                        {
                            errors.Add($"Platform '{p.Id}' preset '{presetName}': weapon '{wid}' not found.");
                            continue;
                        }
                        if (!mount.AllowedWeaponIds.Contains(wid, StringComparer.OrdinalIgnoreCase))
                            errors.Add($"Platform '{p.Id}' preset '{presetName}' mount '{mountId}': weapon '{wid}' is not allowed.");
                        if (count < 0)
                            errors.Add($"Platform '{p.Id}' preset '{presetName}': negative count for '{wid}'.");
                        if (!w.IsEnergyWeapon && w.Type != State.WeaponType.Ciws && w.Type != State.WeaponType.MainGun && w.Type != State.WeaponType.Railgun)
                            usedCells += count * w.VlsSize;
                    }

                    if (mount.MountClass is not ("ciws_gun" or "laser_hel" or "main_gun" or "railgun_pd") && usedCells > mount.Cells + 1e-6)
                    {
                        errors.Add($"Platform '{p.Id}' preset '{presetName}' mount '{mountId}': used {usedCells:F2} cells exceeds capacity {mount.Cells:F2}.");
                    }
                }
            }
        }

        foreach (var sc in db.Scenarios.Values)
        {
            if (sc.TacticalDtS is < 0.25 or > 1.0)
                errors.Add($"Scenario '{sc.Id}': tactical_dt_s must be in [0.25, 1.0].");
            if (sc.OperationalDtS is < 0.5 or > 10.0)
                errors.Add($"Scenario '{sc.Id}': operational_dt_s must be in [0.5, 10.0].");
            if (sc.SatRevisitOverrideS is < 60.0)
                errors.Add($"Scenario '{sc.Id}': sat_revisit_override_s must be >= 60.");
            if (sc.SatSwathWidthM is <= 0.0)
                errors.Add($"Scenario '{sc.Id}': sat_swath_width_m must be > 0.");
            if (sc.AdaptiveReplayCombatIntervalS is < 0.5)
                errors.Add($"Scenario '{sc.Id}': adaptive_replay_combat_interval_s must be >= 0.5.");
            if (sc.CampaignLogistics is { } cl)
            {
                if (cl.CarrierAirMagazineMult <= 0.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.carrier_air_magazine_mult must be > 0.");
                if (cl.AirbaseMagazineMult <= 0.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.airbase_magazine_mult must be > 0.");
                if (cl.StrikeWaveCycleS < 0.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.strike_wave_cycle_s must be >= 0.");
                if (cl.UnrepTriggerAmmoRatio is <= 0.0 or >= 1.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.unrep_trigger_ammo_ratio must be in (0, 1).");
                if (cl.UnrepReplenishFraction is <= 0.0 or > 1.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.unrep_replenish_fraction must be in (0, 1].");
                if (cl.UnrepDurationS < 60.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_logistics.unrep_duration_s must be >= 60.");
            }
            var validWeather = new[] { "clear", "overcast", "storm" };
            foreach (var wf in sc.WeatherFronts)
            {
                if (wf.EndTimeS <= wf.StartTimeS)
                    errors.Add($"Scenario '{sc.Id}' weather_front '{wf.Id}': end_time_s must be > start_time_s.");
                if (wf.RadiusM <= 0.0)
                    errors.Add($"Scenario '{sc.Id}' weather_front '{wf.Id}': radius_m must be > 0.");
                if (!validWeather.Contains(wf.Weather, StringComparer.OrdinalIgnoreCase))
                    errors.Add($"Scenario '{sc.Id}' weather_front '{wf.Id}': invalid weather '{wf.Weather}'.");
                if (wf.SeaStateAdd < 0)
                    errors.Add($"Scenario '{sc.Id}' weather_front '{wf.Id}': sea_state_add must be >= 0.");
            }
            if (sc.DiurnalCycle is { Enabled: true } dc)
            {
                if (dc.StartLocalHour is < 0.0 or >= 24.0)
                    errors.Add($"Scenario '{sc.Id}': diurnal_cycle.start_local_hour must be in [0, 24).");
                if (dc.NightEoMult <= 0.0 || dc.NightIrContrastMult <= 0.0 || dc.NightDeckIntervalMult <= 0.0 || dc.NightDuctingBonusMult <= 0.0)
                    errors.Add($"Scenario '{sc.Id}': diurnal_cycle multipliers must be > 0.");
            }
            foreach (var bz in sc.BathymetryZones)
            {
                if (bz.RadiusM <= 0.0)
                    errors.Add($"Scenario '{sc.Id}' bathymetry_zone '{bz.Name}': radius_m must be > 0.");
                if (bz.WaterDepthM < 40.0)
                    errors.Add($"Scenario '{sc.Id}' bathymetry_zone '{bz.Name}': water_depth_m must be >= 40.");
                if (bz.ActiveSonarReverbMult is <= 0.0 or > 1.5)
                    errors.Add($"Scenario '{sc.Id}' bathymetry_zone '{bz.Name}': active_sonar_reverb_mult must be in (0, 1.5].");
            }
            if (sc.CampaignScoring is { Enabled: true } cs)
            {
                if (cs.CapitalAttritionWeight < 0.0 || cs.SeaControlWeight < 0.0 || cs.AirSuperiorityWeight < 0.0 || cs.LogisticsSustainmentWeight < 0.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_scoring weights must be >= 0.");
                var sumW = cs.CapitalAttritionWeight + cs.SeaControlWeight + cs.AirSuperiorityWeight + cs.LogisticsSustainmentWeight;
                if (sumW < 0.99 || sumW > 1.01)
                    errors.Add($"Scenario '{sc.Id}': campaign_scoring weights must sum to ~1.0 (got {sumW:F3}).");
                if (cs.DrawMarginPoints < 0.0)
                    errors.Add($"Scenario '{sc.Id}': campaign_scoring.draw_margin_points must be >= 0.");
            }
            if (sc.SatIsrDegradation is { Enabled: true } sd)
            {
                if (sd.DegradeStartS < 0.0)
                    errors.Add($"Scenario '{sc.Id}': sat_isr_degradation.degrade_start_s must be >= 0.");
                if (sd.FullDenialAtS <= sd.DegradeStartS)
                    errors.Add($"Scenario '{sc.Id}': sat_isr_degradation.full_denial_at_s must be > degrade_start_s.");
                if (sd.MaxRevisitMult < 1.0)
                    errors.Add($"Scenario '{sc.Id}': sat_isr_degradation.max_revisit_mult must be >= 1.0.");
                if (sd.MinSwathFraction is <= 0.0 or > 1.0)
                    errors.Add($"Scenario '{sc.Id}': sat_isr_degradation.min_swath_fraction must be in (0, 1].");
                if (sd.MinPassProb is < 0.0 or > 1.0)
                    errors.Add($"Scenario '{sc.Id}': sat_isr_degradation.min_pass_prob must be in [0, 1].");
            }
            foreach (var isl in sc.Islands)
            {
                if (isl.RadiusM <= 0)
                    errors.Add($"Scenario '{sc.Id}' island '{isl.Name}': radius_m must be > 0.");
                if (isl.ElevationM < 0)
                    errors.Add($"Scenario '{sc.Id}' island '{isl.Name}': elevation_m must be >= 0.");
            }
            if (sc.MissionGoal is { } mg)
            {
                var validProfiles = new[] { "standard", "convoy_escort", "strait_breakout", "asw_barrier_hunt" };
                if (!validProfiles.Contains(mg.Profile, StringComparer.OrdinalIgnoreCase))
                    errors.Add($"Scenario '{sc.Id}': invalid mission_goal.profile '{mg.Profile}'.");
                if (mg.RequiredSurvivalRatio is <= 0.0 or > 1.0)
                    errors.Add($"Scenario '{sc.Id}': mission_goal.required_survival_ratio must be in (0, 1].");
            }
            ValidateTeam(sc, "team_a", sc.TeamA, db, errors);
            ValidateTeam(sc, "team_b", sc.TeamB, db, errors);
        }

        if (errors.Count > 0)
            throw new InvalidDataException("Data validation failed:\n - " + string.Join("\n - ", errors));
    }

    private static void ValidateTeam(ScenarioSpec sc, string side, TeamSpawnSpec team, SimDatabase db, List<string> errors)
    {
        var scenarioId = sc.Id;
        if (!db.Doctrines.ContainsKey(team.Faction))
            errors.Add($"Scenario '{scenarioId}' {side}: doctrine for faction '{team.Faction}' not found.");

        var tgIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tg in team.TaskGroups)
        {
            if (string.IsNullOrWhiteSpace(tg.Id))
            {
                errors.Add($"Scenario '{scenarioId}' {side}: task_group has empty id.");
                continue;
            }
            if (!tgIds.Add(tg.Id))
                errors.Add($"Scenario '{scenarioId}' {side}: duplicate task_group id '{tg.Id}'.");
            if (tg.PatrolRadiusM <= 0.0)
                errors.Add($"Scenario '{scenarioId}' {side} task_group '{tg.Id}': patrol_radius_m must be > 0.");
            if (tg.EscortRingRadiusM <= 0.0)
                errors.Add($"Scenario '{scenarioId}' {side} task_group '{tg.Id}': escort_ring_radius_m must be > 0.");
            foreach (var wp in tg.Waypoints)
            {
                if (wp.TimeS < 0.0)
                    errors.Add($"Scenario '{scenarioId}' {side} task_group '{tg.Id}': waypoint time_s must be >= 0.");
                if (wp.X < 0.0 || wp.X > sc.WidthM || wp.Y < 0.0 || wp.Y > sc.HeightM)
                    errors.Add($"Scenario '{scenarioId}' {side} task_group '{tg.Id}': waypoint ({wp.X}, {wp.Y}) is out of bounds [0,{sc.WidthM}]x[0,{sc.HeightM}].");
            }
        }

        var abIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ab in team.Airbases)
        {
            if (string.IsNullOrWhiteSpace(ab.Id))
            {
                errors.Add($"Scenario '{scenarioId}' {side}: airbase has empty id.");
                continue;
            }
            if (!abIds.Add(ab.Id))
                errors.Add($"Scenario '{scenarioId}' {side}: duplicate airbase id '{ab.Id}'.");
            if (ab.X < 0.0 || ab.X > sc.WidthM || ab.Y < 0.0 || ab.Y > sc.HeightM)
                errors.Add($"Scenario '{scenarioId}' {side} airbase '{ab.Id}': ({ab.X}, {ab.Y}) out of bounds.");
            if (ab.RunwayHp <= 0.0)
                errors.Add($"Scenario '{scenarioId}' {side} airbase '{ab.Id}': runway_hp must be > 0.");
            if (ab.RepairTimeS <= 0.0)
                errors.Add($"Scenario '{scenarioId}' {side} airbase '{ab.Id}': repair_time_s must be > 0.");
            if (ab.LaunchIntervalS < 5.0)
                errors.Add($"Scenario '{scenarioId}' {side} airbase '{ab.Id}': launch_interval_s must be >= 5.");
        }

        foreach (var u in team.Units)
        {
            if (!db.Platforms.TryGetValue(u.PlatformId, out var p))
            {
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': platform '{u.PlatformId}' not found.");
                continue;
            }
            if (p.LoadoutPresets.Count > 0 && !p.LoadoutPresets.ContainsKey(u.Loadout))
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': loadout '{u.Loadout}' not found on platform '{u.PlatformId}'.");
            if (!string.IsNullOrWhiteSpace(u.TaskGroupId) && !tgIds.Contains(u.TaskGroupId))
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': task_group_id '{u.TaskGroupId}' not found in {side}.task_groups.");
            if (!string.IsNullOrWhiteSpace(u.HomeAirbaseId) && !abIds.Contains(u.HomeAirbaseId))
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': home_airbase_id '{u.HomeAirbaseId}' not found in {side}.airbases.");
            if (u.ArrivalTimeS is < 0.0)
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': arrival_time_s must be >= 0.");
            if (u.HomeBaseXM is { } hbx && (hbx < 0.0 || hbx > sc.WidthM))
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': home_base_x_m={hbx} out of bounds [0,{sc.WidthM}].");
            if (u.HomeBaseYM is { } hby && (hby < 0.0 || hby > sc.HeightM))
                errors.Add($"Scenario '{scenarioId}' {side} '{u.Callsign}': home_base_y_m={hby} out of bounds [0,{sc.HeightM}].");
        }
    }
}
