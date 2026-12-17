using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>
    /// The facility auction board (the rules): active market (biddable), future market
    /// (visible, not biddable), and the face-down draw pile. Invariant after every mutation:
    /// both markets sorted ascending by tier, active = the N lowest-tier facilities in
    /// circulation. Also owns the Phase 2 discount marker (the rules step 1, the rules) and the
    /// every-round purge (D1). The Step 3 marker card is a null entry at the pile bottom;
    /// drawing it is task 1.8's job and fails loudly until then.
    /// </summary>
    public sealed class FacilityMarket
    {
        private List<Facility> _active;
        private List<Facility> _future;
        private readonly List<Facility?> _drawPile; // index 0 = top; null = Step 3 card
        private int _activeSize;
        private readonly int _discountMinimumBid;

        public FacilityMarket(IEnumerable<Facility> active, IEnumerable<Facility> future,
            IEnumerable<Facility?> drawPile, int activeSize, int futureSize, int discountMinimumBid)
        {
            _active = active.OrderBy(f => f.Tier).ToList();
            _future = future.OrderBy(f => f.Tier).ToList();
            _drawPile = drawPile.ToList();
            _activeSize = activeSize;
            _ = futureSize; // future size is derived (circulation minus active); kept for call-site clarity
            _discountMinimumBid = discountMinimumBid;

            var tiers = _active.Concat(_future).Concat(_drawPile.Where(f => f != null)!)
                .Select(f => f!.Tier).ToList();
            if (tiers.Distinct().Count() != tiers.Count)
                throw new ArgumentException("Each facility tier exists exactly once in circulation.");
        }

        public IReadOnlyList<Facility> Active => _active;
        public IReadOnlyList<Facility> Future => _future;

        /// <summary>Facilities left to draw (the Step 3 marker card is not counted).</summary>
        public int DrawPileCount => _drawPile.Count(f => f != null);

        /// <summary>Tier currently holding the discount marker, or null when the marker is aside.</summary>
        public int? DiscountedTier { get; private set; }

        /// <summary>The Step 3 card has surfaced and awaits its transition handling (the rules).</summary>
        public bool Step3CardPending { get; private set; }

        /// <summary>Start-of-Phase-2: marker goes on the lowest-tier active facility (the rules step 1).</summary>
        public void PlaceDiscountMarker() =>
            DiscountedTier = _active.Count > 0 ? _active[0].Tier : (int?)null;

        public int MinimumBidFor(int tier) => tier == DiscountedTier ? _discountMinimumBid : tier;

        /// <summary>Remove a sold facility. Selling the discounted one sets the marker aside.</summary>
        public Facility TakeFromActive(int tier)
        {
            var facility = _active.FirstOrDefault(f => f.Tier == tier)
                ?? throw new InvalidOperationException($"No facility of tier {tier} in the active market.");
            _active.Remove(facility);
            if (DiscountedTier == tier)
                DiscountedTier = null;
            return facility;
        }

        /// <summary>
        /// Draw the next facility into circulation and re-sort so active = N lowest (the rules step
        /// 2.ii.6). Discount rule: replacements lower-tier than the discounted unsold facility
        /// are removed from the game until one isn't, and the marker goes aside (the rules step 1).
        /// No-op once the pile is empty — the market shrinks instead (E11).
        /// </summary>
        public void RefillFromDrawPile()
        {
            Facility? drawn = null;
            var removedAny = false;
            while (_drawPile.Count > 0)
            {
                var card = _drawPile[0];
                _drawPile.RemoveAt(0);
                if (card is null)
                {
                    // The Step 3 card surfaced instead of a facility. The caller resolves the
                    // transition (the rules Scenario A or B); no facility enters on this draw.
                    Step3CardPending = true;
                    break;
                }
                // The discounted tier stays the threshold for the whole drawing sequence:
                // "keep drawing until one isn't lower", each lower card removed from the game.
                if (card.Tier < DiscountedTier)
                {
                    removedAny = true;
                    continue;
                }
                drawn = card;
                break;
            }
            if (removedAny)
                DiscountedTier = null; // marker set aside for the rest of the phase
            Resort(drawn);
        }

        /// <summary>End-of-Phase-2 purge (D1): remove the lowest unsold active facility, draw a replacement.</summary>
        public void PurgeLowestActive()
        {
            if (_active.Count == 0)
                return; // everything sold this round — nothing to purge (the rules step 4)
            _active.RemoveAt(0);
            RefillFromDrawPile();
        }

        /// <summary>
        /// Phase 5 sub-phase 3, Steps 1–2: the highest-tier future facility goes to the reserve —
        /// the very bottom of the pile, below the Step 3 card, so it re-enters circulation only
        /// after Step 3 begins (the rules "Reserve") — then a replacement is drawn.
        /// </summary>
        public void RotateHighestFutureToReserve()
        {
            if (_future.Count > 0)
            {
                var reserved = _future[_future.Count - 1];
                _future.RemoveAt(_future.Count - 1);
                _drawPile.Add(reserved);
            }
            RefillFromDrawPile();
        }

        /// <summary>
        /// Step 2→3 transition (the rules, both scenarios): the Step 3 card and the current lowest-tier
        /// active facility leave the game together, with no replacement drawn for either.
        /// </summary>
        public void RemoveStep3CardAndLowest()
        {
            if (!Step3CardPending)
                throw new InvalidOperationException("The Step 3 card has not been drawn.");
            Step3CardPending = false;
            if (_active.Count > 0)
                _active.RemoveAt(0);
            Resort(null);
        }

        /// <summary>
        /// Step 3 market structure (the rules): the future market ceases to exist — all circulation
        /// becomes one biddable active market of the Step-3 size (the rules).
        /// </summary>
        public void EnterStep3Market(int step3ActiveSize)
        {
            _activeSize = step3ActiveSize;
            Resort(null);
        }

        /// <summary>Shuffle the remaining draw pile (the rules — both Step 3 scenarios call for it).</summary>
        public void ShuffleDrawPile(Engine.IRng rng) => Engine.RngExtensions.Shuffle(rng, _drawPile);

        private void Resort(Facility? drawn)
        {
            var pool = _active.Concat(_future).ToList();
            if (drawn != null)
                pool.Add(drawn);
            pool.Sort((a, b) => a.Tier.CompareTo(b.Tier));
            _active = pool.Take(_activeSize).ToList();
            _future = pool.Skip(_activeSize).ToList();
        }
    }
}
