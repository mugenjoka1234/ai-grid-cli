using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Basic value logic (the design plan, deliberately decent-not-optimal): facilities are
    /// valued by marginal income per round net of fuel cost and bid on up to a multiple of that
    /// value; fuel is stockpiled when the ladder is cheap; expansion accelerates while serving
    /// capacity outruns the network and slows (to save for facilities) when it doesn't.
    /// </summary>
    public sealed class HeuristicBot : IBot
    {
        private const int CheapFuelPrice = 3;   // stockpile threshold on the ladder
        private const int ValueRoundsCap = 3;   // pay at most ~3 rounds of net income for a facility
        private const int SoldOutFuelCost = 8;  // pessimistic fuel price when a ladder is empty

        public string Kind => "heuristic";

        public Move ChooseMove(GameEngine engine)
        {
            var pending = engine.PendingInput;
            var state = engine.State;
            var player = state.GetPlayer(pending.PlayerId);
            return pending.Kind switch
            {
                InputKind.NominateOrPass => Nomination(engine, player),
                InputKind.BidOrPass => Bid(engine, player),
                InputKind.ScrapFacility => Scrap(player),
                InputKind.BuyOrDone => Buy(state, player),
                InputKind.ConnectOrDone => Connect(engine, player),
                InputKind.DeclareService => Service(player),
                _ => throw new InvalidOperationException($"HeuristicBot has no move for {pending.Kind}."),
            };
        }

        /// <summary>Extra income per round if the player adds this facility, minus its fuel bill.</summary>
        private static int NetValuePerRound(GameEngine engine, Player player, Facility facility)
        {
            var data = engine.Data;
            var capacityNow = Math.Min(player.Facilities.Sum(f => f.RegionsServed), data.MaxPayableRegions);
            var capacityThen = Math.Min(capacityNow + facility.RegionsServed, data.MaxPayableRegions);
            var marginalIncome = data.IncomeFor(capacityThen) - data.IncomeFor(capacityNow);
            var fuelCost = facility.Consumption * CheapestFuelPrice(engine.State, facility);
            return marginalIncome - fuelCost;
        }

        private static int CheapestFuelPrice(GameState state, Facility facility) =>
            MoveCandidates.AcceptedResources(facility.Fuel)
                .Select(r => state.Resources!.NextPrice(r) ?? SoldOutFuelCost)
                .DefaultIfEmpty(0)
                .Min();

        private static bool WantsAFacility(GameState state, Player player) =>
            player.Facilities.Count < player.MaxFacilities
            && (state.Round == 1
                || player.Facilities.Sum(f => f.RegionsServed) < player.ConnectedRegionCount + 4);

        private static Move Nomination(GameEngine engine, Player player)
        {
            var state = engine.State;
            var affordable = MoveCandidates.Nominations(state, player);
            if (affordable.Count == 0 || !WantsAFacility(state, player))
                return state.Round == 1
                    ? (Move?)affordable.OrderBy(n => state.Market!.MinimumBidFor(n.Tier)).FirstOrDefault()
                      ?? throw new InvalidOperationException($"{player.Id} cannot afford any facility in round 1.")
                    : new PassMove(player.Id);

            var best = affordable
                .Select(n => (Move: n, Facility: engine.Data.CreateFacility(n.Tier)))
                .Select(x => (x.Move, Value: NetValuePerRound(engine, player, x.Facility)
                                             - state.Market!.MinimumBidFor(x.Move.Tier) / ValueRoundsCap))
                .OrderByDescending(x => x.Value)
                .First();
            if (best.Value <= 0 && state.Round > 1)
                return new PassMove(player.Id);
            return best.Move;
        }

        private static Move Bid(GameEngine engine, Player player)
        {
            var auction = engine.Auction!;
            if (WantsAFacility(engine.State, player))
            {
                var lot = engine.Data.CreateFacility(auction.LotTier);
                var minimum = engine.State.Market!.MinimumBidFor(auction.LotTier);
                var cap = Math.Min(player.Cash,
                    minimum + ValueRoundsCap * Math.Max(0, NetValuePerRound(engine, player, lot)));
                if (auction.HighBid + 1 <= cap)
                    return new BidMove(player.Id, auction.HighBid + 1);
            }
            return new PassBidMove(player.Id);
        }

        private static Move Scrap(Player player)
        {
            var worst = player.Facilities
                .OrderBy(f => f.RegionsServed)
                .ThenBy(f => f.Tier)
                .First();
            return new ScrapMove(player.Id, worst.Tier);
        }

        private static Move Buy(GameState state, Player player)
        {
            var candidates = MoveCandidates.Buys(state, player);
            // First priority: every facility fueled for one activation.
            var needed = candidates
                .Where(b => player.Facilities.First(f => f.Tier == b.ToFacilityTier).TotalStored
                            < player.Facilities.First(f => f.Tier == b.ToFacilityTier).Consumption)
                .OrderBy(b => state.Resources!.CostOf(b.Resource, 1))
                .FirstOrDefault();
            if (needed != null)
                return needed;
            // Then: stockpile toward the storage limit while the ladder is cheap.
            var bargain = candidates
                .Where(b => state.Resources!.CostOf(b.Resource, 1) <= CheapFuelPrice)
                .OrderBy(b => state.Resources!.CostOf(b.Resource, 1))
                .FirstOrDefault();
            return bargain ?? (Move)new EndTurnMove(player.Id);
        }

        private static Move Connect(GameEngine engine, Player player)
        {
            // Round-1 first connection is compulsory (owner amendment): cheapest, no reserve.
            if (MoveCandidates.MustConnect(engine.State, engine.Data, player))
                return MoveCandidates.Connections(engine.State, engine.Data, player)
                    .OrderBy(c => c.Cost).First().Move;
            var capacity = player.Facilities.Sum(f => f.RegionsServed);
            // Expand hard while capacity outruns the network; hold a bigger cash reserve
            // (for the next facility) once the network has caught up.
            var reserve = capacity > player.ConnectedRegionCount ? 10 : 30;
            var cheapest = MoveCandidates.Connections(engine.State, engine.Data, player)
                .Where(c => c.Cost <= player.Cash - reserve)
                .OrderBy(c => c.Cost)
                .Select(c => c.Move)
                .FirstOrDefault();
            return cheapest ?? (Move)new EndTurnMove(player.Id);
        }

        private static Move Service(Player player)
        {
            // Activate best-capacity facilities only until the connected network is covered —
            // never burn fuel on capacity that cannot pay.
            var activations = new List<FacilityActivation>();
            var served = 0;
            foreach (var facility in player.Facilities
                         .Where(f => f.CanActivate)
                         .OrderByDescending(f => f.RegionsServed))
            {
                if (served >= player.ConnectedRegionCount)
                    break;
                activations.Add(MoveCandidates.ActivationFor(facility));
                served += facility.RegionsServed;
            }
            return new ServeMove(player.Id, activations);
        }
    }
}
