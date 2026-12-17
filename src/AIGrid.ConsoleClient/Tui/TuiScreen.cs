using AIGrid.ConsoleClient.Render;
using AIGrid.Core.Engine;
using AIGrid.Narration;
using Spectre.Console;
using Spectre.Console.Rendering;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// One full screen. Wide terminals get a full-screen split layout — map filling the left
/// half at terminal scale, players + markets stacked on the right, event log pinned along
/// the bottom; narrow terminals (&lt; 100 cols) fall back to a stacked flow. Pure build
/// function — testable via Spectre's TestConsole.
/// </summary>
public static class TuiScreen
{
    private const int WideThreshold = 100;

    public static IRenderable BuildFrame(GameEngine engine, IEnumerable<FeedEvent> events,
        string viewerId, int width = 120, int height = 40, string? flashRegion = null,
        int watermarkIndex = -1)
    {
        var log = events.ToList();
        return width >= WideThreshold
            ? FullScreen(engine, log, viewerId, width, height, flashRegion, watermarkIndex)
            : Stacked(engine, log, viewerId, flashRegion, watermarkIndex);
    }

    /// <summary>The EVENTS panel: the tail of the typed feed through the markup grammar,
    /// with the catch-up watermark where the viewer last acted (design the rules).</summary>
    private static Panel EventsPanel(GameEngine engine, IReadOnlyList<FeedEvent> log,
        string viewerId, int take, int watermarkIndex)
    {
        const int inner = 52;
        var start = Math.Max(0, log.Count - take);
        var lines = new List<string>();
        for (var i = start; i < log.Count; i++)
        {
            if (i == watermarkIndex && i > start)
                lines.Add(Theme.Dim.Mark("·· your turn ended here ··"));
            lines.Add(log[i].ToMarkup(engine, viewerId, inner));
        }
        if (watermarkIndex >= log.Count && log.Count > start)
            lines.Add(Theme.Dim.Mark("·· your turn ended here ··"));
        return new Panel(new Markup(string.Join("\n", lines))).Header("EVENTS");
    }

    private static IRenderable FullScreen(GameEngine engine, IReadOnlyList<FeedEvent> log,
        string viewerId, int width, int height, string? flashRegion, int watermarkIndex)
    {
        // Content-sized composition (owner feedback: Spectre's Layout always stretches to
        // the full console height, pinning events to the bottom and pushing the prompt
        // below the fold). A Grid takes only the height its content needs: compact map with
        // events directly beneath on the left, the tables on the right, prompt right after.
        var mapWidth = Math.Max(40, width / 2 - 6);
        var mapHeight = Math.Clamp(height / 2, 18, 24);

        // Owner layout (round 2, amended): left = map · players · turn order · live
        // auction (bid state right beside the player cards); right = income · markets ·
        // events (the ladder sits with the markets that price it).
        var left = new List<IRenderable>
        {
            MapPanel(engine, viewerId, mapWidth, mapHeight, flashRegion),
            new Panel(new Text(StateRenderer.Players(engine.State, engine.Data))),
            new Markup(Markup.Escape(StateRenderer.TurnOrderLine(engine))
                .Replace("▶", Theme.Attention.Mark("▶"))),
        };
        if (AuctionPanel(engine, viewerId) is { } auctionPanel)
            left.Add(auctionPanel);
        var right = new List<IRenderable>
        {
            new Panel(new Text(StateRenderer.IncomeLadder(engine.Data))),
        };
        right.AddRange(MarketPanels(engine));
        right.Add(EventsPanel(engine, log, viewerId, 10, watermarkIndex));

        var grid = new Grid();
        grid.AddColumn();
        grid.AddColumn();
        grid.AddRow(new Rows(left), new Rows(right));
        return new Rows(Header(engine), grid);
    }

