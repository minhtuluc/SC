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

internal static class SubLeagueRunner
{
    private sealed record LeagueModeConfig(
        string Mode,
        int BestOf,
        int WidthM,
        int HeightM,
        int CenterX,
        int CenterY,
        int AnchorOffsetM,
        int OffsetXM,
        int[] StaggeredY,
        int PatrolRadiusM,
        double WaterDepthM,
        double ThermoclineDepthM,
        double AmbientNoiseDb,
        int SeaState,
        string Weather,
        double MaxDurationS,
        double OperationalDtS,
        double InitialZM,
        TeamPosture Posture,
        List<TaskGroupWaypointSpec> Waypoints,
        int SeedBase,
        double ReplayIntervalS,
        double ReplayCombatIntervalS,
        string FeaturedScenarioId,
        string FeaturedLabel);

    private static LeagueModeConfig BuildConfig(string mode, int bestOf)
    {
        if (string.Equals(mode, "bluewater", StringComparison.OrdinalIgnoreCase))
        {
            return new LeagueModeConfig(
                Mode: "bluewater",
                BestOf: bestOf,
                WidthM: 600000,
                HeightM: 380000,
                CenterX: 300000,
                CenterY: 190000,
                AnchorOffsetM: 220000,
                OffsetXM: 10000,
                StaggeredY: new[] { -70000, -50000, -30000, -10000, 10000, 30000, 50000, 70000 },
                PatrolRadiusM: 40000,
                WaterDepthM: 3500,
                ThermoclineDepthM: -140,
                AmbientNoiseDb: 68,
                SeaState: 4,
                Weather: "overcast",
                MaxDurationS: 259200.0,
                OperationalDtS: 10.0,
                InitialZM: -170.0,
                Posture: TeamPosture.FleetClash,
                Waypoints: new List<TaskGroupWaypointSpec>
                {
                    new() { TimeS = 64800, X = 300000, Y = 190000 },
                    new() { TimeS = 129600, X = 300000, Y = 285000 },
                    new() { TimeS = 194400, X = 300000, Y = 95000 },
                    new() { TimeS = 259200, X = 300000, Y = 190000 }
                },
                SeedBase: 20000,
                ReplayIntervalS: 30.0,
                ReplayCombatIntervalS: 15.0,
                FeaturedScenarioId: "sub_bluewater_endurance_8v8_arena",
                FeaturedLabel: "Featured Blue-Water Arena (Astute vs U212NFS)");
        }
        return new LeagueModeConfig(
            Mode: "close",
            BestOf: bestOf,
            WidthM: 220000,
            HeightM: 220000,
            CenterX: 110000,
            CenterY: 110000,
            AnchorOffsetM: 55000,
            OffsetXM: 8000,
            StaggeredY: new[] { -56000, -40000, -24000, -8000, 8000, 24000, 40000, 56000 },
            PatrolRadiusM: 30000,
            WaterDepthM: 2000,
            ThermoclineDepthM: -120,
            AmbientNoiseDb: 66,
            SeaState: 3,
            Weather: "clear",
            MaxDurationS: 36000.0,
            OperationalDtS: 5.0,
            InitialZM: -150.0,
            Posture: TeamPosture.StealthBreakout,
            Waypoints: new List<TaskGroupWaypointSpec>(),
            SeedBase: 10000,
            ReplayIntervalS: 10.0,
            ReplayCombatIntervalS: 10.0,
            FeaturedScenarioId: "sub_hunter_killer_8v8_arena",
            FeaturedLabel: "Featured Arena (Astute vs SSN-21)");
    }

    private sealed class GameRecord
    {
        public int FixtureIdx { get; init; }
        public int GameIdx { get; init; }
        public int Seed { get; init; }
        public string SubA { get; init; } = string.Empty;
        public string SubB { get; init; } = string.Empty;
        public string Winner { get; init; } = string.Empty;
        public string EndReason { get; init; } = string.Empty;
        public double DurationS { get; init; }
        public double FirstDetA { get; init; }
        public double FirstDetB { get; init; }
        public int SunkByA { get; init; }
        public int SunkByB { get; init; }
        public int MissionKilledA { get; init; }
        public int MissionKilledB { get; init; }
        public double DmgByA { get; init; }
        public double DmgByB { get; init; }
        public int TorpsFiredA { get; init; }
        public int TorpsHitsA { get; init; }
        public int TorpsSoftKilledA { get; init; }
        public int TorpsKillsA { get; init; }
        public int TorpsFiredB { get; init; }
        public int TorpsHitsB { get; init; }
        public int TorpsSoftKilledB { get; init; }
        public int TorpsKillsB { get; init; }
        public int Va111FiredA { get; init; }
        public int Va111HitsA { get; init; }
        public int Va111FiredB { get; init; }
        public int Va111HitsB { get; init; }
        public bool AnySnorkelA { get; set; }
        public bool AnySnorkelB { get; set; }
        public double AvgBatA { get; init; }
        public double AvgBatB { get; init; }
        public double AvgSnorkelA { get; init; }
        public double AvgSnorkelB { get; init; }
        public double UndetSubHighSpeedPct { get; init; }
    }

    private sealed class FixtureResult
    {
        public int FixtureIdx { get; init; }
        public string SubA { get; init; } = string.Empty;
        public string SubB { get; init; } = string.Empty;
        public string FactionA { get; init; } = string.Empty;
        public string FactionB { get; init; } = string.Empty;
        public double PtsA { get; init; }
        public double PtsB { get; init; }
        public int WinsA { get; init; }
        public int WinsB { get; init; }
        public int Draws { get; init; }
        public int LeaguePtsA { get; init; }
        public int LeaguePtsB { get; init; }
        public int SunkByA { get; init; }
        public int SunkByB { get; init; }
        public int GamesPlayed => Games.Count;
        public List<GameRecord> Games { get; init; } = new();
    }

