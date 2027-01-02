using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;

var dataDir = ResolveDataDir(args);
var webRoot = ResolveWebRoot();
var urls = GetArg(args, "--urls") ?? "http://localhost:5050";

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = Directory.GetParent(webRoot)?.FullName ?? AppContext.BaseDirectory,
    WebRootPath = webRoot
});
builder.WebHost.UseUrls(urls);
builder.Services.ConfigureHttpJsonOptions(opts =>
{
    opts.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    opts.SerializerOptions.PropertyNameCaseInsensitive = true;
    opts.SerializerOptions.ReadCommentHandling = JsonCommentHandling.Skip;
    opts.SerializerOptions.AllowTrailingCommas = true;
    opts.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip;
    opts.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower));
});

var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();

var syncLock = new object();
var db = DataLoader.LoadFromDirectory(dataDir);
var outDir = Path.Combine(Directory.GetParent(Path.GetFullPath(dataDir))?.FullName ?? AppContext.BaseDirectory, "out");

Console.WriteLine($"SeaCombat Workbench listening on {urls}");
Console.WriteLine($"Loaded data from: {Path.GetFullPath(dataDir)}");

app.MapGet("/api/replays", () =>
{
    if (!Directory.Exists(outDir))
        return Results.Ok(Array.Empty<object>());

    var files = Directory.GetFiles(outDir, "replay*.json")
        .Concat(Directory.GetFiles(outDir, "replay*.json.gz"))
        .Select(p => new FileInfo(p))
        .OrderByDescending(f => f.LastWriteTimeUtc)
        .Select(f => new
        {
            name = f.Name,
            size_kb = Math.Round(f.Length / 1024.0, 1),
            modified_utc = f.LastWriteTimeUtc.ToString("yyyy-MM-dd HH:mm:ss")
        })
        .ToList();
    return Results.Ok(files);
});

app.MapGet("/api/replays/{name}", (string name, HttpContext httpContext) =>
{
    var safeName = Path.GetFileName(name);
    var isJson = safeName.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    var isGz = safeName.EndsWith(".json.gz", StringComparison.OrdinalIgnoreCase);
    if (string.IsNullOrWhiteSpace(safeName) || (!isJson && !isGz) || safeName != name || safeName.Contains(".."))
        return Results.BadRequest(new { error = "Tên file replay không hợp lệ." });

    var fullPath = Path.Combine(outDir, safeName);
    if (!File.Exists(fullPath))
        return Results.NotFound(new { error = $"Không tìm thấy file replay '{safeName}'." });

    if (isGz)
        httpContext.Response.Headers.ContentEncoding = "gzip";
    return Results.File(fullPath, "application/json");
});

app.MapGet("/api/data", () =>
{
    lock (syncLock)
    {
        return Results.Ok(ToDataPayload(db, dataDir));
    }
});

app.MapPost("/api/data/reload", () =>
{
    lock (syncLock)
    {
        db = DataLoader.LoadFromDirectory(dataDir);
        return Results.Ok(new { message = "Đã reload dữ liệu từ đĩa.", data = ToDataPayload(db, dataDir) });
    }
});

app.MapPost("/api/data/backup", () =>
{
    lock (syncLock)
    {
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var backupDir = Path.Combine(dataDir, "backups", stamp);
        Directory.CreateDirectory(backupDir);
        foreach (var file in Directory.GetFiles(dataDir, "*.json"))
        {
            File.Copy(file, Path.Combine(backupDir, Path.GetFileName(file)), overwrite: true);
        }
        return Results.Ok(new { message = $"Đã tạo backup tại {backupDir}", backup_dir = backupDir });
    }
});

app.MapPut("/api/data/constants", (SimConstants constants) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = constants,
            Incidents = db.Incidents,
            Weapons = db.Weapons,
            Sensors = db.Sensors,
            Platforms = db.Platforms,
            Doctrines = db.Doctrines,
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "sim_constants.json"), constants);
        db = nextDb;
        return new { message = "Đã lưu sim_constants.json" };
    });
});

