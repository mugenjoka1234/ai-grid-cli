using System.Text;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Sim.Bots;

namespace AIGrid.ConsoleClient.Render;

/// <summary>
/// Pure state → text rendering (the design plan): tables for the two markets and the
/// players, the board as an adjacency list, a turn banner, and move narration for bot seats.
/// No Console calls here — the loop owns the actual writer.
/// </summary>
public static class StateRenderer
{
    public static string Banner(GameEngine engine)
    {
        var state = engine.State;
        var sb = new StringBuilder();
        sb.AppendLine(new string('═', 66));
        sb.AppendLine($"  Round {state.Round} · Step {(int)state.Step} · Phase {(int)state.Phase} — {PhaseName(state.Phase)}");
        if (engine.IsGameOver)
        {
            sb.AppendLine("  GAME OVER");
        }
        else
        {
            var pending = engine.PendingInput;
            sb.AppendLine($"  Waiting for {pending.PlayerId} — {KindPrompt(pending.Kind)}");
            var auction = engine.Auction;
            if (auction != null)
                sb.AppendLine($"  Live auction: tier {auction.LotTier} — high bid {auction.HighBid} by {auction.HighBidder}");
        }
        sb.Append(new string('═', 66));
        return sb.ToString();
    }

    /// <summary>highlightTier marks the lot currently under auction with ▶ … ON THE BLOCK.
    /// (A per-facility income column was tried and reverted — owner wants the payment
    /// ladder as its own card instead; see IncomeLadder.)</summary>
    /// <summary>markup: fuel-color each row (design language the rules — a card's identity is its
    /// fuel) with the on-the-block markers in the attention color; plain callers get the
    /// same table markup-free.</summary>
    public static string FacilityMarket(GameState state, int? highlightTier = null,
        bool markup = false)
    {
        var market = state.Market!;
        string Lead(Facility f) => f.Tier != highlightTier ? "  "
            : markup ? Theme.Attention.Mark("▶") + " " : "▶ ";
        string Tail(Facility f) => f.Tier != highlightTier ? ""
            : markup ? "  " + Theme.Attention.Mark("◀ ON THE BLOCK") : "  ◀ ON THE BLOCK";
        string Row(Facility f, string body) => markup ? Theme.For(f.Fuel).Mark(body) : body;
        var sb = new StringBuilder();
        sb.AppendLine("FACILITY MARKET");
        sb.AppendLine($"  {"",-8}{"tier",5}  {"min bid",7}  {"burns",-16}{"serves",6}");
        foreach (var f in market.Active)
        {
            var bid = f.Tier == market.DiscountedTier
                ? $"{market.MinimumBidFor(f.Tier)}*"
                : market.MinimumBidFor(f.Tier).ToString();
            sb.AppendLine(Lead(f)
                + Row(f, $"{"ACTIVE",-8}{f.Tier,5}  {bid,7}  {FuelLabel(f),-16}{f.RegionsServed,6}")
                + Tail(f));
        }
        foreach (var f in market.Future)
            sb.AppendLine("  " + Row(f, $"{"FUTURE",-8}{f.Tier,5}  {"—",7}  {FuelLabel(f),-16}{f.RegionsServed,6}"));
        sb.Append($"  Draw pile: {market.DrawPileCount} cards");
        if (market.DiscountedTier != null)
            sb.Append($" · * discount marker (lowest active facility always opens at 1)");
        return sb.ToString();
    }

