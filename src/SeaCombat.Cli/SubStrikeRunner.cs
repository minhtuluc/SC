using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using SeaCombat.SimCore;
using SeaCombat.SimCore.Data;
using SeaCombat.SimCore.Output;
using SeaCombat.SimCore.State;

namespace SeaCombat.Cli;

internal static class SubStrikeRunner
{
    private const double MarginDrawPts = 3.0;
    private const double Weight3A = 0.90;
    private const double Weight3B = 1.10;
    private const int SeedBase3A = 31000;
    private const int SeedBase3B = 32000;

    private static readonly string[] HvuCallsigns = { "HVU-1", "HVU-2", "HVU-3", "HVU-4" };
    private static readonly string[] Escort3ACallsigns = { "DDG-1", "DDG-2", "FFG-1", "FFG-2" };
    private static readonly string[] Escort3BCallsigns = { "DDG-51", "FFG-T26-1", "FFG-T26-2" };

    private sealed class StrikeGameRecord
    {
        public string Mission { get; init; } = string.Empty; // "3A" | "3B"
        public string PlatformId { get; init; } = string.Empty;
        public string Faction { get; init; } = string.Empty;
        public int SeedIdx { get; init; }
        public int Seed { get; init; }
        public string Winner { get; init; } = string.Empty;
        public string EndReason { get; init; } = string.Empty;
        public double DurationS { get; init; }
        public double Score { get; init; }
        public double PrimaryTargetDestPct { get; init; } // HVU dest (3A) or Capital dest (3B)
        public double SecondaryTargetDestPct { get; init; } // Escort attr (3A) or Escort warship dest (3B)
        public double SubSurvPct { get; init; }
        public int SubsAlive { get; init; }
        public int SubsSunk { get; init; }
        public int SubsMissionKilled { get; init; }
        public int HvuSunk { get; init; }
        public int EscortsSunk3A { get; init; }
        public int CvnSunk { get; init; }
        public int Type055Sunk { get; init; }
        public int EscortWarshipsSunk3B { get; init; }
        public double TotalDmgDealtBySubs { get; init; }
        public double FirstDetSubS { get; init; } // First detection of OPFOR by TeamB
        public double FirstDetOpforS { get; init; } // First detection of subs by TeamA
        public int AshmFired { get; init; }
        public int AshmHits { get; init; }
        public int AshmIntercepted { get; init; }
        public int AshmSoftKilled { get; init; }
        public int AshmPointDefKilled { get; init; }
        public int AshmKills { get; init; }
        public int TorpFired { get; init; }
        public int TorpHits { get; init; }
        public int TorpSoftKilled { get; init; }
        public int TorpKills { get; init; }
        public double AvgBatPct { get; init; }
        public double AvgSnorkelS { get; init; }
        public bool AnySnorkel { get; init; }
        public double UndetSubHighSpeedPct { get; init; }
        public Dictionary<string, (int fired, int hits, int intc, int sk, int pd, int kills)> WeaponDetail { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class ClassStrikeSummary
    {
        public int Rank { get; set; }
        public string PlatformId { get; init; } = string.Empty;
        public string Faction { get; init; } = string.Empty;
        public string Propulsion { get; init; } = string.Empty;
        public bool IsNuclear { get; init; }
        public bool HasAshm { get; init; }
        public string StockAshms { get; init; } = string.Empty;
        public double StrikeScore { get; set; }
        public double Score3A { get; set; }
        public double Score3B { get; set; }
        public double EloS3 { get; set; }
        public double Elo3A { get; set; }
        public double Elo3B { get; set; }
        public double HvuDestPct { get; set; }
        public double HvuSunkRatePct { get; set; }
        public double Escort3ADestPct { get; set; }
        public double Escort3ASunkRatePct { get; set; }
        public double Surv3APct { get; set; }
        public double Capital3BDestPct { get; set; }
        public double CvnSunkRatePct { get; set; }
        public double Type055SunkRatePct { get; set; }
        public double Escort3BDestPct { get; set; }
        public double Escort3BSunkRatePct { get; set; }
        public double Surv3BPct { get; set; }
        public int AshmFired { get; set; }
        public int AshmHits { get; set; }
        public int AshmIntercepted { get; set; }
        public int AshmSoftKilled { get; set; }
        public int AshmPointDefKilled { get; set; }
        public int AshmKills { get; set; }
        public int TorpFired { get; set; }
        public int TorpHits { get; set; }
        public int TorpSoftKilled { get; set; }
        public int TorpKills { get; set; }
        public double AvgDmgBySubs { get; set; }
        public double AvgFirstDetBySubsS { get; set; }
        public double AvgFirstDetByOpforS { get; set; }
        public int GamesWithOpforDetect { get; set; }
        public double AvgBatPct { get; set; }
        public double SnorkelGamesPct { get; set; }
        public double MaxUndetFastPct { get; set; }
        public int TotalGames { get; set; }
        public int Win3A { get; set; }
        public int Win3B { get; set; }
    }

    public static int Run(SimDatabase db, string outDir, int numSeeds, bool sampleOnly, string[]? classFilter)
    {
        Directory.CreateDirectory(outDir);

        if (!db.Scenarios.TryGetValue("sub_convoy_raid_2v_escort", out var base3A) ||
            !db.Scenarios.TryGetValue("sub_warship_strike_2v_sag", out var base3B))
        {
            Console.Error.WriteLine("[ERROR] Missing canonical Stage-3 scenarios (sub_convoy_raid_2v_escort / sub_warship_strike_2v_sag) in data/scenarios.json.");
            return 1;
        }

        var allSubs = db.Platforms.Values
            .Where(p => p.Domain == Domain.Subsurface)
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

        List<PlatformSpec> subs;
        if (classFilter is { Length: > 0 })
        {
            var wanted = classFilter.Select(s => s.Trim()).Where(s => s.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            subs = allSubs.Where(p => wanted.Contains(p.Id)).ToList();
            if (subs.Count == 0)
            {
                Console.Error.WriteLine($"[ERROR] No subsurface platforms matched --classes filter: {string.Join(",", classFilter)}");
                return 1;
            }
        }
        else
        {
            subs = allSubs;
        }

        var tasks = new List<(string mission, PlatformSpec spec, int seedIdx, int seed)>(subs.Count * numSeeds * 2);
        foreach (var spec in subs)
        {
            for (var s = 1; s <= numSeeds; s++)
            {
                tasks.Add(("3A", spec, s, SeedBase3A + s));
                tasks.Add(("3B", spec, s, SeedBase3B + s));
            }
        }

        Console.WriteLine($"=== SUBMARINE ANTI-SURFACE STRIKE GAUNTLET [STAGE 3{(sampleOnly ? " SAMPLE" : "")}] ===");
        Console.WriteLine($"Classes     : {subs.Count} submarine classes (2x same-class wolfpack, loadout=balanced)");
        Console.WriteLine($"Missions    : 3A Convoy Raid (4x HVU + 2x DDG-51 + 2x FFG-62 + 2x MH-60R + P-8A)");
        Console.WriteLine($"              3B Heavy Warship Strike (CVN-91 + Type-055 + DDG-51 + 2x Type-26 + 2x AW101-ASW + P-8A)");
        Console.WriteLine($"Seeds/Class : {numSeeds} matched seeds per mission ({tasks.Count} total games)");
        Console.WriteLine($"Options     : SatISR=ON (revisit=600s), StrictFoW=ON, Withdrawal=OFF, Incidents={(db.Incidents.Enabled ? "ON" : "OFF")}");
        Console.WriteLine();

        var engine = new BattleEngine(db);
        var records = new StrikeGameRecord[tasks.Count];
        var completed = 0;
        var sw = Stopwatch.StartNew();

        // Pre-build cloned scenarios per (mission, platformId)
        var scMap = new Dictionary<(string mission, string id), ScenarioSpec>();
        foreach (var spec in subs)
        {
            scMap[("3A", spec.Id)] = CloneForSub(base3A, spec, $"strike3a_{spec.Id}");
            scMap[("3B", spec.Id)] = CloneForSub(base3B, spec, $"strike3b_{spec.Id}");
        }

        Parallel.For(0, tasks.Count, idx =>
        {
            var (mission, spec, seedIdx, seed) = tasks[idx];
            var sc = scMap[(mission, spec.Id)];
            var (rep, _) = engine.RunBattle(sc, seed, recordReplay: false);

            var subUnits = rep.Units.Where(u => u.Team == "TeamB").ToList();
            var aliveSubs = subUnits.Count(u => u.Outcome != "sunk");
            var sunkSubs = subUnits.Count(u => u.Outcome == "sunk");
            var mkSubs = subUnits.Count(u => u.Outcome == "mission_killed");
            var subSurvPct = 100.0 * aliveSubs / Math.Max(1, subUnits.Count);

            var unitByCallsign = rep.Units.ToDictionary(u => u.Callsign, StringComparer.OrdinalIgnoreCase);

            double primaryDestPct, secondaryDestPct, score;
            int hvuSunk = 0, escortsSunk3A = 0, cvnSunk = 0, t055Sunk = 0, escortWarshipsSunk3B = 0;

            if (mission == "3A")
            {
                primaryDestPct = 100.0 * HvuCallsigns.Average(cs => DestructionFactor(unitByCallsign, cs));
                secondaryDestPct = 100.0 * Escort3ACallsigns.Average(cs => DestructionFactor(unitByCallsign, cs));
                hvuSunk = HvuCallsigns.Count(cs => IsSunk(unitByCallsign, cs));
                escortsSunk3A = Escort3ACallsigns.Count(cs => IsSunk(unitByCallsign, cs));
                score = 0.55 * primaryDestPct + 0.20 * secondaryDestPct + 0.25 * subSurvPct;
            }
            else
            {
                var cvnD = DestructionFactor(unitByCallsign, "CVN-1");
                var cgD = DestructionFactor(unitByCallsign, "CG-055");
                primaryDestPct = 100.0 * (0.60 * cvnD + 0.40 * cgD);
                secondaryDestPct = 100.0 * Escort3BCallsigns.Average(cs => DestructionFactor(unitByCallsign, cs));
                cvnSunk = IsSunk(unitByCallsign, "CVN-1") ? 1 : 0;
                t055Sunk = IsSunk(unitByCallsign, "CG-055") ? 1 : 0;
                escortWarshipsSunk3B = Escort3BCallsigns.Count(cs => IsSunk(unitByCallsign, cs));
                score = 0.45 * primaryDestPct + 0.30 * secondaryDestPct + 0.25 * subSurvPct;
            }

            var ashmStats = rep.WeaponsTeamB.Where(w => w.Type == "ashm").ToList();
            var torpStats = rep.WeaponsTeamB.Where(w => w.Type == "torpedo").ToList();
            var detail = new Dictionary<string, (int, int, int, int, int, int)>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in rep.WeaponsTeamB)
            {
                if (w.Fired > 0 && w.Type is "ashm" or "torpedo")
                    detail[w.WeaponId] = (w.Fired, w.Hits, w.SamIntercepted, w.SoftKilled, w.PointDefKilled, w.Kills);
            }

            records[idx] = new StrikeGameRecord
            {
                Mission = mission,
                PlatformId = spec.Id,
                Faction = spec.Factions[0],
                SeedIdx = seedIdx,
                Seed = seed,
                Winner = rep.Winner,
                EndReason = rep.EndReason,
                DurationS = rep.DurationS,
                Score = score,
                PrimaryTargetDestPct = primaryDestPct,
                SecondaryTargetDestPct = secondaryDestPct,
                SubSurvPct = subSurvPct,
                SubsAlive = aliveSubs,
                SubsSunk = sunkSubs,
                SubsMissionKilled = mkSubs,
                HvuSunk = hvuSunk,
                EscortsSunk3A = escortsSunk3A,
                CvnSunk = cvnSunk,
                Type055Sunk = t055Sunk,
                EscortWarshipsSunk3B = escortWarshipsSunk3B,
                TotalDmgDealtBySubs = subUnits.Sum(u => u.DamageDealt),
                FirstDetSubS = rep.FirstDetectionTeamBS,
                FirstDetOpforS = rep.FirstDetectionTeamAS,
                AshmFired = ashmStats.Sum(w => w.Fired),
                AshmHits = ashmStats.Sum(w => w.Hits),
                AshmIntercepted = ashmStats.Sum(w => w.SamIntercepted),
                AshmSoftKilled = ashmStats.Sum(w => w.SoftKilled),
                AshmPointDefKilled = ashmStats.Sum(w => w.PointDefKilled),
                AshmKills = ashmStats.Sum(w => w.Kills),
                TorpFired = torpStats.Sum(w => w.Fired),
                TorpHits = torpStats.Sum(w => w.Hits),
                TorpSoftKilled = torpStats.Sum(w => w.SoftKilled),
                TorpKills = torpStats.Sum(w => w.Kills),
                AvgBatPct = subUnits.Count > 0 ? subUnits.Average(u => u.BatteryPct) : 0.0,
                AvgSnorkelS = subUnits.Count > 0 ? subUnits.Average(u => u.SnorkelTimeS) : 0.0,
                AnySnorkel = subUnits.Any(u => u.SnorkelTimeS > 0.0),
                UndetSubHighSpeedPct = rep.AiSanity.UndetectedSubHighSpeedPct,
                WeaponDetail = detail
            };

            var done = Interlocked.Increment(ref completed);
            if (done % 80 == 0 || done == tasks.Count)
                Console.WriteLine(FormattableString.Invariant($"  Progress: {done,4}/{tasks.Count} games ({sw.Elapsed.TotalSeconds:F1}s)"));
        });
        sw.Stop();
        Console.WriteLine(FormattableString.Invariant($"\n[OK] Completed {tasks.Count} games in {sw.Elapsed.TotalSeconds:F2}s ({tasks.Count / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F1} sims/s)"));

        // Aggregate per-class summaries
        var ids = subs.Select(s => s.Id).ToList();
        var recsByClass = records.GroupBy(r => r.PlatformId, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var score3AMap = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var score3BMap = new Dictionary<string, double[]>(StringComparer.Ordinal);
        var summaries = new Dictionary<string, ClassStrikeSummary>(StringComparer.Ordinal);

        foreach (var spec in subs)
        {
            var gAll = recsByClass[spec.Id];
            var g3A = gAll.Where(g => g.Mission == "3A").OrderBy(g => g.SeedIdx).ToList();
            var g3B = gAll.Where(g => g.Mission == "3B").OrderBy(g => g.SeedIdx).ToList();
            score3AMap[spec.Id] = g3A.Select(g => g.Score).ToArray();
            score3BMap[spec.Id] = g3B.Select(g => g.Score).ToArray();

            var balanced = spec.LoadoutPresets.TryGetValue("balanced", out var bal) ? bal : new();
            var stockAshms = balanced.Values
                .SelectMany(m => m)
                .Where(kv => db.Weapons.TryGetValue(kv.Key, out var ws) && ws.Type == WeaponType.Ashm && kv.Value > 0)
                .GroupBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Select(grp => $"{grp.Key}x{grp.Sum(x => x.Value)}")
                .ToList();

            var detOpforGames = gAll.Where(g => g.FirstDetOpforS >= 0.0).ToList();
            var detSubGames = gAll.Where(g => g.FirstDetSubS >= 0.0).ToList();

            var m3a = g3A.Average(g => g.Score);
            var m3b = g3B.Average(g => g.Score);

            summaries[spec.Id] = new ClassStrikeSummary
            {
                PlatformId = spec.Id,
                Faction = spec.Factions[0],
                Propulsion = spec.BatteryAipSpec?.Type.ToString().ToLowerInvariant() ?? "unknown",
                IsNuclear = spec.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear,
                HasAshm = stockAshms.Count > 0,
                StockAshms = stockAshms.Count > 0 ? string.Join("+", stockAshms) : "torp-only",
                Score3A = m3a,
                Score3B = m3b,
                StrikeScore = 0.45 * m3a + 0.55 * m3b,
                HvuDestPct = g3A.Average(g => g.PrimaryTargetDestPct),
                HvuSunkRatePct = 100.0 * g3A.Sum(g => g.HvuSunk) / Math.Max(1, g3A.Count * 4),
                Escort3ADestPct = g3A.Average(g => g.SecondaryTargetDestPct),
                Escort3ASunkRatePct = 100.0 * g3A.Sum(g => g.EscortsSunk3A) / Math.Max(1, g3A.Count * 4),
                Surv3APct = g3A.Average(g => g.SubSurvPct),
                Capital3BDestPct = g3B.Average(g => g.PrimaryTargetDestPct),
                CvnSunkRatePct = 100.0 * g3B.Sum(g => g.CvnSunk) / Math.Max(1, g3B.Count),
                Type055SunkRatePct = 100.0 * g3B.Sum(g => g.Type055Sunk) / Math.Max(1, g3B.Count),
                Escort3BDestPct = g3B.Average(g => g.SecondaryTargetDestPct),
                Escort3BSunkRatePct = 100.0 * g3B.Sum(g => g.EscortWarshipsSunk3B) / Math.Max(1, g3B.Count * 3),
                Surv3BPct = g3B.Average(g => g.SubSurvPct),
                AshmFired = gAll.Sum(g => g.AshmFired),
                AshmHits = gAll.Sum(g => g.AshmHits),
                AshmIntercepted = gAll.Sum(g => g.AshmIntercepted),
                AshmSoftKilled = gAll.Sum(g => g.AshmSoftKilled),
                AshmPointDefKilled = gAll.Sum(g => g.AshmPointDefKilled),
                AshmKills = gAll.Sum(g => g.AshmKills),
                TorpFired = gAll.Sum(g => g.TorpFired),
                TorpHits = gAll.Sum(g => g.TorpHits),
                TorpSoftKilled = gAll.Sum(g => g.TorpSoftKilled),
                TorpKills = gAll.Sum(g => g.TorpKills),
                AvgDmgBySubs = gAll.Average(g => g.TotalDmgDealtBySubs),
                AvgFirstDetBySubsS = detSubGames.Count > 0 ? detSubGames.Average(g => g.FirstDetSubS) : -1.0,
                AvgFirstDetByOpforS = detOpforGames.Count > 0 ? detOpforGames.Average(g => g.FirstDetOpforS) : -1.0,
                GamesWithOpforDetect = detOpforGames.Count,
                AvgBatPct = gAll.Average(g => g.AvgBatPct),
                SnorkelGamesPct = 100.0 * gAll.Count(g => g.AnySnorkel) / Math.Max(1, gAll.Count),
                MaxUndetFastPct = gAll.Max(g => g.UndetSubHighSpeedPct),
                TotalGames = gAll.Count,
                Win3A = g3A.Count(g => g.Winner == nameof(BattleWinner.TeamB)),
                Win3B = g3B.Count(g => g.Winner == nameof(BattleWinner.TeamB))
            };
        }

        // Compute Matched-Seed Pairwise Bradley-Terry Elo
        var eloS3 = ComputeMatchedSeedElo(ids, score3AMap, score3BMap, Weight3A, Weight3B, numSeeds);
        var elo3A = ComputeMatchedSeedElo(ids, score3AMap, null, 1.0, 0.0, numSeeds);
        var elo3B = ComputeMatchedSeedElo(ids, null, score3BMap, 0.0, 1.0, numSeeds);
        foreach (var id in ids)
        {
            summaries[id].EloS3 = eloS3[id];
            summaries[id].Elo3A = elo3A[id];
            summaries[id].Elo3B = elo3B[id];
        }

        var ranked = summaries.Values
            .OrderByDescending(s => s.EloS3)
            .ThenByDescending(s => s.StrikeScore)
            .ThenByDescending(s => s.Score3B)
            .ToList();
        for (var i = 0; i < ranked.Count; i++) ranked[i].Rank = i + 1;

        // Print Leaderboard
        Console.WriteLine("\n=== STAGE 3 STANDINGS (ANTI-SURFACE STRIKE: 3A CONVOY + 3B WARSHIP SAG) ===");
        Console.WriteLine($"{"#",-3} {"Platform",-16} {"Fac",-7} {"Prop",-8} {"EloS3",6} {"Score",6} {"3A",5} {"HVU%",5} {"EscA%",6} {"SrvA%",6} {"3B",5} {"CVN%",5} {"055%",5} {"EscB%",6} {"SrvB%",6} {"AShM(F/H)",11} {"Torp(F/H)",10} {"UFS%",5}");
        foreach (var s in ranked)
        {
            Console.WriteLine(FormattableString.Invariant(
                $"{s.Rank,-3} {s.PlatformId,-16} {s.Faction,-7} {s.Propulsion,-8} {s.EloS3,6:F1} {s.StrikeScore,6:F1} {s.Score3A,5:F1} {s.HvuSunkRatePct,5:F0} {s.Escort3ASunkRatePct,6:F0} {s.Surv3APct,6:F0} {s.Score3B,5:F1} {s.CvnSunkRatePct,5:F0} {s.Type055SunkRatePct,5:F0} {s.Escort3BSunkRatePct,6:F0} {s.Surv3BPct,6:F0} {s.AshmFired + "/" + s.AshmHits,11} {s.TorpFired + "/" + s.TorpHits,10} {s.MaxUndetFastPct,5:F2}"));
        }

        // Weapon-level summary across all games
        var weaponAgg = new Dictionary<string, (int fired, int hits, int intc, int sk, int pd, int kills)>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in records)
        {
            foreach (var kv in r.WeaponDetail)
            {
                var cur = weaponAgg.GetValueOrDefault(kv.Key);
                weaponAgg[kv.Key] = (
                    cur.fired + kv.Value.fired,
                    cur.hits + kv.Value.hits,
                    cur.intc + kv.Value.intc,
                    cur.sk + kv.Value.sk,
                    cur.pd + kv.Value.pd,
                    cur.kills + kv.Value.kills);
            }
        }
        Console.WriteLine("\n=== WEAPON TELEMETRY SUMMARY ===");
        foreach (var kv in weaponAgg.OrderByDescending(x => x.Value.fired))
        {
            var v = kv.Value;
            var hitPct = v.fired > 0 ? 100.0 * v.hits / v.fired : 0.0;
            Console.WriteLine(FormattableString.Invariant(
                $"  {kv.Key,-18} Fired={v.fired,4} Hits={v.hits,4} ({hitPct,5:F1}%) Intc={v.intc,4} SK={v.sk,3} PD={v.pd,3} Kills={v.kills,3}"));
        }

        // Export replays
        var replayMeta = ExportReplays(db, engine, scMap, ranked, sampleOnly, outDir);

        // Export CSVs
        WriteStandingsCsv(Path.Combine(outDir, "standings.csv"), ranked);
        WriteGamesCsv(Path.Combine(outDir, "games_all.csv"), records);

        // Optional 3-Stage Overall Elo merge
        var overallStandings = TryComputeOverall3Stage(ranked, outDir);

        // Audit stats
        var zeroDetSub3A = records.Count(r => r.Mission == "3A" && r.FirstDetSubS < 0.0);
        var zeroDetSub3B = records.Count(r => r.Mission == "3B" && r.FirstDetSubS < 0.0);
        var zeroDetOpfor3A = records.Count(r => r.Mission == "3A" && r.FirstDetOpforS < 0.0);
        var zeroDetOpfor3B = records.Count(r => r.Mission == "3B" && r.FirstDetOpforS < 0.0);
        var maxUndetFast = records.Max(r => r.UndetSubHighSpeedPct);
        var avgUndetFast = records.Average(r => r.UndetSubHighSpeedPct);

        var summaryObj = new
        {
            stage = 3,
            sample_only = sampleOnly,
            classes = subs.Count,
            seeds_per_mission = numSeeds,
            total_games = records.Length,
            wall_clock_s = Math.Round(sw.Elapsed.TotalSeconds, 2),
            config = new
            {
                loadout = "balanced",
                enable_sat_isr = true,
                sat_revisit_override_s = 600,
                strict_fog_of_war = true,
                withdrawal_enabled = false,
                incidents_enabled = db.Incidents.Enabled,
                weight_3a = Weight3A,
                weight_3b = Weight3B,
                draw_margin_pts = MarginDrawPts,
                seed_base_3a = SeedBase3A,
                seed_base_3b = SeedBase3B
            },
            audit = new
            {
                zero_sub_detect_3a = zeroDetSub3A,
                zero_sub_detect_3b = zeroDetSub3B,
                zero_opfor_detect_3a = zeroDetOpfor3A,
                zero_opfor_detect_3b = zeroDetOpfor3B,
                max_undet_sub_high_speed_pct = Math.Round(maxUndetFast, 4),
                avg_undet_sub_high_speed_pct = Math.Round(avgUndetFast, 4),
                total_hvu_sunk = records.Where(r => r.Mission == "3A").Sum(r => r.HvuSunk),
                total_cvn_sunk = records.Where(r => r.Mission == "3B").Sum(r => r.CvnSunk),
                total_055_sunk = records.Where(r => r.Mission == "3B").Sum(r => r.Type055Sunk),
                total_subs_sunk = records.Sum(r => r.SubsSunk)
            },
            weapons = weaponAgg.OrderByDescending(x => x.Value.fired).Select(kv => new
            {
                weapon_id = kv.Key,
                fired = kv.Value.fired,
                hits = kv.Value.hits,
                hit_pct = kv.Value.fired > 0 ? Math.Round(100.0 * kv.Value.hits / kv.Value.fired, 2) : 0.0,
                sam_intercepted = kv.Value.intc,
                soft_killed = kv.Value.sk,
                point_def_killed = kv.Value.pd,
                kills = kv.Value.kills
            }).ToList(),
            replays = replayMeta,
            standings = ranked.Select(s => new
            {
                rank = s.Rank,
                platform_id = s.PlatformId,
                faction = s.Faction,
                propulsion = s.Propulsion,
                is_nuclear = s.IsNuclear,
                has_ashm = s.HasAshm,
                stock_ashms = s.StockAshms,
                elo_s3 = Math.Round(s.EloS3, 1),
                elo_3a = Math.Round(s.Elo3A, 1),
                elo_3b = Math.Round(s.Elo3B, 1),
                strike_score = Math.Round(s.StrikeScore, 2),
                score_3a = Math.Round(s.Score3A, 2),
                hvu_dest_pct = Math.Round(s.HvuDestPct, 2),
                hvu_sunk_rate_pct = Math.Round(s.HvuSunkRatePct, 2),
                escort_3a_dest_pct = Math.Round(s.Escort3ADestPct, 2),
                escort_3a_sunk_rate_pct = Math.Round(s.Escort3ASunkRatePct, 2),
                surv_3a_pct = Math.Round(s.Surv3APct, 2),
                score_3b = Math.Round(s.Score3B, 2),
                capital_3b_dest_pct = Math.Round(s.Capital3BDestPct, 2),
                cvn_sunk_rate_pct = Math.Round(s.CvnSunkRatePct, 2),
                type055_sunk_rate_pct = Math.Round(s.Type055SunkRatePct, 2),
                escort_3b_dest_pct = Math.Round(s.Escort3BDestPct, 2),
                escort_3b_sunk_rate_pct = Math.Round(s.Escort3BSunkRatePct, 2),
                surv_3b_pct = Math.Round(s.Surv3BPct, 2),
                ashm_fired = s.AshmFired,
                ashm_hits = s.AshmHits,
                ashm_intercepted = s.AshmIntercepted,
                ashm_soft_killed = s.AshmSoftKilled,
                ashm_point_def_killed = s.AshmPointDefKilled,
                ashm_kills = s.AshmKills,
                torp_fired = s.TorpFired,
                torp_hits = s.TorpHits,
                torp_soft_killed = s.TorpSoftKilled,
                torp_kills = s.TorpKills,
                avg_dmg_by_subs = Math.Round(s.AvgDmgBySubs, 0),
                avg_first_det_by_subs_s = Math.Round(s.AvgFirstDetBySubsS, 1),
                avg_first_det_by_opfor_s = Math.Round(s.AvgFirstDetByOpforS, 1),
                games_with_opfor_detect = s.GamesWithOpforDetect,
                avg_bat_pct = Math.Round(s.AvgBatPct, 1),
                snorkel_games_pct = Math.Round(s.SnorkelGamesPct, 1),
                max_undet_fast_pct = Math.Round(s.MaxUndetFastPct, 4),
                win_3a = s.Win3A,
                win_3b = s.Win3B,
                total_games = s.TotalGames
            }).ToList(),
            overall_3stage_standings = overallStandings
        };

        File.WriteAllText(
            Path.Combine(outDir, "summary.json"),
            JsonSerializer.Serialize(summaryObj, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"\n[OK] Stage 3 outputs written to: {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static ScenarioSpec CloneForSub(ScenarioSpec template, PlatformSpec sub, string newId)
    {
        var json = JsonSerializer.Serialize(template, DataLoader.JsonOptions);
        var sc = JsonSerializer.Deserialize<ScenarioSpec>(json, DataLoader.JsonOptions)!;
        sc.Id = newId;
        sc.TeamB.Name = $"{sub.Id} Wolfpack (2x)";
        sc.TeamB.Faction = sub.Factions[0];
        foreach (var u in sc.TeamB.Units)
        {
            u.PlatformId = sub.Id;
            u.Loadout = "balanced";
        }
        return sc;
    }

    private static double DestructionFactor(Dictionary<string, UnitReport> byCs, string cs)
    {
        if (!byCs.TryGetValue(cs, out var u)) return 0.0;
        if (u.Outcome == "sunk") return 1.0;
        var dmgFrac = Math.Clamp((100.0 - u.HullPct) / 100.0, 0.0, 1.0);
        if (u.Outcome == "mission_killed") return Math.Max(0.80, 0.70 * dmgFrac);
        return 0.70 * dmgFrac;
    }

    private static bool IsSunk(Dictionary<string, UnitReport> byCs, string cs)
        => byCs.TryGetValue(cs, out var u) && u.Outcome == "sunk";

    private static Dictionary<string, double> ComputeMatchedSeedElo(
        List<string> ids,
        Dictionary<string, double[]>? scores3A,
        Dictionary<string, double[]>? scores3B,
        double w3A,
        double w3B,
        int numSeeds)
    {
        const double Prior = 0.05;
        var n = ids.Count;
        var wins = new double[n];
        var gamesMat = new double[n, n];

        for (var i = 0; i < n; i++)
        {
            for (var j = i + 1; j < n; j++)
            {
                if (scores3A is not null && w3A > 0.0)
                {
                    var a = scores3A[ids[i]];
                    var b = scores3A[ids[j]];
                    for (var k = 0; k < numSeeds; k++)
                    {
                        gamesMat[i, j] += w3A;
                        gamesMat[j, i] += w3A;
                        var d = a[k] - b[k];
                        if (d > MarginDrawPts) wins[i] += w3A;
                        else if (d < -MarginDrawPts) wins[j] += w3A;
                        else { wins[i] += 0.5 * w3A; wins[j] += 0.5 * w3A; }
                    }
                }
                if (scores3B is not null && w3B > 0.0)
                {
                    var a = scores3B[ids[i]];
                    var b = scores3B[ids[j]];
                    for (var k = 0; k < numSeeds; k++)
                    {
                        gamesMat[i, j] += w3B;
                        gamesMat[j, i] += w3B;
                        var d = a[k] - b[k];
                        if (d > MarginDrawPts) wins[i] += w3B;
                        else if (d < -MarginDrawPts) wins[j] += w3B;
                        else { wins[i] += 0.5 * w3B; wins[j] += 0.5 * w3B; }
                    }
                }
            }
        }

        for (var i = 0; i < n; i++)
        {
            wins[i] += Prior * (n - 1) * 0.5;
            for (var j = 0; j < n; j++)
                if (i != j) gamesMat[i, j] += Prior;
        }

        var strength = Enumerable.Repeat(1.0, n).ToArray();
        for (var iter = 0; iter < 500; iter++)
        {
            var next = new double[n];
            var maxRelDelta = 0.0;
            for (var i = 0; i < n; i++)
            {
                var denom = 0.0;
                for (var j = 0; j < n; j++)
                {
                    if (i == j || gamesMat[i, j] <= 0.0) continue;
                    denom += gamesMat[i, j] / (strength[i] + strength[j]);
                }
                next[i] = denom > 0.0 ? wins[i] / denom : strength[i];
            }
            var geoMean = Math.Exp(next.Average(x => Math.Log(Math.Max(x, 1e-12))));
            for (var i = 0; i < n; i++)
            {
                next[i] /= geoMean;
                var rel = Math.Abs(next[i] - strength[i]) / Math.Max(strength[i], 1e-12);
                if (rel > maxRelDelta) maxRelDelta = rel;
            }
            strength = next;
            if (maxRelDelta < 1e-9) break;
        }

        var res = new Dictionary<string, double>(StringComparer.Ordinal);
        for (var i = 0; i < n; i++)
            res[ids[i]] = 1500.0 + 400.0 * Math.Log10(Math.Max(strength[i], 1e-12));
        return res;
    }

    private static List<object> ExportReplays(
        SimDatabase db,
        BattleEngine engine,
        Dictionary<(string mission, string id), ScenarioSpec> scMap,
        List<ClassStrikeSummary> ranked,
        bool sampleOnly,
        string outDir)
    {
        var saved = new List<object>();
        var opts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };

        void SaveOne(string mission, string classId, string fileName, string label)
        {
            var seed = mission == "3A" ? SeedBase3A + 1 : SeedBase3B + 1;
            var sc = scMap[(mission, classId)];
            var (rep, replay) = engine.RunBattle(sc, seed, recordReplay: true, replayIntervalS: 15.0);
            if (replay is null) return;
            var fullPath = Path.Combine(outDir, fileName);
            using (var fs = File.Create(fullPath))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
                JsonSerializer.Serialize(gz, replay, opts);
            Console.WriteLine(FormattableString.Invariant($"  [Replay] {fileName}: {mission} {classId} (seed={seed}) -> {rep.Winner} ({rep.EndReason}, {rep.DurationS / 3600:F2}h, {replay.Snapshots.Count} snaps)"));
            saved.Add(new { file = fileName, label, mission, platform_id = classId, seed, winner = rep.Winner, end_reason = rep.EndReason, duration_s = Math.Round(rep.DurationS, 1), snapshots = replay.Snapshots.Count, events = replay.Events.Count });
        }

        if (sampleOnly)
        {
            foreach (var s in ranked)
            {
                SaveOne("3A", s.PlatformId, $"sample_3a_{s.PlatformId}.json.gz", $"Sample 3A {s.PlatformId}");
                SaveOne("3B", s.PlatformId, $"sample_3b_{s.PlatformId}.json.gz", $"Sample 3B {s.PlatformId}");
            }
            return saved;
        }

        // Featured 6 replays: #1 Overall S3, Best Torpedo-Only SSK, Best Hypersonic/SSGN (distinct if possible)
        var picked = new List<(string id, string tag)>();
        var top1 = ranked[0].PlatformId;
        picked.Add((top1, "rank1"));

        var bestTorp = ranked.FirstOrDefault(s => !s.HasAshm)?.PlatformId;
        if (bestTorp is not null && picked.All(p => p.id != bestTorp))
            picked.Add((bestTorp, "best_torp_only"));

        var hyperOrSsgn = ranked.FirstOrDefault(s =>
            picked.All(p => p.id != s.PlatformId) &&
            (s.PlatformId is "Project-885M" or "Type-095" or "SSGN-726" or "Project-949A" || s.StockAshms.Contains("3M22") || s.StockAshms.Contains("YJ-21")))?.PlatformId;
        if (hyperOrSsgn is not null)
            picked.Add((hyperOrSsgn, "best_strike_specialist"));

        foreach (var (id, tag) in picked)
        {
            SaveOne("3A", id, $"replay_{tag}_3a_{id}.json.gz", $"{tag} 3A ({id})");
            SaveOne("3B", id, $"replay_{tag}_3b_{id}.json.gz", $"{tag} 3B ({id})");
        }
        return saved;
    }

    private static List<object>? TryComputeOverall3Stage(List<ClassStrikeSummary> s3List, string outDir)
    {
        var s1Path = Path.Combine("out", "sub_league_8v8", "summary.json");
        var s2Path = Path.Combine("out", "sub_league_bluewater_8v8", "summary.json");
        if (!File.Exists(s1Path) || !File.Exists(s2Path) || s3List.Count < 20) return null;

        Dictionary<string, double> LoadElo(string path)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var map = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var el in doc.RootElement.GetProperty("standings").EnumerateArray())
            {
                var id = el.GetProperty("platform_id").GetString()!;
                var elo = el.GetProperty("elo").GetDouble();
                map[id] = elo;
            }
            return map;
        }

        var elo1 = LoadElo(s1Path);
        var elo2 = LoadElo(s2Path);
        if (s3List.Any(s => !elo1.ContainsKey(s.PlatformId) || !elo2.ContainsKey(s.PlatformId))) return null;

        var rows = s3List.Select(s =>
        {
            var e1 = elo1[s.PlatformId];
            var e2 = elo2[s.PlatformId];
            var e3 = s.EloS3;
            return new
            {
                s.PlatformId,
                s.Faction,
                s.Propulsion,
                s.HasAshm,
                EloS1 = e1,
                EloS2 = e2,
                EloS3 = e3,
                Elo3A = s.Elo3A,
                Elo3B = s.Elo3B,
                OverallElo = (e1 + e2 + e3) / 3.0
            };
        }).OrderByDescending(r => r.OverallElo).ToList();

        var sb = new StringBuilder();
        sb.AppendLine("rank,platform_id,faction,propulsion,has_ashm,elo_s1_close,elo_s2_bluewater,elo_s3_strike,elo_3a_convoy,elo_3b_warship,overall_elo");
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            sb.AppendLine(FormattableString.Invariant(
                $"{i + 1},{r.PlatformId},{r.Faction},{r.Propulsion},{r.HasAshm},{r.EloS1:F1},{r.EloS2:F1},{r.EloS3:F1},{r.Elo3A:F1},{r.Elo3B:F1},{r.OverallElo:F1}"));
        }
        File.WriteAllText(Path.Combine(outDir, "overall_3stage_elo.csv"), sb.ToString());

        Console.WriteLine("\n=== OVERALL 3-STAGE SUBMARINE ELO LEADERBOARD ===");
        Console.WriteLine($"{"#",-3} {"Platform",-16} {"Prop",-8} {"EloS1",7} {"EloS2",7} {"EloS3",7} {"Overall",8}");
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            Console.WriteLine(FormattableString.Invariant(
                $"{i + 1,-3} {r.PlatformId,-16} {r.Propulsion,-8} {r.EloS1,7:F1} {r.EloS2,7:F1} {r.EloS3,7:F1} {r.OverallElo,8:F1}"));
        }

        return rows.Select((r, i) => (object)new
        {
            rank = i + 1,
            platform_id = r.PlatformId,
            faction = r.Faction,
            propulsion = r.Propulsion,
            has_ashm = r.HasAshm,
            elo_s1_close = Math.Round(r.EloS1, 1),
            elo_s2_bluewater = Math.Round(r.EloS2, 1),
            elo_s3_strike = Math.Round(r.EloS3, 1),
            elo_3a_convoy = Math.Round(r.Elo3A, 1),
            elo_3b_warship = Math.Round(r.Elo3B, 1),
            overall_elo = Math.Round(r.OverallElo, 1)
        }).ToList();
    }

    private static void WriteStandingsCsv(string path, List<ClassStrikeSummary> ranked)
    {
        var sb = new StringBuilder();
        sb.AppendLine("rank,platform_id,faction,propulsion,is_nuclear,has_ashm,stock_ashms,elo_s3,elo_3a,elo_3b,strike_score,score_3a,hvu_dest_pct,hvu_sunk_rate_pct,escort_3a_dest_pct,escort_3a_sunk_rate_pct,surv_3a_pct,score_3b,capital_3b_dest_pct,cvn_sunk_rate_pct,type055_sunk_rate_pct,escort_3b_dest_pct,escort_3b_sunk_rate_pct,surv_3b_pct,ashm_fired,ashm_hits,ashm_intercepted,ashm_soft_killed,ashm_point_def_killed,ashm_kills,torp_fired,torp_hits,torp_soft_killed,torp_kills,avg_dmg_by_subs,avg_first_det_by_subs_s,avg_first_det_by_opfor_s,games_with_opfor_detect,avg_bat_pct,snorkel_games_pct,max_undet_fast_pct,win_3a,win_3b,total_games");
        foreach (var s in ranked)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{s.Rank},{s.PlatformId},{s.Faction},{s.Propulsion},{s.IsNuclear},{s.HasAshm},{s.StockAshms},{s.EloS3:F1},{s.Elo3A:F1},{s.Elo3B:F1},{s.StrikeScore:F2},{s.Score3A:F2},{s.HvuDestPct:F2},{s.HvuSunkRatePct:F2},{s.Escort3ADestPct:F2},{s.Escort3ASunkRatePct:F2},{s.Surv3APct:F2},{s.Score3B:F2},{s.Capital3BDestPct:F2},{s.CvnSunkRatePct:F2},{s.Type055SunkRatePct:F2},{s.Escort3BDestPct:F2},{s.Escort3BSunkRatePct:F2},{s.Surv3BPct:F2},{s.AshmFired},{s.AshmHits},{s.AshmIntercepted},{s.AshmSoftKilled},{s.AshmPointDefKilled},{s.AshmKills},{s.TorpFired},{s.TorpHits},{s.TorpSoftKilled},{s.TorpKills},{s.AvgDmgBySubs:F0},{s.AvgFirstDetBySubsS:F1},{s.AvgFirstDetByOpforS:F1},{s.GamesWithOpforDetect},{s.AvgBatPct:F1},{s.SnorkelGamesPct:F1},{s.MaxUndetFastPct:F4},{s.Win3A},{s.Win3B},{s.TotalGames}"));
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static void WriteGamesCsv(string path, StrikeGameRecord[] records)
    {
        var sb = new StringBuilder();
        sb.AppendLine("mission,platform_id,faction,seed_idx,seed,winner,end_reason,duration_s,score,primary_dest_pct,secondary_dest_pct,sub_surv_pct,subs_alive,subs_sunk,subs_mk,hvu_sunk,escorts_sunk_3a,cvn_sunk,type055_sunk,escorts_sunk_3b,dmg_by_subs,first_det_sub_s,first_det_opfor_s,ashm_fired,ashm_hits,ashm_intc,ashm_sk,ashm_pd,ashm_kills,torp_fired,torp_hits,torp_sk,torp_kills,avg_bat_pct,avg_snorkel_s,any_snorkel,undet_fast_pct");
        foreach (var r in records.OrderBy(x => x.PlatformId, StringComparer.Ordinal).ThenBy(x => x.Mission).ThenBy(x => x.SeedIdx))
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{r.Mission},{r.PlatformId},{r.Faction},{r.SeedIdx},{r.Seed},{r.Winner},{r.EndReason},{r.DurationS:F1},{r.Score:F2},{r.PrimaryTargetDestPct:F2},{r.SecondaryTargetDestPct:F2},{r.SubSurvPct:F2},{r.SubsAlive},{r.SubsSunk},{r.SubsMissionKilled},{r.HvuSunk},{r.EscortsSunk3A},{r.CvnSunk},{r.Type055Sunk},{r.EscortWarshipsSunk3B},{r.TotalDmgDealtBySubs:F0},{r.FirstDetSubS:F1},{r.FirstDetOpforS:F1},{r.AshmFired},{r.AshmHits},{r.AshmIntercepted},{r.AshmSoftKilled},{r.AshmPointDefKilled},{r.AshmKills},{r.TorpFired},{r.TorpHits},{r.TorpSoftKilled},{r.TorpKills},{r.AvgBatPct:F1},{r.AvgSnorkelS:F1},{r.AnySnorkel},{r.UndetSubHighSpeedPct:F4}"));
        }
        File.WriteAllText(path, sb.ToString());
    }
}