app.MapPut("/api/data/incidents", (IncidentConfig incidents) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = incidents,
            Weapons = db.Weapons,
            Sensors = db.Sensors,
            Platforms = db.Platforms,
            Doctrines = db.Doctrines,
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "incidents.json"), incidents);
        db = nextDb;
        return new { message = "Đã lưu incidents.json" };
    });
});

app.MapPut("/api/data/weapons", (List<WeaponSpec> weapons) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = db.Incidents,
            Weapons = ToDict(weapons, w => w.Id, "weapon"),
            Sensors = db.Sensors,
            Platforms = db.Platforms,
            Doctrines = db.Doctrines,
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "weapons.json"), weapons);
        db = nextDb;
        return new { message = $"Đã lưu weapons.json ({weapons.Count} vũ khí)" };
    });
});

app.MapPut("/api/data/sensors", (List<SensorSpec> sensors) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = db.Incidents,
            Weapons = db.Weapons,
            Sensors = ToDict(sensors, s => s.Id, "sensor"),
            Platforms = db.Platforms,
            Doctrines = db.Doctrines,
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "sensors.json"), sensors);
        db = nextDb;
        return new { message = $"Đã lưu sensors.json ({sensors.Count} cảm biến)" };
    });
});

app.MapPut("/api/data/platforms", (List<PlatformSpec> platforms) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = db.Incidents,
            Weapons = db.Weapons,
            Sensors = db.Sensors,
            Platforms = ToDict(platforms, p => p.Id, "platform"),
            Doctrines = db.Doctrines,
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "platforms.json"), platforms);
        db = nextDb;
        return new { message = $"Đã lưu platforms.json ({platforms.Count} phương tiện)" };
    });
});

app.MapPut("/api/data/doctrines", (List<DoctrineSpec> doctrines) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = db.Incidents,
            Weapons = db.Weapons,
            Sensors = db.Sensors,
            Platforms = db.Platforms,
            Doctrines = ToDict(doctrines, d => d.Faction, "doctrine"),
            Scenarios = db.Scenarios
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "doctrines.json"), doctrines);
        db = nextDb;
        return new { message = $"Đã lưu doctrines.json ({doctrines.Count} học thuyết)" };
    });
});

app.MapPut("/api/data/scenarios", (List<ScenarioSpec> scenarios) =>
{
    return TrySave(syncLock, () =>
    {
        var nextDb = new SimDatabase
        {
            Constants = db.Constants,
            Incidents = db.Incidents,
            Weapons = db.Weapons,
            Sensors = db.Sensors,
            Platforms = db.Platforms,
            Doctrines = db.Doctrines,
            Scenarios = ToDict(scenarios, s => s.Id, "scenario")
        };
        DataLoader.Validate(nextDb);
        WriteJson(Path.Combine(dataDir, "scenarios.json"), scenarios);
        db = nextDb;
        return new { message = $"Đã lưu scenarios.json ({scenarios.Count} kịch bản)" };
    });
});