    /// <summary>Data-aware overload: marginal prices for the next few units and the
    /// per-round resupply rate (owner feedback: next-unit prices + replenishment were
    /// invisible). The data-less form remains for callers without a GameData.</summary>
    /// <summary>markup: color each row's glyph+name in its resource hue and SOLD OUT in
    /// the danger color (6p US-game unit 3: the panel rendered colorless).</summary>
    public static string ResourceMarket(GameState state, GameData? data = null,
        bool markup = false)
    {
        var resources = state.Resources!;
        var sb = new StringBuilder();
        sb.AppendLine("RESOURCE MARKET");
        // -15, not -13: "↯ electricity" is exactly 13 chars — a 13-wide field would butt
        // the name straight against the first price ("electricity1 2 2 …").
        sb.AppendLine($"  {"resource",-15}{"next unit prices",-18}{"in market",9}  {"pool",5}"
                      + (data != null ? "  next resupply" : ""));
        foreach (var r in Enum.GetValues<ResourceType>())
        {
            var available = resources.TokensInMarket(r);
            string prices;
            if (available == 0)
            {
                prices = "SOLD OUT";
            }
            else
            {
                var marginals = Enumerable.Range(1, Math.Min(5, available))
                    .Select(k => resources.CostOf(r, k) - (k == 1 ? 0 : resources.CostOf(r, k - 1)));
                prices = string.Join(" ", marginals) + (available > 5 ? " …" : "");
            }
            // Rows lead with the resource's glyph — the same identity mark the facility
            // cards carry (design the rules); in markup mode the identity carries its hue too.
            var name = $"{Theme.For(r).Glyph} {r.ToString().ToLowerInvariant()}";
            var namePadded = $"{name,-15}";
            if (markup)
                namePadded = Theme.For(r).Mark(namePadded);
            if (markup && available == 0)
                prices = $"[{Theme.Danger.Color}]SOLD OUT[/]" + new string(' ', 10);
            var line = $"  {namePadded}{(markup && available == 0 ? prices : $"{prices,-18}")}{available,9}  {resources.PoolOf(r),5}";
            if (data != null)
            {
                var nominal = data.ResupplyFor(state.Players.Count, r, state.Step);
                var actual = Math.Min(nominal, resources.PoolOf(r));
                line += actual == nominal
                    ? $"  +{nominal}"
                    : $"  +{actual} (pool holds only {resources.PoolOf(r)}; rule +{nominal})";
            }
            sb.AppendLine(line);
        }
        sb.Append("  (each unit costs its ladder price — cheap first, climbing as stock sells;"
                  + " resupply moves pool → market every round 5)");
        return sb.ToString();
    }

    public static string Players(GameState state, GameData data)
    {
        var endTrigger = data.ForPlayers(state.Players.Count).EndTrigger;
        var sb = new StringBuilder();
        sb.AppendLine($"PLAYERS (turn order · game ends at {endTrigger} cities)");
        foreach (var id in state.TurnOrder)
        {
            var p = state.GetPlayer(id);
            var capacity = p.Facilities.Sum(f => f.RegionsServed);
            sb.AppendLine($"  {p.Id,-12} cash {p.Cash,4} · cities {p.ConnectedRegionCount,2}"
                          + $" · capacity {capacity,2} · can serve now {FinalScoring.MaxServable(p),2}");
            foreach (var f in p.Facilities)
                sb.AppendLine($"      tier {f.Tier,3}: {FuelLabel(f),-16} serves {f.RegionsServed}  stored [{StoredLabel(f)}]");
        }
        return sb.ToString().TrimEnd();
    }

