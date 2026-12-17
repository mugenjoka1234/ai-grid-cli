using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Income-maximization with a small predictive horizon (1–2 rounds). The whole game reduces
    /// to income = IncomeFor(min(serving capacity, connected regions)): every credit spent must
    /// push the binding side of that min within the horizon, so the bot alternates naturally
    /// between revenue engine (facilities + fuel) and expansion (connections). It also races the
    /// end trigger — but only when the final-scoring chain says pulling it wins.
    /// </summary>
    public sealed class PlannerBot : IBot
    {
        private const int Horizon = 2;            // rounds of projected income a credit must repay
        private const int ConnectsPerRound = 2;   // predicted expansion pace when valuing capacity
        private const int SoldOutFuelCost = 8;    // pessimistic fuel price for an empty ladder
        private const int StockpilePrice = 4;     // stockpile a 2nd activation at or below this
    private const int StallCash = 70;         // idle money above this loses to ANY decent card
    private const int CatchUpGap = 5;         // leader this far ahead → payback gates come off
    private const int DenialCap = 8;          // tax the leader's walkovers up to tier + this

        public string Kind => "planner";

        public Move ChooseMove(GameEngine engine)
        {
            var pending = engine.PendingInput;
            var player = engine.State.GetPlayer(pending.PlayerId);
            return pending.Kind switch
            {
                InputKind.NominateOrPass => Nomination(engine, player),
                InputKind.BidOrPass => Bid(engine, player),
                InputKind.ScrapFacility => ScrapChoice(player),
                InputKind.BuyOrDone => Buy(engine, player),
                InputKind.ConnectOrDone => Connect(engine, player),
                InputKind.DeclareService => Service(player),
                _ => throw new InvalidOperationException($"PlannerBot has no move for {pending.Kind}."),
            };
        }

        // --- The value model ---

        private static int Income(GameData data, int servable, int connected) =>
            data.IncomeFor(Math.Min(Math.Min(servable, connected), data.MaxPayableRegions));

        private static int CapacityPotential(Player player) =>
            player.Facilities.Sum(f => f.RegionsServed);

        /// <summary>
        /// Lifetime value of owning `facility` (replacing `scrapped` when at the cap): income
        /// delta accrued round by round over the game's estimated remaining length against a
        /// network growing at the predicted pace, minus the recurring fuel bill at the
        /// contention-marked price. Fuel-free capacity keeps its whole income stream — the
        /// long-term benefit the fixed horizon used to hide (owner, round-3 human play).
        /// </summary>
        private static int FacilityHorizonValue(GameEngine engine, Player player, Facility facility,
            Facility? scrapped)
        {
            var data = engine.Data;
            var capacityNow = CapacityPotential(player);
            var capacityThen = capacityNow + facility.RegionsServed - (scrapped?.RegionsServed ?? 0);
            var rounds = RemainingRounds(engine);
            var fuelDelta = ContendedFuelBill(engine, player, facility)
                            - (scrapped != null ? ContendedFuelBill(engine, player, scrapped) : 0);
            // GAUNTLET-3's game-loser + GAUNTLET-7's pre-trigger war: near the end a
            // plant is worth only its REMAINING activations at the network the player
            // can still afford — one phase out (someone can trigger now) or two.
            var phasesLeft = TriggerImminent(engine) ? 1 : TriggerClose(engine) ? 2 : 0;
            if (phasesLeft > 0)
            {
                var reachable = player.ConnectedRegionCount
                    + AffordableConnects(engine, player, player.Cash - facility.Tier);
                return phasesLeft * (Income(data, capacityThen, reachable)
                                     - Income(data, capacityNow, reachable) - fuelDelta);
            }
            var value = 0;
            for (var k = 1; k <= rounds; k++)
            {
                var network = player.ConnectedRegionCount + ConnectsPerRound * k;
                value += Income(data, capacityThen, network) - Income(data, capacityNow, network)
                         - fuelDelta;
            }
            return value;
        }

        /// <summary>Owner directives (2026-07-11/12): high capacity with no demand is bad
        /// economics, and the threshold is STEP-AWARE. Step 1 is the land grab — cities are
        /// exclusive until Step 2, so even small idle capacity means the cash belongs in
        /// connections, not plants. Steps 2/3 reopen the board (2nd/3rd operator slots):
        /// the gate relaxes to the horizon's growth and capacity investment resumes. Late
        /// game (trigger close) is always exempt — a decisive facility can still convert.</summary>
        private static bool CapacityIsAheadOfDemand(GameEngine engine, Player player)
        {
            var idle = CapacityPotential(player) - player.ConnectedRegionCount;
            var lateGame = RemainingRounds(engine) <= Horizon;
            var idleCap = engine.State.Step == GameStep.Step1
                ? ConnectsPerRound                 // Step 1: claim cities while they're exclusive
                : ConnectsPerRound * Horizon;      // Steps 2/3: slots reopened, growth resumes
            return idle >= idleCap && !lateGame;
        }

        /// <summary>Estimated rounds left in the game: the connection leader's distance to the
        /// end trigger at the predicted expansion pace, clamped so valuations stay bounded.</summary>
        private static int RemainingRounds(GameEngine engine)
        {
            var trigger = engine.Data.ForPlayers(engine.State.Players.Count).EndTrigger;
            var leader = engine.State.Players.Max(p => p.ConnectedRegionCount);
            var remaining = (trigger - leader + ConnectsPerRound - 1) / ConnectsPerRound;
            return Math.Clamp(remaining, Horizon, 3 * Horizon);
        }

        /// <summary>How far the board leader is ahead of this player in connected cities.</summary>
        private static int LeaderGap(GameEngine engine, Player player) =>
            engine.State.Players.Max(p => p.ConnectedRegionCount) - player.ConnectedRegionCount;

        /// <summary>Per-activation fuel bill at the price outlook, not today's sticker: rival
        /// fleets burning the same resource beyond the market's resupply rate will climb the
        /// ladder, so their excess demand marks the price up proportionally.</summary>
        private static int ContendedFuelBill(GameEngine engine, Player player, Facility facility)
        {
            if (facility.Consumption == 0)
                return 0;
            var state = engine.State;
            return facility.Consumption * MoveCandidates.AcceptedResources(facility.Fuel)
                .Select(r =>
                {
                    var price = state.Resources?.NextPrice(r) ?? SoldOutFuelCost;
                    var rivalDemand = state.Players
                        .Where(p => p.Id != player.Id)
                        .SelectMany(p => p.Facilities)
                        .Where(f => f.Fuel.Accepts(r))
                        .Sum(f => f.Consumption);
                    var resupply = Math.Max(1, engine.Data.ResupplyFor(state.Players.Count, r, state.Step));
                    // Cap the markup at 2x: uncapped, 6p rival fleets tripled every fuel
                    // bill and the planner refused every fueled card, stalling with 90+
                    // cash (agent-game finding).
                    var marked = price * (resupply + Math.Max(0, rivalDemand - resupply)) / resupply;
                    return Math.Min(marked, price * 2);
                })
                .DefaultIfEmpty(0)
                .Min();
        }

        private static int FuelBillPerActivation(GameState state, Facility facility) =>
            facility.Consumption * (MoveCandidates.AcceptedResources(facility.Fuel)
                .Select(r => state.Resources?.NextPrice(r) ?? SoldOutFuelCost)
                .DefaultIfEmpty(0)
                .Min());

        /// <summary>Cash to hold back for next round's fuel (missing tokens for one activation each).</summary>
        private static int FuelReserve(GameState state, Player player) =>
            player.Facilities
                .Where(f => f.TotalStored < f.Consumption)
                .Sum(f => (f.Consumption - f.TotalStored)
                          * (MoveCandidates.AcceptedResources(f.Fuel)
                              .Select(r => state.Resources?.NextPrice(r) ?? SoldOutFuelCost)
                              .DefaultIfEmpty(0)
                              .Min()));

        private static Facility? WorstFacility(Player player) =>
            player.Facilities.OrderBy(f => f.RegionsServed).ThenBy(f => f.Tier).FirstOrDefault();

        // --- Phase 2 ---

        private Move Nomination(GameEngine engine, Player player)
        {
            var state = engine.State;
            var affordable = MoveCandidates.Nominations(state, player);
            if (affordable.Count == 0)
                return state.Round == 1
                    ? throw new InvalidOperationException($"{player.Id} cannot afford any facility in round 1.")
                    : new PassMove(player.Id);
            // The idle-capacity gate yields only to catch-up (a far-ahead leader makes
            // capacity urgent again) — a cash-rich but capacity-gated bot spends on
            // CITIES via Connect, not on more idle plants.
            if (state.Round > 1 && CapacityIsAheadOfDemand(engine, player)
                && LeaderGap(engine, player) < CatchUpGap)
                return new PassMove(player.Id);

            var scrapped = player.Facilities.Count >= player.MaxFacilities ? WorstFacility(player) : null;
            // GAUNTLET-3 root cause: all five bots bought big plants at min in round 2,
            // spent to 0-13 cash simultaneously, and conceded rounds 3-4 tempo. In the
            // broke window a nomination must leave fuel + one connect affordable.
            if (state.Round is >= 2 and <= 4)
            {
                var connect = MoveCandidates.Connections(state, engine.Data, player)
                    .Select(c => c.Cost)
                    .DefaultIfEmpty(0)
                    .Min();
                affordable = affordable
                    .Where(n => state.Market!.MinimumBidFor(n.Tier)
                                <= player.Cash
                                   - FuelBillPerActivation(state, engine.Data.CreateFacility(n.Tier))
                                   - connect)
                    .ToList();
                if (affordable.Count == 0)
                    return new PassMove(player.Id);
            }
            // GAUNTLET-2 (planner-6): catch-up pressure bought a ∅6 giant on 4 cities
            // with no expansion cash left — dead capacity. A gated bot's extra capacity
            // must still be mannable with the money that survives the purchase.
            if (state.Round > 1 && CapacityIsAheadOfDemand(engine, player))
            {
                affordable = affordable
                    .Where(n => CanMan(engine, player, engine.Data.CreateFacility(n.Tier),
                        state.Market!.MinimumBidFor(n.Tier)))
                    .ToList();
                if (affordable.Count == 0)
                    return new PassMove(player.Id);
            }
            var ranked = affordable
                .Select(n => (Move: n,
                    Gain: FacilityHorizonValue(engine, player, engine.Data.CreateFacility(n.Tier), scrapped)
                          - state.Market!.MinimumBidFor(n.Tier)))
                .OrderByDescending(x => x.Gain)
                .ToList();

            if (state.Round == 1)
                return ranked[0].Move; // must buy something; take the best of what's affordable
            // Stall-breaker (agent-game finding: 90+ cash idle at game end) and catch-up
            // (leader far ahead): idle money loses to any decent card — buy the best one.
            var pressured = (player.Cash >= StallCash || LeaderGap(engine, player) >= CatchUpGap)
                && !TriggerImminent(engine); // sprint cash outranks any card now
            return ranked[0].Gain > 0 || pressured ? ranked[0].Move : new PassMove(player.Id);
        }

        private Move Bid(GameEngine engine, Player player)
        {
            var auction = engine.Auction!;
            var lot = engine.Data.CreateFacility(auction.LotTier);
            var scrapped = player.Facilities.Count >= player.MaxFacilities ? WorstFacility(player) : null;
            var value = FacilityHorizonValue(engine, player, lot, scrapped);
            // Round 1 everyone must end up with a facility — be willing to pay real money.
            var mustBuy = engine.State.Round == 1 && player.Facilities.Count == 0;
            // GAUNTLET finding: gated bots watched fuel-free engines go at min bid. A
            // positive-value ∅ card is immune to the resource war — always worth a fight.
            var fuelFreeGem = lot.Fuel == FuelKind.None && value > 0
                && CanMan(engine, player, lot, auction.HighBid + 1);
            if (!mustBuy && !fuelFreeGem && CapacityIsAheadOfDemand(engine, player))
                return TryDenialBid(engine, player, auction, auction.HighBid + 1);

            // Budgeted ceiling (human hard-mode finding: 30s opening bids starved fuel +
            // expansion): a winning bid must still leave money to fuel the plant, fuel the
            // existing fleet, and make the horizon's connections.
            var ceiling = player.Cash
                          - FuelBillPerActivation(engine.State, lot)
                          - (mustBuy ? 0 : FuelReserve(engine.State, player))
                          - ExpansionReserve(engine, player, lot);
            // GAUNTLET's round-1 bait: nominate junk, watch bots chase it 10 over min.
            // The must-buy chase is relative to the best alternative still on the table —
            // losing this lot only costs the DIFFERENCE (buy one of those instead).
            var bestAltNet = engine.State.Market!.Active
                .Where(f => f.Tier != auction.LotTier
                            && engine.State.Market.MinimumBidFor(f.Tier) <= player.Cash)
                .Select(f => FacilityHorizonValue(engine, player, engine.Data.CreateFacility(f.Tier), scrapped)
                             - engine.State.Market.MinimumBidFor(f.Tier))
                .DefaultIfEmpty(int.MinValue)
                .Max();
            var chase = mustBuy
                ? Math.Max(bestAltNet > int.MinValue ? 4 : 12,
                    bestAltNet > int.MinValue ? value - bestAltNet : value)
                : value;
            var cap = Math.Min(ceiling,
                engine.State.Market.MinimumBidFor(auction.LotTier) + chase);

            // GAUNTLET-7: the pre-trigger capacity war (68-81 paid for 34-44-min cards).
            // With the end within two expansion phases a card returns only its remaining
            // activations — never bid past that, whatever the ceiling allows.
            if (TriggerClose(engine))
                cap = Math.Min(cap, value);

            // GAUNTLET-4: planner-2 nominated the deck's best ∅ and folded to a +1 raise
            // — the fuel reserve clipped its ceiling below the raise. Choosing to nominate
            // a fuel-free gem commits to defending it up to real value.
            var selfGem = auction.Nominator == player.Id && lot.Fuel == FuelKind.None
                && lot.RegionsServed >= 2 && value > 0;
            if (selfGem)
                cap = Math.Max(cap, Math.Min(player.Cash,
                    engine.State.Market.MinimumBidFor(auction.LotTier) + Math.Min(value, DenialCap)));

            var nextPrice = auction.HighBid + 1;
            // Owner round-4 finding: the leading bot passed the final auction — and the
            // win with it. Near the end, a card that converts to final SERVED and flips
            // the scoring forecast is worth whatever it costs while the win stays funded.
            if (TriggerClose(engine)
                && !WouldWinFinalScoring(engine, player, 0, 0)
                && WouldWinFinalScoring(engine, player,
                    lot.RegionsServed - (scrapped?.RegionsServed ?? 0),
                    nextPrice + FuelBillPerActivation(engine.State, lot)))
                return new BidMove(player.Id, nextPrice);

            // Future-market opportgraphical cost (same finding): if a queued card nets clearly more
            // than winning this lot at the next price, wait for it.
            if (!mustBuy && !selfGem && BestFutureNet(engine, player, scrapped) >= value - nextPrice + FutureWaitMargin)
                return TryDenialBid(engine, player, auction, nextPrice);

            if (nextPrice <= cap)
                return new BidMove(player.Id, nextPrice);
            return TryDenialBid(engine, player, auction, nextPrice);
        }

        /// <summary>Spoiler tax (simulation finding: min-bid engines win games): when the
        /// board LEADER is walking away with a card the planner doesn't want, bid them up
        /// — bounded by tier + DenialCap and a quarter of the bankroll, so accidentally
        /// winning the tax is survivable. Never in round 1 (the forced buys stay calm).</summary>
        private static Move TryDenialBid(GameEngine engine, Player player, AuctionView auction,
            int nextPrice)
        {
            var state = engine.State;
            if (state.Round == 1)
                return new PassBidMove(player.Id);
            var leader = state.Players.OrderByDescending(p => p.ConnectedRegionCount).First();
            var isLeaderWalkover = auction.HighBidder == leader.Id && leader.Id != player.Id
                && leader.ConnectedRegionCount > player.ConnectedRegionCount;
            // Endgame race + fuel-free monopoly (GAUNTLET): a rival near the trigger, or
            // ANY rival walking away with a multi-city fuel-free plant, gets taxed too.
            var lot = engine.Data.CreateFacility(auction.LotTier);
            var freePlantWalkover = lot.Fuel == FuelKind.None && lot.RegionsServed >= 2
                && auction.HighBidder != player.Id;
            var threatWalkover = auction.HighBidder != player.Id
                && state.Players.Any(p => p.Id == auction.HighBidder
                    && CanTriggerSoon(engine, p));
            // GAUNTLET-5's last half-point: fueled 5+-serve cards still walked at min
            // past cash/4 — premium capacity is taxable whatever it burns. GAUNTLET-6:
            // in the broke window even 3-serve cards are too cheap to walk.
            var premiumWalkover = lot.RegionsServed >= 5 && auction.HighBidder != player.Id;
            var midWalkover = lot.RegionsServed >= 3 && auction.HighBidder != player.Id
                && state.Round <= 4;
            // GAUNTLET-2: cash/4 is right late, but rounds 2-4 are the broke window
            // where ∅ walkovers happen — the tax must be affordable exactly then.
            var guard = state.Round <= 4 || threatWalkover ? player.Cash / 2 : player.Cash / 4;
            // GAUNTLET-4/5: mid-game tables never hold 2x a gem's price. A multi-city ∅
            // in the broke window, or any 5+-serve card, stretches to all but one connect
            // and the plant's own fuel bill (an accidental win must still activate) —
            // never when the final-scoring sprint needs the cash instead.
            if (((freePlantWalkover && state.Round <= 4) || premiumWalkover || midWalkover)
                && !TriggerImminent(engine))
            {
                var connect = MoveCandidates.Connections(state, engine.Data, player)
                    .Select(c => c.Cost)
                    .DefaultIfEmpty(0)
                    .Min();
                guard = Math.Max(guard,
                    player.Cash - connect - FuelBillPerActivation(state, lot));
            }
            if ((isLeaderWalkover || freePlantWalkover || threatWalkover || premiumWalkover
                 || midWalkover)
                && nextPrice <= auction.LotTier + DenialCap
                && nextPrice <= guard)
                return new BidMove(player.Id, nextPrice);
            return new PassBidMove(player.Id);
        }

        private const int FutureWaitMargin = 5; // a queued card must beat the lot by this to wait

        /// <summary>Cash held back for expansion: roughly two horizon connections at base build
        /// cost plus a typical short path.</summary>
        private static int ExpansionBudget(GameEngine engine) =>
            Horizon * (engine.Data.BuildCostByOccupant[0] + 5);

        /// <summary>What a winning bid must leave untouched for expansion. GAUNTLET-2's
        /// soft spot: a flat reserve made rich bots drop 5-city plants at min+1. When
        /// the plant on the block IS the expansion play (5+ cities while demand isn't
        /// covered) nothing is reserved; otherwise reserve the player's actual cheapest
        /// horizon connects, never more than the flat estimate.</summary>
        private static int ExpansionReserve(GameEngine engine, Player player, Facility lot)
        {
            if (engine.State.Round == 1)
                return ExpansionBudget(engine); // opening sales stay in realistic territory
            // A fuel-free multi-city card IS the long-game play (GAUNTLET-3: the ∅2
            // walked at min because the reserve priced every eligible buyer out).
            if (lot.Fuel == FuelKind.None && lot.RegionsServed >= 2)
                return 0;
            if (lot.RegionsServed >= 5 && !CapacityIsAheadOfDemand(engine, player))
                return 0;
            var cheapest = MoveCandidates.Connections(engine.State, engine.Data, player)
                .OrderBy(c => c.Cost)
                .Take(Horizon)
                .ToList();
            if (cheapest.Count == 0)
                return 0; // fully boxed in — nothing to save for
            return Math.Min(cheapest.Sum(c => c.Cost), ExpansionBudget(engine));
        }

        /// <summary>GAUNTLET-2 (planner-6 finding): a fuel-free giant is dead capacity if
        /// the bot can never afford the cities to man it. Extra serves beyond today's
        /// network must be coverable by the cheapest available connects with the cash
        /// left after the purchase.</summary>
        private static bool CanMan(GameEngine engine, Player player, Facility lot, int spend)
        {
            var extra = lot.RegionsServed - player.ConnectedRegionCount;
            if (extra <= 0)
                return true;
            var cheapest = MoveCandidates.Connections(engine.State, engine.Data, player)
                .OrderBy(c => c.Cost)
                .Take(extra)
                .ToList();
            return cheapest.Count == extra && cheapest.Sum(c => c.Cost) <= player.Cash - spend;
        }

        /// <summary>Best net gain among visible future-market cards (horizon value minus the
        /// tier they'll open at). What bidding on the current lot forgoes.</summary>
        private static int BestFutureNet(GameEngine engine, Player player, Facility? scrapped) =>
            engine.State.Market!.Future
                .Select(f => FacilityHorizonValue(engine, player, f, scrapped) - f.Tier)
                .DefaultIfEmpty(int.MinValue)
                .Max();

        /// <summary>Scrap the lowest-capacity facility, moving its stored tokens to any survivor
        /// with room (E5) instead of burning them via the shared <see cref="ScrapRedistribution"/>
        /// helper (a later phase task 5 — same algorithm `AuctionScreenLogic.AutoMaxTransfers` and
        /// `ViewModelBuilder.Scrap` use). Public for direct unit testing.</summary>
        public static ScrapMove ScrapChoice(Player player)
        {
            var doomed = WorstFacility(player)!;
            return new ScrapMove(player.Id, doomed.Tier, ScrapRedistribution.AutoMax(player, doomed.Tier));
        }

        // --- Phase 3 ---

        private static Move Buy(GameEngine engine, Player player)
        {
            var state = engine.State;
            var candidates = MoveCandidates.Buys(state, player);
            // 1) Revenue first: every facility fueled for one activation, cheapest token first.
            var needed = candidates
                .Where(b => Owned(player, b.ToFacilityTier).TotalStored < Owned(player, b.ToFacilityTier).Consumption)
                .OrderBy(b => state.Resources!.CostOf(b.Resource, 1))
                .FirstOrDefault();
            if (needed != null)
                return needed;
            // 2) Predictive stockpile: a second activation's worth while the ladder is cheap —
            //    but never at the expense of expansion money while the network is the binding
            //    constraint (round-3 human finding: fuel hoarding starved city growth).
            var networkBound = CapacityPotential(player) > player.ConnectedRegionCount;
            var bargain = candidates
                .Where(b => state.Resources!.CostOf(b.Resource, 1) <= StockpilePrice
                            && Owned(player, b.ToFacilityTier).TotalStored
                               < 2 * Owned(player, b.ToFacilityTier).Consumption
                            && (!networkBound
                                || player.Cash - state.Resources.CostOf(b.Resource, 1) >= ExpansionBudget(engine)))
                .OrderBy(b => state.Resources!.CostOf(b.Resource, 1))
                .FirstOrDefault();
            return bargain ?? (Move)new EndTurnMove(player.Id);
        }

        private static Facility Owned(Player player, int tier) =>
            player.Facilities.First(f => f.Tier == tier);

        // --- Phase 4 ---

        private static Move Connect(GameEngine engine, Player player)
        {
            var state = engine.State;
            var data = engine.Data;
            var options = MoveCandidates.Connections(state, data, player)
                .OrderBy(c => c.Cost)
                .ToList();
            if (options.Count == 0)
                return new EndTurnMove(player.Id);
            // First settlement ever: weigh cluster room, not just price (PACIFIC finding:
            // identical cheapest-first choices herded every planner into one cluster).
            if (player.ConnectedRegionCount == 0)
                return options
                    .OrderByDescending(c => OpeningScore(state, c.Move.RegionId, c.Cost))
                    .First().Move;
            // Round-1 first connection is compulsory (owner amendment): take the cheapest.
            if (MoveCandidates.MustConnect(state, data, player))
                return options[0].Move;

            // End-trigger sprint: if we can reach the trigger with what we can afford right now
            // AND final scoring (served → cash → connected → tier) crowns us, end the game.
            var endTrigger = data.ForPlayers(state.Players.Count).EndTrigger;
            if ((CanReachTrigger(player, options, endTrigger) || RivalCanTrigger(engine, player))
                && WouldWinFinalScoring(engine, player, 0, 0))
            {
                // GAUNTLET-6 (overshoot blindness): scoring counts served UNCAPPED — past
                // the trigger, keep connecting only while the fuel-ready fleet can serve
                // the extra city; then stop and bank the cash for tiebreak #2.
                var sprintReady = player.Facilities.Where(f => f.CanActivate).Sum(f => f.RegionsServed);
                if (player.ConnectedRegionCount < endTrigger
                    || player.ConnectedRegionCount < sprintReady)
                {
                    var next = options.FirstOrDefault(c => c.Cost <= player.Cash);
                    if (next.Move != null)
                        return next.Move;
                }
                return new EndTurnMove(player.Id);
            }

            // Rival trigger-threat (owner directive 2026-07-11): when a competitor can afford
            // to reach the trigger, there may be no next round — income payback and the fuel
            // reserve stop mattering. Convert cash into final-scoring position: connect while
            // it raises servable (connected < fuel-ready capacity), cash-only constraint.
            var fuelReady = player.Facilities.Where(f => f.CanActivate).Sum(f => f.RegionsServed);
            if (RivalCanTrigger(engine, player) && player.ConnectedRegionCount < fuelReady)
            {
                var defensive = options.FirstOrDefault(c => c.Cost <= player.Cash);
                if (defensive.Move != null)
                    return defensive.Move;
            }

            // Catch-up (agent-game finding: runaway leaders went unanswered until the
            // trigger): a leader CatchUpGap ahead means payback gates come off — claim
            // board with raw cash while it lasts.
            if (LeaderGap(engine, player) >= CatchUpGap)
            {
                var claim = options.FirstOrDefault(c => c.Cost <= player.Cash);
                if (claim.Move != null)
                    return claim.Move;
            }

            // Otherwise: connect while the network is the binding constraint and the region
            // repays its cost within the horizon; bank toward capacity when it isn't.
            var reserve = FuelReserve(state, player);
            var fueledCapacity = CapacityPotential(player);
            var gain = Horizon * (Income(data, fueledCapacity, player.ConnectedRegionCount + 1)
                                  - Income(data, fueledCapacity, player.ConnectedRegionCount));
            var affordable = options.FirstOrDefault(c => c.Cost <= player.Cash - reserve);
            if (affordable.Move != null && gain > affordable.Cost / Horizon)
                return affordable.Move;
            return new EndTurnMove(player.Id);
        }

        /// <summary>Opening desirability: open neighbors are future expansion; occupants in
    /// the area are the herd. Cheap is good but room is better.</summary>
    private static int OpeningScore(GameState state, string regionId, int cost)
    {
        var area = state.Graph.GetRegion(regionId).Area;
        var openNeighbors = state.Graph.Neighbors(regionId)
            .Count(n => state.Players.All(p => !p.IsConnectedTo(n.RegionId)));
        var areaOccupants = state.Graph.Regions
            .Where(r => r.Area == area)
            .Count(r => state.Players.Any(p => p.IsConnectedTo(r.Id)));
        return openNeighbors * 4 - areaOccupants * 6 - cost;
    }

    private static bool CanReachTrigger(Player player,
            IReadOnlyList<(ConnectMove Move, int Cost)> optionsByCost, int endTrigger)
        {
            var missing = endTrigger - player.ConnectedRegionCount;
            if (missing <= 0) return true;
            if (missing > optionsByCost.Count) return false;
            return optionsByCost.Take(missing).Sum(c => c.Cost) <= player.Cash;
        }

        /// <summary>Final-scoring forecast with EVERYONE sprinting: my standing after
        /// buying extraCapacity for spend and connecting my cheapest affordable cities,
        /// against each rival running their own cheapest sprint. Owner round-4 finding:
        /// the old gate scored CURRENT standings, so a bot that was behind never
        /// sprinted (or bought the converting card) even when doing so flipped the win.</summary>
        private static bool WouldWinFinalScoring(GameEngine engine, Player player,
            int extraCapacity, int spend)
        {
            var (served, cash, connected) = SprintForecast(engine, player, extraCapacity, -spend);
            if (cash < 0)
                return false;
            var trigger = engine.Data.ForPlayers(engine.State.Players.Count).EndTrigger;
            if (connected < trigger && !RivalCanTrigger(engine, player))
                return false; // nobody ends the game — "winning now" means nothing
            foreach (var rival in engine.State.Players.Where(p => p.Id != player.Id))
            {
                var (rServed, rCash, rConnected) = SprintForecast(engine, rival, 0, 0);
                if (rServed > served)
                    return false;
                if (rServed == served && (rCash > cash
                    || (rCash == cash && rConnected > connected)
                    || (rCash == cash && rConnected == connected
                        && rival.HighestFacilityTier > player.HighestFacilityTier)))
                    return false;
            }
            return true;
        }

        /// <summary>One player's cheapest end-sprint: connect cheapest available cities
        /// until the trigger AND the fuel-ready fleet are both covered or cash runs out.</summary>
        private static (int Served, int Cash, int Connected) SprintForecast(GameEngine engine,
            Player who, int extraCapacity, int cashDelta)
        {
            var fuelReady = who.Facilities.Where(f => f.CanActivate).Sum(f => f.RegionsServed)
                            + extraCapacity;
            var connected = who.ConnectedRegionCount;
            var cash = who.Cash + cashDelta;
            var trigger = engine.Data.ForPlayers(engine.State.Players.Count).EndTrigger;
            var target = Math.Max(trigger, fuelReady);
            foreach (var c in MoveCandidates.Connections(engine.State, engine.Data, who)
                         .OrderBy(c => c.Cost))
            {
                if (connected >= target || c.Cost > cash)
                    break;
                connected++;
                cash -= c.Cost;
            }
            return (Math.Min(fuelReady, connected), cash, connected);
        }

        /// <summary>A rival within one plausible expansion phase of the end trigger, with the
        /// cash to pay for it (their cheapest missing connections, priced on the live board).</summary>
        private static bool RivalCanTrigger(GameEngine engine, Player self) =>
            engine.State.Players.Any(p => p.Id != self.Id && CanTriggerSoon(engine, p));

        /// <summary>Whether one specific player could reach the end trigger next phase.</summary>
        private static bool CanTriggerSoon(GameEngine engine, Player who) =>
            CanTriggerWithin(engine, who, phases: 1);

        /// <summary>Whether a player could reach the end trigger within N expansion phases,
        /// funding later phases' connects out of income at their current earning rate.</summary>
        private static bool CanTriggerWithin(GameEngine engine, Player who, int phases)
        {
            var state = engine.State;
            var trigger = engine.Data.ForPlayers(state.Players.Count).EndTrigger;
            var missing = trigger - who.ConnectedRegionCount;
            if (missing <= 0)
                return true;
            if (missing > 3 + ConnectsPerRound * (phases - 1))
                return false; // implausible pace; cheap cutoff before pathfinding
            var cheapest = MoveCandidates.Connections(state, engine.Data, who)
                .OrderBy(c => c.Cost)
                .Take(missing)
                .ToList();
            var warchest = who.Cash + (phases - 1)
                * Income(engine.Data, CapacityPotential(who), who.ConnectedRegionCount);
            return cheapest.Count == missing && cheapest.Sum(c => c.Cost) <= warchest;
        }

        /// <summary>The game can end at the next expansion phase (any player, self included).</summary>
        private static bool TriggerImminent(GameEngine engine) =>
            engine.State.Players.Any(p => CanTriggerSoon(engine, p));

        /// <summary>The game can plausibly end within two expansion phases.</summary>
        private static bool TriggerClose(GameEngine engine) =>
            engine.State.Players.Any(p => CanTriggerWithin(engine, p, phases: 2));

        /// <summary>How many of the cheapest available connects fit in the given budget.</summary>
        private static int AffordableConnects(GameEngine engine, Player player, int budget)
        {
            var count = 0;
            foreach (var c in MoveCandidates.Connections(engine.State, engine.Data, player)
                         .OrderBy(c => c.Cost))
            {
                budget -= c.Cost;
                if (budget < 0)
                    break;
                count++;
            }
            return count;
        }

        // --- Phase 5 ---

        private static Move Service(Player player)
        {
            // Maximal paid service: biggest activatable facilities until the network is covered.
            var activations = new List<FacilityActivation>();
            var served = 0;
            foreach (var facility in player.Facilities
                         .Where(f => f.CanActivate)
                         .OrderByDescending(f => f.RegionsServed))
            {
                if (served >= player.ConnectedRegionCount)
                    break;
                activations.Add(MoveCandidates.ActivationFor(facility));
                served += facility.RegionsServed;
            }
            return new ServeMove(player.Id, activations);
        }
    }
}
