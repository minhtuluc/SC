using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using SeaCombat.CampaignCore;
using SeaCombat.SimCore.Data;

namespace SeaCombat.Cli;

internal static class CampaignCliRunner
{
    public static int Run(SimDatabase db, string[] args, Func<string[], string, string?> getArg)
    {
        var specPath = getArg(args, "--spec") ?? Path.Combine("data", "campaigns", "chain_a_griffin_vs_lion.json");
        var seed = int.TryParse(getArg(args, "--seed"), out var s) ? s : 1;
        var runs = int.TryParse(getArg(args, "--runs"), out var r) && r >= 1 ? r : 1;
        var outDir = getArg(args, "--out") ?? Path.Combine("out", "campaign_run");
        var recordReplays = args.Any(a => string.Equals(a, "--record-replays", StringComparison.OrdinalIgnoreCase));
        var recordFirst = int.TryParse(getArg(args, "--record-first"), out var rf) && rf > 0 ? rf : 0;
        var replayInterval = double.TryParse(getArg(args, "--replay-interval"), NumberStyles.Float, CultureInfo.InvariantCulture, out var ri) && ri > 0 ? ri : 60.0;
        var forceNodeArg = getArg(args, "--force-node");
        var extSupplyArg = getArg(args, "--external-supply");

        var spec = CampaignEngine.LoadAndValidate(specPath, db);
        if (double.TryParse(extSupplyArg, NumberStyles.Float, CultureInfo.InvariantCulture, out var extSup))
            spec.ExternalSupplyFactor = Math.Clamp(extSup, 0.0, 1.0);

        Directory.CreateDirectory(outDir);
        var engine = new CampaignEngine(db);

        // Optional diagnostic single-node battle replay
        if (int.TryParse(forceNodeArg, out var forceNode))
        {
            var sw = Stopwatch.StartNew();
            var (report, replay, ctx) = engine.RunSingleNodeDiagnostic(spec, forceNode, seed, recordReplay: recordReplays, replayIntervalS: replayInterval);
            sw.Stop();
            Console.WriteLine($"=== DIAGNOSTIC NODE {forceNode:+0;-0;0} ({ctx.Scenario.Id}, seed={seed}) ===");
            Console.WriteLine($"Winner      : {report.Winner} ({report.EndReason}) | Duration={report.DurationS:F0}s ({report.DurationS / 3600.0:F2}h) | Wall={sw.Elapsed.TotalMilliseconds:F0}ms");
            Console.WriteLine($"Deployed    : A={ctx.DeployedShipsA} ships + {ctx.DeployedAirA} air | B={ctx.DeployedShipsB} ships + {ctx.DeployedAirB} air");
            Console.WriteLine($"AI Sanity   : Pass={report.AiSanity.PassedAll} | Overkill={report.AiSanity.OverkillVsMissionKillPct:F2}% | UndetSSK={report.AiSanity.UndetectedSubHighSpeedPct:F2}% | WastedSAM={(report.AiSanity.WastedExpensiveSamVsDronePct.HasValue ? $"{report.AiSanity.WastedExpensiveSamVsDronePct:F2}%" : "N/A")}");
            if (recordReplays && replay is not null)
            {
                var repPath = Path.Combine(outDir, $"diag_node_{forceNode:+0;-0;0}.replay.json.gz");
                var opts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };
                using (var fs = File.Create(repPath))
                using (var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
                    JsonSerializer.Serialize(gz, replay, opts);
                File.WriteAllText(Path.Combine(outDir, $"diag_node_{forceNode:+0;-0;0}_scenario.json"), JsonSerializer.Serialize(ctx.Scenario, DataLoader.JsonOptions));
                Console.WriteLine($"[OK] Diagnostic replay written: {repPath}");
            }
            var diagWrap = new CampaignOutcomeReport
            {
                CampaignId = $"{spec.Id}_diag_node_{forceNode}",
                Seed = seed,
                Winner = report.Winner,
                VictoryType = "Diagnostic",
                TurnsPlayed = 1,
                FinalNodeIndex = forceNode,
                TotalBattlesFought = 1,
                TotalSingleDraws = report.Winner == "Draw" ? 1 : 0,
                Turns = new List<CampaignTurnRecord>
                {
                    new()
                    {
                        Turn = 2,
                        DayStart = 15,
                        NodeIndex = forceNode,
                        NodeId = ctx.Scenario.Id,
                        BattleFought = true,
                        BattleSeed = seed,
                        Winner = report.Winner,
                        EndReason = report.EndReason,
                        DurationS = report.DurationS,
                        NextNodeIndex = forceNode,
                        DeployedShipsA = ctx.DeployedShipsA,
                        DeployedShipsB = ctx.DeployedShipsB,
                        DeployedAirA = ctx.DeployedAirA,
                        DeployedAirB = ctx.DeployedAirB,
                        AiSanityPassed = report.AiSanity.PassedAll,
                        OverkillPct = report.AiSanity.OverkillVsMissionKillPct,
                        UndetSubFastPct = report.AiSanity.UndetectedSubHighSpeedPct,
                        WastedSamPct = report.AiSanity.WastedExpensiveSamVsDronePct,
                        ReplayFile = recordReplays ? $"diag_node_{forceNode:+0;-0;0}.replay.json.gz" : null,
                        Notes = ctx.Notes
                    }
                }
            };
            File.WriteAllText(Path.Combine(outDir, $"diag_node_{forceNode:+0;-0;0}_aar.json"), JsonSerializer.Serialize(diagWrap, DataLoader.JsonOptions));
            return 0;
        }

        if (runs == 1)
        {
            var sw = Stopwatch.StartNew();
            var outcome = engine.RunCampaign(spec, seed, replayOutDir: recordReplays ? outDir : null, replayIntervalS: replayInterval);
            sw.Stop();
            if (!recordReplays)
                File.WriteAllText(Path.Combine(outDir, "campaign_aar.json"), JsonSerializer.Serialize(outcome, DataLoader.JsonOptions));

            Console.WriteLine($"=== CAMPAIGN REPORT: {spec.Id} (seed={seed}, ext_supply={spec.ExternalSupplyFactor:F2}) ===");
            Console.WriteLine($"Winner      : {outcome.Winner} ({outcome.VictoryType}) | Turns={outcome.TurnsPlayed}/{spec.MaxTurns} | Days={outcome.TotalDaysElapsed} | FinalNode={outcome.FinalNodeIndex:+0;-0;0} | Wall={sw.Elapsed.TotalSeconds:F2}s");
            Console.WriteLine($"Settlement  : A={outcome.SettlementScore.TotalA:F1} (F={outcome.SettlementScore.FrontlineA:F1} Fl={outcome.SettlementScore.FleetValueA:F1} Blk={outcome.SettlementScore.BlockadeControlA:F1} Log={outcome.SettlementScore.LogisticsReservesA:F1}) | B={outcome.SettlementScore.TotalB:F1} (F={outcome.SettlementScore.FrontlineB:F1} Fl={outcome.SettlementScore.FleetValueB:F1} Blk={outcome.SettlementScore.BlockadeControlB:F1} Log={outcome.SettlementScore.LogisticsReservesB:F1})");
            Console.WriteLine($"Battles     : {outcome.TotalBattlesFought} fought, {outcome.TotalSingleDraws} draws, {outcome.TotalOperationalYields} yields | AmmoErr={outcome.TotalAmmoConservationError}");
            Console.WriteLine($"Sunk Ships  : A={outcome.TotalSunkShipsA} | B={outcome.TotalSunkShipsB} | DockOverflow: A={outcome.DrydockOverflowTurnsA} (max {outcome.MaxDrydockQueueA}) B={outcome.DrydockOverflowTurnsB} (max {outcome.MaxDrydockQueueB})");
            Console.WriteLine();
            Console.WriteLine($"{"T",2} {"Day",4} {"+d",3} {"Ph",3} {"Nd",3} {"Winner",6} {"Reason",-18} {"DurH",5} {"DepA",6} {"DepB",6} {"SnkA",4} {"SnkB",4} {"AmmoErr",7} {"San",3} {"Next",4}");
            foreach (var t in outcome.Turns)
            {
                var ndStr = t.NodeIndex.ToString("+0;-0;0");
                var nxStr = t.NextNodeIndex.ToString("+0;-0;0");
                Console.WriteLine($"{t.Turn,2} {t.DayStart,4} {t.InterludeDaysAfter,3} {$"{t.IndustrialPhaseA}/{t.IndustrialPhaseB}",3} {ndStr,3} {t.Winner,6} {t.EndReason,-18} {t.DurationS / 3600.0,5:F2} {$"{t.DeployedShipsA}+{t.DeployedAirA}",6} {$"{t.DeployedShipsB}+{t.DeployedAirB}",6} {t.SunkShipsA,4} {t.SunkShipsB,4} {$"{t.AmmoConservationErrorA}/{t.AmmoConservationErrorB}",7} {(t.AiSanityPassed ? "OK" : "BAD"),3} {nxStr,4}");
            }
            if (outcome.BottleneckWeaponsA.Count > 0)
                Console.WriteLine($"Bottlenecks A: {string.Join(", ", outcome.BottleneckWeaponsA)}");
            if (outcome.BottleneckWeaponsB.Count > 0)
                Console.WriteLine($"Bottlenecks B: {string.Join(", ", outcome.BottleneckWeaponsB)}");
            Console.WriteLine($"[OK] AAR written: {Path.Combine(outDir, "campaign_aar.json")}");
            return 0;
        }

        // Batch mode
        var results = new CampaignOutcomeReport[runs];
        var bsw = Stopwatch.StartNew();
        Parallel.For(0, runs, i =>
        {
            var runSeed = seed + i;
            var repDir = i < recordFirst ? Path.Combine(outDir, $"replay_s{runSeed}") : null;
            results[i] = engine.RunCampaign(spec, runSeed, replayOutDir: repDir, replayIntervalS: replayInterval);
        });
        bsw.Stop();

        var summary = CampaignAnalytics.Summarize(results);
        File.WriteAllText(Path.Combine(outDir, "batch_summary.json"), JsonSerializer.Serialize(summary, DataLoader.JsonOptions));
        File.WriteAllText(Path.Combine(outDir, "batch_runs.json"), JsonSerializer.Serialize(results, DataLoader.JsonOptions));

        Console.WriteLine($"=== CAMPAIGN BATCH SUMMARY: {spec.Id} ({runs} runs, seed={seed}..{seed + runs - 1}, ext_supply={spec.ExternalSupplyFactor:F2}, wall={bsw.Elapsed.TotalSeconds:F2}s) ===");
        Console.WriteLine($"Winner      : TeamA({spec.TeamA.Name})={summary.WinsA}/{runs} ({summary.WinRateAPct:F1}%) | TeamB({spec.TeamB.Name})={summary.WinsB}/{runs} ({summary.WinRateBPct:F1}%) | Draw={summary.Draws}/{runs} ({summary.DrawRatePct:F1}%)");
        Console.WriteLine($"VictoryType : {string.Join(", ", summary.VictoryTypes.Select(kv => $"{kv.Key}={kv.Value}"))}");
        Console.WriteLine($"Pacing      : AvgTurns={summary.AvgTurns:F2} | AvgDays={summary.AvgDaysElapsed:F1} | AvgBattles={summary.AvgBattles:F2} | SingleDraw={summary.SingleBattleDrawRatePct:F1}% | AmmoErrTotal={summary.TotalAmmoConservationErrors}");
        Console.WriteLine($"Arc (WinA)  : Early(T1-4)={summary.EarlyTurnWinRateAPct:F1}% | Late(T5+)={summary.LateTurnWinRateAPct:F1}%");
        Console.WriteLine($"AI Sanity   : PassRate={summary.AiSanityPassRatePct:F1}% | AvgOverkill={summary.AvgOverkillPct:F2}% | AvgUndetSSK={summary.AvgUndetSubFastPct:F2}% | AvgWastedSAM={(summary.AvgWastedSamPct.HasValue ? $"{summary.AvgWastedSamPct:F2}%" : "N/A")}");
        Console.WriteLine($"Losses/Run  : SunkA={summary.AvgSunkShipsA:F2} (DockOv={summary.AvgDrydockOverflowA:F2}) | SunkB={summary.AvgSunkShipsB:F2} (DockOv={summary.AvgDrydockOverflowB:F2})");
        Console.WriteLine($"Node Heatmap: {string.Join(", ", summary.NodeSharePct.Select(kv => $"{kv.Key}={kv.Value:F1}% ({summary.NodeBattleCounts[kv.Key]})"))}");
        Console.WriteLine($"Top Sunk A  : {string.Join(", ", summary.AvgSunkByClassA.Take(6).Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Console.WriteLine($"Top Sunk B  : {string.Join(", ", summary.AvgSunkByClassB.Take(6).Select(kv => $"{kv.Key}={kv.Value:F2}"))}");
        Console.WriteLine($"Bottleneck A: {string.Join(", ", summary.BottleneckFrequencyA.Take(6).Select(kv => $"{kv.Key}={kv.Value}/{runs}"))}");
        Console.WriteLine($"Bottleneck B: {string.Join(", ", summary.BottleneckFrequencyB.Take(6).Select(kv => $"{kv.Key}={kv.Value}/{runs}"))}");
        Console.WriteLine($"[OK] Batch summary written: {Path.Combine(outDir, "batch_summary.json")}");
        return 0;
    }
}
