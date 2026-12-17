using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Sim.Bots;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// Pure menu builders: everything selectable in the TUI, with decision-relevant numbers in
/// the label. The interactive shell just displays these — all game knowledge lives here
/// (testable) and in Core (authoritative).
/// </summary>
public static class TuiChoices
{
    /// <summary>One selectable entry. Move==null means the shell handles it specially
    /// (custom bid amount, rearrange, quit, help, hint).</summary>
    public sealed record Choice(string Label, Move? Move,
        bool IsQuit = false, bool IsCustomBid = false, bool IsRearrange = false,
        bool IsHelp = false, bool IsHint = false);

    public static List<Choice> For(GameEngine engine, InputRequest pending)
    {
        var state = engine.State;
        var player = state.GetPlayer(pending.PlayerId);
        var list = pending.Kind switch
        {
            InputKind.NominateOrPass => Nominations(engine, player),
            InputKind.BidOrPass => Bids(engine, player),
            InputKind.ScrapFacility => Scraps(player),
            InputKind.BuyOrDone => Buys(state, player),
            InputKind.ConnectOrDone => Connects(engine, player),
            _ => new List<Choice>(),
        };
        // The onboarding surface (the onboarding design, OD1): one help hub row and the
        // always-available Hint, in every choice menu.
        list.Add(new Choice("?  Help & rules", null, IsHelp: true));
        list.Add(new Choice("»  Hint — ask the strong bot", null, IsHint: true));
        list.Add(new Choice("Quit (abandon game)", null, IsQuit: true));
        return list;
    }

    private static List<Choice> Nominations(GameEngine engine, Player player)
    {
        var state = engine.State;
        var list = MoveCandidates.Nominations(state, player)
            .Select(n =>
            {
                var f = engine.Data.CreateFacility(n.Tier);
                var bid = state.Market!.MinimumBidFor(n.Tier);
                var discount = n.Tier == state.Market.DiscountedTier ? " (discounted)" : "";
                return new Choice(
                    $"Nominate tier {n.Tier} — opens at {bid}{discount}, burns {FuelText(f)}, serves {f.RegionsServed}",
                    n);
            })
            .ToList();
        if (state.Round > 1)
            list.Add(new Choice("Pass (no facility this round)", new PassMove(player.Id)));
        return list;
    }

    private static List<Choice> Bids(GameEngine engine, Player player)
    {
        var auction = engine.Auction!;
        var list = new List<Choice>();
        if (auction.HighBid + 1 <= player.Cash)
        {
            list.Add(new Choice($"Raise to {auction.HighBid + 1} (minimum raise)",
                new BidMove(player.Id, auction.HighBid + 1)));
            list.Add(new Choice("Bid a custom amount…", null, IsCustomBid: true));
        }
        list.Add(new Choice(
            auction.HighBid + 1 <= player.Cash
                ? "Pass (drop out of this auction)"
                : $"Pass — high bid {auction.HighBid} is at/above your cash {player.Cash}, no raise possible",
            new PassBidMove(player.Id)));
        return list;
    }

    private static List<Choice> Scraps(Player player) =>
        player.Facilities.Select(f =>
        {
            var move = ScrapWithTransfers(player, f.Tier);
            var saved = move.Transfers.Sum(t => t.Count);
            var lost = f.TotalStored - saved;
            var tokens = f.TotalStored == 0 ? "empty"
                : lost == 0 ? $"{f.TotalStored} stored tokens auto-moved"
                : $"{saved} tokens moved, {lost} LOST";
            return new Choice($"Scrap tier {f.Tier} (serves {f.RegionsServed}; {tokens})", move);
        }).ToList();