    private sealed class TeamStanding
    {
        public string PlatformId { get; init; } = string.Empty;
        public string Faction { get; init; } = string.Empty;
        public string Propulsion { get; init; } = string.Empty;
        public bool IsNuclear { get; init; }
        public int SeriesPlayed { get; set; }
        public int SeriesW { get; set; }
        public int SeriesD { get; set; }
        public int SeriesL { get; set; }
        public int LeaguePts { get; set; }
        public int GamesPlayed { get; set; }
        public int GameW { get; set; }
        public int GameD { get; set; }
        public int GameL { get; set; }
        public int EnemiesSunk { get; set; }
        public int OwnSunk { get; set; }
        public int OwnMissionKilled { get; set; }
        public int TotalUnitsFielded { get; set; }
        public double TotalDamageDealt { get; set; }
        public int TorpsFired { get; set; }
        public int TorpsHits { get; set; }
        public int TorpsSoftKilled { get; set; }
        public int TorpsKills { get; set; }
        public int FirstDetectGames { get; set; }
        public int FirstDetectWins { get; set; }
        public int DetectedGames { get; set; }
        public double SumFirstDetectS { get; set; }
        public double SumDurationS { get; set; }
        public double SumBatteryPct { get; set; }
        public double SumSnorkelS { get; set; }
        public int SnorkelGames { get; set; }
        public double SumUndetFastPct { get; set; }
        public double MaxUndetFastPct { get; set; }
        public int VsSsnW { get; set; }
        public int VsSsnD { get; set; }
        public int VsSsnL { get; set; }
        public int VsSskW { get; set; }
        public int VsSskD { get; set; }
        public int VsSskL { get; set; }
        public int HomeGameW { get; set; }
        public int HomeGameD { get; set; }
        public int HomeGameL { get; set; }
        public int AwayGameW { get; set; }
        public int AwayGameD { get; set; }
        public int AwayGameL { get; set; }
        public double Elo { get; set; } = 1500.0;
        public int Rank { get; set; }

        public int GameDiff => GameW - GameL;
        public int SubKillDiff => EnemiesSunk - OwnSunk;
        public double SurvPct => TotalUnitsFielded > 0 ? 100.0 * (TotalUnitsFielded - OwnSunk - OwnMissionKilled) / TotalUnitsFielded : 0.0;
        public double TorpHitPct => TorpsFired > 0 ? 100.0 * TorpsHits / TorpsFired : 0.0;
        public double FirstDetectPct => GamesPlayed > 0 ? 100.0 * FirstDetectGames / GamesPlayed : 0.0;
        public double FirstDetectWinPct => FirstDetectGames > 0 ? 100.0 * FirstDetectWins / FirstDetectGames : 0.0;
        public double AvgFirstDetectS => DetectedGames > 0 ? SumFirstDetectS / DetectedGames : -1.0;
        public double AvgDurationS => GamesPlayed > 0 ? SumDurationS / GamesPlayed : 0.0;
        public double AvgDurationH => AvgDurationS / 3600.0;
        public double AvgBatteryPct => GamesPlayed > 0 ? SumBatteryPct / GamesPlayed : 0.0;
        public double AvgSnorkelS => GamesPlayed > 0 ? SumSnorkelS / GamesPlayed : 0.0;
        public double AvgSnorkelMin => AvgSnorkelS / 60.0;
        public double SnorkelGamesPct => GamesPlayed > 0 ? 100.0 * SnorkelGames / GamesPlayed : 0.0;
        public double AvgUndetFastPct => GamesPlayed > 0 ? SumUndetFastPct / GamesPlayed : 0.0;
    }

