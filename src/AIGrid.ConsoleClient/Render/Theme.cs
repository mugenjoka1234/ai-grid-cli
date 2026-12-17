using System.Text;
using AIGrid.Core.Model;

namespace AIGrid.ConsoleClient.Render;

/// <summary>
/// The design language's single binding site (TUI_DESIGN_LANGUAGE.md the rules, ratified
/// 2026-07-10). Every visual meaning is a semantic token: (Spectre color, glyph, ASCII
/// fallback, graphical client hint). Renderers name meanings, never colors — a Spectre color literal
/// outside this file fails the theme tests. graphical client (the baseline)
/// rebinds the same token names via theme tokens.
/// </summary>
public static class Theme
{
    /// <summary>Glyphs → ASCII fallbacks everywhere (env AIGRID_ASCII=1 or --ascii).</summary>
    public static bool AsciiOnly { get; set; } =
        Environment.GetEnvironmentVariable("AIGRID_ASCII") == "1";

    public sealed record Token(string Name, string Color, string GlyphChar, string Ascii,
        string Hex, string Meaning)
    {
        public string Glyph => AsciiOnly ? Ascii : GlyphChar;
        /// <summary>Wrap text in this token's color markup.</summary>
        public string Mark(string text) => $"[{Color}]{text}[/]";
    }

    // Resource identities (hue = which one; the glyph is the colorblind/green-theme channel).
    public static readonly Token Electricity = new("res.electricity", "gold1", "↯", "E", "#F0E442", "Electricity resource + facilities burning it");
    public static readonly Token Water = new("res.water", "deepskyblue1", "≈", "~", "#56B4E9", "Water resource + water-burning facilities");
    public static readonly Token Chips = new("res.chips", "orchid", "▦", "#", "#CC79A7", "Chips resource + chip-burning facilities");
    public static readonly Token Bandwidth = new("res.bandwidth", "turquoise2", "⇅", "B", "#26C6DA", "Bandwidth resource + bandwidth facilities");
    public static readonly Token Free = new("res.free", "grey62", "∅", "0", "#9E9E9E", "Fuel-free facilities — burn nothing");

    // Player identity (D1: viewer-relative; seat tokens reserved behind the Owner resolver).
    public static readonly Token Self = new("player.self", "green3", "", "", "#009E73", "The viewer: their id, cities, auction dot");
    public static readonly Token Rival = new("player.rival", "red3", "", "", "#CC3311", "Opponent map presence");

    // UI state.
    public static readonly Token Attention = new("ui.attention", "yellow1", "★", "*", "#FFC107", "THE live hot spot: to-act, high bid, on the block, just-connected flash");
    public static readonly Token Gain = new("money.gain", "chartreuse1", "+", "+", "#8BC34A", "Positive cash deltas");
    public static readonly Token Spend = new("money.spend", "grey62", "-", "-", "#9E9E9E", "Negative deltas + balances — routine, never red");
    public static readonly Token Danger = new("state.danger", "red1", "×", "x", "#D32F2F", "Destruction: purge, scrap loss, sold out, game over, errors");
    public static readonly Token Body = new("ui.body", "grey78", "", "", "#C9D1D9", "Body text — explicit, never default foreground");
    public static readonly Token Dim = new("ui.dim", "grey54", "·", ".", "#8B949E", "Receipts, legends, footnotes, transient chatter");
    public static readonly Token Banner = new("ui.banner", "white", "▲", "^", "#FFFFFF", "Round/step banners — the stream's rhythm markers");
    public static readonly Token MapEdge = new("map.edge", "grey35", "", "", "#484F58", "Map wiring");
    public static readonly Token MapCost = new("map.cost", "grey58", "", "", "#6E7681", "Link-cost digits");
    public static readonly Token AuctionIn = new("auction.in", "grey78", "●", "o", "#C9D1D9", "Still-in bidder");
    public static readonly Token AuctionOut = new("auction.out", "grey54", "○", ".", "#8B949E", "Dropped-out bidder");

    // Surface elevation ramp + hint accent (the coaching layer): authored for the graphical shell's
    // --surface-0/1/2 / --hint-ghost tokens; mirrored here so the shared contract export stays 1:1.
    public static readonly Token Surface0 = new("surface.0", "grey7", "", "", "#0D1117", "Base app background — the deepest surface");
    public static readonly Token Surface1 = new("surface.1", "grey11", "", "", "#161B22", "Raised panels/cards above the base surface");
    public static readonly Token Surface2 = new("surface.2", "grey15", "", "", "#21262D", "Overlays/elevated surfaces above panels");
    public static readonly Token HintGhost = new("hint.ghost", "slateblue1", "", "", "#8B93C7", "Hint ghost accent — subtle, deliberately NOT on the yellow attention channel (the rules)");

    // D3: muted area sextet — unclaimed geography recedes, ownership + resources pop.
    private static readonly Token[] Areas =
    {
        new("map.area.0", "steelblue", "", "", "#4E7CA1", "Board area 0 (unclaimed cities)"),
        new("map.area.1", "plum3", "", "", "#B08CB0", "Board area 1 (unclaimed cities)"),
        new("map.area.2", "rosybrown", "", "", "#BC8F8F", "Board area 2 (unclaimed cities)"),
        new("map.area.3", "paleturquoise4", "", "", "#5F8787", "Board area 3 (unclaimed cities)"),
        new("map.area.4", "khaki3", "", "", "#BDB76B", "Board area 4 (unclaimed cities)"),
        new("map.area.5", "grey63", "", "", "#A0A0A0", "Board area 5 (unclaimed cities)"),
    };

