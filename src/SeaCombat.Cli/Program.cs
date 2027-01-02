using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SeaCombat.Cli;
using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
    {
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    }
    return null;
}

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine("SeaCombat Headless Simulator CLI");
    Console.WriteLine("Commands:");
    Console.WriteLine("  validate --data <dir>");
    Console.WriteLine("  run      --data <dir> --scenario <id> [--seed 42] [--replay <path>] [--replay-interval <s>] [--sat-isr on|off] [--sat-revisit-s <s>] [--sat-swath-km <km>] [--max-hours <h>]");
    Console.WriteLine("  batch      --data <dir> --scenario <id> [--runs 50] [--seed 1] [--csv <path>] [--sat-isr on|off] [--sat-revisit-s <s>] [--sat-swath-km <km>] [--max-hours <h>]");
    Console.WriteLine("  sub-league --data <dir> [--mode close|bluewater] [--bo 3|5] [--out out/sub_league_8v8] [--no-incidents]");
    Console.WriteLine("  sub-strike --data <dir> [--seeds 20] [--out out/sub_league_strike_gauntlet] [--sample-only] [--classes id1,id2,...] [--no-incidents]");
    Console.WriteLine("  campaign   --data <dir> [--spec data/campaigns/chain_a_griffin_vs_lion.json] [--seed 1] [--runs 1] [--out out/campaign_run] [--record-replays] [--record-first 0] [--replay-interval 60] [--force-node <n>] [--external-supply <0..1>]");
    return 0;
}

var cmd = args[0].ToLowerInvariant();
var dataDir = GetArg(args, "--data") ?? "data";
var db = DataLoader.LoadFromDirectory(dataDir);
if (args.Any(a => string.Equals(a, "--no-incidents", StringComparison.OrdinalIgnoreCase)))
{
    db.Incidents.Enabled = false;
    db.Incidents.EnablePkUncertainty = false;
}

if (cmd == "validate")
{
    Console.WriteLine($"[OK] Validated data directory: {Path.GetFullPath(dataDir)}");
    Console.WriteLine($"  Weapons   : {db.Weapons.Count}");
    Console.WriteLine($"  Sensors   : {db.Sensors.Count}");
    Console.WriteLine($"  Platforms : {db.Platforms.Count}");
    Console.WriteLine($"  Doctrines : {db.Doctrines.Count}");
    Console.WriteLine($"  Scenarios : {db.Scenarios.Count} ({string.Join(", ", db.Scenarios.Keys)})");
    return 0;
}

if (cmd == "sub-league")
{
    var mode = (GetArg(args, "--mode") ?? "close").ToLowerInvariant();
    var defaultOut = mode == "bluewater" ? Path.Combine("out", "sub_league_bluewater_8v8") : Path.Combine("out", "sub_league_8v8");
    var outDir = GetArg(args, "--out") ?? defaultOut;
    var defaultBo = mode == "bluewater" ? 3 : 5;
    var bo = int.TryParse(GetArg(args, "--bo"), out var b) && b is 3 or 5 ? b : defaultBo;
    return SubLeagueRunner.Run(db, outDir, mode, bo);
}

if (cmd == "sub-strike")
{
    var outDir = GetArg(args, "--out") ?? Path.Combine("out", "sub_league_strike_gauntlet");
    var seeds = int.TryParse(GetArg(args, "--seeds"), out var sd) && sd >= 1 ? sd : 20;
    var sampleOnly = args.Any(a => string.Equals(a, "--sample-only", StringComparison.OrdinalIgnoreCase));
    var classesRaw = GetArg(args, "--classes");
    var classFilter = string.IsNullOrWhiteSpace(classesRaw)
        ? null
        : classesRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    return SubStrikeRunner.Run(db, outDir, seeds, sampleOnly, classFilter);
}

if (cmd == "campaign")
{
    return CampaignCliRunner.Run(db, args, GetArg);
}

var scenarioId = GetArg(args, "--scenario") ?? db.Scenarios.Keys.First();
if (!db.Scenarios.TryGetValue(scenarioId, out var baseScenario))
{
    Console.Error.WriteLine($"Scenario '{scenarioId}' not found. Available: {string.Join(", ", db.Scenarios.Keys)}");
    return 1;
}

