using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// The rules state machine (the design plan): owns which phase the game is in, whose
    /// input it's waiting for, and whether a submitted move is legal. Phase 1 (turn order,
    /// the rules) resolves automatically — it needs no player input — so externally the
    /// engine is never observed sitting in DetermineTurnOrder. Phases 2–5 gain their move
    /// handlers in tasks 1.5–1.8; until then Submit fails loudly for them.
    /// </summary>
    public sealed class GameEngine
    {
        private readonly GameData _data;
        private readonly IRng _rng; // round-1 re-randomization, deck setup, area picking
        private readonly List<Move> _moveLog = new();
        private IPhaseHandler? _handler;

        /// <summary>Wrap an existing state (mid-game, loaded, or test-built). Auto-resolves Phase 1 if due.</summary>
        public GameEngine(GameState state, GameData data, IRng rng)
        {
            State = state ?? throw new ArgumentNullException(nameof(state));
            _data = data ?? throw new ArgumentNullException(nameof(data));
            _rng = rng ?? throw new ArgumentNullException(nameof(rng));
            if (State.Phase == GamePhase.DetermineTurnOrder)
                ResolveTurnOrderPhase();
            EnterCurrentPhase();
        }

        public GameState State { get; }

        /// <summary>The game configuration this engine plays by (build costs, payment table, triggers).</summary>
        public GameData Data => _data;

        public IReadOnlyList<Move> MoveLog => _moveLog;

        /// <summary>Non-null once the end-game trigger has fired and the final evaluation ran (the rules).</summary>
        public GameResult? Result { get; private set; }

        public bool IsGameOver => Result != null;

        /// <summary>The live Phase-2 auction, if one is running (what bidders see); otherwise null.</summary>
        public AuctionView? Auction => (_handler as AuctionPhase)?.CurrentAuction;

        /// <summary>
        /// The current phase's player sequence: turn order forward for Phases 2/5, reversed
        /// for Phases 3/4 (the rules Phase 1 outputs, E15).
        /// </summary>
        public IReadOnlyList<string> ActingOrder =>
            State.Phase == GamePhase.BuyResources || State.Phase == GamePhase.NetworkExpansion
                ? State.TurnOrder.Reverse().ToList()
                : State.TurnOrder;

        /// <summary>Whose move the engine is waiting for. Never null; kind is GameOver once finished.</summary>
        public InputRequest PendingInput =>
            IsGameOver
                ? new InputRequest(State.Phase, "", InputKind.GameOver)
                : _handler?.PendingInput
                  ?? new InputRequest(State.Phase, ActingOrder[0], DefaultKindFor(State.Phase));

        private static InputKind DefaultKindFor(GamePhase phase) => phase switch
        {
            GamePhase.Auction => InputKind.NominateOrPass,
            GamePhase.BuyResources => InputKind.BuyOrDone,
            GamePhase.NetworkExpansion => InputKind.ConnectOrDone,
            GamePhase.Bureaucracy => InputKind.DeclareService,
            _ => InputKind.Unspecified,
        };

        /// <summary>
        /// Game setup per the rules (the engine-owned parts that exist so far: players
        /// with data-driven cash/caps, the area-subsetted board, randomized seat order the rules)
        /// followed by round 1's automatic Phase 1. Facility deck and resource market setup
        /// join in tasks 1.5/1.6.
        /// </summary>
        public static GameEngine StartNew(GameData data, IReadOnlyList<string> playerIds, IRng rng,
            IReadOnlyList<int>? areas = null)
        {
            if (data is null) throw new ArgumentNullException(nameof(data));
            if (playerIds is null) throw new ArgumentNullException(nameof(playerIds));
            if (rng is null) throw new ArgumentNullException(nameof(rng));

            var config = data.ForPlayers(playerIds.Count);
            var board = BuildBoard(data.BuildRegionGraph(), config.AreasUsed, areas, rng);

            var seatOrder = playerIds.ToList();
            rng.Shuffle(seatOrder);
            var players = seatOrder
                .Select(id => new Player(id, data.StartingCash, config.MaxFacilitiesPerPlayer))
                .ToList();
            var market = MarketSetup.Build(data, playerIds.Count, rng);
            var resources = MarketSetup.BuildResourceMarket(data);

            return new GameEngine(new GameState(players, board, market, resources), data, rng);
        }

        public void Submit(Move move)
        {
            if (move is null) throw new ArgumentNullException(nameof(move));
            if (IsGameOver)
                throw new InvalidOperationException("The game is over — no further moves are accepted.");
            State.GetPlayer(move.PlayerId); // throws for unknown players
            var awaited = PendingInput;
            if (move.PlayerId != awaited.PlayerId)
                throw new InvalidOperationException(
                    $"Not {move.PlayerId}'s turn — waiting for {awaited.PlayerId} ({awaited.Phase}).");

            if (_handler is null)
                throw MissingHandlerError();
            _handler.Apply(move);
            _moveLog.Add(move);
            if (_handler.IsComplete)
                FinishPhase();
        }

        private Exception MissingHandlerError() => State.Phase switch
        {
            GamePhase.Auction => new InvalidOperationException(
                "This game state has no facility market; Phase 2 cannot run."),
            GamePhase.BuyResources => new InvalidOperationException(
                "This game state has no resource market; Phase 3 cannot run."),
            _ => new NotSupportedException($"No handler exists for {State.Phase}."),
        };

        /// <summary>Apply phase-end effects, advance, and enter the next phase.</summary>
        private void FinishPhase()
        {
            switch (State.Phase)
            {
                case GamePhase.Auction:
                    // the rules step 4 (D1): unconditional purge of the lowest unsold active facility.
                    State.Market!.PurgeLowestActive();
                    if (State.Market.Step3CardPending)
                    {
                        // the rules Scenario A: after the purge, the card and the lowest facility
                        // leave together; Step 3 formally starts at Phase 3 this round.
                        State.Market.ShuffleDrawPile(_rng);
                        State.Market.RemoveStep3CardAndLowest();
                        BeginStep3();
                    }
                    // Amendment : the round-1 turn-order
                    // re-determination is DROPPED — the setup order holds for all of
                    // round 1; order is recomputed only at round 2's Phase 1. (Round-4
                    // human finding: a mid-round reorder read as a bug.)
                    break;
                case GamePhase.NetworkExpansion:
                    // End-game check: only after the WHOLE phase resolves (the rules, E10). When it
                    // fires, the final evaluation replaces Phase 5 income and nothing else runs.
                    var endTrigger = _data.ForPlayers(State.Players.Count).EndTrigger;
                    if (State.Players.Any(p => p.ConnectedRegionCount >= endTrigger))
                    {
                        Result = FinalScoring.Evaluate(State.Players);
                        _handler = null;
                        return; // game over — the state freezes here
                    }
                    break;
                case GamePhase.Bureaucracy when _handler is BureaucracyPhase b && b.Step3EntryPending:
                    // the rules Scenario B: Step 3 formally starts with the new round.
                    BeginStep3();
                    break;
            }
            _handler = null;
            State.AdvancePhase();
            if (State.Phase == GamePhase.DetermineTurnOrder)
                ResolveTurnOrderPhase(); // new round: Phase 1 is automatic
            EnterCurrentPhase();
        }

        /// <summary>
        /// Enter Step 3 (the rules): if Step 2 never fired, execute its changes first in full — the
        /// game never skips Step 2's occupancy change and one-time market action (note,
        /// "execute all Step 2 changes first, then Step 3").
        /// </summary>
        private void BeginStep3()
        {
            if (State.Step == GameStep.Step1)
            {
                State.AdvanceStep(GameStep.Step2);
                State.Market?.PurgeLowestActive();
            }
            State.AdvanceStep(GameStep.Step3);
            State.Market?.EnterStep3Market(_data.Step3MarketSize);
        }

        /// <summary>Create the current phase's handler, if the phase has one and the state supports it.</summary>
        private void EnterCurrentPhase()
        {
            _handler = State.Phase switch
            {
                GamePhase.Auction when State.Market != null => new AuctionPhase(State, _rng),
                GamePhase.BuyResources when State.Resources != null => new BuyResourcesPhase(State),
                GamePhase.NetworkExpansion => new NetworkExpansionPhase(State, _data),
                GamePhase.Bureaucracy => new BureaucracyPhase(State, _data, _rng),
                _ => (IPhaseHandler?)null,
            };
        }

        /// <summary>
        /// Phase 1 — Determine Turn Order (the rules): connected regions desc, then highest
        /// facility tier desc, then previous track order (E8 closure — only facility-less players
        /// can tie that far, since each tier exists exactly once). In round 1 everyone is tied at
        /// nothing, so this reproduces the setup seat order.
        /// </summary>
        private void ResolveTurnOrderPhase()
        {
            var ordered = State.TurnOrder
                .Select((id, previousIndex) => (Player: State.GetPlayer(id), PreviousIndex: previousIndex))
                .OrderByDescending(x => x.Player.ConnectedRegionCount)
                .ThenByDescending(x => x.Player.HighestFacilityTier)
                .ThenBy(x => x.PreviousIndex)
                .Select(x => x.Player.Id)
                .ToList();
            State.SetTurnOrder(ordered);
            State.AdvancePhase();
        }

        private static RegionGraph BuildBoard(RegionGraph full, int areasUsed, IReadOnlyList<int>? areas, IRng rng)
        {
            if (areas != null)
            {
                var chosen = areas.Distinct().ToList();
                if (chosen.Count != areasUsed)
                    throw new ArgumentException(
                        $"This player count plays on {areasUsed} areas; got {chosen.Count}.", nameof(areas));
                var board = full.SubgraphByAreas(chosen);
                if (!board.IsConnected())
                    throw new ArgumentException(
                        $"Areas [{string.Join(", ", chosen)}] do not form a connected board (the rules).",
                        nameof(areas));
                return board;
            }

            var allAreas = full.Regions.Select(r => r.Area).Distinct().OrderBy(a => a).ToList();
            var candidates = Combinations(allAreas, areasUsed).ToList();
            rng.Shuffle(candidates);
            foreach (var combo in candidates)
            {
                var board = full.SubgraphByAreas(combo);
                if (board.IsConnected())
                    return board;
            }
            throw new InvalidOperationException(
                $"No connected combination of {areasUsed} areas exists in this graph — bad map data.");
        }

        private static IEnumerable<List<int>> Combinations(IReadOnlyList<int> items, int choose)
        {
            if (choose == 0)
            {
                yield return new List<int>();
                yield break;
            }
            for (var i = 0; i <= items.Count - choose; i++)
            {
                foreach (var rest in Combinations(items.Skip(i + 1).ToList(), choose - 1))
                {
                    rest.Insert(0, items[i]);
                    yield return rest;
                }
            }
        }
    }
}