    public static string Board(GameState state)
    {
        var sb = new StringBuilder();
        sb.AppendLine("BOARD (region: neighbors(link cost) — occupants in brackets; aN = board area N)");
        foreach (var region in state.Graph.Regions.OrderBy(r => r.Area).ThenBy(r => r.Id))
        {
            var occupants = state.Players
                .Where(p => p.IsConnectedTo(region.Id))
                .Select(p => p.Id)
                .ToList();
            var occupancy = occupants.Count > 0 ? $" [{string.Join(",", occupants)}]" : "";
            var neighbors = state.Graph.Neighbors(region.Id)
                .OrderBy(n => n.Cost)
                .Select(n => $"{n.RegionId}({n.Cost})");
            sb.AppendLine($"  {region.Id,-16} a{region.Area}{occupancy}: {string.Join(", ", neighbors)}");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>The cheapest affordable connections with total cost (path + build premium) —
    /// so Phase 4 doesn't require hand-running Dijkstra over the edge list (round-1 finding).</summary>
    public static string ConnectPreview(GameState state, GameData data, Player player)
    {
        var options = Sim.Bots.MoveCandidates.Connections(state, data, player)
            .OrderBy(c => c.Cost)
            .Take(8)
            .Select(c => $"{c.Move.RegionId} ({c.Cost})")
            .ToList();
        return options.Count == 0
            ? "No affordable regions to connect this turn."
            : $"Cheapest connects (total = cheapest path + build; your first city has no path cost): "
              + $"{string.Join(", ", options)} — connect <region>";
    }

    /// <summary>Scrap-prompt context: what's at stake and how to save stored tokens (E5) —
    /// round 1 showed players discovering the cap AND losing fuel in the same surprise.</summary>
    public static string ScrapContext(Player player)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Facility cap is {player.MaxFacilities} — winning a {player.MaxFacilities + 1}th means scrapping one now:");
        sb.AppendLine("  scrap <tier> [move <count> <resource> <toTier>]...");
        sb.AppendLine("Stored tokens on the scrapped facility are LOST unless you move them to a facility with room.");
        // Names, not glyphs, here: this prompt teaches the typed transfer syntax, and
        // "move 2 chips 4 30" needs the word the player must type.
        sb.Append("Yours: " + string.Join(" · ",
            player.Facilities.Select(f => $"tier {f.Tier} [{NamedStored(f)}]")));
        return sb.ToString();
    }

    private static string NamedStored(Facility f)
    {
        var parts = Enum.GetValues<ResourceType>()
            .Where(r => f.Stored(r) > 0)
            .Select(r => $"{r.ToString().ToLowerInvariant()}:{f.Stored(r)}")
            .ToList();
        return parts.Count == 0 ? "empty" : string.Join(" ", parts);
    }

    /// <summary>One line per player: the win-relevant numbers always visible (round-1 finding:
    /// the 2p ending read as an ambush; round-2 finding: point-in-time "servable" reads 0
    /// right after fuel burns — capacity + last round's served are the useful mid-game view).</summary>
    public static string RoundStandings(GameState state, IReadOnlyDictionary<string, int> lastServed)
    {
        var sb = new StringBuilder();
        foreach (var id in state.TurnOrder)
        {
            var p = state.GetPlayer(id);
            var capacity = p.Facilities.Sum(f => f.RegionsServed);
            sb.AppendLine($"  {p.Id,-14} cash {p.Cash,4} · connected {p.ConnectedRegionCount,2}"
                          + $" · capacity {capacity,2} · served {lastServed.GetValueOrDefault(id),2} last round");
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>The payment table — how much a player makes per cities served overall
    /// (owner clarification: a standing card of its own, not per-facility math). Wrapped
    /// in rows of 7 so it reads as a card.</summary>
    public static string IncomeLadder(GameData data)
    {
        var steps = Enumerable.Range(0, data.MaxPayableRegions + 1)
            .Select(n => $"{n,2}→{data.IncomeFor(n),3}")
            .ToList();
        var rows = steps.Chunk(7).Select(chunk => "  " + string.Join("  ", chunk));
        return "INCOME by total cities served (cities served→cash each round)\n"
               + string.Join("\n", rows);
    }

    /// <summary>This phase's acting sequence with a ▶ on whoever is up — turn order and
    /// who's-next were invisible in play (owner feedback). Phases 3/4 run in reverse.</summary>
    public static string TurnOrderLine(GameEngine engine)
    {
        var pending = engine.IsGameOver ? null : engine.PendingInput;
        var order = engine.ActingOrder
            .Select(id => id == pending?.PlayerId ? $"▶{id}" : id);
        var reversed = AIGrid.Narration.StepNarration.ReverseOrderSuffix(engine.State.Phase) ?? "";
        return $"Turn order: {string.Join(" → ", order)}{reversed}";
    }

    public static string StartBanner(GameData data, int playerCount)
    {
        var config = data.ForPlayers(playerCount);
        return $"Win: most served regions (ties: cash → connected cities → top facility tier).\n"
               + $"The game ends after an expansion phase in which a player reaches {config.EndTrigger} connected cities.\n"
               + "Final scoring counts the regions you could serve with fuel on hand at that moment — refuel before you trigger.\n"
               + $"Facility cap: {config.MaxFacilitiesPerPlayer} per player (a 4th purchase forces a scrap).";
    }

    /// <summary>Banners for every step between `from` (exclusive) and `to` (inclusive) —
    /// a the rules Scenario-A game can jump Step 1→3 in one move, and both transitions must be
    /// explained (mp1 finding: the jump read as one cryptic line). Delegates to the shared
    /// AIGrid.Narration.StepNarration (the narration design) so the CLI and graphical client's the graphical session narrate
    /// step transitions identically.</summary>
    public static string StepBanners(GameStep from, GameStep to) =>
        string.Join("\n", AIGrid.Narration.StepNarration.StepBanners(from, to).Select(b => b.Text));

    public static string StepBanner(GameStep step) => AIGrid.Narration.StepNarration.StepBanner(step).Text;

    /// <summary>One-line narration of a submitted move — how bot turns show up in the log.
    /// Delegates to the canonical `MoveDescription.Of` (the coaching layer, the rules feasibility-G) so
    /// the CLI feed and the graphical feed/Coach.Hint describe a move identically.</summary>
    public static string Describe(Move move) => MoveDescription.Of(move);

    public static string Help(InputKind kind) => kind switch
    {
        InputKind.NominateOrPass =>
            "nominate <tier> — put an active-market facility up for auction (you open at its min bid)\n"
            + "pass            — sit out Phase 2 this round (illegal in round 1)",
        InputKind.BidOrPass =>
            "bid <amount> — raise the current bid (must top the high bid, within your cash)\n"
            + "pass         — drop out of this auction",
        InputKind.ScrapFacility =>
            "scrap <tier> [move <count> <resource> <toTier>]... — you won a 4th facility;\n"
            + "choose which one to scrap, optionally moving its stored tokens to survivors",
        InputKind.BuyOrDone =>
            "buy <count> <resource> <facilityTier>          — buy fuel onto one of your facilities\n"
            + "move <count> <resource> <fromTier> <toTier>    — shuffle stored tokens between them\n"
            + "done                                           — end your buying turn",
        InputKind.ConnectOrDone =>
            "connect <region> — pay cheapest path + build cost to add a region (prefix ok)\n"
            + "done             — end your expansion turn",
        InputKind.DeclareService =>
            "serve <tier> <tier> ...  — activate ALL listed facilities in one command, e.g. 'serve 16 24 26'\n"
            + "                           (burns their fuel; income = cities served, capped by your network)\n"
            + "serve none               — activate nothing and take the income floor",
        _ => "No input is expected right now.",
    };

    private static string PhaseName(GamePhase phase) => phase switch
    {
        GamePhase.DetermineTurnOrder => "Turn Order",
        GamePhase.Auction => "Facility Auction",
        GamePhase.BuyResources => "Buy Resources",
        GamePhase.NetworkExpansion => "Network Expansion",
        GamePhase.Bureaucracy => "Income & Bureaucracy",
        _ => phase.ToString(),
    };

    private static string KindPrompt(InputKind kind) => kind switch
    {
        InputKind.NominateOrPass => "nominate a facility or pass",
        InputKind.BidOrPass => "bid or pass",
        InputKind.ScrapFacility => "choose a facility to scrap",
        InputKind.BuyOrDone => "buy resources or done",
        InputKind.ConnectOrDone => "connect regions or done",
        InputKind.DeclareService => "declare which facilities serve",
        _ => kind.ToString(),
    };

    /// <summary>Glyph fuel form (design language the rules): consumption glyphs + fuel name.
    /// `↯↯ electricity` · `↯≈ elec/water` · `∅ free`. Markup-free (plain-mode safe).</summary>
    private static string FuelLabel(Facility f) => f.Fuel switch
    {
        FuelKind.None => $"{Theme.FuelGlyphs(f)} free",
        FuelKind.ElectricityOrWater => $"{Theme.FuelGlyphs(f)} elec/water",
        _ => $"{Theme.FuelGlyphs(f)} {f.Fuel.ToString().ToLowerInvariant()}",
    };

    /// <summary>Stored fuel as tokens-on-the-card (board-game physicality): stored glyphs
    /// + `·` for each empty slot against the storage cap. `↯···` · `—` for fuel-free.</summary>
    private static string StoredLabel(Facility f)
    {
        if (f.StorageLimit == 0)
            return "—";
        var glyphs = string.Concat(Enum.GetValues<ResourceType>()
            .Where(r => f.Stored(r) > 0)
            .Select(r => string.Concat(Enumerable.Repeat(Theme.For(r).Glyph, f.Stored(r)))));
        return glyphs + new string('·', Math.Max(0, f.StorageLimit - f.TotalStored));
    }
}
