using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;

namespace AIGrid.ConsoleClient.Guidance
{

/// <summary>
/// The player-facing string table (ONBOARDING_GUIDANCE.md Appendices A–C, owner-ratified
/// copy pending the one-PR read-through). Rules of this file: every game number is
/// interpolated from GameData at render time (never hardcoded — the repo's provisional-
/// numbers convention), every card cites its the rules section, and unsolicited text
/// states mechanics, never advice (both enforced by GuidanceTests).
/// </summary>
public static class GuidanceTexts
{
    // --- Primer (Appendix A): 3 screens, ~45 seconds, once ---

    public static IReadOnlyList<string> PrimerScreens(GameData data, int players)
    {
        var cfg = data.ForPlayers(players);
        return new[]
        {
            @"HOW YOU WIN
You run an AI infrastructure operator. The winner is whoever
can SERVE the most cities when the game ends.

Serving a city takes all three, every round:
  1. CONNECT it            (pay path + build cost)
  2. Facility CAPACITY     (win facility auctions)
  3. FUEL to activate      (buy resources)

Each round you're paid from a payment table — the more cities
you serve, the more you earn. But you're never paid for more than
the SMALLER of: your activated capacity, or your connected
cities. Grow both. (the rules Phase 5)",
            @"ONE ROUND = 5 PHASES, always in order
1 TURN ORDER  best position goes first: most connected cities,
              then highest facility tier.
2 AUCTION     buy at most ONE facility: pick one from the active
              market and put it up for auction (""nominate"" — you
              open the bidding at its tier number, so tier 4
              starts at 4), or pass.
3 RESOURCES   REVERSE order — worst position shops first, at the
              cheapest prices. Prices climb as stock sells.
4 EXPANSION   REVERSE order again. New city = cheapest path
              from your network + build cost.
5 SERVE       activate facilities (burning their fuel), get paid,
              markets resupply.
Being first in turn order is a mixed blessing — you pay more for
fuel and build after everyone else has picked their spots.
(the rules)",
            $@"THE GAME ESCALATES: 3 STEPS, THEN THE END
STEP 1  every city holds ONE operator. Claim key spots early.
STEP 2  when a player reaches {cfg.Step2Trigger} cities: a 2nd
        operator may enter each city (higher build cost) and
        resource resupply speeds up.
STEP 3  when the Step 3 card surfaces from the draw pile: 3
        operators per city, and every market facility is biddable.

THE END  the moment any player has {cfg.EndTrigger} connected
cities, that round's expansion phase still finishes for everyone
— then the game ends. Final scoring counts only the cities you
could serve with fuel ALREADY ON HAND — there is no shopping
after that. Refuel before anyone ends it.

ROUND 1 IS SPECIAL: you must buy a facility (no passing), you must
make your first connection, and turn order re-randomizes after the
round-1 auction. (the rules, the rules, the rules Phase 2 step 0)",
        };
    }

    // --- Coach card copy (Appendix B) — bodies only; triggers live in Coach ---

    internal static string Phase2First(GameEngine e) =>
        "COACH · Your first auction. Nominating means putting a facility up for sale — you "
        + "open the bidding at its tier number (tier 4 starts at 4) and the highest bidder "
        + "pays and takes it. Watch the 'burns' column — a cheap facility "
        + "with expensive fuel still costs every round; live fuel prices are in RESOURCE "
        + "MARKET. Round 1: everyone must buy exactly one facility. (the rules Phase 2)";

    internal static string BidFirst(GameEngine e) =>
        "COACH · You're in a live auction: raise (any amount above the high bid, within your "
        + "cash) or pass. Passing drops you from THIS auction only — you can still nominate "
        + "or bid later this phase. No rule stops you spending everything — but fuel (Phase 3) "
        + "and expansion (Phase 4) still cost money later this round. (the rules Phase 2)";

    internal static string Phase3First(GameEngine e) =>
        "COACH · Fuel time — reverse turn order, so the worst-placed player shops first at "
        + "the cheapest prices. You can only buy types your facilities burn, and each "
        + "facility stores at most 2× what it burns per activation. Prices climb as stock "
        + "sells and refill every round in Phase 5. (the rules Phase 3)";

    internal static string Phase4First(GameEngine e) =>
        $"COACH · Expansion — reverse order again. A city costs the cheapest path from "
        + $"your network + build cost ({e.Data.BuildCostByOccupant[0]} for its 1st operator). "
        + "Your very first city has NO path cost — start anywhere with room. Connected "
        + $"cities decide turn order and the end trigger "
        + $"({e.Data.ForPlayers(e.State.Players.Count).EndTrigger}), but income also needs "
        + "capacity + fuel. Round 1: you must connect at least one city (unless none is "
        + "affordable). (the rules Phase 4)";

    internal static string ServeFirst(GameEngine e) =>
        "COACH · Payday. Each facility you activate burns its full fuel cost and serves up "
        + "to its capacity. You're paid from the payment table for cities SERVED — at most "
        + "the smaller of activated capacity and connected cities. Serving nothing still "
        + $"pays the minimum ({e.Data.IncomeFor(0)}). Burned fuel goes back to the supply "
        + "pool (it returns to the market later via resupply). (the rules Phase 5)";

    internal static string ScrapFirst(GameEngine e, int cap) =>
        $"COACH · You just hit the {cap}-facility limit: you must scrap one of your OTHER "
        + "facilities (not the new one). Stored fuel on the scrapped facility is LOST unless "
        + "it fits on a survivor. (the rules Phase 2, E4)";

