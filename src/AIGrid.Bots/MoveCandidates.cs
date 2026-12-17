using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Shared legal-move candidate generation. Each helper mirrors the engine's own validation
    /// (the rules) so a candidate is always submittable; RandomBot samples these directly,
    /// the smarter bots rank them.
    /// </summary>
    public static class MoveCandidates
    {
        /// <summary>Active-market facilities the player can afford to open at minimum bid (E2).</summary>
        public static List<NominateMove> Nominations(GameState state, Player player) =>
            state.Market!.Active
                .Where(f => state.Market.MinimumBidFor(f.Tier) <= player.Cash)
                .Select(f => new NominateMove(player.Id, f.Tier))
                .ToList();

        /// <summary>Single-token purchases that pass the engine's storage/cash/depletion checks (E6).</summary>
        public static List<BuyResourceMove> Buys(GameState state, Player player)
        {
            var buys = new List<BuyResourceMove>();
            foreach (var facility in player.Facilities)
            {
                if (facility.TotalStored >= facility.StorageLimit)
                    continue;
                foreach (var resource in AcceptedResources(facility.Fuel))
                {
                    if (state.Resources!.TokensInMarket(resource) > 0
                        && state.Resources.CostOf(resource, 1) <= player.Cash)
                        buys.Add(new BuyResourceMove(player.Id, resource, 1, facility.Tier));
                }
            }
            return buys;
        }

        /// <summary>Connectable regions with their total cost (path + occupancy premium), affordable only.</summary>
        public static List<(ConnectMove Move, int Cost)> Connections(GameState state, GameData data, Player player)
        {
            var options = new List<(ConnectMove, int)>();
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
                if (cost <= player.Cash)
                    options.Add((new ConnectMove(player.Id, region.Id), cost));
            }
            return options;
        }

        /// <summary>Amendment: round-1 expansion is compulsory when affordable —
        /// a bot must not end its round-1 Phase 4 turn while this is true.</summary>
        public static bool MustConnect(GameState state, GameData data, Player player) =>
            state.Round == 1
            && player.ConnectedRegionCount == 0
            && Connections(state, data, player).Count > 0;

        public static IEnumerable<ResourceType> AcceptedResources(FuelKind fuel) => fuel switch
        {
            FuelKind.Electricity => new[] { ResourceType.Electricity },
            FuelKind.Water => new[] { ResourceType.Water },
            FuelKind.Chips => new[] { ResourceType.Chips },
            FuelKind.Bandwidth => new[] { ResourceType.Bandwidth },
            FuelKind.ElectricityOrWater => new[] { ResourceType.Electricity, ResourceType.Water },
            _ => Array.Empty<ResourceType>(),
        };

        /// <summary>A valid activation for this facility; hybrids favor whichever fuel is more stocked.</summary>
        public static FacilityActivation ActivationFor(Facility facility)
        {
            if (facility.Fuel != FuelKind.ElectricityOrWater)
                return new FacilityActivation(facility.Tier);
            var electricityStored = facility.Stored(ResourceType.Electricity);
            var waterStored = facility.Stored(ResourceType.Water);
            var fromRicher = electricityStored >= waterStored
                ? ResourceType.Electricity
                : ResourceType.Water;
            var richerAmount = Math.Min(facility.Stored(fromRicher), facility.Consumption);
            return new FacilityActivation(facility.Tier, new Dictionary<ResourceType, int>
            {
                [fromRicher] = richerAmount,
                [fromRicher == ResourceType.Electricity ? ResourceType.Water : ResourceType.Electricity] =
                    facility.Consumption - richerAmount,
            });
        }
    }
}
