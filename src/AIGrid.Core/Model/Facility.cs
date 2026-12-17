using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>
    /// A facility card: immutable definition (tier, fuel, consumption, capacity) plus its
    /// current resource storage. Storage limit is 2× consumption (the rules); dual-fuel
    /// facilities share one limit across any Electricity/Water mix (the rules P10). All mutation
    /// goes through methods that preserve invariants.
    /// </summary>
    public sealed class Facility
    {
        private readonly Dictionary<ResourceType, int> _stored = new();

        public Facility(int tier, FuelKind fuel, int consumption, int regionsServed)
        {
            if (tier < 1) throw new ArgumentException("Tier must be positive.", nameof(tier));
            if (regionsServed < 1) throw new ArgumentException("Regions served must be positive.", nameof(regionsServed));
            if (fuel == FuelKind.None && consumption != 0)
                throw new ArgumentException("A facility with no fuel cannot have consumption.", nameof(consumption));
            if (fuel != FuelKind.None && consumption < 1)
                throw new ArgumentException("A fueled facility must consume at least 1 token.", nameof(consumption));

            Tier = tier;
            Fuel = fuel;
            Consumption = consumption;
            RegionsServed = regionsServed;
        }

        public int Tier { get; }
        public FuelKind Fuel { get; }
        public int Consumption { get; }
        public int RegionsServed { get; }

        /// <summary>Max tokens storable across all accepted resource types (the rules).</summary>
        public int StorageLimit => 2 * Consumption;

        public int TotalStored => _stored.Values.Sum();

        public int Stored(ResourceType resource) => _stored.TryGetValue(resource, out var n) ? n : 0;

        public bool CanStore(ResourceType resource) =>
            Fuel.Accepts(resource) && TotalStored < StorageLimit;

        public void Store(ResourceType resource, int count = 1)
        {
            if (count < 1) throw new ArgumentException("Count must be positive.", nameof(count));
            if (!Fuel.Accepts(resource))
                throw new InvalidOperationException($"Facility {Tier} ({Fuel}) cannot store {resource}.");
            if (TotalStored + count > StorageLimit)
                throw new InvalidOperationException(
                    $"Facility {Tier} storage limit {StorageLimit} exceeded ({TotalStored} stored, adding {count}).");
            _stored[resource] = Stored(resource) + count;
        }

        public void Remove(ResourceType resource, int count = 1)
        {
            if (count < 1) throw new ArgumentException("Count must be positive.", nameof(count));
            if (Stored(resource) < count)
                throw new InvalidOperationException(
                    $"Facility {Tier} has {Stored(resource)} {resource}, cannot remove {count}.");
            _stored[resource] -= count;
        }

        /// <summary>True if stored fuel suffices for one activation (no partial activation, the rules Phase 5).</summary>
        public bool CanActivate => TotalStored >= Consumption;

        /// <summary>
        /// Consume fuel for one activation using the given mix (must sum exactly to Consumption,
        /// all of accepted types and available). Returns the consumed tokens so the engine can
        /// route them back to the off-market supply pool.
        /// </summary>
        public IReadOnlyDictionary<ResourceType, int> Activate(IReadOnlyDictionary<ResourceType, int> mix)
        {
            if (mix.Values.Any(v => v < 0))
                throw new ArgumentException("Mix counts cannot be negative.", nameof(mix));
            if (mix.Values.Sum() != Consumption)
                throw new InvalidOperationException(
                    $"Facility {Tier} requires exactly {Consumption} tokens per activation.");
            foreach (var (resource, count) in mix)
            {
                if (count == 0) continue;
                if (!Fuel.Accepts(resource))
                    throw new InvalidOperationException($"Facility {Tier} ({Fuel}) cannot burn {resource}.");
                if (Stored(resource) < count)
                    throw new InvalidOperationException(
                        $"Facility {Tier} has {Stored(resource)} {resource}, needs {count}.");
            }

            var consumed = new Dictionary<ResourceType, int>();
            foreach (var (resource, count) in mix)
            {
                if (count == 0) continue;
                _stored[resource] -= count;
                consumed[resource] = count;
            }
            return consumed;
        }

        /// <summary>
        /// Convenience for single-fuel (or zero-consumption) facilities: activate using stored fuel.
        /// Dual-fuel facilities must specify the mix explicitly.
        /// </summary>
        public IReadOnlyDictionary<ResourceType, int> Activate()
        {
            if (Fuel == FuelKind.None) return new Dictionary<ResourceType, int>();
            if (Fuel == FuelKind.ElectricityOrWater)
                throw new InvalidOperationException(
                    $"Facility {Tier} burns a mix; call Activate(mix) with the chosen split.");

            var resource = Fuel switch
            {
                FuelKind.Electricity => ResourceType.Electricity,
                FuelKind.Water => ResourceType.Water,
                FuelKind.Chips => ResourceType.Chips,
                _ => ResourceType.Bandwidth,
            };
            return Activate(new Dictionary<ResourceType, int> { [resource] = Consumption });
        }
    }
}
