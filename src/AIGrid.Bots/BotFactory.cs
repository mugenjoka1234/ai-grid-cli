using System;
using AIGrid.Core.Engine;

namespace AIGrid.Sim.Bots
{
    public static class BotFactory
    {
        public static readonly string[] Kinds = { "random", "greedy", "heuristic", "planner" };

        /// <summary>Create a bot by kind. The seed only matters for stochastic bots (random).</summary>
        public static IBot Create(string kind, ulong seed) => kind.ToLowerInvariant() switch
        {
            "random" => new RandomBot(new XorShiftRng(seed)),
            "greedy" => new GreedyBot(),
            "heuristic" => new HeuristicBot(),
            "planner" => new PlannerBot(),
            _ => throw new ArgumentException(
                $"Unknown bot kind '{kind}' (known: {string.Join(", ", Kinds)}).", nameof(kind)),
        };
    }
}
