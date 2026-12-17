using System;
using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// A phase's move handler: exposes whose input is awaited, validates and applies moves,
    /// and reports completion. Phase-end side effects (purges, transitions) stay in GameEngine.
    /// </summary>
    internal interface IPhaseHandler
    {
        InputRequest PendingInput { get; }
        bool IsComplete { get; }
        void Apply(Move move);
    }

    /// <summary>
    /// Phase 3 — Buy Resources (the rules Phase 3): players act once each in reversed
    /// turn order; within a turn, any number of purchases and free rearrangements, ended by
    /// an EndTurnMove. All storage/type/cash legality is checked at purchase time (E6).
    /// </summary>
    internal sealed class BuyResourcesPhase : IPhaseHandler
    {
        private readonly GameState _state;
        private readonly ResourceMarket _market;
        private readonly System.Collections.Generic.List<string> _order; // reversed turn order
        private int _actorPos;

        public BuyResourcesPhase(GameState state)
        {
            _state = state;
            _market = state.Resources
                ?? throw new InvalidOperationException("This game state has no resource market; Phase 3 cannot run.");
            _order = state.TurnOrder.Reverse().ToList();
        }

        public bool IsComplete => _actorPos >= _order.Count;

        public InputRequest PendingInput =>
            new InputRequest(GamePhase.BuyResources, _order[_actorPos], InputKind.BuyOrDone);

        public void Apply(Move move)
        {
            switch (move)
            {
                case BuyResourceMove m:
                    ApplyBuy(m);
                    break;
                case RearrangeMove m:
                    ApplyRearrange(m);
                    break;
                case EndTurnMove _:
                    _actorPos++;
                    break;
                default:
                    throw new InvalidOperationException(
                        $"{move.GetType().Name} is not a legal input right now (waiting for {InputKind.BuyOrDone}).");
            }
        }

        private void ApplyBuy(BuyResourceMove move)
        {
            var player = _state.GetPlayer(move.PlayerId);
            var facility = OwnedFacility(player, move.ToFacilityTier);
            if (!facility.Fuel.Accepts(move.Resource))
                throw new InvalidOperationException(
                    $"Facility {facility.Tier} ({facility.Fuel}) does not consume {move.Resource} " +
                    "— players may only buy types their facilities burn (the rules Phase 3 step 2.1).");
            if (facility.TotalStored + move.Count > facility.StorageLimit)
                throw new InvalidOperationException(
                    $"Facility {facility.Tier} can store {facility.StorageLimit - facility.TotalStored} more " +
                    $"tokens, not {move.Count} — storage is checked at purchase time (E6).");

            var cost = _market.CostOf(move.Resource, move.Count); // throws when depleted
            if (player.Cash < cost)
                throw new InvalidOperationException(
                    $"{player.Id} has {player.Cash}, cannot pay {cost} for {move.Count} {move.Resource}.");

            player.Debit(cost);
            _market.Buy(move.Resource, move.Count);
            facility.Store(move.Resource, move.Count);
        }

        private void ApplyRearrange(RearrangeMove move)
        {
            var player = _state.GetPlayer(move.PlayerId);
            var from = OwnedFacility(player, move.FromTier);
            var to = OwnedFacility(player, move.ToTier);
            if (from == to)
                throw new InvalidOperationException("Source and target facility are the same.");
            if (!to.Fuel.Accepts(move.Resource))
                throw new InvalidOperationException(
                    $"Facility {to.Tier} ({to.Fuel}) cannot store {move.Resource}.");
            if (from.Stored(move.Resource) < move.Count)
                throw new InvalidOperationException(
                    $"Facility {from.Tier} holds {from.Stored(move.Resource)} {move.Resource}, cannot move {move.Count}.");
            if (to.TotalStored + move.Count > to.StorageLimit)
                throw new InvalidOperationException(
                    $"Facility {to.Tier} storage limit {to.StorageLimit} would be exceeded.");

            from.Remove(move.Resource, move.Count);
            to.Store(move.Resource, move.Count);
        }

        private static Facility OwnedFacility(Player player, int tier) =>
            player.Facilities.FirstOrDefault(f => f.Tier == tier)
            ?? throw new InvalidOperationException($"{player.Id} owns no facility of tier {tier}.");
    }
}