app.MapPost("/api/sim/run", (SimRunRequest req) =>
{
    SimDatabase snapshotDb;
    ScenarioSpec scenario;
    lock (syncLock)
    {
        snapshotDb = db;
        if (req.ScenarioOverride is not null)
        {
            scenario = req.ScenarioOverride;
            var err = ValidateScenarioOnly(snapshotDb, scenario);
            if (err is not null) return Results.BadRequest(new { error = err });
        }
        else if (!string.IsNullOrWhiteSpace(req.ScenarioId) && snapshotDb.Scenarios.TryGetValue(req.ScenarioId, out var sc))
        {
            scenario = sc;
        }
        else
        {
            return Results.BadRequest(new { error = $"Không tìm thấy kịch bản '{req.ScenarioId}'." });
        }
    }

    if (req.IncidentsEnabledOverride.HasValue)
    {
        var inc = snapshotDb.Incidents.Clone();
        inc.Enabled = req.IncidentsEnabledOverride.Value;
        inc.EnablePkUncertainty = req.IncidentsEnabledOverride.Value;
        snapshotDb = new SimDatabase
        {
            Constants = snapshotDb.Constants,
            Incidents = inc,
            Weapons = snapshotDb.Weapons,
            Sensors = snapshotDb.Sensors,
            Platforms = snapshotDb.Platforms,
            Doctrines = snapshotDb.Doctrines,
            Scenarios = snapshotDb.Scenarios
        };
    }

    if (req.EnableSatIsrOverride.HasValue || req.SatRevisitOverrideS.HasValue || req.SatSwathWidthMOverride.HasValue)
    {
        scenario = scenario.ShallowCloneWithOverrides(
            req.EnableSatIsrOverride,
            req.SatRevisitOverrideS is >= 60.0 ? req.SatRevisitOverrideS : null,
            req.SatSwathWidthMOverride is > 0.0 ? req.SatSwathWidthMOverride : null);
    }

    var seed = req.Seed ?? 42;
    var interval = Math.Clamp(req.ReplayIntervalS ?? 1.0, 0.5, 300.0);
    var sw = Stopwatch.StartNew();
    var engine = new BattleEngine(snapshotDb);
    var (report, replay) = engine.RunBattle(scenario, seed, recordReplay: true, replayIntervalS: interval);
    sw.Stop();

    return Results.Ok(new
    {
        report,
        replay,
        elapsed_ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
        realtime_mult = Math.Round(report.DurationS / Math.Max(sw.Elapsed.TotalSeconds, 1e-6), 0)
    });
});

