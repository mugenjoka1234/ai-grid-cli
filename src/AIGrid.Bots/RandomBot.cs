using System;
using System.Linq;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Uniformly random legal play — the termination floor from the design plan: if games
    /// finish under this bot, ending the game never depends on player intent. Deliberately has
    /// no preferences at all; even its bid raises are uniform over the whole affordable range.
    /// </summary>
    public sealed class RandomBot : IBot
    {
        private readonly IRng _rng;

        public RandomBot(IRng rng) => _rng = rng;

        public string Kind => "random";

        public Move ChooseMove(GameEngine engine)
        {
            var pending = engine.PendingInput;
            var state = engine.State;
            var player = state.GetPlayer(pending.PlayerId);
            return pending.Kind switch
            {
                InputKind.NominateOrPass => Nomination(state, player),
                InputKind.BidOrPass => Bid(engine, player),
                InputKind.ScrapFacility => Scrap(player),
                InputKind.BuyOrDone => Buy(state, player),
                InputKind.ConnectOrDone => Connect(engine, player),
                InputKind.DeclareService => Service(player),
                _ => throw new InvalidOperationException($"RandomBot has no move for {pending.Kind}."),
            };
        }

        private Move Nomination(GameState state, Player player)
        {
            var candidates = MoveCandidates.Nominations(state, player).Cast<Move>().ToList();
            if (state.Round > 1)
                candidates.Add(new PassMove(player.Id));
            if (candidates.Count == 0)
                throw new InvalidOperationException(
                    $"{player.Id} must nominate in round 1 but can afford nothing (cash {player.Cash}).");
            return candidates[_rng.Next(candidates.Count)];
        }

        private Move Bid(GameEngine engine, Player player)
        {
            var auction = engine.Auction!;
            if (player.Cash > auction.HighBid && _rng.Next(2) == 1)
                return new BidMove(player.Id, auction.HighBid + 1 + _rng.Next(player.Cash - auction.HighBid));
            return new PassBidMove(player.Id);
        }

        private Move Scrap(Player player) =>
            // Leftover tokens flow to the supply pool — legal without any transfers.
            new ScrapMove(player.Id, player.Facilities[_rng.Next(player.Facilities.Count)].Tier);

        private Move Buy(GameState state, Player player)
        {
            var candidates = MoveCandidates.Buys(state, player).Cast<Move>().ToList();
            candidates.Add(new EndTurnMove(player.Id));
            return candidates[_rng.Next(candidates.Count)];
        }

        private Move Connect(GameEngine engine, Player player)
        {
            var candidates = MoveCandidates.Connections(engine.State, engine.Data, player)
                .Select(c => (Move)c.Move).ToList();
            if (!MoveCandidates.MustConnect(engine.State, engine.Data, player))
                candidates.Add(new EndTurnMove(player.Id)); // round-1 first connection is compulsory
            return candidates[_rng.Next(candidates.Count)];
        }

        private Move Service(Player player)
        {
            var activations = player.Facilities
                .Where(f => f.CanActivate && _rng.Next(2) == 1)
                .Select(MoveCandidates.ActivationFor)
                .ToList();
            return new ServeMove(player.Id, activations);
        }
    }
}
