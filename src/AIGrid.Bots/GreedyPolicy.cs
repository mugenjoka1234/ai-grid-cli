using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// A deterministic greedy policy: returns one legal move for whatever the engine is waiting on.
    /// Shipped (netstandard2.1, graphical client-buildable) so the cross-platform determinism spike can run
    /// the SAME move-selection under .NET and IL2CPP/WebGL. This is the exact logic the
    /// AIGrid.Net.Tests `GreedyDriver` uses (which produced the live 6-player match hash), lifted
    /// here with its one test-only dependency (`NetTestData.Game.BuildCostByOccupant`) replaced by
    /// the engine's own <see cref="GameEngine.Data"/> — so it reproduces the identical move stream.
    /// </summary>
    public static class GreedyPolicy
    {
        public static Move Next(GameEngine engine)
        {
            var pending = engine.PendingInput;
            var state = engine.State;
            var player = state.GetPlayer(pending.PlayerId);
            return pending.Kind switch
            {
                InputKind.NominateOrPass => Nomination(state, player),
                InputKind.BidOrPass => new PassBidMove(player.Id),
                InputKind.BuyOrDone => Purchase(state, player),
                InputKind.ConnectOrDone => Connection(state, player, engine.Data),
                InputKind.DeclareService => Service(player),
                _ => throw new InvalidOperationException($"Policy has no move for {pending.Kind}."),
            };
        }

        private static Move Nomination(GameState state, Player player)
        {
            var affordable = state.Market!.Active
                .Where(f => state.Market.MinimumBidFor(f.Tier) <= player.Cash)
                .OrderBy(f => f.Tier)
                .FirstOrDefault();
            var wantsOne = player.Facilities.Count < player.MaxFacilities
                           && (state.Round == 1 || player.Cash >= 60);
            if (affordable != null && wantsOne)
                return new NominateMove(player.Id, affordable.Tier);
            return new PassMove(player.Id);
        }

        private static Move Purchase(GameState state, Player player)
        {
            foreach (var facility in player.Facilities)
            {
                var headroom = facility.StorageLimit - facility.TotalStored;
                if (headroom == 0)
                    continue;
                foreach (var resource in AcceptedResources(facility.Fuel))
                {
                    if (state.Resources!.TokensInMarket(resource) > 0
                        && state.Resources.CostOf(resource, 1) <= player.Cash)
                        return new BuyResourceMove(player.Id, resource, 1, facility.Tier);
                }
            }
            return new EndTurnMove(player.Id);
        }

        private static Move Connection(GameState state, Player player, GameData data)
        {
            string? best = null;
            var bestCost = int.MaxValue;
            foreach (var region in state.Graph.Regions)
            {
                if (player.IsConnectedTo(region.Id) || state.OccupancyOf(region.Id) >= (int)state.Step)
                    continue;
                var path = player.ConnectedRegionCount == 0
                    ? 0
                    : state.Graph.CheapestPathCost(player.ConnectedRegions, region.Id) ?? int.MaxValue;
                if (path == int.MaxValue)
                    continue;
                var cost = path + data.BuildCostByOccupant[state.OccupancyOf(region.Id)];
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = region.Id;
                }
            }
            return best != null && bestCost <= player.Cash
                ? new ConnectMove(player.Id, best)
                : (Move)new EndTurnMove(player.Id);
        }

        private static Move Service(Player player)
        {
            var activations = new List<FacilityActivation>();
            foreach (var facility in player.Facilities.Where(f => f.CanActivate))
            {
                if (facility.Fuel == FuelKind.ElectricityOrWater)
                {
                    var electricity = Math.Min(facility.Stored(ResourceType.Electricity), facility.Consumption);
                    activations.Add(new FacilityActivation(facility.Tier, new Dictionary<ResourceType, int>
                    {
                        [ResourceType.Electricity] = electricity,
                        [ResourceType.Water] = facility.Consumption - electricity,
                    }));
                }
                else
                {
                    activations.Add(new FacilityActivation(facility.Tier));
                }
            }
            return new ServeMove(player.Id, activations);
        }

        private static IEnumerable<ResourceType> AcceptedResources(FuelKind fuel) => fuel switch
        {
            FuelKind.Electricity => new[] { ResourceType.Electricity },
            FuelKind.Water => new[] { ResourceType.Water },
            FuelKind.Chips => new[] { ResourceType.Chips },
            FuelKind.Bandwidth => new[] { ResourceType.Bandwidth },
            FuelKind.ElectricityOrWater => new[] { ResourceType.Electricity, ResourceType.Water },
            _ => Array.Empty<ResourceType>(),
        };
    }

    /// <summary>
    /// The cross-platform determinism spike (Risk #1): play a fixed deterministic game
    /// (<paramref name="players"/> greedy seats from <paramref name="seed"/>) to completion and
    /// return the move count + canonical <see cref="StateHash"/>. Running this under .NET 8 and a
    /// WebGL/IL2CPP build and comparing the hashes is the make-or-break determinism check.
    /// </summary>
    public static class DeterminismSpike
    {
        public static (int Moves, string Hash) Run(GameData data, ulong seed, int players)
        {
            var playerIds = Enumerable.Range(1, players).Select(i => $"P{i}").ToList();
            var engine = GameEngine.StartNew(data, playerIds, new XorShiftRng(seed));
            int moves = 0;
            while (!engine.IsGameOver)
            {
                engine.Submit(GreedyPolicy.Next(engine));
                if (++moves > 5000) throw new InvalidOperationException("determinism spike move cap");
            }
            return (moves, StateHash.Of(engine.State));
        }
    }
}