app.MapPost("/api/sim/batch", (SimBatchRequest req) =>
{
    SimDatabase snapshotDb;
    ScenarioSpec scenario;
    lock (syncLock)
    {
        snapshotDb = db;
        if (req.ScenarioOverride is not null)
        {
            scenario = req.ScenarioOverride;
            var err = ValidateScenarioOnly(snapshotDb, scenario);
            if (err is not null) return Results.BadRequest(new { error = err });
        }
        else if (!string.IsNullOrWhiteSpace(req.ScenarioId) && snapshotDb.Scenarios.TryGetValue(req.ScenarioId, out var sc))
        {
            scenario = sc;
        }
        else
        {
            return Results.BadRequest(new { error = $"Không tìm thấy kịch bản '{req.ScenarioId}'." });
        }
    }

    if (req.IncidentsEnabledOverride.HasValue)
    {
        var inc = snapshotDb.Incidents.Clone();
        inc.Enabled = req.IncidentsEnabledOverride.Value;
        inc.EnablePkUncertainty = req.IncidentsEnabledOverride.Value;
        snapshotDb = new SimDatabase
        {
            Constants = snapshotDb.Constants,
            Incidents = inc,
            Weapons = snapshotDb.Weapons,
            Sensors = snapshotDb.Sensors,
            Platforms = snapshotDb.Platforms,
            Doctrines = snapshotDb.Doctrines,
            Scenarios = snapshotDb.Scenarios
        };
    }

    if (req.EnableSatIsrOverride.HasValue || req.SatRevisitOverrideS.HasValue || req.SatSwathWidthMOverride.HasValue)
    {
        scenario = scenario.ShallowCloneWithOverrides(
            req.EnableSatIsrOverride,
            req.SatRevisitOverrideS is >= 60.0 ? req.SatRevisitOverrideS : null,
            req.SatSwathWidthMOverride is > 0.0 ? req.SatSwathWidthMOverride : null);
    }

    var runs = Math.Clamp(req.Runs ?? 50, 1, 500);
    var baseSeed = req.BaseSeed ?? 1;
    var reports = new BattleReport[runs];
    var engine = new BattleEngine(snapshotDb);

    var sw = Stopwatch.StartNew();
    Parallel.For(0, runs, i =>
    {
        reports[i] = engine.RunBattle(scenario, baseSeed + i, recordReplay: false).Report;
    });
    sw.Stop();

    var winA = reports.Count(r => r.Winner == nameof(BattleWinner.TeamA));
    var winB = reports.Count(r => r.Winner == nameof(BattleWinner.TeamB));
    var draw = reports.Count(r => r.Winner == nameof(BattleWinner.Draw));
    var totalSimS = reports.Sum(r => r.DurationS);

    var unitRows = reports
        .SelectMany(r => r.Units)
        .GroupBy(u => (u.Team, u.Callsign, u.PlatformId, u.Domain))
        .Select(g =>
        {
            var n = (double)g.Count();
            return new
            {
                team = g.Key.Team,
                callsign = g.Key.Callsign,
                platform_id = g.Key.PlatformId,
                domain = g.Key.Domain,
                surv_pct = Math.Round(100.0 * g.Count(x => x.Outcome == "survived") / n, 1),
                mkill_pct = Math.Round(100.0 * g.Count(x => x.Outcome == "mission_killed") / n, 1),
                sunk_pct = Math.Round(100.0 * g.Count(x => x.Outcome == "sunk") / n, 1),
                avg_hull_pct = Math.Round(g.Average(x => x.HullPct), 1),
                avg_damage = Math.Round(g.Average(x => x.DamageDealt), 0),
                avg_kills = Math.Round(g.Average(x => x.Kills), 2),
                avg_intercepts = Math.Round(g.Average(x => x.InterceptsScored), 2),
                avg_ammo_cost = Math.Round(g.Average(x => x.AmmoCostBurned), 1)
            };
        })
        .ToList();

    var fdA = reports.Where(r => r.FirstDetectionTeamAS >= 0).Select(r => r.FirstDetectionTeamAS).ToList();
    var fdB = reports.Where(r => r.FirstDetectionTeamBS >= 0).Select(r => r.FirstDetectionTeamBS).ToList();

    return Results.Ok(new
    {
        scenario_id = scenario.Id,
        team_a_name = scenario.TeamA.Name,
        team_b_name = scenario.TeamB.Name,
        runs,
        win_a = winA,
        win_b = winB,
        draw,
        win_a_pct = Math.Round(100.0 * winA / runs, 1),
        win_b_pct = Math.Round(100.0 * winB / runs, 1),
        draw_pct = Math.Round(100.0 * draw / runs, 1),
        avg_duration_s = Math.Round(reports.Average(r => r.DurationS), 1),
        avg_first_detect_a_s = Math.Round(fdA.DefaultIfEmpty(-1).Average(), 1),
        avg_first_detect_b_s = Math.Round(fdB.DefaultIfEmpty(-1).Average(), 1),
        first_detect_a_min_s = fdA.Count > 0 ? Math.Round(fdA.Min(), 1) : -1,
        first_detect_a_max_s = fdA.Count > 0 ? Math.Round(fdA.Max(), 1) : -1,
        first_detect_b_min_s = fdB.Count > 0 ? Math.Round(fdB.Min(), 1) : -1,
        first_detect_b_max_s = fdB.Count > 0 ? Math.Round(fdB.Max(), 1) : -1,
        avg_ammo_cost_a = Math.Round(reports.Average(r => r.TotalAmmoCostTeamA), 1),
        avg_ammo_cost_b = Math.Round(reports.Average(r => r.TotalAmmoCostTeamB), 1),
        playbooks_a_init = reports.GroupBy(r => r.InitialPlaybookTeamA).ToDictionary(g => g.Key, g => g.Count()),
        playbooks_b_init = reports.GroupBy(r => r.InitialPlaybookTeamB).ToDictionary(g => g.Key, g => g.Count()),
        avg_switches_a = Math.Round(reports.Average(r => r.PlaybookSwitchesA), 2),
        avg_switches_b = Math.Round(reports.Average(r => r.PlaybookSwitchesB), 2),
        end_reasons = reports.GroupBy(r => r.EndReason).ToDictionary(g => g.Key, g => g.Count()),
        ai_sanity = new
        {
            wasted_sam_pct = reports.Any(r => r.AiSanity.WastedExpensiveSamVsDronePct.HasValue)
                ? (double?)Math.Round(reports.Where(r => r.AiSanity.WastedExpensiveSamVsDronePct.HasValue).Average(r => r.AiSanity.WastedExpensiveSamVsDronePct!.Value), 2)
                : null,
            overkill_pct = Math.Round(reports.Average(r => r.AiSanity.OverkillVsMissionKillPct), 2),
            undet_ssk_fast_pct = Math.Round(reports.Average(r => r.AiSanity.UndetectedSubHighSpeedPct), 2)
        },
        drfm_ghost_shots_wasted = reports.Sum(r => r.DrfmGhostShotsWasted),
        drfm_ghost_distractions = reports.Sum(r => r.DrfmGhostDistractions),
        elapsed_ms = Math.Round(sw.Elapsed.TotalMilliseconds, 1),
        sims_per_s = Math.Round(runs / Math.Max(sw.Elapsed.TotalSeconds, 1e-6), 1),
        realtime_mult = Math.Round(totalSimS / Math.Max(sw.Elapsed.TotalSeconds, 1e-6), 0),
        incidents_total = reports.SelectMany(r => r.IncidentsTriggered)
            .GroupBy(kv => kv.Key)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Value)),
        units = unitRows,
        weapons_a = AggregateWeaponStats(reports.SelectMany(r => r.WeaponsTeamA), runs),
        weapons_b = AggregateWeaponStats(reports.SelectMany(r => r.WeaponsTeamB), runs)
    });
});

