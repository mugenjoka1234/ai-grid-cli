using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>Game progression steps — only ever advance (the rules).</summary>
    public enum GameStep
    {
        Step1 = 1,
        Step2 = 2,
        Step3 = 3,
    }

    /// <summary>The five phases of a round, in strict order (the rules).</summary>
    public enum GamePhase
    {
        DetermineTurnOrder = 1,
        Auction = 2,
        BuyResources = 3,
        NetworkExpansion = 4,
        Bureaucracy = 5,
    }

    /// <summary>
    /// The shared game state container: players (in seat order), turn order, round/step/phase,
    /// and the board. Phase/step *logic* (triggers, legality) belongs to the engine (task 1.4);
    /// this class only guarantees structural invariants — valid turn orders, forward-only steps,
    /// 5-phase round cycling.
    /// </summary>
    public sealed class GameState
    {
        private readonly List<Player> _players;
        private List<string> _turnOrder;

        public GameState(IReadOnlyList<Player> playersInSeatOrder, RegionGraph graph,
            FacilityMarket? market = null, ResourceMarket? resources = null)
        {
            if (playersInSeatOrder.Count < 2 || playersInSeatOrder.Count > 6)
                throw new ArgumentException("AI Grid is a 2–6 player game.", nameof(playersInSeatOrder));
            if (playersInSeatOrder.Select(p => p.Id).Distinct().Count() != playersInSeatOrder.Count)
                throw new ArgumentException("Player ids must be unique.", nameof(playersInSeatOrder));

            _players = playersInSeatOrder.ToList();
            Graph = graph ?? throw new ArgumentNullException(nameof(graph));
            Market = market;
            Resources = resources;
            _turnOrder = _players.Select(p => p.Id).ToList();
            Round = 1;
            Step = GameStep.Step1;
            Phase = GamePhase.DetermineTurnOrder;
        }

        public RegionGraph Graph { get; }

        /// <summary>The facility auction board. Nullable so partial states (model tests) stay buildable;
        /// the engine requires it to run Phase 2.</summary>
        public FacilityMarket? Market { get; }

        /// <summary>The resource price ladders + supply pool. Nullable like <see cref="Market"/>;
        /// the engine requires it to run Phase 3.</summary>
        public ResourceMarket? Resources { get; }
        public int Round { get; private set; }
        public GameStep Step { get; private set; }
        public GamePhase Phase { get; private set; }

        public IReadOnlyList<Player> Players => _players;

        /// <summary>
        /// The random setup order (the rules). Fixed all game; used for within-auction
        /// bidding rotation (the rules P9). The ctor receives players already in this order.
        /// </summary>
        public IReadOnlyList<string> SeatOrder => _players.Select(p => p.Id).ToList();

        /// <summary>Current round's turn order (Phase 1 output). Forward for Phases 2/5, reversed for 3/4.</summary>
        public IReadOnlyList<string> TurnOrder => _turnOrder;

        public Player GetPlayer(string id) =>
            _players.FirstOrDefault(p => p.Id == id)
            ?? throw new InvalidOperationException($"Unknown player '{id}'.");

        public void SetTurnOrder(IReadOnlyList<string> order)
        {
            if (order.Count != _players.Count
                || order.Distinct().Count() != order.Count
                || order.Any(id => _players.All(p => p.Id != id)))
                throw new ArgumentException("Turn order must be a permutation of all player ids.", nameof(order));
            _turnOrder = order.ToList();
        }

        /// <summary>Move to the next phase; wrapping past Bureaucracy starts the next round at Phase 1.</summary>
        public void AdvancePhase()
        {
            if (Phase == GamePhase.Bureaucracy)
            {
                Phase = GamePhase.DetermineTurnOrder;
                Round++;
            }
            else
            {
                Phase = Phase + 1;
            }
        }

        /// <summary>Steps only advance, never regress or repeat (the rules).</summary>
        public void AdvanceStep(GameStep to)
        {
            if (to <= Step)
                throw new InvalidOperationException($"Cannot advance step from {Step} to {to}; steps only move forward.");
            Step = to;
        }

        /// <summary>How many operators occupy a region — derived from player connections, never tracked separately.</summary>
        public int OccupancyOf(string regionId)
        {
            Graph.GetRegion(regionId);
            return _players.Count(p => p.IsConnectedTo(regionId));
        }
    }
}