    public static int Run(SimDatabase db, string outDir, string mode = "close", int bestOf = 5)
    {
        var cfg = BuildConfig(mode, bestOf);
        var winThreshold = (bestOf / 2) + 1.0; // Bo3 -> 2.0, Bo5 -> 3.0
        Directory.CreateDirectory(outDir);
        var subs = db.Platforms.Values
            .Where(p => p.Domain == Domain.Subsurface)
            .OrderBy(p => p.Id, StringComparer.Ordinal)
            .ToList();

        if (subs.Count != 20)
            Console.WriteLine($"[WARN] Expected 20 subsurface platforms, found {subs.Count}.");

        var pairs = new List<(int idx, PlatformSpec a, PlatformSpec b)>();
        var fixtureIdx = 0;
        for (var i = 0; i < subs.Count; i++)
        {
            for (var j = 0; j < subs.Count; j++)
            {
                if (i == j) continue;
                pairs.Add((fixtureIdx++, subs[i], subs[j]));
            }
        }

        Console.WriteLine($"=== SUBMARINE HUNTER-KILLER 8v8 LEAGUE [{cfg.Mode.ToUpperInvariant()} / Bo{cfg.BestOf}] ===");
        Console.WriteLine($"Teams       : {subs.Count} submarine classes (8x same-class per team)");
        Console.WriteLine($"Format      : Double Round-Robin ({pairs.Count} Bo{cfg.BestOf} fixtures, Football Scoring: W=1/D=0.5/L=0, first to {winThreshold:0}, 3-1-0 league pts)");
        Console.WriteLine($"Arena       : {cfg.WidthM / 1000}x{cfg.HeightM / 1000} km, depth={cfg.WaterDepthM:F0}m, thermo={cfg.ThermoclineDepthM:F0}m, NL={cfg.AmbientNoiseDb:F0}dB, SS={cfg.SeaState}, R={cfg.PatrolRadiusM / 1000}km, max={cfg.MaxDurationS / 3600:F0}h, opDt={cfg.OperationalDtS:F0}s");
        Console.WriteLine($"Options     : loadout=sub_hunter, initial_z={cfg.InitialZM:F0}m, posture={cfg.Posture}, waypoints={cfg.Waypoints.Count}, withdrawal=OFF, incidents={(db.Incidents.Enabled ? "ON" : "OFF")}");
        Console.WriteLine();

        var engine = new BattleEngine(db);
        var results = new FixtureResult[pairs.Count];
        var completed = 0;
        var sw = Stopwatch.StartNew();

        Parallel.For(0, pairs.Count, k =>
        {
            var (idx, specA, specB) = pairs[k];
            var scenario = BuildArenaScenario(cfg, $"league_{cfg.Mode}_{idx:D3}_{specA.Id}_vs_{specB.Id}", specA, specB, recordReplayInterval: false);
            var games = new List<GameRecord>(cfg.BestOf);
            double ptsA = 0.0, ptsB = 0.0;
            int winsA = 0, winsB = 0, draws = 0;
            int sunkByA = 0, sunkByB = 0;

            for (var g = 1; g <= cfg.BestOf; g++)
            {
                var seed = cfg.SeedBase + idx * 10 + g;
                var (rep, _) = engine.RunBattle(scenario, seed, recordReplay: false);

                if (rep.Winner == nameof(BattleWinner.TeamA)) { ptsA += 1.0; winsA++; }
                else if (rep.Winner == nameof(BattleWinner.TeamB)) { ptsB += 1.0; winsB++; }
                else { ptsA += 0.5; ptsB += 0.5; draws++; }

                var unitsA = rep.Units.Where(u => u.Team == "TeamA").ToList();
                var unitsB = rep.Units.Where(u => u.Team == "TeamB").ToList();
                var gSunkByA = unitsB.Count(u => u.Outcome == "sunk");
                var gSunkByB = unitsA.Count(u => u.Outcome == "sunk");
                var gMkA = unitsA.Count(u => u.Outcome == "mission_killed");
                var gMkB = unitsB.Count(u => u.Outcome == "mission_killed");
                sunkByA += gSunkByA;
                sunkByB += gSunkByB;

                var tA = rep.WeaponsTeamA.Where(w => w.Type == "torpedo").ToList();
                var tB = rep.WeaponsTeamB.Where(w => w.Type == "torpedo").ToList();
                var vaA = rep.WeaponsTeamA.Where(w => w.WeaponId.Equals("VA-111", StringComparison.OrdinalIgnoreCase)).ToList();
                var vaB = rep.WeaponsTeamB.Where(w => w.WeaponId.Equals("VA-111", StringComparison.OrdinalIgnoreCase)).ToList();

                games.Add(new GameRecord
                {
                    FixtureIdx = idx,
                    GameIdx = g,
                    Seed = seed,
                    SubA = specA.Id,
                    SubB = specB.Id,
                    Winner = rep.Winner,
                    EndReason = rep.EndReason,
                    DurationS = rep.DurationS,
                    FirstDetA = rep.FirstDetectionTeamAS,
                    FirstDetB = rep.FirstDetectionTeamBS,
                    SunkByA = gSunkByA,
                    SunkByB = gSunkByB,
                    MissionKilledA = gMkA,
                    MissionKilledB = gMkB,
                    DmgByA = unitsA.Sum(u => u.DamageDealt),
                    DmgByB = unitsB.Sum(u => u.DamageDealt),
                    TorpsFiredA = tA.Sum(w => w.Fired),
                    TorpsHitsA = tA.Sum(w => w.Hits),
                    TorpsSoftKilledA = tA.Sum(w => w.SoftKilled),
                    TorpsKillsA = tA.Sum(w => w.Kills),
                    TorpsFiredB = tB.Sum(w => w.Fired),
                    TorpsHitsB = tB.Sum(w => w.Hits),
                    TorpsSoftKilledB = tB.Sum(w => w.SoftKilled),
                    TorpsKillsB = tB.Sum(w => w.Kills),
                    Va111FiredA = vaA.Sum(w => w.Fired),
                    Va111HitsA = vaA.Sum(w => w.Hits),
                    Va111FiredB = vaB.Sum(w => w.Fired),
                    Va111HitsB = vaB.Sum(w => w.Hits),
                    AvgBatA = unitsA.Count > 0 ? unitsA.Average(u => u.BatteryPct) : 0.0,
                    AvgBatB = unitsB.Count > 0 ? unitsB.Average(u => u.BatteryPct) : 0.0,
                    AvgSnorkelA = unitsA.Count > 0 ? unitsA.Average(u => u.SnorkelTimeS) : 0.0,
                    AvgSnorkelB = unitsB.Count > 0 ? unitsB.Average(u => u.SnorkelTimeS) : 0.0,
                    AnySnorkelA = unitsA.Any(u => u.SnorkelTimeS > 0.0),
                    AnySnorkelB = unitsB.Any(u => u.SnorkelTimeS > 0.0),
                    UndetSubHighSpeedPct = rep.AiSanity.UndetectedSubHighSpeedPct
                });

                if (ptsA >= winThreshold || ptsB >= winThreshold)
                    break;
            }

            int lPtsA, lPtsB;
            if (ptsA > ptsB) { lPtsA = 3; lPtsB = 0; }
            else if (ptsB > ptsA) { lPtsA = 0; lPtsB = 3; }
            else { lPtsA = 1; lPtsB = 1; }

            results[k] = new FixtureResult
            {
                FixtureIdx = idx,
                SubA = specA.Id,
                SubB = specB.Id,
                FactionA = specA.Factions[0],
                FactionB = specB.Factions[0],
                PtsA = ptsA,
                PtsB = ptsB,
                WinsA = winsA,
                WinsB = winsB,
                Draws = draws,
                LeaguePtsA = lPtsA,
                LeaguePtsB = lPtsB,
                SunkByA = sunkByA,
                SunkByB = sunkByB,
                Games = games
            };

            var done = Interlocked.Increment(ref completed);
            if (done % 50 == 0 || done == pairs.Count)
                Console.WriteLine(FormattableString.Invariant($"  Progress: {done,3}/{pairs.Count} fixtures ({sw.Elapsed.TotalSeconds:F1}s)"));
        });
        sw.Stop();

        var allGames = results.SelectMany(r => r.Games).ToList();
        var totalSimHours = allGames.Sum(g => g.DurationS) / 3600.0;
        Console.WriteLine(FormattableString.Invariant($"\n[OK] Finished {results.Length} Bo{cfg.BestOf} fixtures ({allGames.Count} games) in {sw.Elapsed.TotalSeconds:F2}s ({allGames.Count / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F1} sims/s, {totalSimHours * 3600.0 / Math.Max(sw.Elapsed.TotalSeconds, 1e-6):F0}x RT)"));

        // Build standings
        var standings = subs.ToDictionary(
            s => s.Id,
            s => new TeamStanding
            {
                PlatformId = s.Id,
                Faction = s.Factions[0],
                Propulsion = s.BatteryAipSpec?.Type.ToString().ToLowerInvariant() ?? "unknown",
                IsNuclear = s.BatteryAipSpec?.Type == SubmarinePowerType.Nuclear
            },
            StringComparer.Ordinal);

        var h2hSeriesPts = new Dictionary<(string a, string b), int>();
        var h2hRecord = new Dictionary<(string a, string b), (int w, int d, int l, double gw, double gl)>();

        foreach (var fx in results)
        {
            var sa = standings[fx.SubA];
            var sb = standings[fx.SubB];

            sa.SeriesPlayed++; sb.SeriesPlayed++;
            sa.LeaguePts += fx.LeaguePtsA; sb.LeaguePts += fx.LeaguePtsB;
            if (fx.LeaguePtsA == 3) { sa.SeriesW++; sb.SeriesL++; if (sb.IsNuclear) sa.VsSsnW++; else sa.VsSskW++; if (sa.IsNuclear) sb.VsSsnL++; else sb.VsSskL++; }
            else if (fx.LeaguePtsB == 3) { sa.SeriesL++; sb.SeriesW++; if (sb.IsNuclear) sa.VsSsnL++; else sa.VsSskL++; if (sa.IsNuclear) sb.VsSsnW++; else sb.VsSskW++; }
            else { sa.SeriesD++; sb.SeriesD++; if (sb.IsNuclear) sa.VsSsnD++; else sa.VsSskD++; if (sa.IsNuclear) sb.VsSsnD++; else sb.VsSskD++; }

            AddH2h(h2hSeriesPts, h2hRecord, fx.SubA, fx.SubB, fx.LeaguePtsA, fx.PtsA, fx.PtsB);
            AddH2h(h2hSeriesPts, h2hRecord, fx.SubB, fx.SubA, fx.LeaguePtsB, fx.PtsB, fx.PtsA);

            foreach (var g in fx.Games)
            {
                sa.GamesPlayed++; sb.GamesPlayed++;
                sa.TotalUnitsFielded += 8; sb.TotalUnitsFielded += 8;
                sa.EnemiesSunk += g.SunkByA; sa.OwnSunk += g.SunkByB;
                sb.EnemiesSunk += g.SunkByB; sb.OwnSunk += g.SunkByA;
                sa.OwnMissionKilled += g.MissionKilledA; sb.OwnMissionKilled += g.MissionKilledB;
                sa.TotalDamageDealt += g.DmgByA; sb.TotalDamageDealt += g.DmgByB;
                sa.TorpsFired += g.TorpsFiredA; sa.TorpsHits += g.TorpsHitsA; sa.TorpsSoftKilled += g.TorpsSoftKilledA; sa.TorpsKills += g.TorpsKillsA;
                sb.TorpsFired += g.TorpsFiredB; sb.TorpsHits += g.TorpsHitsB; sb.TorpsSoftKilled += g.TorpsSoftKilledB; sb.TorpsKills += g.TorpsKillsB;
                sa.SumDurationS += g.DurationS; sb.SumDurationS += g.DurationS;
                sa.SumBatteryPct += g.AvgBatA; sb.SumBatteryPct += g.AvgBatB;
                sa.SumSnorkelS += g.AvgSnorkelA; sb.SumSnorkelS += g.AvgSnorkelB;
                if (g.AnySnorkelA) sa.SnorkelGames++;
                if (g.AnySnorkelB) sb.SnorkelGames++;
                sa.SumUndetFastPct += g.UndetSubHighSpeedPct; sb.SumUndetFastPct += g.UndetSubHighSpeedPct;
                if (g.UndetSubHighSpeedPct > sa.MaxUndetFastPct) sa.MaxUndetFastPct = g.UndetSubHighSpeedPct;
                if (g.UndetSubHighSpeedPct > sb.MaxUndetFastPct) sb.MaxUndetFastPct = g.UndetSubHighSpeedPct;

                if (g.FirstDetA >= 0.0) { sa.DetectedGames++; sa.SumFirstDetectS += g.FirstDetA; }
                if (g.FirstDetB >= 0.0) { sb.DetectedGames++; sb.SumFirstDetectS += g.FirstDetB; }

                var aDetFirst = g.FirstDetA >= 0.0 && (g.FirstDetB < 0.0 || g.FirstDetA < g.FirstDetB);
                var bDetFirst = g.FirstDetB >= 0.0 && (g.FirstDetA < 0.0 || g.FirstDetB < g.FirstDetA);
                if (aDetFirst) { sa.FirstDetectGames++; if (g.Winner == nameof(BattleWinner.TeamA)) sa.FirstDetectWins++; }
                if (bDetFirst) { sb.FirstDetectGames++; if (g.Winner == nameof(BattleWinner.TeamB)) sb.FirstDetectWins++; }

                if (g.Winner == nameof(BattleWinner.TeamA)) { sa.GameW++; sa.HomeGameW++; sb.GameL++; sb.AwayGameL++; }
                else if (g.Winner == nameof(BattleWinner.TeamB)) { sa.GameL++; sa.HomeGameL++; sb.GameW++; sb.AwayGameW++; }
                else { sa.GameD++; sa.HomeGameD++; sb.GameD++; sb.AwayGameD++; }
            }
        }

        ComputeBradleyTerryElo(subs.Select(s => s.Id).ToList(), allGames, standings);

        // Sort with head-to-head tie-breaker inside equal (LeaguePts, GameDiff, SubKillDiff) buckets
        var ordered = standings.Values
            .OrderByDescending(s => s.LeaguePts)
            .ThenByDescending(s => s.GameDiff)
            .ThenByDescending(s => s.SubKillDiff)
            .ToList();

        var finalList = new List<TeamStanding>(ordered.Count);
        var pos = 0;
        while (pos < ordered.Count)
        {
            var end = pos + 1;
            while (end < ordered.Count
                   && ordered[end].LeaguePts == ordered[pos].LeaguePts
                   && ordered[end].GameDiff == ordered[pos].GameDiff
                   && ordered[end].SubKillDiff == ordered[pos].SubKillDiff)
                end++;

            if (end - pos == 1)
            {
                finalList.Add(ordered[pos]);
            }
            else
            {
                var tied = ordered.GetRange(pos, end - pos);
                var tiedIds = tied.Select(t => t.PlatformId).ToHashSet(StringComparer.Ordinal);
                tied.Sort((x, y) =>
                {
                    var hx = tiedIds.Where(id => id != x.PlatformId).Sum(id => h2hSeriesPts.GetValueOrDefault((x.PlatformId, id)));
                    var hy = tiedIds.Where(id => id != y.PlatformId).Sum(id => h2hSeriesPts.GetValueOrDefault((y.PlatformId, id)));
                    var cmp = hy.CompareTo(hx);
                    if (cmp != 0) return cmp;
                    return y.Elo.CompareTo(x.Elo);
                });
                finalList.AddRange(tied);
            }
            pos = end;
        }
        for (var i = 0; i < finalList.Count; i++) finalList[i].Rank = i + 1;

        // Global symmetry & sanity audit
        var globalWinA = allGames.Count(g => g.Winner == nameof(BattleWinner.TeamA));
        var globalWinB = allGames.Count(g => g.Winner == nameof(BattleWinner.TeamB));
        var globalDraw = allGames.Count(g => g.Winner == nameof(BattleWinner.Draw));
        var zeroContactGames = allGames.Count(g => g.FirstDetA < 0.0 && g.FirstDetB < 0.0);
        var endReasons = allGames.GroupBy(g => g.EndReason).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count());
        var avgUndetFast = allGames.Average(g => g.UndetSubHighSpeedPct);
        var maxUndetFast = allGames.Max(g => g.UndetSubHighSpeedPct);
        var totalVaFired = allGames.Sum(g => g.Va111FiredA + g.Va111FiredB);
        var totalVaHits = allGames.Sum(g => g.Va111HitsA + g.Va111HitsB);

