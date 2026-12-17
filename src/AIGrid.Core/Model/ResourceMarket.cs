using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>
    /// One resource's price ladder + off-market supply pool (the rules, the rules Phase 3/5).
    /// Purchases always drain the cheapest occupied rung; resupply and initial fill occupy
    /// from the most expensive end — so occupancy is always contiguous from the top and a
    /// single token count fully describes the ladder. Conservation invariant:
    /// market + pool + tokens-on-facilities == total tokens in the game, always.
    /// </summary>
    public sealed class ResourceLadder
    {
        private readonly IReadOnlyList<int> _slotPrices; // ascending, one entry per slot

        public ResourceLadder(IEnumerable<int> slotPrices, int initialFill, int totalTokens)
        {
            _slotPrices = slotPrices.ToList();
            if (_slotPrices.Count == 0)
                throw new ArgumentException("A ladder needs at least one slot.", nameof(slotPrices));
            if (initialFill < 0 || initialFill > _slotPrices.Count)
                throw new ArgumentException("Initial fill must fit the ladder.", nameof(initialFill));
            if (totalTokens < initialFill)
                throw new ArgumentException("Total tokens cannot be below the initial fill.", nameof(totalTokens));

            TokensInMarket = initialFill;
            SupplyPool = totalTokens - initialFill;
            TotalTokens = totalTokens;
        }

        public int TokensInMarket { get; private set; }
        public int SupplyPool { get; private set; }
        public int TotalTokens { get; }

        /// <summary>Price of the cheapest occupied rung — what the next token costs. Null when empty.</summary>
        public int? NextPrice =>
            TokensInMarket == 0 ? (int?)null : _slotPrices[_slotPrices.Count - TokensInMarket];

        /// <summary>Total cost of buying <paramref name="count"/> tokens, walking up the ladder.</summary>
        public int CostOf(int count)
        {
            if (count < 1)
                throw new ArgumentException("Count must be positive.", nameof(count));
            if (count > TokensInMarket)
                throw new InvalidOperationException(
                    $"Only {TokensInMarket} tokens in the market — the rest return at Phase 5 resupply (the rules Phase 3 depletion).");
            return Enumerable.Range(_slotPrices.Count - TokensInMarket, count)
                .Sum(i => _slotPrices[i]);
        }

        /// <summary>Remove bought tokens from the market (they move onto a facility — caller's job).</summary>
        public void Buy(int count)
        {
            CostOf(count); // validates availability
            TokensInMarket -= count;
        }

        /// <summary>Consumed/scrapped tokens return here, not to the market (note: "return to supply").</summary>
        public void ReturnToPool(int count)
        {
            if (count < 1)
                throw new ArgumentException("Count must be positive.", nameof(count));
            var inPlay = TotalTokens - TokensInMarket - SupplyPool;
            if (count > inPlay)
                throw new InvalidOperationException(
                    $"Only {inPlay} tokens are in play on facilities; cannot return {count} (conservation).");
            SupplyPool += count;
        }

        /// <summary>
        /// Phase 5 sub-phase 2: move up to <paramref name="requested"/> tokens pool → market,
        /// filling the highest empty rung downward. Limited by both the pool (the "Limited
        /// Supply") and ladder capacity; the shortfall is simply not placed.
        /// </summary>
        public void Resupply(int requested)
        {
            if (requested < 0)
                throw new ArgumentException("Requested resupply cannot be negative.", nameof(requested));
            var placed = Math.Min(requested, Math.Min(SupplyPool, _slotPrices.Count - TokensInMarket));
            TokensInMarket += placed;
            SupplyPool -= placed;
        }
    }

    /// <summary>The four resource ladders as one market (the rules "Resource market").</summary>
    public sealed class ResourceMarket
    {
        private readonly IReadOnlyDictionary<ResourceType, ResourceLadder> _ladders;

        public ResourceMarket(IReadOnlyDictionary<ResourceType, ResourceLadder> ladders)
        {
            var missing = ((ResourceType[])Enum.GetValues(typeof(ResourceType)))
                .Where(t => !ladders.ContainsKey(t)).ToList();
            if (missing.Count > 0)
                throw new ArgumentException($"Missing ladders for: {string.Join(", ", missing)}.", nameof(ladders));
            _ladders = ladders;
        }

        public ResourceLadder Ladder(ResourceType resource) => _ladders[resource];

        public int? NextPrice(ResourceType resource) => Ladder(resource).NextPrice;
        public int CostOf(ResourceType resource, int count) => Ladder(resource).CostOf(count);
        public int TokensInMarket(ResourceType resource) => Ladder(resource).TokensInMarket;
        public int PoolOf(ResourceType resource) => Ladder(resource).SupplyPool;
        public void Buy(ResourceType resource, int count) => Ladder(resource).Buy(count);
        public void ReturnToPool(ResourceType resource, int count) => Ladder(resource).ReturnToPool(count);
        public void Resupply(ResourceType resource, int requested) => Ladder(resource).Resupply(requested);
    }
}
