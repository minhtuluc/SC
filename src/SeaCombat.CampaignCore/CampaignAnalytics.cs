namespace SeaCombat.CampaignCore;

public sealed class CampaignBatchSummary
{
    public string CampaignId { get; init; } = string.Empty;
    public int Runs { get; init; }
    public int WinsA { get; init; }
    public int WinsB { get; init; }
    public int Draws { get; init; }
    public double WinRateAPct { get; init; }
    public double WinRateBPct { get; init; }
    public double DrawRatePct { get; init; }
    public double AvgTurns { get; init; }
    public double AvgDaysElapsed { get; init; }
    public double AvgBattles { get; init; }
    public double SingleBattleDrawRatePct { get; init; }
    public double AiSanityPassRatePct { get; init; }
    public double AvgOverkillPct { get; init; }
    public double AvgUndetSubFastPct { get; init; }
    public double? AvgWastedSamPct { get; init; }
    public double EarlyTurnWinRateAPct { get; init; }
    public double LateTurnWinRateAPct { get; init; }
    public int TotalAmmoConservationErrors { get; init; }
    public double AvgSunkShipsA { get; init; }
    public double AvgSunkShipsB { get; init; }
    public double AvgDrydockOverflowA { get; init; }
    public double AvgDrydockOverflowB { get; init; }
    public Dictionary<string, int> VictoryTypes { get; init; } = new();
    public Dictionary<string, int> NodeBattleCounts { get; init; } = new();
    public Dictionary<string, double> NodeSharePct { get; init; } = new();
    public Dictionary<string, double> AvgSunkByClassA { get; init; } = new();
    public Dictionary<string, double> AvgSunkByClassB { get; init; } = new();
    public Dictionary<string, int> BottleneckFrequencyA { get; init; } = new();
    public Dictionary<string, int> BottleneckFrequencyB { get; init; } = new();
}

public static class CampaignAnalytics
{
    public static CampaignBatchSummary Summarize(IReadOnlyList<CampaignOutcomeReport> runs)
    {
        if (runs.Count == 0) return new CampaignBatchSummary();
        var n = (double)runs.Count;
        var allTurns = runs.SelectMany(r => r.Turns).ToList();
        var battles = allTurns.Where(t => t.BattleFought).ToList();
        var totalBattles = Math.Max(1, battles.Count);

        var nodeCounts = battles
            .GroupBy(t => $"node_{t.NodeIndex:+0;-0;0}")
            .OrderBy(g => g.Key)
            .ToDictionary(g => g.Key, g => g.Count());
        var nodeShare = nodeCounts.ToDictionary(kv => kv.Key, kv => Math.Round(100.0 * kv.Value / totalBattles, 1));

        var earlyBattles = battles.Where(t => t.Turn <= 4 && !string.Equals(t.Winner, "Draw", StringComparison.OrdinalIgnoreCase)).ToList();
        var lateBattles = battles.Where(t => t.Turn >= 5 && !string.Equals(t.Winner, "Draw", StringComparison.OrdinalIgnoreCase)).ToList();

        var wastedSamples = battles.Where(b => b.WastedSamPct.HasValue).Select(b => b.WastedSamPct!.Value).ToList();

        Dictionary<string, double> AvgSunkMap(IEnumerable<Dictionary<string, int>> dicts)
        {
            var agg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in dicts)
                foreach (var (k, v) in d)
                    agg[k] = agg.GetValueOrDefault(k) + v;
            return agg.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => Math.Round(kv.Value / n, 2));
        }

        Dictionary<string, int> FreqMap(IEnumerable<List<string>> lists)
        {
            var agg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var lst in lists)
                foreach (var item in lst)
                {
                    var key = item.Split(' ')[0];
                    agg[key] = agg.GetValueOrDefault(key) + 1;
                }
            return agg.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
        }

        var winsA = runs.Count(r => r.Winner == "TeamA");
        var winsB = runs.Count(r => r.Winner == "TeamB");
        var draws = runs.Count(r => r.Winner == "Draw");

        return new CampaignBatchSummary
        {
            CampaignId = runs[0].CampaignId,
            Runs = runs.Count,
            WinsA = winsA,
            WinsB = winsB,
            Draws = draws,
            WinRateAPct = Math.Round(100.0 * winsA / n, 1),
            WinRateBPct = Math.Round(100.0 * winsB / n, 1),
            DrawRatePct = Math.Round(100.0 * draws / n, 1),
            AvgTurns = Math.Round(runs.Average(r => r.TurnsPlayed), 2),
            AvgDaysElapsed = Math.Round(runs.Average(r => r.TotalDaysElapsed), 1),
            AvgBattles = Math.Round(runs.Average(r => r.TotalBattlesFought), 2),
            SingleBattleDrawRatePct = Math.Round(100.0 * battles.Count(b => b.Winner == "Draw") / totalBattles, 1),
            AiSanityPassRatePct = Math.Round(100.0 * battles.Count(b => b.AiSanityPassed) / totalBattles, 1),
            AvgOverkillPct = Math.Round(battles.Average(b => b.OverkillPct), 2),
            AvgUndetSubFastPct = Math.Round(battles.Average(b => b.UndetSubFastPct), 2),
            AvgWastedSamPct = wastedSamples.Count > 0 ? Math.Round(wastedSamples.Average(), 2) : null,
            EarlyTurnWinRateAPct = earlyBattles.Count > 0 ? Math.Round(100.0 * earlyBattles.Count(b => b.Winner == "TeamA") / earlyBattles.Count, 1) : 0.0,
            LateTurnWinRateAPct = lateBattles.Count > 0 ? Math.Round(100.0 * lateBattles.Count(b => b.Winner == "TeamA") / lateBattles.Count, 1) : 0.0,
            TotalAmmoConservationErrors = runs.Sum(r => r.TotalAmmoConservationError),
            AvgSunkShipsA = Math.Round(runs.Average(r => r.TotalSunkShipsA), 2),
            AvgSunkShipsB = Math.Round(runs.Average(r => r.TotalSunkShipsB), 2),
            AvgDrydockOverflowA = Math.Round(runs.Average(r => r.DrydockOverflowTurnsA), 2),
            AvgDrydockOverflowB = Math.Round(runs.Average(r => r.DrydockOverflowTurnsB), 2),
            VictoryTypes = runs.GroupBy(r => r.VictoryType).OrderByDescending(g => g.Count()).ToDictionary(g => g.Key, g => g.Count()),
            NodeBattleCounts = nodeCounts,
            NodeSharePct = nodeShare,
            AvgSunkByClassA = AvgSunkMap(runs.Select(r => r.SunkByClassA)),
            AvgSunkByClassB = AvgSunkMap(runs.Select(r => r.SunkByClassB)),
            BottleneckFrequencyA = FreqMap(runs.Select(r => r.BottleneckWeaponsA)),
            BottleneckFrequencyB = FreqMap(runs.Select(r => r.BottleneckWeaponsB))
        };
    }
}
