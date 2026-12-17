using System.Globalization;
using System.Text;
using AIGrid.Core.Data;
using AIGrid.Sim.Bots;
using Newtonsoft.Json;

namespace AIGrid.Sim.Runner;

public sealed class SimConfig
{
    public int Players { get; set; } = 2;

    /// <summary>Bot kinds by seat; cycled if shorter than Players.</summary>
    public List<string> Bots { get; set; } = new() { "greedy" };

    public int Games { get; set; } = 100;
    public ulong Seed { get; set; } = 1;
    public string OutDir { get; set; } = "sim-out";

    /// <summary>Write the (large) per-round curve CSVs, not just per-game rows.</summary>
    public bool Curves { get; set; }

    public int RoundCap { get; set; } = GameRunner.DefaultRoundCap;
    public string MapId { get; set; } = "uscorridor";
}

/// <summary>
/// the design plan: run N configured games and write per-game and aggregate stats.
/// Files: games.csv + standings.csv + auctions.csv always; rounds.csv + prices.csv with
/// Curves; summary.json with the aggregates.
/// </summary>
public static class SimBattery
{
    public static string Run(GameData data, SimConfig config, Action<string>? progress = null)
    {
        Directory.CreateDirectory(config.OutDir);
        var results = new List<GameMetrics>();
        for (var i = 0; i < config.Games; i++)
        {
            var gameSeed = config.Seed + (ulong)i;
            var seats = Enumerable.Range(0, config.Players)
                .Select(seat =>
                {
                    var kind = config.Bots[seat % config.Bots.Count];
                    return ($"{kind}-{seat}", BotFactory.Create(kind, gameSeed * 1_000_003UL + (ulong)seat));
                })
                .ToList();
            results.Add(GameRunner.Run(data, seats, gameSeed, config.RoundCap));
            if ((i + 1) % 100 == 0 || i + 1 == config.Games)
                progress?.Invoke($"  {i + 1}/{config.Games} games ({results.Count(r => !r.Completed)} DNF)");
        }

        WriteGamesCsv(results, Path.Combine(config.OutDir, "games.csv"));
        WriteStandingsCsv(results, Path.Combine(config.OutDir, "standings.csv"));
        WriteAuctionsCsv(results, Path.Combine(config.OutDir, "auctions.csv"));
        if (config.Curves)
        {
            WriteRoundsCsv(results, Path.Combine(config.OutDir, "rounds.csv"));
            WritePricesCsv(results, Path.Combine(config.OutDir, "prices.csv"));
        }
        var summaryPath = Path.Combine(config.OutDir, "summary.json");
        File.WriteAllText(summaryPath, JsonConvert.SerializeObject(Summarize(config, results), Formatting.Indented));
        return summaryPath;
    }

    private static object Summarize(SimConfig config, List<GameMetrics> results)
    {
        var completed = results.Where(r => r.Completed).ToList();
        var winsByBot = completed
            .SelectMany(r => r.Winners.Select(w => (Bot: r.BotByPlayer[w], Share: 1.0 / r.Winners.Count)))
            .GroupBy(w => w.Bot)
            .ToDictionary(g => g.Key, g => Math.Round(g.Sum(w => w.Share), 2));
        return new
        {
            config.Players,
            config.Bots,
            config.Games,
            config.Seed,
            CompletedRate = Rate(completed.Count, results.Count),
            AvgRounds = completed.Count == 0 ? 0 : Math.Round(completed.Average(r => r.Rounds), 1),
            MinRounds = completed.Count == 0 ? 0 : completed.Min(r => r.Rounds),
            MaxRounds = completed.Count == 0 ? 0 : completed.Max(r => r.Rounds),
            WinsByBot = winsByBot,
            SharedWinRate = Rate(completed.Count(r => r.Winners.Count > 1), completed.Count),
            TriggerWonRate = Rate(completed.Count(r => r.TriggerWon == true), completed.Count),
            AvgStep2Round = AvgOf(completed, r => r.Step2Round),
            AvgStep3Round = AvgOf(completed, r => r.Step3Round),
            Step3ReachedRate = Rate(completed.Count(r => r.Step3Round != null), completed.Count),
            AvgAuctionPrice = completed.SelectMany(r => r.AuctionSales).Any()
                ? Math.Round(completed.SelectMany(r => r.AuctionSales).Average(s => s.Price), 1)
                : 0,
        };
    }

    private static double Rate(int part, int whole) => whole == 0 ? 0 : Math.Round((double)part / whole, 3);

    private static double? AvgOf(List<GameMetrics> games, Func<GameMetrics, int?> selector)
    {
        var values = games.Select(selector).Where(v => v != null).Select(v => (double)v!).ToList();
        return values.Count == 0 ? null : Math.Round(values.Average(), 1);
    }

    private static void WriteCsv(string path, string header, IEnumerable<string> rows)
    {
        var sb = new StringBuilder().AppendLine(header);
        foreach (var row in rows)
            sb.AppendLine(row);
        File.WriteAllText(path, sb.ToString());
    }

    private static string Join(params object?[] fields) =>
        string.Join(",", fields.Select(f => Convert.ToString(f, CultureInfo.InvariantCulture)));

    private static void WriteGamesCsv(List<GameMetrics> results, string path) =>
        WriteCsv(path, "seed,players,completed,rounds,moves,winners,step2Round,step3Round,triggerPlayers,triggerWon",
            results.Select(r => Join(r.Seed, r.PlayerCount, r.Completed, r.Rounds, r.Moves,
                string.Join(";", r.Winners), r.Step2Round, r.Step3Round,
                string.Join(";", r.TriggerPlayers), r.TriggerWon)));

    private static void WriteStandingsCsv(List<GameMetrics> results, string path) =>
        WriteCsv(path, "seed,playerId,bot,regionsServed,cash,connectedRegions,highestTier,isWinner",
            results.SelectMany(r => r.Standings.Select(s => Join(r.Seed, s.PlayerId, r.BotByPlayer[s.PlayerId],
                s.RegionsServed, s.Cash, s.ConnectedRegions, s.HighestFacilityTier, r.Winners.Contains(s.PlayerId)))));

    private static void WriteAuctionsCsv(List<GameMetrics> results, string path) =>
        WriteCsv(path, "seed,round,tier,price,buyer,buyerBot",
            results.SelectMany(r => r.AuctionSales.Select(s =>
                Join(r.Seed, s.Round, s.Tier, s.Price, s.Buyer, r.BotByPlayer[s.Buyer]))));

    private static void WriteRoundsCsv(List<GameMetrics> results, string path) =>
        WriteCsv(path, "seed,round,playerId,bot,cash,connectedRegions,facilities",
            results.SelectMany(r => r.RoundCurves.Select(c =>
                Join(r.Seed, c.Round, c.PlayerId, r.BotByPlayer[c.PlayerId], c.Cash, c.ConnectedRegions, c.Facilities))));

    private static void WritePricesCsv(List<GameMetrics> results, string path) =>
        WriteCsv(path, "seed,round,resource,nextPrice",
            results.SelectMany(r => r.PriceCurves.Select(p => Join(r.Seed, p.Round, p.Resource, p.NextPrice))));
}
