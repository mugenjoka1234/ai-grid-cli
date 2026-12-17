using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Phase 5 — Resupply &amp; Bureaucracy (the rules Phase 5). The Step 1→2 trigger is
    /// checked at construction — i.e., at the start of Phase 5, before any income (the rules).
    /// Sub-phase 1 (income) takes one ServeMove per player in forward turn order; sub-phases
    /// 2 (resupply) and 3 (market rotation) then run automatically. If the Step 3 card
    /// surfaces here (Scenario B), the card and lowest facility leave immediately and
    /// <see cref="Step3EntryPending"/> tells the engine to start Step 3 with the new round.
    /// </summary>
    internal sealed class BureaucracyPhase : IPhaseHandler
    {
        private readonly GameState _state;
        private readonly GameData _data;
        private readonly IRng _rng;
        private readonly List<string> _order; // forward turn order
        private int _actorPos;

        public BureaucracyPhase(GameState state, GameData data, IRng rng)
        {
            _state = state;
            _data = data;
            _rng = rng;
            _order = state.TurnOrder.ToList();

            // Step 1→2 trigger, checked at the start of Phase 5 (the rules). Skipped if the step
            // already moved past 1 (e.g., a Phase-2 Step 3 entry superseded it this round).
            if (_state.Step == GameStep.Step1)
            {
                var threshold = _data.ForPlayers(_state.Players.Count).Step2Trigger;
                if (_state.Players.Any(p => p.ConnectedRegionCount >= threshold))
                {
                    _state.AdvanceStep(GameStep.Step2);
                    if (_state.Market != null)
                    {
                        _state.Market.PurgeLowestActive(); // one-time market action (the rules step 5)
                        HandleStep3IfDrawn();
                    }
                }
            }
        }

        /// <summary>Scenario B fired: the engine must begin Step 3 when this phase ends (the rules).</summary>
        public bool Step3EntryPending { get; private set; }

        public bool IsComplete => _actorPos >= _order.Count;

        public InputRequest PendingInput =>
            new InputRequest(GamePhase.Bureaucracy, _order[_actorPos], InputKind.DeclareService);

        public void Apply(Move move)
        {
            if (!(move is ServeMove serve))
                throw new InvalidOperationException(
                    $"{move.GetType().Name} is not a legal input right now (waiting for {InputKind.DeclareService}).");
            ApplyServe(serve);
            _actorPos++;
            if (IsComplete)
                RunAutomaticSubPhases();
        }

        private void ApplyServe(ServeMove move)
        {
            var player = _state.GetPlayer(move.PlayerId);
            if (move.Activations.Select(a => a.Tier).Distinct().Count() != move.Activations.Count)
                throw new InvalidOperationException("Each facility can be activated at most once.");

            // Validate every activation before consuming anything — a rejected declaration
            // must leave all storage untouched (no partial activation, the rules sub-phase 1.2).
            var plans = new List<(Facility Facility, IReadOnlyDictionary<ResourceType, int> Mix)>();
            foreach (var activation in move.Activations)
            {
                var facility = player.Facilities.FirstOrDefault(f => f.Tier == activation.Tier)
                    ?? throw new InvalidOperationException(
                        $"{player.Id} owns no facility of tier {activation.Tier}.");
                plans.Add((facility, ResolveMix(facility, activation.Mix)));
            }

            foreach (var (facility, mix) in plans)
                foreach (var (resource, count) in facility.Activate(mix))
                    _state.Resources?.ReturnToPool(resource, count); // consumed → pool, not market

            var capacity = plans.Sum(p => p.Facility.RegionsServed);
            var served = Math.Min(capacity, player.ConnectedRegionCount);
            player.Credit(_data.IncomeFor(Math.Min(served, _data.MaxPayableRegions)));
        }

        private static IReadOnlyDictionary<ResourceType, int> ResolveMix(
            Facility facility, IReadOnlyDictionary<ResourceType, int>? declared)
        {
            if (declared != null)
            {
                foreach (var (resource, count) in declared)
                {
                    if (count < 0)
                        throw new InvalidOperationException("Mix counts cannot be negative.");
                    if (count == 0)
                        continue;
                    if (!facility.Fuel.Accepts(resource))
                        throw new InvalidOperationException(
                            $"Facility {facility.Tier} ({facility.Fuel}) cannot burn {resource}.");
                    if (facility.Stored(resource) < count)
                        throw new InvalidOperationException(
                            $"Facility {facility.Tier} has {facility.Stored(resource)} {resource}, needs {count}.");
                }
                if (declared.Values.Sum() != facility.Consumption)
                    throw new InvalidOperationException(
                        $"Facility {facility.Tier} requires exactly {facility.Consumption} tokens per activation.");
                return declared;
            }
            if (facility.Fuel == FuelKind.None)
                return new Dictionary<ResourceType, int>();
            if (facility.Fuel == FuelKind.ElectricityOrWater)
                throw new InvalidOperationException(
                    $"Facility {facility.Tier} burns a mix; declare the Electricity/Water split.");
            if (!facility.CanActivate)
                throw new InvalidOperationException(
                    $"Facility {facility.Tier} has {facility.TotalStored} of {facility.Consumption} tokens needed.");
            var fuel = facility.Fuel switch
            {
                FuelKind.Electricity => ResourceType.Electricity,
                FuelKind.Water => ResourceType.Water,
                FuelKind.Chips => ResourceType.Chips,
                _ => ResourceType.Bandwidth,
            };
            return new Dictionary<ResourceType, int> { [fuel] = facility.Consumption };
        }

        /// <summary>Sub-phase 2 (resupply) then sub-phase 3 (market rotation), the rules Phase 5.</summary>
        private void RunAutomaticSubPhases()
        {
            if (_state.Resources != null)
                foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
                    _state.Resources.Resupply(resource,
                        _data.ResupplyFor(_state.Players.Count, resource, _state.Step));

            if (_state.Market != null)
            {
                if (_state.Step == GameStep.Step3)
                    _state.Market.PurgeLowestActive(); // Step 3: lowest active leaves for good
                else
                    _state.Market.RotateHighestFutureToReserve(); // Steps 1–2 rotation
                HandleStep3IfDrawn();
            }
        }

        private void HandleStep3IfDrawn()
        {
            if (_state.Market!.Step3CardPending)
            {
                // Scenario B (the rules): card + lowest active leave now; the shuffled remainder
                // (including reserves) becomes the Step 3 pile; Step 3 starts next round.
                _state.Market.ShuffleDrawPile(_rng);
                _state.Market.RemoveStep3CardAndLowest();
                Step3EntryPending = true;
            }
        }
    }
}
