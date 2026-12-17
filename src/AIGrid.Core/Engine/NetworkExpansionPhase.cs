using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Phase 4 — Network Expansion (the rules Phase 4): players act once each in reversed
    /// turn order; within a turn, any number of ConnectMoves (each paid immediately, each new
    /// region instantly usable as a path source — step 2.6), ended by an EndTurnMove.
    /// Cost = cheapest path from the player's network (0 for a first-ever connection, which
    /// may enter anywhere — step 2.1) + the per-occupant build premium (step 2.2). A region
    /// holds at most as many operators as the current step number (step 2.3).
    /// </summary>
    internal sealed class NetworkExpansionPhase : IPhaseHandler
    {
        private readonly GameState _state;
        private readonly GameData _data;
        private readonly List<string> _order; // reversed turn order
        private int _actorPos;

        public NetworkExpansionPhase(GameState state, GameData data)
        {
            _state = state;
            _data = data;
            _order = state.TurnOrder.Reverse().ToList();
        }

        public bool IsComplete => _actorPos >= _order.Count;

        public InputRequest PendingInput =>
            new InputRequest(GamePhase.NetworkExpansion, _order[_actorPos], InputKind.ConnectOrDone);

        public void Apply(Move move)
        {
            switch (move)
            {
                case ConnectMove m:
                    ApplyConnect(m);
                    break;
                case EndTurnMove m:
                    EnsureRound1ConnectionMade(m.PlayerId);
                    _actorPos++;
                    break;
                default:
                    throw new InvalidOperationException(
                        $"{move.GetType().Name} is not a legal input right now (waiting for {InputKind.ConnectOrDone}).");
            }
        }

        /// <summary>Amendment (DECISIONS.md): round-1 expansion is
        /// compulsory — every player must connect at least one region in round 1's Phase 4.
        /// Escape hatch mirroring E2's affordability principle: a player who cannot afford
        /// any first connection (base build cost, no path cost for a first-ever entry, any
        /// region with occupancy room) may end their turn.</summary>
        private void EnsureRound1ConnectionMade(string playerId)
        {
            if (_state.Round != 1)
                return;
            var player = _state.GetPlayer(playerId);
            if (player.ConnectedRegionCount > 0)
                return;
            var canAffordSomewhere = _state.Graph.Regions.Any(r =>
                _state.OccupancyOf(r.Id) < (int)_state.Step
                && _data.BuildCostByOccupant[_state.OccupancyOf(r.Id)] <= player.Cash);
            if (canAffordSomewhere)
                throw new InvalidOperationException(
                    $"{playerId} must connect at least one region in round 1 before ending the "
                    + "turn (owner amendment 2026-07-10; a first connection pays only the build cost).");
        }

        private void ApplyConnect(ConnectMove move)
        {
            var player = _state.GetPlayer(move.PlayerId);
            _state.Graph.GetRegion(move.RegionId); // throws for unknown regions
            if (player.IsConnectedTo(move.RegionId))
                throw new InvalidOperationException(
                    $"{player.Id} is already connected to {move.RegionId} (the rules Phase 4 step 2.4).");

            var occupancy = _state.OccupancyOf(move.RegionId);
            var cap = (int)_state.Step; // Step 1 = 1 operator, Step 2 = 2, Step 3 = 3 (step 2.3)
            if (occupancy >= cap)
                throw new InvalidOperationException(
                    $"{move.RegionId} already holds {occupancy} operator(s) — the cap in {_state.Step} " +
                    "(the rules Phase 4 step 2.3).");

            // First-ever connection enters anywhere at zero path cost (step 2.1).
            var pathCost = player.ConnectedRegionCount == 0
                ? 0
                : _state.Graph.CheapestPathCost(player.ConnectedRegions, move.RegionId)
                  ?? throw new InvalidOperationException(
                      $"{move.RegionId} is unreachable from {player.Id}'s network.");
            var total = pathCost + _data.BuildCostByOccupant[occupancy];
            if (player.Cash < total)
                throw new InvalidOperationException(
                    $"Connecting {move.RegionId} costs {total} (path {pathCost} + build " +
                    $"{_data.BuildCostByOccupant[occupancy]}); {player.Id} has {player.Cash}.");

            player.Debit(total);
            player.ConnectRegion(move.RegionId);
        }
    }
}