    /// <summary>Scrap a specific tier, auto-moving its stored tokens to survivors with room
    /// (E5) — the TUI never silently burns fuel a player could legally keep.</summary>
    public static ScrapMove ScrapWithTransfers(Player player, int tierToScrap)
    {
        var doomed = player.Facilities.First(f => f.Tier == tierToScrap);
        var transfers = new List<ResourceTransfer>();
        var headroom = player.Facilities
            .Where(f => f.Tier != tierToScrap)
            .ToDictionary(f => f, f => f.StorageLimit - f.TotalStored);
        foreach (var resource in Enum.GetValues<ResourceType>())
        {
            var remaining = doomed.Stored(resource);
            foreach (var survivor in headroom.Keys.Where(f => f.Fuel.Accepts(resource)))
            {
                if (remaining == 0) break;
                var take = Math.Min(remaining, headroom[survivor]);
                if (take <= 0) continue;
                transfers.Add(new ResourceTransfer(survivor.Tier, resource, take));
                headroom[survivor] -= take;
                remaining -= take;
            }
        }
        return new ScrapMove(player.Id, tierToScrap, transfers);
    }

    private static List<Choice> Buys(GameState state, Player player)
    {
        var list = MoveCandidates.Buys(state, player)
            .Select(b => new Choice(
                $"Buy 1 {b.Resource} → tier {b.ToFacilityTier} (price {state.Resources!.CostOf(b.Resource, 1)})",
                b))
            .ToList();
        if (player.Facilities.Count > 1 && player.Facilities.Any(f => f.TotalStored > 0))
            list.Add(new Choice("Rearrange stored tokens…", null, IsRearrange: true));
        // No buy rows = nothing affordable/storable — say why (6p US game, unit 6:
        // "didn't get to buy" after a 14-cash auction win left 2 in the bank).
        var done = "Done buying";
        if (list.All(c => c.Move is not BuyResourceMove))
        {
            var cheapest = Enum.GetValues<ResourceType>()
                .Where(r => player.Facilities.Any(f => f.Fuel.Accepts(r)
                                                       && f.TotalStored < f.StorageLimit))
                .Select(r => state.Resources!.NextPrice(r))
                .Where(pr => pr != null)
                .Min();
            done = cheapest != null && cheapest > player.Cash
                ? $"Done buying (nothing affordable — cheapest useful unit costs {cheapest}, you have {player.Cash})"
                : "Done buying (nothing to buy — storage full or market empty)";
        }
        list.Add(new Choice(done, new EndTurnMove(player.Id)));
        return list;
    }

    private static List<Choice> Connects(GameEngine engine, Player player)
    {
        // First settlement: the whole board is a candidate (path cost 0 everywhere) —
        // capping the list hid most cities (6p US game, unit 4). The prompt pages instead.
        var cap = player.ConnectedRegionCount == 0 ? int.MaxValue : 12;
        var list = MoveCandidates.Connections(engine.State, engine.Data, player)
            .OrderBy(c => c.Cost)
            .ThenBy(c => c.Move.RegionId, StringComparer.Ordinal)
            .Take(cap)
            // City names carry their map color so the list and the map read as one.
            .Select(c => new Choice(
                $"Connect [{MapGrid.ColorFor(engine.State, c.Move.RegionId, player.Id)}]{c.Move.RegionId}[/] ({c.Cost})",
                c.Move))
            .ToList();
        // Round-1 first connection is compulsory (owner amendment) — no Done until made.
        if (!MoveCandidates.MustConnect(engine.State, engine.Data, player))
            list.Add(new Choice("Done expanding", new EndTurnMove(player.Id)));
        return list;
    }

    /// <summary>Multi-select entries for the serve prompt: label + ready-made activation.</summary>
    public sealed record ServeOption(string Label, FacilityActivation Activation);

    public static List<ServeOption> ServeOptions(Player player) =>
        player.Facilities
            .Where(f => f.CanActivate)
            .OrderByDescending(f => f.RegionsServed)
            .Select(f => new ServeOption(
                $"tier {f.Tier} — serves {f.RegionsServed}, burns {FuelText(f)}",
                MoveCandidates.ActivationFor(f)))
            .ToList();

    private static string FuelText(Facility f) => f.Fuel switch
    {
        FuelKind.None => "nothing",
        FuelKind.ElectricityOrWater => $"{f.Consumption}× elec/water",
        _ => $"{f.Consumption}× {f.Fuel.ToString().ToLowerInvariant()}",
    };
}