bool? satIsrOverride = GetArg(args, "--sat-isr")?.ToLowerInvariant() switch
{
    "on" or "true" or "1" => true,
    "off" or "false" or "0" => false,
    _ => null
};
double? satRevisitOverride = double.TryParse(GetArg(args, "--sat-revisit-s"), NumberStyles.Float, CultureInfo.InvariantCulture, out var srs) && srs >= 60.0 ? srs : null;
double? satSwathOverride = double.TryParse(GetArg(args, "--sat-swath-km"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ssk) && ssk > 0.0 ? ssk * 1000.0 : null;
double? maxDurOverride = double.TryParse(GetArg(args, "--max-hours"), NumberStyles.Float, CultureInfo.InvariantCulture, out var mh) && mh > 0.0 ? mh * 3600.0 : null;

var scenario = (satIsrOverride.HasValue || satRevisitOverride.HasValue || satSwathOverride.HasValue || maxDurOverride.HasValue)
    ? baseScenario.ShallowCloneWithOverrides(satIsrOverride, satRevisitOverride, satSwathOverride, maxDurOverride)
    : baseScenario;

var engine = new BattleEngine(db);

if (cmd == "run")
{
    var seed = int.TryParse(GetArg(args, "--seed"), out var s) ? s : 42;
    var replayPath = GetArg(args, "--replay");
    var replayInterval = double.TryParse(GetArg(args, "--replay-interval"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ri) && ri > 0 ? ri : 1.0;

    var sw = Stopwatch.StartNew();
    var (report, replay) = engine.RunBattle(scenario, seed, recordReplay: replayPath is not null, replayIntervalS: replayInterval);
    sw.Stop();

    Console.WriteLine($"=== BATTLE REPORT: {scenario.Id} (seed={seed}) ===");
    Console.WriteLine($"Winner      : {report.Winner} ({report.EndReason})");
    Console.WriteLine($"Duration    : {report.DurationS:F1} s ({report.DurationS / 60.0:F1} min) | Wall-clock: {sw.Elapsed.TotalMilliseconds:F1} ms ({report.DurationS / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F0}x RT)");
    var satDegTxt = scenario.SatIsrDegradation is { Enabled: true } sd
        ? $", degrade={sd.DegradeStartS / 3600.0:F0}h->{sd.FullDenialAtS / 3600.0:F0}h"
        : string.Empty;
    Console.WriteLine($"Ticks       : Tactical={report.TacticalTicks} | Operational={report.OperationalTicks} | SatISR={(scenario.EnableSatIsr ? $"ON (revisit={(scenario.SatRevisitOverrideS ?? db.Doctrines[scenario.TeamA.Faction].SatRevisitS):F0}s, swath={(scenario.SatSwathWidthM.HasValue ? $"{scenario.SatSwathWidthM.Value / 1000.0:F0}km" : "full")}{satDegTxt})" : "OFF (Organic FoW)")}");
    Console.WriteLine($"1st Detect  : TeamA={report.FirstDetectionTeamAS:F1}s | TeamB={report.FirstDetectionTeamBS:F1}s");
    Console.WriteLine($"Playbooks   : TeamA=[{report.PostureTeamA}] {report.InitialPlaybookTeamA}->{report.PlaybookTeamA} ({report.PlaybookSwitchesA} sw) | TeamB=[{report.PostureTeamB}] {report.InitialPlaybookTeamB}->{report.PlaybookTeamB} ({report.PlaybookSwitchesB} sw)");
    Console.WriteLine($"Ammo Burned : TeamA={report.TotalAmmoCostTeamA:F1} | TeamB={report.TotalAmmoCostTeamB:F1}");
    if (report.CampaignScore is { } csc)
        Console.WriteLine($"Campaign    : TeamA={csc.TotalA:F1} (Cap={csc.CapitalA:F1} Sea={csc.SeaControlA:F1} Air={csc.AirSuperiorityA:F1} Log={csc.LogisticsA:F1}) | TeamB={csc.TotalB:F1} (Cap={csc.CapitalB:F1} Sea={csc.SeaControlB:F1} Air={csc.AirSuperiorityB:F1} Log={csc.LogisticsB:F1})");
    var wsStr = report.AiSanity.WastedExpensiveSamVsDronePct.HasValue ? $"{report.AiSanity.WastedExpensiveSamVsDronePct.Value:F1}%" : "N/A";
    Console.WriteLine($"AI Sanity   : WastedSAM={wsStr} | Overkill={report.AiSanity.OverkillVsMissionKillPct:F1}% | UndetSSKFast={report.AiSanity.UndetectedSubHighSpeedPct:F1}% (Pass={report.AiSanity.PassedAll})");
    if (report.DrfmGhostShotsWasted > 0 || report.DrfmGhostDistractions > 0)
        Console.WriteLine($"DRFM Effect : ShotsWasted={report.DrfmGhostShotsWasted} | Distractions={report.DrfmGhostDistractions}");
    if (report.IncidentsTriggered.Count > 0)
        Console.WriteLine($"Incidents   : {string.Join(", ", report.IncidentsTriggered.Select(kv => $"{kv.Key}={kv.Value}"))}");
    Console.WriteLine();
    Console.WriteLine($"{"Team",-6} {"Callsign",-12} {"Platform",-15} {"Outcome",-14} {"Hull%",6} {"DmgDealt",9} {"K",2} {"Fired",6} {"Int",4} {"AmmoCost",9} {"Bat%",5}");
    foreach (var u in report.Units)
    {
        Console.WriteLine($"{u.Team,-6} {u.Callsign,-12} {u.PlatformId,-15} {u.Outcome,-14} {u.HullPct,6:F1} {u.DamageDealt,9:F0} {u.Kills,2} {u.ShotsFired,6} {u.InterceptsScored,4} {u.AmmoCostBurned,9:F1} {u.BatteryPct,5:F0}");
    }

    PrintWeaponTable("Team A Weapons", report.WeaponsTeamA);
    PrintWeaponTable("Team B Weapons", report.WeaponsTeamB);

    if (replayPath is not null && replay is not null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(replayPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var replayOpts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };
        using (var fs = File.Create(replayPath))
        {
            if (replayPath.EndsWith(".gz", StringComparison.OrdinalIgnoreCase))
            {
                using var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false);
                JsonSerializer.Serialize(gz, replay, replayOpts);
            }
            else
            {
                JsonSerializer.Serialize(fs, replay, replayOpts);
            }
        }
        Console.WriteLine($"\n[OK] Replay written: {Path.GetFullPath(replayPath)} ({replay.Snapshots.Count} snapshots, {replay.Events.Count} events)");
    }
    return 0;
}

if (cmd == "batch")
{
    var runs = int.TryParse(GetArg(args, "--runs"), out var r) ? r : 50;
    var baseSeed = int.TryParse(GetArg(args, "--seed"), out var bs) ? bs : 1;
    var csvPath = GetArg(args, "--csv");

    var reports = new BattleReport[runs];
    var sw = Stopwatch.StartNew();
    Parallel.For(0, runs, i =>
    {
        reports[i] = engine.RunBattle(scenario, baseSeed + i, recordReplay: false).Report;
    });
    sw.Stop();

    var winA = reports.Count(x => x.Winner == nameof(BattleWinner.TeamA));
    var winB = reports.Count(x => x.Winner == nameof(BattleWinner.TeamB));
    var draw = reports.Count(x => x.Winner == nameof(BattleWinner.Draw));
    var avgDur = reports.Average(x => x.DurationS);
    var totalSimS = reports.Sum(x => x.DurationS);

    Console.WriteLine($"=== BATCH SUMMARY: {scenario.Id} ({runs} runs, {sw.Elapsed.TotalSeconds:F2}s, {runs / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F1} sims/s, {totalSimS / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F0}x RT) ===");
    Console.WriteLine($"Team A ({scenario.TeamA.Name,-15}): {winA,3}/{runs} ({100.0 * winA / runs:F1}%)");
    Console.WriteLine($"Team B ({scenario.TeamB.Name,-15}): {winB,3}/{runs} ({100.0 * winB / runs:F1}%)");
    Console.WriteLine($"Draw                    : {draw,3}/{runs} ({100.0 * draw / runs:F1}%)");
    Console.WriteLine($"Avg Duration            : {avgDur:F1} s ({avgDur / 60.0:F1} min)");
    Console.WriteLine($"Avg 1st Detection       : TeamA={reports.Where(x => x.FirstDetectionTeamAS >= 0).Select(x => x.FirstDetectionTeamAS).DefaultIfEmpty(-1).Average():F1}s | TeamB={reports.Where(x => x.FirstDetectionTeamBS >= 0).Select(x => x.FirstDetectionTeamBS).DefaultIfEmpty(-1).Average():F1}s");
    var pbA = string.Join(", ", reports.GroupBy(x => x.InitialPlaybookTeamA).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}={g.Count()}"));
    var pbB = string.Join(", ", reports.GroupBy(x => x.InitialPlaybookTeamB).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}={g.Count()}"));
    Console.WriteLine($"Playbooks Init A        : {pbA} (avg switches={reports.Average(x => x.PlaybookSwitchesA):F2})");
    Console.WriteLine($"Playbooks Init B        : {pbB} (avg switches={reports.Average(x => x.PlaybookSwitchesB):F2})");
    Console.WriteLine($"Avg Ammo Cost Burned    : TeamA={reports.Average(x => x.TotalAmmoCostTeamA):F1} | TeamB={reports.Average(x => x.TotalAmmoCostTeamB):F1}");
    var csList = reports.Where(x => x.CampaignScore is not null).Select(x => x.CampaignScore!).ToList();
    if (csList.Count > 0)
        Console.WriteLine($"Avg Campaign Score      : A={csList.Average(c => c.TotalA):F1} (Cap={csList.Average(c => c.CapitalA):F1} Sea={csList.Average(c => c.SeaControlA):F1} Air={csList.Average(c => c.AirSuperiorityA):F1} Log={csList.Average(c => c.LogisticsA):F1}) | B={csList.Average(c => c.TotalB):F1} (Cap={csList.Average(c => c.CapitalB):F1} Sea={csList.Average(c => c.SeaControlB):F1} Air={csList.Average(c => c.AirSuperiorityB):F1} Log={csList.Average(c => c.LogisticsB):F1})");
    var wsSamples = reports.Where(x => x.AiSanity.WastedExpensiveSamVsDronePct.HasValue).Select(x => x.AiSanity.WastedExpensiveSamVsDronePct!.Value).ToList();
    var wsAvgStr = wsSamples.Count > 0 ? $"{wsSamples.Average():F2}%" : "N/A";
    Console.WriteLine($"Avg AI Sanity           : WastedSAM={wsAvgStr} | Overkill={reports.Average(x => x.AiSanity.OverkillVsMissionKillPct):F2}% | UndetSSKFast={reports.Average(x => x.AiSanity.UndetectedSubHighSpeedPct):F2}%");
    Console.WriteLine($"DRFM Effect (total/{runs}) : ShotsWasted={reports.Sum(x => x.DrfmGhostShotsWasted)} | Distractions={reports.Sum(x => x.DrfmGhostDistractions)}");
    var incAgg = reports.SelectMany(r => r.IncidentsTriggered).GroupBy(kv => kv.Key).OrderByDescending(g => g.Sum(x => x.Value)).ToList();
    if (incAgg.Count > 0)
        Console.WriteLine($"Incidents (total/{runs}) : {string.Join(", ", incAgg.Select(g => $"{g.Key}={g.Sum(x => x.Value)}"))}");
    Console.WriteLine();

    var unitGroups = reports.SelectMany(x => x.Units).GroupBy(u => (u.Team, u.Callsign, u.PlatformId));
    Console.WriteLine($"{"Team",-6} {"Callsign",-12} {"Platform",-15} {"Surv%",6} {"MKill%",7} {"Sunk%",6} {"AvgDmg",8} {"AvgK",6} {"AvgInt",7} {"AvgAmmo",8}");
    foreach (var g in unitGroups)
    {
        var n = (double)g.Count();
        Console.WriteLine($"{g.Key.Team,-6} {g.Key.Callsign,-12} {g.Key.PlatformId,-15} {100.0 * g.Count(u => u.Outcome == "survived") / n,6:F1} {100.0 * g.Count(u => u.Outcome == "mission_killed") / n,7:F1} {100.0 * g.Count(u => u.Outcome == "sunk") / n,6:F1} {g.Average(u => u.DamageDealt),8:F0} {g.Average(u => u.Kills),6:F2} {g.Average(u => u.InterceptsScored),7:F2} {g.Average(u => u.AmmoCostBurned),8:F1}");
    }

    AggregateWeapons("Team A Avg Weapons", reports.SelectMany(x => x.WeaponsTeamA), runs);
    AggregateWeapons("Team B Avg Weapons", reports.SelectMany(x => x.WeaponsTeamB), runs);

    if (csvPath is not null)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(csvPath));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var sb = new StringBuilder();
        sb.AppendLine("seed,winner,end_reason,duration_s,first_det_a_s,first_det_b_s,ammo_a,ammo_b,overkill_pct,wasted_sam_pct,undet_ssk_pct,init_pb_a,final_pb_a,switches_a,init_pb_b,final_pb_b,switches_b,drfm_shots_wasted,drfm_distractions,score_a,score_b,cap_a,cap_b,sea_a,sea_b,air_a,air_b,log_a,log_b");
        foreach (var rep in reports)
        {
            var wsCsv = rep.AiSanity.WastedExpensiveSamVsDronePct.HasValue
                ? rep.AiSanity.WastedExpensiveSamVsDronePct.Value.ToString(CultureInfo.InvariantCulture)
                : "N/A";
            var cs = rep.CampaignScore;
            var csCsv = cs is not null
                ? FormattableString.Invariant($"{cs.TotalA},{cs.TotalB},{cs.CapitalA},{cs.CapitalB},{cs.SeaControlA},{cs.SeaControlB},{cs.AirSuperiorityA},{cs.AirSuperiorityB},{cs.LogisticsA},{cs.LogisticsB}")
                : ",,,,,,,,,";
            sb.AppendLine(FormattableString.Invariant($"{rep.Seed},{rep.Winner},{rep.EndReason},{rep.DurationS},{rep.FirstDetectionTeamAS},{rep.FirstDetectionTeamBS},{rep.TotalAmmoCostTeamA},{rep.TotalAmmoCostTeamB},{rep.AiSanity.OverkillVsMissionKillPct},{wsCsv},{rep.AiSanity.UndetectedSubHighSpeedPct},{rep.InitialPlaybookTeamA},{rep.PlaybookTeamA},{rep.PlaybookSwitchesA},{rep.InitialPlaybookTeamB},{rep.PlaybookTeamB},{rep.PlaybookSwitchesB},{rep.DrfmGhostShotsWasted},{rep.DrfmGhostDistractions},{csCsv}"));
        }
        File.WriteAllText(csvPath, sb.ToString());
        Console.WriteLine($"\n[OK] CSV written: {Path.GetFullPath(csvPath)}");
    }
    return 0;
}

