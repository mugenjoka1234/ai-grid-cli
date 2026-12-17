using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Phase 2 — Facility Auction (the rules Phase 2). Holds the phase's transient
    /// sub-state: who has bought/passed out, the live auction (lot, high bid, bidder
    /// rotation), and a pending scrap. Actor identity is validated by GameEngine before
    /// Apply; this class validates everything else. Sub-state is deliberately not part of
    /// GameState — it is reconstructible from the move log (the replay format).
    /// </summary>
    internal sealed class AuctionPhase : IPhaseHandler
    {
        private readonly GameState _state;
        private readonly FacilityMarket _market;
        private readonly HashSet<string> _done = new();
        private int _chooserPos; // index into TurnOrder: whose turn to nominate-or-pass

        // Live auction (null lot = no auction running).
        private Facility? _lot;
        private int _highBid;
        private string _highBidder = "";
        private string _nominator = "";
        private List<string> _bidders = new(); // seat-order rotation; actor = _bidders[_actorPos]
        private int _actorPos;

        // Pending 4th-facility scrap (the rules step 2.ii.5): purchase paid but not completed.
        private string? _scrapper;
        private Facility? _wonFacility;

        private readonly IRng _rng;

        public AuctionPhase(GameState state, IRng rng)
        {
            _state = state;
            _rng = rng;
            _market = state.Market
                ?? throw new InvalidOperationException("This game state has no facility market; Phase 2 cannot run.");
            // Amendment (DECISIONS.md): classic-2004 minimum bids — no
            // discount marker is placed; every facility opens at its tier. The market's
            // discount plumbing remains for the model but is never armed by the engine.
        }

        /// <summary>
        /// Refill after a purchase; if the Step 3 card surfaces (the rules Scenario A), shuffle the
        /// remaining pile immediately — further refills this phase draw from the shuffled pile.
        /// The card itself waits in limbo until the engine's end-of-phase handling.
        /// </summary>
        private void RefillAfterPurchase()
        {
            var alreadyPending = _market.Step3CardPending;
            _market.RefillFromDrawPile();
            if (_market.Step3CardPending && !alreadyPending)
                _market.ShuffleDrawPile(_rng);
        }

        public bool IsComplete => _done.Count == _state.Players.Count;

        public InputRequest PendingInput =>
            _scrapper != null ? new InputRequest(GamePhase.Auction, _scrapper, InputKind.ScrapFacility)
            : _lot != null ? new InputRequest(GamePhase.Auction, _bidders[_actorPos], InputKind.BidOrPass)
            : new InputRequest(GamePhase.Auction, _state.TurnOrder[_chooserPos], InputKind.NominateOrPass);

        /// <summary>The live auction, if one is running — what bidders need to see to act.</summary>
        internal AuctionView? CurrentAuction =>
            _lot != null ? new AuctionView(_lot.Tier, _highBid, _highBidder, _nominator, _bidders) : null;

        public void Apply(Move move)
        {
            switch (move)
            {
                case ScrapMove m when _scrapper != null:
                    ApplyScrap(m);
                    break;
                case NominateMove m when _scrapper == null && _lot == null:
                    ApplyNominate(m);
                    break;
                case PassMove _ when _scrapper == null && _lot == null:
                    ApplyPass();
                    break;
                case BidMove m when _scrapper == null && _lot != null:
                    ApplyBid(m);
                    break;
                case PassBidMove _ when _scrapper == null && _lot != null:
                    ApplyPassBid();
                    break;
                default:
                    throw new InvalidOperationException(
                        $"{move.GetType().Name} is not a legal input right now (waiting for {PendingInput.Kind}).");
            }
        }

        private void ApplyNominate(NominateMove move)
        {
            var facility = _market.Active.FirstOrDefault(f => f.Tier == move.Tier)
                ?? throw new InvalidOperationException(
                    $"Tier {move.Tier} is not in the active market; only active-market facilities can be nominated.");
            var minimum = _market.MinimumBidFor(move.Tier);
            var nominator = _state.GetPlayer(move.PlayerId);
            if (nominator.Cash < minimum)
                throw new InvalidOperationException(
                    $"{move.PlayerId} has {nominator.Cash}, below tier {move.Tier}'s minimum bid {minimum} (E2).");

            _lot = facility;
            _highBid = minimum;
            _highBidder = move.PlayerId;
            _nominator = move.PlayerId;

            var eligible = _state.Players.Select(p => p.Id).Where(id => !_done.Contains(id)).ToHashSet();
            if (eligible.Count == 1)
            {
                // Last player rule / E13: nobody can outbid — immediate win at minimum.
                ResolveWinner();
                return;
            }

            // Bidding rotates in seat order starting after the nominator (the rules step 2.ii.3, P9).
            var seats = _state.SeatOrder;
            var start = seats.ToList().IndexOf(move.PlayerId);
            _bidders = Enumerable.Range(1, seats.Count)
                .Select(offset => seats[(start + offset) % seats.Count])
                .Where(eligible.Contains)
                .ToList(); // nominator lands last
            _actorPos = 0;
        }

        private void ApplyPass()
        {
            if (_state.Round == 1)
                throw new InvalidOperationException(
                    "No player may pass in round 1 — every player must buy a facility (the rules Phase 2 step 0).");
            FinishTurn(_state.TurnOrder[_chooserPos]);
        }

        private void ApplyBid(BidMove move)
        {
            if (move.Amount <= _highBid)
                throw new InvalidOperationException(
                    $"Bid {move.Amount} does not beat the current high bid {_highBid}.");
            var bidder = _state.GetPlayer(move.PlayerId);
            if (bidder.Cash < move.Amount)
                throw new InvalidOperationException(
                    $"{move.PlayerId} has {bidder.Cash}, cannot bid {move.Amount} (E2).");

            _highBidder = move.PlayerId;
            _highBid = move.Amount;
            _actorPos = (_actorPos + 1) % _bidders.Count;
            SkipHighBidder();
        }

        private void ApplyPassBid()
        {
            _bidders.RemoveAt(_actorPos); // out of THIS auction only (the rules step 2.ii.3)
            if (_bidders.Count == 1)
            {
                ResolveWinner();
                return;
            }
            _actorPos %= _bidders.Count;
            SkipHighBidder();
        }

        private void SkipHighBidder()
        {
            while (_bidders[_actorPos] == _highBidder)
                _actorPos = (_actorPos + 1) % _bidders.Count;
        }

        private void ResolveWinner()
        {
            var winner = _state.GetPlayer(_highBidder);
            winner.Debit(_highBid);
            var facility = _market.TakeFromActive(_lot!.Tier);
            _lot = null;
            _bidders = new List<string>();

            if (winner.Facilities.Count == winner.MaxFacilities)
            {
                // the rules step 2.ii.5 / E4: scrap resolves fully before the market refill.
                _scrapper = winner.Id;
                _wonFacility = facility;
                return;
            }

            winner.AddFacility(facility);
            RefillAfterPurchase();
            FinishTurn(winner.Id);
        }

        private void ApplyScrap(ScrapMove move)
        {
            var player = _state.GetPlayer(move.PlayerId);
            var scrapped = player.Facilities.FirstOrDefault(f => f.Tier == move.TierToScrap)
                ?? throw new InvalidOperationException(
                    $"{move.PlayerId} owns no facility of tier {move.TierToScrap} to scrap " +
                    "(the just-won facility cannot be the one scrapped — E4).");

            // Validate the whole redistribution before mutating anything, so a rejected
            // move leaves the pending-scrap state fully intact (E5, storage checked here).
            var remaining = player.Facilities.Where(f => f != scrapped).Append(_wonFacility!).ToList();
            foreach (var group in move.Transfers.GroupBy(t => t.Resource))
            {
                if (group.Sum(t => t.Count) > scrapped.Stored(group.Key))
                    throw new InvalidOperationException(
                        $"Scrapped facility holds {scrapped.Stored(group.Key)} {group.Key}, " +
                        $"cannot transfer {group.Sum(t => t.Count)}.");
            }
            foreach (var byTarget in move.Transfers.GroupBy(t => t.ToTier))
            {
                var target = remaining.FirstOrDefault(f => f.Tier == byTarget.Key)
                    ?? throw new InvalidOperationException(
                        $"No remaining facility of tier {byTarget.Key} to receive resources.");
                foreach (var t in byTarget)
                    if (!target.Fuel.Accepts(t.Resource))
                        throw new InvalidOperationException(
                            $"Facility {target.Tier} ({target.Fuel}) cannot store {t.Resource}.");
                if (target.TotalStored + byTarget.Sum(t => t.Count) > target.StorageLimit)
                    throw new InvalidOperationException(
                        $"Facility {target.Tier} storage limit {target.StorageLimit} would be exceeded.");
            }

            player.RemoveFacility(scrapped.Tier);
            player.AddFacility(_wonFacility!);
            foreach (var t in move.Transfers)
            {
                scrapped.Remove(t.Resource, t.Count);
                player.Facilities.First(f => f.Tier == t.ToTier).Store(t.Resource, t.Count);
            }
            // Tokens still on the scrapped facility return to the off-market supply pool —
            // not the resource market (E5). Without a resource market in state they leave play.
            foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
            {
                var leftover = scrapped.Stored(resource);
                if (leftover > 0)
                {
                    scrapped.Remove(resource, leftover);
                    _state.Resources?.ReturnToPool(resource, leftover);
                }
            }

            _scrapper = null;
            _wonFacility = null;
            RefillAfterPurchase();
            FinishTurn(player.Id);
        }

        /// <summary>
        /// Mark a player's Phase-2 turn complete (bought or passed-out). Nomination duty
        /// (conformance fix): the chooser keeps
        /// choosing until THEY buy or pass — duty only advances when the current chooser
        /// is done, so a nominator who loses their own auction nominates again immediately.
        /// </summary>
        private void FinishTurn(string playerId)
        {
            _done.Add(playerId);
            if (IsComplete)
                return;
            while (_done.Contains(_state.TurnOrder[_chooserPos]))
                _chooserPos = (_chooserPos + 1) % _state.TurnOrder.Count;
        }
    }
}