    private static IRenderable Stacked(GameEngine engine, IReadOnlyList<FeedEvent> log,
        string viewerId, string? flashRegion, int watermarkIndex)
    {
        var rows = new List<IRenderable>
        {
            Header(engine),
            MapPanel(engine, viewerId, 68, 22, flashRegion),
        };
        rows.Add(new Markup(Markup.Escape(StateRenderer.TurnOrderLine(engine))
            .Replace("▶", Theme.Attention.Mark("▶"))));
        rows.Add(new Panel(new Text(StateRenderer.Players(engine.State, engine.Data))));
        if (AuctionPanel(engine, viewerId) is { } auctionPanel)
            rows.Add(auctionPanel);
        rows.AddRange(MarketPanels(engine));
        rows.Add(new Panel(new Text(StateRenderer.IncomeLadder(engine.Data))));
        rows.Add(EventsPanel(engine, log, viewerId, 14, watermarkIndex));
        return new Rows(rows);
    }

    private static Rule Header(GameEngine engine)
    {
        var state = engine.State;
        var pending = engine.IsGameOver ? null : engine.PendingInput;
        return new Rule(
            $"[bold]AI GRID[/] · {Markup.Escape(engine.Data.MapName)} · Round {state.Round} · Step {(int)state.Step} · "
            + (engine.IsGameOver
                ? Theme.Danger.Mark("GAME OVER")
                : $"Phase {(int)state.Phase} · {Theme.Attention.Mark(pending!.PlayerId)} to act"))
        { Justification = Justify.Left };
    }

    /// <summary>One line per player showing their live-auction state (round-2 human
    /// feedback: in/out was only readable from the event stream).</summary>
    public static string AuctionStatus(GameEngine engine, string viewerId = "")
    {
        var auction = engine.Auction;
        if (auction == null)
            return "";
        return string.Join("  ", engine.State.Players.Select(p =>
            p.Id == auction.HighBidder
                ? $"[bold]{Theme.Attention.Mark($"★ {p.Id} ({auction.HighBid})")}[/]"
                : auction.ActiveBidders.Contains(p.Id)
                    ? (p.Id == viewerId
                        ? Theme.Self.Mark($"● {p.Id}")
                        : Theme.Body.Mark($"● {p.Id}"))
                    : Theme.Dim.Mark($"○ {p.Id} out")));
    }

    /// <summary>The live-auction panel, or null when no auction is running.</summary>
    private static Panel? AuctionPanel(GameEngine engine, string viewerId) =>
        engine.Auction is { } auction
            ? new Panel(new Markup(
                    $"[bold]LIVE AUCTION[/] tier {auction.LotTier} — high bid {Theme.Attention.Mark(auction.HighBid.ToString())} by {auction.HighBidder}\n"
                    + AuctionStatus(engine, viewerId)))
                .Header(Theme.Dim.Mark("★ high bid · ● still in · ○ out"))
            : null;

    private static Panel MapPanel(GameEngine engine, string viewerId, int width, int height,
        string? flashRegion) =>
        new Panel(new Markup(string.Join("\n",
                MapGrid.Build(engine.State, CityCoords.ForMap(engine.Data.MapId), viewerId, width, height, flashRegion,
                    CityCodes.ForMap(engine.Data.MapId)))))
            .Header($"MAP  {Theme.Self.Mark("you")} · {Theme.Rival.Mark("them")} · ₊ contested · areas "
                    + MapGrid.AreaLegend(engine.State))
            .Expand();

    /// <summary>Auction + facility + resource panels (the narrow-layout variant also
    /// prepends turn order and players via Stacked()).</summary>
    private static List<IRenderable> MarketPanels(GameEngine engine)
    {
        var state = engine.State;
        // No .Expand() here: an expanded panel greedily fills the whole layout cell and
        // crops every panel after it.
        var panels = new List<IRenderable>();
        if (state.Market != null)
            // Fuel-colored rows; attention color only on the ▶…◀ markers (design the rules: the
            // card keeps its fuel identity at the exact moment you're bidding on it).
            panels.Add(new Panel(new Markup(
                StateRenderer.FacilityMarket(state, engine.Auction?.LotTier, markup: true))));
        if (state.Resources != null)
            panels.Add(new Panel(new Markup(StateRenderer.ResourceMarket(state, engine.Data, markup: true))));
        return panels;
    }
}