        Console.WriteLine("\n=== SYMMETRY & SANITY AUDIT ===");
        Console.WriteLine(FormattableString.Invariant($"  Total Games   : {allGames.Count} | TeamA Wins={globalWinA} ({100.0 * globalWinA / allGames.Count:F2}%) | TeamB Wins={globalWinB} ({100.0 * globalWinB / allGames.Count:F2}%) | Draws={globalDraw} ({100.0 * globalDraw / allGames.Count:F2}%)"));
        Console.WriteLine(FormattableString.Invariant($"  0-Contact     : {zeroContactGames}/{allGames.Count} ({100.0 * zeroContactGames / allGames.Count:F2}%)"));
        Console.WriteLine(FormattableString.Invariant($"  UndetSSKFast  : avg={avgUndetFast:F3}% | max={maxUndetFast:F3}%"));
        Console.WriteLine(FormattableString.Invariant($"  VA-111 Shkval : fired={totalVaFired}, hits={totalVaHits}"));
        Console.WriteLine($"  End Reasons   : {string.Join(", ", endReasons.Select(kv => $"{kv.Key}={kv.Value}"))}");

        Console.WriteLine("\n=== FINAL 20-CLASS 8v8 HUNTER-KILLER LEAGUE TABLE ===");
        Console.WriteLine($"{"#",2} {"Platform",-16} {"Fac",-8} {"Prop",-7} {"Pts",3} {"S:W-D-L",-8} {"G:W-D-L",-10} {"GD",4} {"Sunk/Lost",-10} {"K/D",5} {"Surv%",6} {"1stDet%",7} {"Bat%",5} {"Snk%",5} {"Elo",6}");
        foreach (var s in finalList)
        {
            var kd = s.OwnSunk > 0 ? (double)s.EnemiesSunk / s.OwnSunk : s.EnemiesSunk;
            Console.WriteLine(FormattableString.Invariant(
                $"{s.Rank,2} {s.PlatformId,-16} {s.Faction,-8} {(s.IsNuclear ? "nuclear" : s.Propulsion.Length > 7 ? s.Propulsion[..7] : s.Propulsion),-7} {s.LeaguePts,3} {$"{s.SeriesW}-{s.SeriesD}-{s.SeriesL}",-8} {$"{s.GameW}-{s.GameD}-{s.GameL}",-10} {s.GameDiff,+4} {$"{s.EnemiesSunk}/{s.OwnSunk}",-10} {kd,5:F2} {s.SurvPct,6:F1} {s.FirstDetectPct,7:F1} {s.AvgBatteryPct,5:F0} {s.SnorkelGamesPct,5:F0} {s.Elo,6:F0}"));
        }

        WriteLeagueCsv(Path.Combine(outDir, "league_table.csv"), finalList);
        WriteFixturesCsv(Path.Combine(outDir, "fixtures_380.csv"), results);
        WriteH2hMatrixCsv(Path.Combine(outDir, "head_to_head_matrix.csv"), finalList, h2hSeriesPts, h2hRecord);

        // Save 4 featured replays
        var replayMeta = SaveFeaturedReplays(db, engine, cfg, finalList, results, outDir);

        var summaryObj = new
        {
            mode = cfg.Mode,
            format = $"double_round_robin_bo{cfg.BestOf}_football",
            teams = finalList.Count,
            fixtures = results.Length,
            total_games = allGames.Count,
            elapsed_seconds = Math.Round(sw.Elapsed.TotalSeconds, 2),
            arena = new
            {
                width_m = cfg.WidthM,
                height_m = cfg.HeightM,
                water_depth_m = cfg.WaterDepthM,
                thermocline_depth_m = cfg.ThermoclineDepthM,
                ambient_noise_db = cfg.AmbientNoiseDb,
                sea_state = cfg.SeaState,
                weather = cfg.Weather,
                anchor_offset_m = cfg.AnchorOffsetM,
                patrol_radius_m = cfg.PatrolRadiusM,
                max_match_duration_s = cfg.MaxDurationS,
                operational_dt_s = cfg.OperationalDtS,
                loadout = "sub_hunter",
                initial_z_m = cfg.InitialZM,
                posture = cfg.Posture.ToString(),
                waypoints = cfg.Waypoints.Count,
                withdrawal_enabled = false,
                incidents_enabled = db.Incidents.Enabled
            },
            symmetry_audit = new
            {
                team_a_wins = globalWinA,
                team_b_wins = globalWinB,
                draws = globalDraw,
                team_a_win_pct = Math.Round(100.0 * globalWinA / allGames.Count, 2),
                team_b_win_pct = Math.Round(100.0 * globalWinB / allGames.Count, 2),
                draw_pct = Math.Round(100.0 * globalDraw / allGames.Count, 2),
                zero_contact_games = zeroContactGames,
                zero_contact_pct = Math.Round(100.0 * zeroContactGames / allGames.Count, 2),
                avg_undet_sub_high_speed_pct = Math.Round(avgUndetFast, 4),
                max_undet_sub_high_speed_pct = Math.Round(maxUndetFast, 4),
                va111_fired = totalVaFired,
                va111_hits = totalVaHits,
                end_reasons = endReasons
            },
            replays = replayMeta,
            standings = finalList.Select(s => new
            {
                rank = s.Rank,
                platform_id = s.PlatformId,
                faction = s.Faction,
                propulsion = s.Propulsion,
                is_nuclear = s.IsNuclear,
                league_pts = s.LeaguePts,
                series_w = s.SeriesW,
                series_d = s.SeriesD,
                series_l = s.SeriesL,
                games_played = s.GamesPlayed,
                game_w = s.GameW,
                game_d = s.GameD,
                game_l = s.GameL,
                game_diff = s.GameDiff,
                enemies_sunk = s.EnemiesSunk,
                own_sunk = s.OwnSunk,
                sub_kill_diff = s.SubKillDiff,
                own_mission_killed = s.OwnMissionKilled,
                surv_pct = Math.Round(s.SurvPct, 2),
                total_damage_dealt = Math.Round(s.TotalDamageDealt, 0),
                torps_fired = s.TorpsFired,
                torps_hits = s.TorpsHits,
                torps_soft_killed = s.TorpsSoftKilled,
                torps_kills = s.TorpsKills,
                torp_hit_pct = Math.Round(s.TorpHitPct, 2),
                first_detect_games = s.FirstDetectGames,
                first_detect_pct = Math.Round(s.FirstDetectPct, 2),
                first_detect_win_pct = Math.Round(s.FirstDetectWinPct, 2),
                avg_first_detect_s = Math.Round(s.AvgFirstDetectS, 1),
                avg_duration_s = Math.Round(s.AvgDurationS, 1),
                avg_duration_h = Math.Round(s.AvgDurationH, 2),
                avg_battery_pct = Math.Round(s.AvgBatteryPct, 1),
                avg_snorkel_s = Math.Round(s.AvgSnorkelS, 1),
                avg_snorkel_min = Math.Round(s.AvgSnorkelMin, 1),
                snorkel_games_pct = Math.Round(s.SnorkelGamesPct, 1),
                vs_ssn = $"{s.VsSsnW}-{s.VsSsnD}-{s.VsSsnL}",
                vs_ssk = $"{s.VsSskW}-{s.VsSskD}-{s.VsSskL}",
                home_games = $"{s.HomeGameW}-{s.HomeGameD}-{s.HomeGameL}",
                away_games = $"{s.AwayGameW}-{s.AwayGameD}-{s.AwayGameL}",
                elo = Math.Round(s.Elo, 1)
            }).ToList()
        };

        File.WriteAllText(
            Path.Combine(outDir, "summary.json"),
            JsonSerializer.Serialize(summaryObj, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"\n[OK] Outputs written to: {Path.GetFullPath(outDir)}");
        return 0;
    }

    private static void AddH2h(
        Dictionary<(string a, string b), int> seriesPts,
        Dictionary<(string a, string b), (int w, int d, int l, double gw, double gl)> records,
        string a, string b, int lPtsA, double gwA, double gwB)
    {
        seriesPts[(a, b)] = seriesPts.GetValueOrDefault((a, b)) + lPtsA;
        var cur = records.GetValueOrDefault((a, b));
        if (lPtsA == 3) cur.w++;
        else if (lPtsA == 1) cur.d++;
        else cur.l++;
        cur.gw += gwA;
        cur.gl += gwB;
        records[(a, b)] = cur;
    }

    private static void ComputeBradleyTerryElo(List<string> ids, List<GameRecord> games, Dictionary<string, TeamStanding> standings)
    {
        // Iterative MM algorithm for Bradley-Terry with small Laplace prior (0.1 virtual draws vs average) to avoid infinity for undefeated teams
        const double Prior = 0.05;
        var n = ids.Count;
        var idxOf = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i, StringComparer.Ordinal);
        var wins = new double[n];
        var gamesMat = new double[n, n];

        foreach (var g in games)
        {
            var i = idxOf[g.SubA];
            var j = idxOf[g.SubB];
            gamesMat[i, j] += 1.0;
            gamesMat[j, i] += 1.0;
            if (g.Winner == nameof(BattleWinner.TeamA)) wins[i] += 1.0;
            else if (g.Winner == nameof(BattleWinner.TeamB)) wins[j] += 1.0;
            else { wins[i] += 0.5; wins[j] += 0.5; }
        }
        // Weak symmetric prior stabilizes undefeated/winless extremes cleanly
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
                strength[i] = next[i];
            }
            if (maxRelDelta < 1e-9) break;
        }

        for (var i = 0; i < n; i++)
            standings[ids[i]].Elo = 1500.0 + 400.0 * Math.Log10(Math.Max(strength[i], 1e-12));
    }

    private static ScenarioSpec BuildArenaScenario(LeagueModeConfig cfg, string id, PlatformSpec specA, PlatformSpec specB, bool recordReplayInterval)
    {
        var unitsA = Enumerable.Range(0, 8).Select(i => new UnitSpawnSpec
        {
            Callsign = $"A-SUB-{i + 1}",
            PlatformId = specA.Id,
            Loadout = "sub_hunter",
            OffsetXM = i % 2 == 0 ? cfg.OffsetXM : -cfg.OffsetXM,
            OffsetYM = cfg.StaggeredY[i],
            InitialZM = cfg.InitialZM,
            TaskGroupId = "tg_a"
        }).ToList();

        var unitsB = Enumerable.Range(0, 8).Select(i => new UnitSpawnSpec
        {
            Callsign = $"B-SUB-{i + 1}",
            PlatformId = specB.Id,
            Loadout = "sub_hunter",
            OffsetXM = i % 2 == 0 ? -cfg.OffsetXM : cfg.OffsetXM,
            OffsetYM = cfg.StaggeredY[i],
            InitialZM = cfg.InitialZM,
            TaskGroupId = "tg_b"
        }).ToList();

        return new ScenarioSpec
        {
            Id = id,
            Description = $"8v8 Pure Submarine Hunter-Killer ({cfg.Mode}): 8x {specA.Id} vs 8x {specB.Id}",
            MapBand = "open_ocean",
            WidthM = cfg.WidthM,
            HeightM = cfg.HeightM,
            WaterDepthM = cfg.WaterDepthM,
            ThermoclineDepthM = cfg.ThermoclineDepthM,
            AmbientNoiseDb = cfg.AmbientNoiseDb,
            SeaState = cfg.SeaState,
            Weather = cfg.Weather,
            MaxMatchDurationS = cfg.MaxDurationS,
            StrictFogOfWar = true,
            EnableSatIsr = false,
            EnableSbirsWarning = false,
            AdaptiveDtEnabled = true,
            TacticalDtS = 0.5,
            OperationalDtS = cfg.OperationalDtS,
            AdaptiveReplayCombatIntervalS = recordReplayInterval ? cfg.ReplayCombatIntervalS : null,
            WithdrawalRules = new WithdrawalRulesSpec { Enabled = false },
            ObjectiveZone = new ObjectiveZoneSpec { X = cfg.CenterX, Y = cfg.CenterY, RadiusM = cfg.PatrolRadiusM, PointsPerS = 0.0 },
            CampaignScoring = new CampaignScoringSpec
            {
                Enabled = true,
                CapitalAttritionWeight = 1.0,
                SeaControlWeight = 0.0,
                AirSuperiorityWeight = 0.0,
                LogisticsSustainmentWeight = 0.0,
                DrawMarginPoints = 4.0
            },
            Islands = new List<IslandObstacleSpec>(),
            TeamA = new TeamSpawnSpec
            {
                Name = $"{specA.Id} (8x)",
                Faction = specA.Factions[0],
                AnchorXM = cfg.CenterX - cfg.AnchorOffsetM,
                AnchorYM = cfg.CenterY,
                HeadingDeg = 0,
                Posture = cfg.Posture,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new()
                    {
                        Id = "tg_a",
                        Role = TaskGroupRole.SubBarrier,
                        PatrolX = cfg.CenterX,
                        PatrolY = cfg.CenterY,
                        PatrolRadiusM = cfg.PatrolRadiusM,
                        EscortRingRadiusM = 25000,
                        Waypoints = cfg.Waypoints.ToList()
                    }
                },
                Units = unitsA
            },
            TeamB = new TeamSpawnSpec
            {
                Name = $"{specB.Id} (8x)",
                Faction = specB.Factions[0],
                AnchorXM = cfg.CenterX + cfg.AnchorOffsetM,
                AnchorYM = cfg.CenterY,
                HeadingDeg = 180,
                Posture = cfg.Posture,
                TaskGroups = new List<TaskGroupSpec>
                {
                    new()
                    {
                        Id = "tg_b",
                        Role = TaskGroupRole.SubBarrier,
                        PatrolX = cfg.CenterX,
                        PatrolY = cfg.CenterY,
                        PatrolRadiusM = cfg.PatrolRadiusM,
                        EscortRingRadiusM = 25000,
                        Waypoints = cfg.Waypoints.ToList()
                    }
                },
                Units = unitsB
            }
        };
    }

    private static List<object> SaveFeaturedReplays(
        SimDatabase db, BattleEngine engine, LeagueModeConfig cfg, List<TeamStanding> ranked, FixtureResult[] results, string outDir)
    {
        var saved = new List<object>();
        void Export(string fileName, string label, string subAId, string subBId, int seed)
        {
            var specA = db.Platforms[subAId];
            var specB = db.Platforms[subBId];
            var sc = BuildArenaScenario(cfg, Path.GetFileNameWithoutExtension(fileName), specA, specB, recordReplayInterval: true);
            var (rep, replay) = engine.RunBattle(sc, seed, recordReplay: true, replayIntervalS: cfg.ReplayIntervalS);
            if (replay is null) return;
            var path = Path.Combine(outDir, fileName);
            var opts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };
            using (var fs = File.Create(path))
            using (var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
                JsonSerializer.Serialize(gz, replay, opts);
            Console.WriteLine(FormattableString.Invariant($"  [Replay] {fileName}: {subAId} vs {subBId} (seed={seed}) -> {rep.Winner} ({rep.EndReason}, {rep.DurationS / 3600:F2}h, {replay.Snapshots.Count} snaps)"));
            saved.Add(new { file = fileName, label, sub_a = subAId, sub_b = subBId, seed, winner = rep.Winner, end_reason = rep.EndReason, duration_s = Math.Round(rep.DurationS, 1), snapshots = replay.Snapshots.Count, events = replay.Events.Count });
        }

        // 1. Rank #1 vs Rank #2 (pick closest high-kill game)
        var r1 = ranked[0].PlatformId;
        var r2 = ranked[1].PlatformId;
        var g12 = PickMostDramaticGame(results.Where(f => (f.SubA == r1 && f.SubB == r2) || (f.SubA == r2 && f.SubB == r1)));
        if (g12 is not null) Export("replay_rank1_vs_rank2.json.gz", "#1 vs #2 Overall", g12.SubA, g12.SubB, g12.Seed);

        // 2. Best nuclear SSN vs Best SSK/AIP
        var bestSsn = ranked.FirstOrDefault(s => s.IsNuclear)?.PlatformId;
        var bestSsk = ranked.FirstOrDefault(s => !s.IsNuclear)?.PlatformId;
        if (bestSsn is not null && bestSsk is not null)
        {
            var gCross = PickMostDramaticGame(results.Where(f => (f.SubA == bestSsn && f.SubB == bestSsk) || (f.SubA == bestSsk && f.SubB == bestSsn)));
            if (gCross is not null) Export("replay_best_ssn_vs_best_ssk.json.gz", "Best SSN vs Best SSK/AIP", gCross.SubA, gCross.SubB, gCross.Seed);
        }

        // 3. Closest thriller among Top 8 (distinct from #1v#2 and BestSSN vs BestSSK)
        var top8 = ranked.Take(8).Select(s => s.PlatformId).ToHashSet(StringComparer.Ordinal);
        bool IsUsedPair(FixtureResult f)
        {
            var p12 = (f.SubA == r1 && f.SubB == r2) || (f.SubA == r2 && f.SubB == r1);
            var pCross = bestSsn is not null && bestSsk is not null
                         && ((f.SubA == bestSsn && f.SubB == bestSsk) || (f.SubA == bestSsk && f.SubB == bestSsn));
            return p12 || pCross;
        }
        var thrillerFx = results
            .Where(f => !IsUsedPair(f) && top8.Contains(f.SubA) && top8.Contains(f.SubB) && Math.Abs(f.PtsA - f.PtsB) <= 1.0 && f.GamesPlayed == cfg.BestOf)
            .OrderByDescending(f => f.SunkByA + f.SunkByB)
            .FirstOrDefault()
            ?? results.Where(f => !IsUsedPair(f) && top8.Contains(f.SubA) && top8.Contains(f.SubB)).OrderBy(f => Math.Abs(f.PtsA - f.PtsB)).ThenByDescending(f => f.SunkByA + f.SunkByB).FirstOrDefault();
        if (thrillerFx is not null)
        {
            var gThrill = PickMostDramaticGame(new[] { thrillerFx });
            if (gThrill is not null) Export("replay_closest_thriller.json.gz", $"Top-8 Thriller ({thrillerFx.PtsA:0.#}-{thrillerFx.PtsB:0.#})", gThrill.SubA, gThrill.SubB, gThrill.Seed);
        }

        // 4. Featured canonical arena scenario
        if (db.Scenarios.TryGetValue(cfg.FeaturedScenarioId, out var arenaSc))
        {
            var (rep, replay) = engine.RunBattle(arenaSc, seed: 1, recordReplay: true, replayIntervalS: cfg.ReplayIntervalS);
            if (replay is not null)
            {
                var fn = "replay_arena_featured.json.gz";
                var opts = new JsonSerializerOptions(DataLoader.JsonOptions) { WriteIndented = false };
                using (var fs = File.Create(Path.Combine(outDir, fn)))
                using (var gz = new GZipStream(fs, CompressionLevel.Optimal, leaveOpen: false))
                    JsonSerializer.Serialize(gz, replay, opts);
                Console.WriteLine(FormattableString.Invariant($"  [Replay] {fn}: {cfg.FeaturedScenarioId} (seed=1) -> {rep.Winner} ({rep.EndReason}, {rep.DurationS / 3600:F2}h, {replay.Snapshots.Count} snaps)"));
                saved.Add(new { file = fn, label = cfg.FeaturedLabel, sub_a = arenaSc.TeamA.Units[0].PlatformId, sub_b = arenaSc.TeamB.Units[0].PlatformId, seed = 1, winner = rep.Winner, end_reason = rep.EndReason, duration_s = Math.Round(rep.DurationS, 1), snapshots = replay.Snapshots.Count, events = replay.Events.Count });
            }
        }
        return saved;
    }

    private static GameRecord? PickMostDramaticGame(IEnumerable<FixtureResult> fixtures)
    {
        return fixtures.SelectMany(f => f.Games)
            .OrderByDescending(g => Math.Min(g.SunkByA, g.SunkByB))
            .ThenByDescending(g => g.SunkByA + g.SunkByB)
            .ThenBy(g => g.DurationS)
            .FirstOrDefault();
    }

    private static void WriteLeagueCsv(string path, List<TeamStanding> ranked)
    {
        var sb = new StringBuilder();
        sb.AppendLine("rank,platform_id,faction,propulsion,is_nuclear,league_pts,series_w,series_d,series_l,games_played,game_w,game_d,game_l,game_diff,enemies_sunk,own_sunk,sub_kill_diff,own_mk,surv_pct,dmg_dealt,torps_fired,torps_hits,torps_soft_killed,torps_kills,torp_hit_pct,first_det_pct,first_det_win_pct,avg_first_det_s,avg_dur_s,avg_dur_h,avg_bat_pct,avg_snorkel_s,avg_snorkel_min,snorkel_games_pct,vs_ssn,vs_ssk,home_games,away_games,elo");
        foreach (var s in ranked)
        {
            sb.AppendLine(FormattableString.Invariant(
                $"{s.Rank},{s.PlatformId},{s.Faction},{s.Propulsion},{s.IsNuclear},{s.LeaguePts},{s.SeriesW},{s.SeriesD},{s.SeriesL},{s.GamesPlayed},{s.GameW},{s.GameD},{s.GameL},{s.GameDiff},{s.EnemiesSunk},{s.OwnSunk},{s.SubKillDiff},{s.OwnMissionKilled},{s.SurvPct:F2},{s.TotalDamageDealt:F0},{s.TorpsFired},{s.TorpsHits},{s.TorpsSoftKilled},{s.TorpsKills},{s.TorpHitPct:F2},{s.FirstDetectPct:F2},{s.FirstDetectWinPct:F2},{s.AvgFirstDetectS:F1},{s.AvgDurationS:F1},{s.AvgDurationH:F2},{s.AvgBatteryPct:F1},{s.AvgSnorkelS:F1},{s.AvgSnorkelMin:F1},{s.SnorkelGamesPct:F1},{s.VsSsnW}-{s.VsSsnD}-{s.VsSsnL},{s.VsSskW}-{s.VsSskD}-{s.VsSskL},{s.HomeGameW}-{s.HomeGameD}-{s.HomeGameL},{s.AwayGameW}-{s.AwayGameD}-{s.AwayGameL},{s.Elo:F1}"));
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static void WriteFixturesCsv(string path, FixtureResult[] results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("fixture_idx,team_a,faction_a,team_b,faction_b,games_played,pts_a,pts_b,wins_a,wins_b,draws,league_pts_a,league_pts_b,sunk_by_a,sunk_by_b,seeds");
        foreach (var fx in results.OrderBy(r => r.FixtureIdx))
        {
            var seeds = string.Join("|", fx.Games.Select(g => $"{g.Seed}:{g.Winner[0]}"));
            sb.AppendLine(FormattableString.Invariant(
                $"{fx.FixtureIdx},{fx.SubA},{fx.FactionA},{fx.SubB},{fx.FactionB},{fx.GamesPlayed},{fx.PtsA:0.#},{fx.PtsB:0.#},{fx.WinsA},{fx.WinsB},{fx.Draws},{fx.LeaguePtsA},{fx.LeaguePtsB},{fx.SunkByA},{fx.SunkByB},{seeds}"));
        }
        File.WriteAllText(path, sb.ToString());
    }

    private static void WriteH2hMatrixCsv(
        string path,
        List<TeamStanding> ranked,
        Dictionary<(string a, string b), int> seriesPts,
        Dictionary<(string a, string b), (int w, int d, int l, double gw, double gl)> records)
    {
        var sb = new StringBuilder();
        sb.Append("platform_id");
        foreach (var col in ranked) sb.Append(',').Append(col.PlatformId);
        sb.AppendLine();

        foreach (var row in ranked)
        {
            sb.Append(row.PlatformId);
            foreach (var col in ranked)
            {
                if (row.PlatformId == col.PlatformId)
                {
                    sb.Append(",---");
                }
                else
                {
                    var pts = seriesPts.GetValueOrDefault((row.PlatformId, col.PlatformId));
                    var rec = records.GetValueOrDefault((row.PlatformId, col.PlatformId));
                    sb.Append(FormattableString.Invariant($",{pts} ({rec.w}-{rec.d}-{rec.l} | {rec.gw:0.#}-{rec.gl:0.#})"));
                }
            }
            sb.AppendLine();
        }
        File.WriteAllText(path, sb.ToString());
    }
}