    // D1: reserved per-seat identity palette (Okabe-Ito) — in the contract, unused until
    // a seat-color trial is ratified; adoption is an Owner() resolver swap.
    private static readonly Token[] Seats =
    {
        new("seat.1", "dodgerblue1", "₁", "1", "#0072B2", "Seat 1 identity (reserved)"),
        new("seat.2", "orange1", "₂", "2", "#E69F00", "Seat 2 identity (reserved)"),
        new("seat.3", "springgreen3", "₃", "3", "#009E73", "Seat 3 identity (reserved)"),
        new("seat.4", "plum2", "₄", "4", "#CC79A7", "Seat 4 identity (reserved)"),
        new("seat.5", "skyblue1", "₅", "5", "#56B4E9", "Seat 5 identity (reserved)"),
        new("seat.6", "khaki1", "₆", "6", "#F0E442", "Seat 6 identity (reserved)"),
    };

    public static Token Area(int area) => Areas[((area % Areas.Length) + Areas.Length) % Areas.Length];

    public static IEnumerable<Token> All => new[]
    {
        Electricity, Water, Chips, Bandwidth, Free, Self, Rival, Attention, Gain, Spend,
        Danger, Body, Dim, Banner, MapEdge, MapCost, AuctionIn, AuctionOut,
    }.Concat(Areas).Concat(Seats).Concat(new[] { Surface0, Surface1, Surface2, HintGhost });

    public static Token For(ResourceType r) => r switch
    {
        ResourceType.Electricity => Electricity,
        ResourceType.Water => Water,
        ResourceType.Chips => Chips,
        ResourceType.Bandwidth => Bandwidth,
        _ => throw new ArgumentOutOfRangeException(nameof(r)),
    };

    /// <summary>Primary token for a fuel kind (hybrids lead with electricity; signatures
    /// render both glyphs via CardSignature).</summary>
    public static Token For(FuelKind fuel) => fuel switch
    {
        FuelKind.None => Free,
        FuelKind.Electricity => Electricity,
        FuelKind.Water => Water,
        FuelKind.Chips => Chips,
        FuelKind.Bandwidth => Bandwidth,
        FuelKind.ElectricityOrWater => Electricity,
        _ => throw new ArgumentOutOfRangeException(nameof(fuel)),
    };

    /// <summary>Compact chip (D4): tier + one fuel glyph, fuel-colored — the card's name in
    /// event lines. `[gold1]t12↯[/]`.</summary>
    public static string CardChip(Facility f) =>
        f.Fuel == FuelKind.ElectricityOrWater
            ? Electricity.Mark($"t{f.Tier:D2}{Electricity.Glyph}") + Water.Mark(Water.Glyph)
            : For(f.Fuel).Mark($"t{f.Tier:D2}{For(f.Fuel).Glyph}");

    /// <summary>Full signature (tables): tier + consumption glyphs + serves.
    /// `[gold1]t12 ↯↯[/]→⌂3`; hybrid renders each glyph in its own color.</summary>
    public static string CardSignature(Facility f)
    {
        var serves = $"→{House}{f.RegionsServed}";
        if (f.Fuel == FuelKind.None)
            return Free.Mark($"t{f.Tier:D2} {Free.Glyph}") + serves;
        if (f.Fuel == FuelKind.ElectricityOrWater)
            return Electricity.Mark($"t{f.Tier:D2} {new string(Electricity.Glyph[0], Math.Max(1, f.Consumption - 1))}")
                   + Water.Mark(Water.Glyph) + serves;
        var t = For(f.Fuel);
        return t.Mark($"t{f.Tier:D2} {string.Concat(Enumerable.Repeat(t.Glyph, f.Consumption))}") + serves;
    }

    private static string House => AsciiOnly ? "c" : "⌂";

    /// <summary>Plain (markup-free) consumption glyph run: `↯↯`, hybrid `↯≈`, free `∅`.
    /// Safe in the shared plain-mode renderer.</summary>
    public static string FuelGlyphs(Facility f) => f.Fuel switch
    {
        FuelKind.None => Free.Glyph,
        FuelKind.ElectricityOrWater =>
            string.Concat(Enumerable.Repeat(Electricity.Glyph, Math.Max(1, f.Consumption - 1)))
            + Water.Glyph,
        _ => string.Concat(Enumerable.Repeat(For(f.Fuel).Glyph, f.Consumption)),
    };

    /// <summary>The D1 resolver seam: a city's color by ownership, viewer-relative today
    /// (seat colors would swap only this function). D2: shared cities take the
    /// viewer-relative color + ₊ subscript — never yellow.</summary>
    public static string Owner(GameState state, string regionId, string viewerId)
    {
        if (state.GetPlayer(viewerId).IsConnectedTo(regionId))
            return Self.Color;
        if (state.Players.Any(p => p.Id != viewerId && p.IsConnectedTo(regionId)))
            return Rival.Color;
        return Area(state.Graph.GetRegion(regionId).Area).Color;
    }

    /// <summary>The shared contract: the full token table as stable JSON, committed at
    /// theme tokens and drift-guarded by ThemeContractTest.</summary>
    public static string ExportJson()
    {
        var sb = new StringBuilder();
        sb.Append("{\n  \"comment\": \"AI Grid design tokens (the design language). Generated by Theme.ExportJson — do not hand-edit.\",\n  \"tokens\": [\n");
        sb.Append(string.Join(",\n", All.Select(t =>
            $"    {{ \"name\": \"{t.Name}\", \"spectre\": \"{t.Color}\", \"glyph\": \"{t.GlyphChar}\", "
            + $"\"ascii\": \"{t.Ascii.Replace("\\", "\\\\").Replace("\"", "\\\"")}\", \"hex\": \"{t.Hex}\", \"meaning\": \"{t.Meaning}\" }}")));
        sb.Append("\n  ]\n}\n");
        return sb.ToString();
    }
}