Console.Error.WriteLine($"Unknown command: {cmd}");
return 1;

static void PrintWeaponTable(string title, List<WeaponStats> list)
{
    if (list.Count == 0) return;
    Console.WriteLine($"\n--- {title} ---");
    Console.WriteLine($"{"Weapon",-15} {"Type",-12} {"Fired",6} {"SAMInt",7} {"SoftK",6} {"PDK",5} {"Hits",5} {"Kills",6} {"Dmg",8}");
    foreach (var w in list)
    {
        Console.WriteLine($"{w.WeaponId,-15} {w.Type,-12} {w.Fired,6} {w.SamIntercepted,7} {w.SoftKilled,6} {w.PointDefKilled,5} {w.Hits,5} {w.Kills,6} {w.TotalDamage,8:F0}");
    }
}

static void AggregateWeapons(string title, IEnumerable<WeaponStats> all, int runs)
{
    var groups = all.GroupBy(w => (w.WeaponId, w.Type)).OrderBy(g => g.Key.Type).ThenBy(g => g.Key.WeaponId).ToList();
    if (groups.Count == 0) return;
    Console.WriteLine($"\n--- {title} (per match) ---");
    Console.WriteLine($"{"Weapon",-15} {"Type",-12} {"Fired",6} {"SAMInt",7} {"SoftK",6} {"PDK",5} {"Hits",6} {"Kills",6} {"AvgDmg",8}");
    foreach (var g in groups)
    {
        Console.WriteLine($"{g.Key.WeaponId,-15} {g.Key.Type,-12} {g.Sum(x => x.Fired) / (double)runs,6:F1} {g.Sum(x => x.SamIntercepted) / (double)runs,7:F1} {g.Sum(x => x.SoftKilled) / (double)runs,6:F1} {g.Sum(x => x.PointDefKilled) / (double)runs,5:F1} {g.Sum(x => x.Hits) / (double)runs,6:F1} {g.Sum(x => x.Kills) / (double)runs,6:F2} {g.Sum(x => x.TotalDamage) / (double)runs,8:F0}");
    }
}
