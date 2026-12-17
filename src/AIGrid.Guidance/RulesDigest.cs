using System;
using System.Collections.Generic;
using AIGrid.Core.Engine;

namespace AIGrid.ConsoleClient.Guidance
{

/// <summary>
/// The in-game rules reference (the onboarding design): quick-reference topics behind
/// the one `? Help & rules` menu row. Content derives from the rules.md by quotation +
/// interpolation (numbers from GameData at render time); each topic cites its sections.
/// </summary>
public static class RulesDigest
{
    public sealed record Topic(string Id, string Title, Func<GameEngine, string> Body);

    public static IReadOnlyList<Topic> Topics { get; } = new List<Topic>
    {
        new("auction", "Phase 2 — the facility auction", e =>
            $@"PHASE 2 — FACILITY AUCTION
In turn order, each player either NOMINATES one active-market facility or PASSES.

· Opening bid = the facility's tier number — you make that bid when you nominate.
· Bidding then goes around in SEAT ORDER (the random order from setup — not this
  round's turn order): raise by any amount within your cash, or pass out of this
  one auction.
· Last bidder standing wins, pays the bank, and is done with Phase 2 this round
  (max 1 facility bought per player per round).
· If someone else wins the facility YOU nominated, you nominate again immediately
  — nomination duty stays with you until you buy or pass.
· If nobody can outbid you, you win at your opening bid (the last-player rule).
· PASS = out of Phase 2 entirely this round. Round 1 exception: nobody may pass —
  every player must buy exactly one facility.
· Own {e.State.Players[0].MaxFacilities}? Winning another forces an immediate
  SCRAP of one of your OTHER facilities.
· End of phase, every round: the lowest-tier UNSOLD facility is purged from the
  market and replaced (an AI Grid rule — not a bug).

spec: the rules Phase 2"),
        new("income", "Income — how you get paid", e =>
            $@"INCOME — HOW YOU GET PAID (Phase 5)
You are paid for cities SERVED, not connected. Served is
whichever is SMALLER:
    · your connected cities, or
    · the total serve capacity of the facilities you activate

· Activating a facility burns its EXACT fuel requirement — no partial activation.
  Spent fuel returns to the supply pool (it comes back via resupply, not the market).
· Serving is a choice: you may activate fewer facilities than you could, but
  capacity you don't fuel, and cities you can't cover, earn nothing.
· Serving 0 still pays the minimum of {e.Data.IncomeFor(0)}.
· Income (plus your starting cash) is ALL the money there is —
  facilities, fuel, and connections are never refunded or resold.

WHY IT DECIDES THE GAME: final scoring is this same computation — when the end
triggers, the winner is whoever can serve the most cities with the fuel already
on their facilities at that moment. Refuel BEFORE anyone triggers the end.

spec: the rules Phase 5 · the rules"),
        new("steps", "Steps — the rules change mid-game", e =>
            $@"STEPS — THE RULES CHANGE MID-GAME (1 → 2 → 3, never backward)

           operators/city   build cost for that slot
  STEP 1         1            {e.Data.BuildCostByOccupant[0]}
  STEP 2         2            {e.Data.BuildCostByOccupant[0]} / {e.Data.BuildCostByOccupant[1]}
  STEP 3         3            {e.Data.BuildCostByOccupant[0]} / {e.Data.BuildCostByOccupant[1]} / {e.Data.BuildCostByOccupant[2]}

STEP 2 begins when any player has connected {e.Data.ForPlayers(e.State.Players.Count).Step2Trigger}+
cities — checked in Phase 5. Immediately: the lowest active facility is purged
once, and resupply switches to Step-2 rates.

STEP 3 begins when the ""STEP 3"" card surfaces from the facility deck. The future
market disappears (all facilities biddable), the deck is reshuffled, and from
then on the lowest active facility is removed each round.

spec: the rules"),
        new("orders", "Turn order vs seat order", _ =>
            @"TURN ORDER VS SEAT ORDER
Two different orders are in play, by design:
· TURN ORDER is recomputed every round (Phase 1): most connected cities first,
  highest facility tier breaking ties. It runs forward in Phases 2 and 5, and
  REVERSED in Phases 3 and 4.
· SEAT ORDER is the random order fixed at setup. Within an auction, bidding
  rotates in seat order starting from the seat after the nominator — the
  digital version of 'clockwise around the table'.
Nomination duty follows turn order; if your nominated facility is won by someone
else, you nominate again immediately — your Phase-2 turn only ends when YOU buy
or pass.

spec: the rules Phase 2 · the rules Phase 1"),
        new("market", "The facility market — why cards appear and vanish", _ =>
            @"THE FACILITY MARKET: WHY CARDS APPEAR AND VANISH
The active market always shows the lowest-tier facilities in circulation, sorted
ascending; the future market queues the rest (visible, not yet biddable). Three
separate rules move cards out:
· Every Phase 2 ends by PURGING the lowest-tier UNSOLD active facility (gone for
  good) — this happens every round.
· Every Phase 5 (Steps 1–2) ROTATES the highest future-market facility to a
  reserve stack — it returns once Step 3 begins.
· Entering Step 2 removes one extra lowest facility, once.
Every departure draws a replacement while the pile lasts. The draw pile is
SHUFFLED at setup (and some cards are removed unseen, scaling with player
count) — so tiers arrive in random order, with gaps: a tier you have never
seen can appear in round 5. In Step 3 the future
market is gone and the lowest facility is removed each round instead.

spec: the rules Phase 2 · the rules · the rules"),
        new("glossary", "Glossary", e =>
            $@"GLOSSARY
CITY — one node on the map: what you connect, serve, and fight over. The rules
spec calls cities ""regions"" internally — same thing; the game always says city.
(the rules)

AREA — one of the map's 6 colored zones (a1–a6), each holding 7 cities. Fewer
players use fewer areas; areas exist only to size the board. (the rules)

TIER — a facility's rank number. Sets market sort order, its minimum opening
bid, and the turn-order tiebreak. Each tier exists exactly once. (the rules)

STEP — one of 3 escalating game stages. Governs operators-per-city, build
premiums, and resupply rates. Steps only advance, never regress. (the rules)

PURGE — end of Phase 2, every round: the lowest-tier UNSOLD facility leaves the
active market for good and a new card replaces it. (Other cards also move for
other reasons — see the ""facility market"" help topic.) (the rules)

SCRAP — permanently discarding an owned facility, forced when a purchase would
exceed the {e.State.Players[0].MaxFacilities}-facility cap. You choose which
OTHER facility dies; its stored fuel moves to survivors with room, the rest is
lost to the supply pool. (E4, E5)

CONNECTED vs SERVED — connected = you paid to place a marker there (counts for
turn order and the end trigger). Served = connected AND covered by an activated,
fueled facility this round (counts for income and the win). Connections are
PERMANENT: nobody can ever take a city away from you — later steps only let
opponents move in alongside you. (the rules)

FUEL-FREE (∅) — a facility that burns nothing: it activates every round at zero
fuel cost. Nothing is wrong with it — that is its whole appeal. (the rules)

RESERVE — facilities set aside under the Step 3 card during Steps 1–2; all of
them re-enter circulation when Step 3 begins. (the rules Phase 5)

TRIGGER (end) — the moment any player reaches
{e.Data.ForPlayers(e.State.Players.Count).EndTrigger} connected cities, that
round's Phase 4 still finishes for everyone — then the game ends. Final scoring
replaces the last income phase. (the rules)"),
    };

    /// <summary>the narration design "Right now" tab: what the acting player can do at this exact
    /// prompt, in plain language. Switches on InputKind over the existing per-phase
    /// MoveCandidates helpers where they exist (Nominate/Buy/Connect); Bid/Scrap/Serve have
    /// no shared candidate generator (there is no unified enumerator across all six InputKinds
    /// — the spec), so those three describe the prompt generically instead of enumerating.</summary>
    public static string RightNow(GameEngine engine, InputRequest pending)
    {
        var state = engine.State;
        var player = state.GetPlayer(pending.PlayerId);
        return pending.Kind switch
        {
            InputKind.NominateOrPass =>
                $"RIGHT NOW: nominate one of the {Sim.Bots.MoveCandidates.Nominations(state, player).Count} "
                + "active-market facilities you can afford to open bidding on, or pass. "
                + "spec: the rules Phase 2",
            InputKind.BidOrPass =>
                $"RIGHT NOW: a live auction is running — raise above the current high bid (within "
                + $"your {player.Cash} cash) or pass out of this one auction. spec: the rules Phase 2",
            InputKind.ScrapFacility =>
                $"RIGHT NOW: you've hit the {player.MaxFacilities}-facility cap — choose which OTHER "
                + "facility to scrap; move its stored fuel to a survivor with room, or lose it. "
                + "spec: the rules Phase 2, E4",
            InputKind.BuyOrDone =>
                $"RIGHT NOW: buy up to {Sim.Bots.MoveCandidates.Buys(state, player).Count} kinds of "
                + "fuel your facilities burn (reverse order — you're shopping at today's cheapest "
                + "prices), or move stored tokens between facilities, or done. spec: the rules Phase 3",
            InputKind.ConnectOrDone =>
                $"RIGHT NOW: connect to any of the {Sim.Bots.MoveCandidates.Connections(state, engine.Data, player).Count} "
                + "cities you can afford (cheapest path + build cost), or done. spec: the rules Phase 4",
            InputKind.DeclareService =>
                "RIGHT NOW: activate any set of your facilities (burns their fuel, pays for cities "
                + "served up to your connected count), or serve none for the income floor. "
                + "spec: the rules Phase 5",
            _ => "No input is expected right now.",
        };
    }
}
}