    internal static string PassedOut(GameEngine e) =>
        "COACH · You passed your auction turn — you're out of Phase 2 for this whole round "
        + "(no nominating, no bidding). The cash goes further in fuel and expansion instead. "
        + "(the rules Phase 2)";

    internal static string Round2(GameEngine e) =>
        "COACH · Round 2 — same 5 phases, every round, until the end trigger. Turn order is "
        + "now earned: most connected cities first (highest facility tier breaks ties). "
        + "From now on you MAY pass in the auction. (the rules Phase 1)";

    internal static string CoachFade(GameEngine e) =>
        "COACH · You've now played every phase. The coach goes quiet from here — it only "
        + "returns for new events (scrap, step changes, the endgame). '?  Help & rules' "
        + "stays in every menu.";

    internal static string Step2Begins(GameEngine e) =>
        $"COACH · Step 2 is live. Cities now accept a 2nd operator (build cost "
        + $"{e.Data.BuildCostByOccupant[1]} instead of {e.Data.BuildCostByOccupant[0]} for "
        + "that slot), resupply is faster, and one facility was removed from the market the moment "
        + "Step 2 began. Contested cities just opened — check where opponents sit. (the rules)";

    internal static string Step3Begins(GameEngine e) =>
        $"COACH · Step 3 — endgame mode. Cities accept a 3rd operator (build "
        + $"{e.Data.BuildCostByOccupant[2]}), the future market is gone (every facility "
        + "shown is biddable), and the lowest facility leaves the market each round. Final "
        + "scoring counts only the fuel already on your facilities. (the rules)";

    internal static string EndNear(GameEngine e, string leader, int away) =>
        $"COACH · Endgame alert: {leader} is {away} city(s) from the end trigger "
        + $"({e.Data.ForPlayers(e.State.Players.Count).EndTrigger}). The game ends after the "
        + "expansion phase where anyone reaches it — final scoring counts cities you could "
        + "SERVE with fuel already stored. No income, no shopping after the trigger. "
        + "(the rules)";

    internal static string ScrapWarning(GameEngine e, int cap) =>
        $"COACH · You own {cap} facilities — the cap. Winning another means immediately "
        + $"scrapping one of your current {cap}; fuel stored on it is lost unless a "
        + "surviving facility has storage room. (the rules Phase 2, E4)";

    internal static string BindNetwork(GameEngine e, int capacity, int connected) =>
        $"COACH · You can serve {capacity} cities but are connected to only {connected} — "
        + "income is paid on the smaller number. Cities connected this phase count for "
        + $"THIS round's income (Phase 5 comes after Phase 4): {connected} served pays "
        + $"{e.Data.IncomeFor(connected)}, {capacity} pays {e.Data.IncomeFor(capacity)}. "
        + "(the rules Phase 5)";

    internal static string BindCapacity(GameEngine e, int capacity, int connected) =>
        $"COACH · You're connected to {connected} cities but your facilities can serve "
        + $"only {capacity} — income is paid on the smaller number: {e.Data.IncomeFor(capacity)} "
        + $"at {capacity} served vs {e.Data.IncomeFor(connected)} at {connected}. "
        + "(the rules Phase 5)";

    internal static string FuelStarved(GameEngine e, int tier) =>
        $"COACH · Tier {tier} can't activate — it's short of fuel. An unfueled facility "
        + "serves nothing and earns nothing this round. (the rules Phase 5)";

    /// <summary>Every unsolicited coach body, rendered — the advice-vocabulary guard's input.</summary>
    public static IEnumerable<string> AllCoachCopy(GameEngine e)
    {
        yield return Phase2First(e);
        yield return BidFirst(e);
        yield return Phase3First(e);
        yield return Phase4First(e);
        yield return ServeFirst(e);
        yield return ScrapFirst(e, 3);
        yield return PassedOut(e);
        yield return Round2(e);
        yield return CoachFade(e);
        yield return Step2Begins(e);
        yield return Step3Begins(e);
        yield return EndNear(e, "x", 1);
        yield return ScrapWarning(e, 3);
        yield return BindNetwork(e, 4, 2);
        yield return BindCapacity(e, 2, 4);
        yield return FuelStarved(e, 12);
    }

    /// <summary>One representative RulesDigest.RightNow call per InputKind that carries a
    /// citation (GameOver/Unspecified have none) — feeds AllSpecRefs so RightNow's own
    /// citations get the same verbatim-in-spec guard as every other guidance string.</summary>
    internal static IEnumerable<string> AllRightNow(GameEngine e)
    {
        var playerId = e.State.Players[0].Id;
        foreach (var kind in new[]
        {
            InputKind.NominateOrPass, InputKind.BidOrPass, InputKind.ScrapFacility,
            InputKind.BuyOrDone, InputKind.ConnectOrDone, InputKind.DeclareService,
        })
            yield return RulesDigest.RightNow(e, new InputRequest(e.State.Phase, playerId, kind));
    }

    /// <summary>Every spec citation used anywhere in the string table — the CI guard
    /// asserts each appears verbatim in the rules.md.</summary>
    public static IEnumerable<string> AllSpecRefs(GameEngine e) =>
        AllCoachCopy(e)
            .Concat(PrimerScreens(e.Data, e.State.Players.Count))
            .Concat(RulesDigest.Topics.Select(t => t.Body(e)))
            .Concat(AllRightNow(e))
            .SelectMany(text => System.Text.RegularExpressions.Regex.Matches(text, @"§\d+(\.\d+)?")
                .Select(m => m.Value))
            .Distinct();
}
}