app.Run();

static object ToDataPayload(SimDatabase db, string dataDir) => new
{
    data_dir = Path.GetFullPath(dataDir),
    constants = db.Constants,
    incidents = db.Incidents,
    weapons = db.Weapons.Values.OrderBy(w => w.Type).ThenBy(w => w.Id).ToList(),
    sensors = db.Sensors.Values.OrderBy(s => s.Type).ThenBy(s => s.Id).ToList(),
    platforms = db.Platforms.Values.OrderBy(p => p.Domain).ThenBy(p => p.Id).ToList(),
    doctrines = db.Doctrines.Values.OrderBy(d => d.Faction).ToList(),
    scenarios = db.Scenarios.Values.ToList()
};

static IResult TrySave(object syncLock, Func<object> action)
{
    lock (syncLock)
    {
        try
        {
            return Results.Ok(action());
        }
        catch (Exception ex)
        {
            return Results.BadRequest(new { error = ex.Message });
        }
    }
}

static void WriteJson<T>(string path, T value)
{
    File.WriteAllText(path, JsonSerializer.Serialize(value, DataLoader.JsonOptions));
}

static Dictionary<string, T> ToDict<T>(List<T> list, Func<T, string> key, string label)
{
    var d = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
    foreach (var item in list)
    {
        var k = key(item);
        if (string.IsNullOrWhiteSpace(k))
            throw new InvalidDataException($"Empty ID in {label}.");
        if (!d.TryAdd(k, item))
            throw new InvalidDataException($"Duplicate {label} ID: '{k}'.");
    }
    return d;
}

