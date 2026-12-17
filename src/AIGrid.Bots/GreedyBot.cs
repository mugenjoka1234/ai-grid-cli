using System;
using System.Linq;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Always-cheapest play (the design plan): cheapest facility at minimum price (never
    /// raises a bid), one resource token at a time, nearest region. This is the the baseline
    /// integration test's driver, promoted to a bot.
    /// </summary>
    public sealed class GreedyBot : IBot
    {
        public string Kind => "greedy";

        public Move ChooseMove(GameEngine engine)
        {
            var pending = engine.PendingInput;
            var state = engine.State;
            var player = state.GetPlayer(pending.PlayerId);
            return pending.Kind switch
            {
                InputKind.NominateOrPass => Nomination(state, player),
                InputKind.BidOrPass => Bid(engine, player),
                InputKind.ScrapFacility => new ScrapMove(player.Id, player.Facilities.Min(f => f.Tier)),
                InputKind.BuyOrDone => Buy(state, player),
                InputKind.ConnectOrDone => Connect(engine, player),
                InputKind.DeclareService => Service(player),
                _ => throw new InvalidOperationException($"GreedyBot has no move for {pending.Kind}."),
            };
        }

        // Owner tuning (2026-07-12): easy stays myopic but must play a functional game.
        // It raises timidly (never past tier + BidCap), wants a plant when its own board
        // shows a shortfall, and fuels each plant to ONE activation — no hoarding.
        private const int BidCap = 5;

        private static Move Nomination(GameState state, Player player)
        {
            var cheapest = MoveCandidates.Nominations(state, player)
                .OrderBy(n => state.Market!.MinimumBidFor(n.Tier))
                .ThenBy(n => n.Tier)
                .FirstOrDefault();
            var capacity = player.Facilities.Sum(f => f.RegionsServed);
            var wantsOne = player.Facilities.Count < player.MaxFacilities
                           && (state.Round == 1
                               || capacity < player.ConnectedRegionCount
                               || player.Facilities.Count < 2);
            if (cheapest != null && wantsOne)
                return cheapest;
            return new PassMove(player.Id);
        }

        private static Move Bid(GameEngine engine, Player player)
        {
            // A timid human's raise: +1, but never beyond the card's tier + BidCap and
            // never beyond a third of the bankroll.
            var auction = engine.Auction!;
            var next = auction.HighBid + 1;
            var capacity = player.Facilities.Sum(f => f.RegionsServed);
            var wantsOne = player.Facilities.Count < player.MaxFacilities
                           && (engine.State.Round == 1
                               || capacity < player.ConnectedRegionCount
                               || player.Facilities.Count < 2);
            if (wantsOne
                && next <= auction.LotTier + BidCap
                && next <= Math.Max(player.Cash / 3, engine.State.Round == 1 ? player.Cash / 2 : 0))
                return new BidMove(player.Id, next);
            return new PassBidMove(player.Id);
        }

        private static Move Buy(GameState state, Player player)
        {
            // Enough to power the plants, nothing more: buy the cheapest token for a
            // facility still short of one activation; when everything can fire, stop.
            var cheapest = MoveCandidates.Buys(state, player)
                .Where(b =>
                {
                    var f = player.Facilities.First(x => x.Tier == b.ToFacilityTier);
                    return f.TotalStored < f.Consumption;
                })
                .OrderBy(b => state.Resources!.CostOf(b.Resource, 1))
                .FirstOrDefault();
            return cheapest ?? (Move)new EndTurnMove(player.Id);
        }

        private static Move Connect(GameEngine engine, Player player)
        {
            var nearest = MoveCandidates.Connections(engine.State, engine.Data, player)
                .OrderBy(c => c.Cost)
                .Select(c => c.Move)
                .FirstOrDefault();
            return nearest ?? (Move)new EndTurnMove(player.Id);
        }

        private static Move Service(Player player) =>
            new ServeMove(player.Id, player.Facilities
                .Where(f => f.CanActivate)
                .Select(MoveCandidates.ActivationFor)
                .ToList());
    }
}
