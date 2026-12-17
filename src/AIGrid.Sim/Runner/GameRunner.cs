using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Sim.Bots;

namespace AIGrid.Sim.Runner;

/// <summary>
/// Runs one complete game with a bot per seat and collects GameMetrics. Deterministic:
/// (data, seats, seed) fully determine the game, because the engine and every stochastic
/// bot draw from seeded XorShift streams.
/// </summary>
public static class GameRunner
{
    public const int DefaultRoundCap = 300;
    public const int DefaultMoveCap = 300_000;

    public static GameMetrics Run(GameData data, IReadOnlyList<(string Id, IBot Bot)> seats, ulong seed,
        int roundCap = DefaultRoundCap, int moveCap = DefaultMoveCap)
    {
        var engine = GameEngine.StartNew(data, seats.Select(s => s.Id).ToList(), new XorShiftRng(seed));
        var bots = seats.ToDictionary(s => s.Id, s => s.Bot);
        var metrics = new GameMetrics
        {
            Seed = seed,
            PlayerCount = seats.Count,
            BotByPlayer = seats.ToDictionary(s => s.Id, s => s.Bot.Kind),
        };

        var lastRound = engine.State.Round;
        var lastStep = engine.State.Step;
        while (!engine.IsGameOver && engine.State.Round <= roundCap && metrics.Moves < moveCap)
        {
            var pending = engine.PendingInput;
            var inAuction = engine.State.Phase == GamePhase.Auction;
            var lotBefore = engine.Auction?.LotTier;
            var cashBefore = inAuction ? engine.State.Players.ToDictionary(p => p.Id, p => p.Cash) : null;

            var move = bots[pending.PlayerId].ChooseMove(engine);
            engine.Submit(move);
            metrics.Moves++;

            if (cashBefore != null)
                DetectAuctionSale(engine, metrics, move, lotBefore, cashBefore);
            if (engine.State.Step != lastStep)
            {
                RecordStepTransition(engine.State, metrics);
                lastStep = engine.State.Step;
            }
            if (engine.State.Round != lastRound)
            {
                SampleRoundEnd(engine, metrics, lastRound);
                lastRound = engine.State.Round;
            }
        }

        metrics.Completed = engine.IsGameOver;
        metrics.Rounds = engine.State.Round;
        SampleRoundEnd(engine, metrics, engine.State.Round); // final position (post-final-evaluation)

        var result = engine.Result ?? FinalScoring.Evaluate(engine.State.Players); // DNF: snapshot standings
        metrics.Standings = result.Standings.ToList();
        if (engine.IsGameOver)
        {
            metrics.Winners = result.Winners.ToList();
            var threshold = data.ForPlayers(seats.Count).EndTrigger;
            metrics.TriggerPlayers = engine.State.Players
                .Where(p => p.ConnectedRegionCount >= threshold)
                .Select(p => p.Id)
                .ToList();
            metrics.TriggerWon = metrics.Winners.Intersect(metrics.TriggerPlayers).Any();
        }
        return metrics;
    }

    /// <summary>
    /// An auction resolved during this move iff some player's cash dropped in Phase 2 (the
    /// winner pays inside the resolving Submit). The lot is whatever was on the block before
    /// the move — or the nominated tier itself for an instant last-player win (E13).
    /// </summary>
    private static void DetectAuctionSale(GameEngine engine, GameMetrics metrics, Move move,
        int? lotBefore, Dictionary<string, int> cashBefore)
    {
        foreach (var player in engine.State.Players)
        {
            var paid = cashBefore[player.Id] - player.Cash;
            if (paid <= 0)
                continue;
            var tier = lotBefore ?? (move as NominateMove)?.Tier ?? 0;
            metrics.AuctionSales.Add(new AuctionSale(engine.State.Round, tier, paid, player.Id));
        }
    }

    private static void RecordStepTransition(GameState state, GameMetrics metrics)
    {
        if (state.Step >= GameStep.Step2)
            metrics.Step2Round ??= state.Round;
        if (state.Step == GameStep.Step3)
            metrics.Step3Round ??= state.Round;
    }

    /// <summary>Sample every player and every resource ladder as of the end of <paramref name="round"/>.</summary>
    private static void SampleRoundEnd(GameEngine engine, GameMetrics metrics, int round)
    {
        if (metrics.RoundCurves.Any(c => c.Round == round))
            return; // already sampled (e.g. final round after a mid-round game end)
        foreach (var player in engine.State.Players)
            metrics.RoundCurves.Add(new RoundSample(round, player.Id, player.Cash,
                player.ConnectedRegionCount, player.Facilities.Count));
        foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
            metrics.PriceCurves.Add(new PriceSample(round, resource,
                engine.State.Resources!.NextPrice(resource) ?? 0));
    }
}
