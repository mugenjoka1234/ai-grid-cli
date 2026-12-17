using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>One player's final-evaluation line (the rules/the rules).</summary>
    public sealed class PlayerStanding
    {
        public PlayerStanding(string playerId, int regionsServed, int cash, int connectedRegions,
            int highestFacilityTier)
        {
            PlayerId = playerId;
            RegionsServed = regionsServed;
            Cash = cash;
            ConnectedRegions = connectedRegions;
            HighestFacilityTier = highestFacilityTier;
        }

        public string PlayerId { get; }
        public int RegionsServed { get; }
        public int Cash { get; }
        public int ConnectedRegions { get; }
        public int HighestFacilityTier { get; }
    }

    /// <summary>The finished game: standings best-first, and the winner(s) — plural only on a shared win.</summary>
    public sealed class GameResult
    {
        public GameResult(IReadOnlyList<PlayerStanding> standings, IReadOnlyList<string> winners)
        {
            Standings = standings;
            Winners = winners;
        }

        public IReadOnlyList<PlayerStanding> Standings { get; }
        public IReadOnlyList<string> Winners { get; }
    }

    /// <summary>
    /// The final evaluation that replaces the last Phase 5 income (the rules): each
    /// player's maximum servable regions from what they own and hold right now — computed by
    /// the engine, simultaneously, consuming nothing (the game is already over). Winner chain
    /// (the rules, P8): served → cash → connected regions → highest facility tier → shared win.
    /// </summary>
    public static class FinalScoring
    {
        /// <summary>
        /// Max regions servable now: every activatable facility activates (capacity only
        /// helps and fuel has no future value), capped by connected regions.
        /// </summary>
        public static int MaxServable(Player player) =>
            Math.Min(
                player.Facilities.Where(f => f.CanActivate).Sum(f => f.RegionsServed),
                player.ConnectedRegionCount);

        public static GameResult Evaluate(IEnumerable<Player> players)
        {
            var standings = players
                .Select(p => new PlayerStanding(
                    p.Id, MaxServable(p), p.Cash, p.ConnectedRegionCount, p.HighestFacilityTier))
                .OrderByDescending(s => s.RegionsServed)
                .ThenByDescending(s => s.Cash)
                .ThenByDescending(s => s.ConnectedRegions)
                .ThenByDescending(s => s.HighestFacilityTier)
                .ToList();

            var top = standings[0];
            var winners = standings
                .Where(s => s.RegionsServed == top.RegionsServed
                            && s.Cash == top.Cash
                            && s.ConnectedRegions == top.ConnectedRegions
                            && s.HighestFacilityTier == top.HighestFacilityTier)
                .Select(s => s.PlayerId)
                .ToList();
            return new GameResult(standings, winners);
        }
    }
}