static string? ValidateScenarioOnly(SimDatabase db, ScenarioSpec sc)
{
    if (!db.Doctrines.ContainsKey(sc.TeamA.Faction))
        return $"Faction '{sc.TeamA.Faction}' của Team A không có doctrine.";
    if (!db.Doctrines.ContainsKey(sc.TeamB.Faction))
        return $"Faction '{sc.TeamB.Faction}' của Team B không có doctrine.";
    foreach (var isl in sc.Islands)
    {
        if (isl.RadiusM <= 0)
            return $"Đảo '{isl.Name}': radius_m phải > 0.";
        if (isl.ElevationM < 0)
            return $"Đảo '{isl.Name}': elevation_m phải >= 0.";
    }
    if (sc.MissionGoal is { } mg)
    {
        var validProfiles = new[] { "standard", "convoy_escort", "strait_breakout", "asw_barrier_hunt" };
        if (!validProfiles.Contains(mg.Profile, StringComparer.OrdinalIgnoreCase))
            return $"mission_goal.profile '{mg.Profile}' không hợp lệ.";
        if (mg.RequiredSurvivalRatio is <= 0.0 or > 1.0)
            return "mission_goal.required_survival_ratio phải nằm trong (0, 1].";
    }
    if (sc.TacticalDtS is < 0.25 or > 1.0)
        return "tactical_dt_s phải nằm trong [0.25, 1.0].";
    if (sc.OperationalDtS is < 0.5 or > 10.0)
        return "operational_dt_s phải nằm trong [0.5, 10.0].";
    if (sc.SatRevisitOverrideS is < 60.0)
        return "sat_revisit_override_s phải >= 60.";
    if (sc.SatSwathWidthM is <= 0.0)
        return "sat_swath_width_m phải > 0.";
    if (sc.AdaptiveReplayCombatIntervalS is < 0.5)
        return "adaptive_replay_combat_interval_s phải >= 0.5.";
    if (sc.CampaignLogistics is { } cl)
    {
        if (cl.CarrierAirMagazineMult <= 0.0 || cl.AirbaseMagazineMult <= 0.0)
            return "carrier_air_magazine_mult và airbase_magazine_mult phải > 0.";
        if (cl.StrikeWaveCycleS < 0.0 || cl.UnrepDurationS < 60.0)
            return "strike_wave_cycle_s >= 0 và unrep_duration_s >= 60.";
        if (cl.UnrepTriggerAmmoRatio is <= 0.0 or >= 1.0 || cl.UnrepReplenishFraction is <= 0.0 or > 1.0)
            return "unrep_trigger_ammo_ratio trong (0,1), unrep_replenish_fraction trong (0,1].";
    }
    foreach (var (sideLabel, team) in new[] { ("Team A", sc.TeamA), ("Team B", sc.TeamB) })
    {
        var abIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var ab in team.Airbases)
        {
            if (string.IsNullOrWhiteSpace(ab.Id) || !abIds.Add(ab.Id))
                return $"{sideLabel}: airbase id rỗng hoặc trùng '{ab.Id}'.";
            if (ab.RunwayHp <= 0.0 || ab.RepairTimeS <= 0.0 || ab.LaunchIntervalS < 5.0)
                return $"{sideLabel} airbase '{ab.Id}': thông số đường băng không hợp lệ.";
        }
        var tgIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tg in team.TaskGroups)
        {
            if (string.IsNullOrWhiteSpace(tg.Id))
                return $"{sideLabel}: task_group có id rỗng.";
            if (!tgIds.Add(tg.Id))
                return $"{sideLabel}: trùng task_group id '{tg.Id}'.";
            if (tg.PatrolRadiusM <= 0.0 || tg.EscortRingRadiusM <= 0.0)
                return $"{sideLabel} task_group '{tg.Id}': bán kính phải > 0.";
        }
        foreach (var u in team.Units)
        {
            if (!string.IsNullOrWhiteSpace(u.TaskGroupId) && !tgIds.Contains(u.TaskGroupId))
                return $"{sideLabel} '{u.Callsign}': task_group_id '{u.TaskGroupId}' không tồn tại.";
            if (!string.IsNullOrWhiteSpace(u.HomeAirbaseId) && !abIds.Contains(u.HomeAirbaseId))
                return $"{sideLabel} '{u.Callsign}': home_airbase_id '{u.HomeAirbaseId}' không tồn tại.";
            if (u.ArrivalTimeS is < 0.0)
                return $"{sideLabel} '{u.Callsign}': arrival_time_s phải >= 0.";
        }
    }
    foreach (var u in sc.TeamA.Units.Concat(sc.TeamB.Units))
    {
        if (!db.Platforms.TryGetValue(u.PlatformId, out var p))
            return $"Không tìm thấy platform '{u.PlatformId}' ({u.Callsign}).";
        if (p.LoadoutPresets.Count > 0 && !p.LoadoutPresets.ContainsKey(u.Loadout))
            return $"Loadout '{u.Loadout}' không tồn tại trên '{u.PlatformId}'.";
    }
    return null;
}

static object AggregateWeaponStats(IEnumerable<WeaponStats> list, int runs) =>
    list.GroupBy(w => (w.WeaponId, w.Type))
        .OrderBy(g => g.Key.Type)
        .ThenBy(g => g.Key.WeaponId)
        .Select(g => new
        {
            weapon_id = g.Key.WeaponId,
            type = g.Key.Type,
            fired = Math.Round(g.Sum(x => x.Fired) / (double)runs, 1),
            sam_intercepted = Math.Round(g.Sum(x => x.SamIntercepted) / (double)runs, 1),
            soft_killed = Math.Round(g.Sum(x => x.SoftKilled) / (double)runs, 1),
            point_def_killed = Math.Round(g.Sum(x => x.PointDefKilled) / (double)runs, 1),
            hits = Math.Round(g.Sum(x => x.Hits) / (double)runs, 1),
            kills = Math.Round(g.Sum(x => x.Kills) / (double)runs, 2),
            avg_damage = Math.Round(g.Sum(x => x.TotalDamage) / (double)runs, 0)
        }).ToList();

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }
    return null;
}

static string ResolveDataDir(string[] args)
{
    var explicitDir = GetArg(args, "--data");
    if (!string.IsNullOrWhiteSpace(explicitDir) && Directory.Exists(explicitDir))
        return explicitDir;

    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        var candidate = Path.Combine(dir.FullName, "data");
        if (File.Exists(Path.Combine(candidate, "weapons.json")))
            return candidate;
        dir = dir.Parent;
    }
    var cwdCandidate = Path.Combine(Directory.GetCurrentDirectory(), "data");
    if (File.Exists(Path.Combine(cwdCandidate, "weapons.json")))
        return cwdCandidate;

    throw new DirectoryNotFoundException("Could not find SeaCombat data/ directory. Pass --data <path>.");
}

static string ResolveWebRoot()
{
    var local = Path.Combine(AppContext.BaseDirectory, "wwwroot");
    if (Directory.Exists(local) && File.Exists(Path.Combine(local, "index.html")))
        return local;

    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir is not null)
    {
        var c1 = Path.Combine(dir.FullName, "wwwroot");
        if (File.Exists(Path.Combine(c1, "index.html"))) return c1;
        var c2 = Path.Combine(dir.FullName, "src", "SeaCombat.Workbench", "wwwroot");
        if (File.Exists(Path.Combine(c2, "index.html"))) return c2;
        dir = dir.Parent;
    }

    return Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
}

record SimRunRequest(string? ScenarioId, ScenarioSpec? ScenarioOverride, int? Seed, double? ReplayIntervalS, bool? IncidentsEnabledOverride, bool? EnableSatIsrOverride, double? SatRevisitOverrideS, double? SatSwathWidthMOverride);
record SimBatchRequest(string? ScenarioId, ScenarioSpec? ScenarioOverride, int? Runs, int? BaseSeed, bool? IncidentsEnabledOverride, bool? EnableSatIsrOverride, double? SatRevisitOverrideS, double? SatSwathWidthMOverride);
