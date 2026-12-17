using System.Text;
using AIGrid.ConsoleClient.Guidance;
using AIGrid.ConsoleClient.HotSeat;
using AIGrid.ConsoleClient.Input;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Narration;
using Spectre.Console;

namespace AIGrid.ConsoleClient.Tui;

/// <summary>
/// The Spectre-driven hot-seat shell: same engine, same narration (reused from GameLoop
/// through a buffer so plain and TUI events read identically), but menus instead of typed
/// commands. Plain mode (tests, agents, pipes) stays on GameLoop untouched.
/// </summary>
public sealed class TuiGameLoop
{
    private readonly GameLoop _inner;
    private readonly StringWriter _buffer;
    private readonly List<FeedEvent> _log = new();

    /// <summary>The TUI's event feed (banter included) — exposed for tests.</summary>
    internal IReadOnlyList<FeedEvent> Log => _log;
    private int _watermark = -1; // feed index where the human last acted (catch-up marker)
    private readonly int _paceMs;
    private readonly string _viewerId;
    private readonly SaveLog? _saveLog;
    private readonly Render.Banter _banter;
    private readonly PlayerProfile? _profile;
    private readonly string _profilePath;
    private readonly CoachLevel _coachLevel;
    private string? _flashRegion; // just-connected city → attention pulse (D2, owner-ratified)
    private int _promptPageSize = 14;

    private TuiGameLoop(GameLoop inner, StringWriter buffer, int paceMs, SaveLog? saveLog,
        PlayerProfile? profile, string? profilePath, CoachLevel? coachLevel, ulong seed)
    {
        _inner = inner;
        _banter = new Render.Banter(seed,
            inner.Bots.ToDictionary(kv => kv.Key, kv => kv.Value.Kind));
        _buffer = buffer;
        _paceMs = paceMs;
        _saveLog = saveLog;
        _profile = profile;
        _profilePath = profilePath ?? PlayerProfile.DefaultPath;
        _coachLevel = coachLevel ?? profile?.DerivedLevel ?? CoachLevel.Off;
        _viewerId = inner.PlayerIds.FirstOrDefault(id => id.StartsWith("human"))
                    ?? inner.PlayerIds[0];
    }

    /// <summary>paceMs: delay after each bot move with a screen refresh, so opponents play
    /// out one by one instead of instantly (round-2 human feedback). 0 disables.
    /// saveLog: every move appends (crash-only persistence); replay: moves from a resumed
    /// log, re-submitted through the same narration path so the event feed rebuilds.</summary>
    public static TuiGameLoop Create(GameData data, IReadOnlyList<string> seats, ulong seed,
        int paceMs = 650, SaveLog? saveLog = null, IReadOnlyList<Move>? replay = null,
        PlayerProfile? profile = null, string? profilePath = null, CoachLevel? coachLevel = null)
    {
        var buffer = new StringWriter();
        var loop = new TuiGameLoop(GameLoop.Create(data, seats, seed, TextReader.Null, buffer),
            buffer, paceMs, saveLog, profile, profilePath, coachLevel, seed);
        // Replay bypasses the save log — these moves are already in it.
        foreach (var move in replay ?? Array.Empty<Move>())
            loop._inner.SubmitNarrated(move);
        if (replay is { Count: > 0 })
        {
            loop.DrainNarration();
            loop._log.Add(FeedEvent.Info($"  (resumed — {replay.Count} moves replayed)"));
        }
        return loop;
    }

    public GameResult? Run()
    {
        var engine = _inner.Engine;
        AnsiConsole.Clear(); // once, for a clean slate — every repaint after is in-place
        ShowPrimerOnce();
        while (!engine.IsGameOver)
        {
            var pending = engine.PendingInput;
            if (_inner.Bots.TryGetValue(pending.PlayerId, out var bot))
            {
                Submit(bot.ChooseMove(engine));
                if (_paceMs > 0)
                {
                    // Play opponents out one by one: refresh the screen after each bot move
                    // and hold briefly so the human can follow the action.
                    FrameWriter.Paint(TuiScreen.BuildFrame(engine, _log, _viewerId,
                        AnsiConsole.Profile.Width, Math.Max(24, AnsiConsole.Profile.Height - 10),
                        _flashRegion, _watermark));
                    Thread.Sleep(_paceMs);
                }
                continue;
            }
            if (pending.Kind == InputKind.NominateOrPass && GameLoop.ShouldAutoPass(engine.State, pending.PlayerId))
            {
                Submit(new PassMove(pending.PlayerId));
                _log.Add(FeedEvent.Info("  (auto-pass: nothing you can nominate)"));
                continue;
            }
            if (GameLoop.ShouldAutoDone(engine.State, pending.PlayerId, pending.Kind)
                || (pending.Kind == InputKind.ConnectOrDone
                    && Sim.Bots.MoveCandidates.Connections(engine.State, engine.Data,
                        engine.State.GetPlayer(pending.PlayerId)).Count == 0))
            {
                Submit(new EndTurnMove(pending.PlayerId));
                _log.Add(FeedEvent.Info("  (auto-done: nothing affordable)"));
                continue;
            }
            if (!HumanTurn(pending))
                return null; // abandoned — the save log stays for --resume
        }
        _saveLog?.Complete();
        foreach (var signOff in _banter.GameOver(engine))
            _log.Add(signOff); // gracious gg lines, win or lose
        if (_profile != null)
        {
            _profile.GamesCompleted++;
            _profile.Save(_profilePath);
        }

        FrameWriter.Paint(new Rows(
            TuiScreen.BuildFrame(engine, _log, engine.State.Players[0].Id,
                AnsiConsole.Profile.Width, Math.Max(24, AnsiConsole.Profile.Height - 8)),
            new Panel(new Text(GameLoop.FinalStandings(engine.Result!)))
                .Header("[bold]FINAL STANDINGS[/]")));
        // The TUI lives on the alternate screen buffer — leaving erases it, so hold the
        // final board until the player is done looking (standings reprint on the main
        // buffer as the lasting receipt).
        AnsiConsole.Prompt(new TextPrompt<string>(Render.Theme.Dim.Mark("Press Enter to leave the table"))
            .AllowEmpty());
        return engine.Result;
    }

    private bool HumanTurn(InputRequest pending)
    {
        var engine = _inner.Engine;
        // Cap the frame at 90% of its allotment so the interactive menu always renders
        // above the fold (owner feedback); the remainder is the prompt's page budget.
        var frameHeight = Math.Max(22, (AnsiConsole.Profile.Height - 10) * 9 / 10);
        _promptPageSize = Math.Clamp(AnsiConsole.Profile.Height - frameHeight - 4, 4, 14);
        FrameWriter.Paint(TuiScreen.BuildFrame(engine, _log, pending.PlayerId,
            AnsiConsole.Profile.Width, frameHeight, _flashRegion, _watermark));
        ShowCoachCards(pending);

        try
        {
            var keepPlaying = pending.Kind == InputKind.DeclareService
                ? ServePrompt(pending)
                : ChoicePrompt(pending);
            _watermark = _log.Count; // the catch-up marker: everything after is bot action
            return keepPlaying;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            _log.Add(FeedEvent.Error($"! {e.Message}"));
            return true; // re-render and re-prompt
        }
    }

    private bool ChoicePrompt(InputRequest pending)
    {
        var choices = TuiChoices.For(_inner.Engine, pending);
        var prompt = new SelectionPrompt<TuiChoices.Choice>()
            .Title($"{Render.Theme.Attention.Mark(pending.PlayerId)} — your move:")
            .PageSize(_promptPageSize)
            .UseConverter(c => c.Label)
            .AddChoices(choices);
        var picked = AnsiConsole.Prompt(prompt);

        if (picked.IsHelp)
        {
            HelpBrowser();
            return true;
        }
        if (picked.IsHint)
        {
            // OD1: the strong bot suggests, never auto-plays; the move lands in the feed.
            _log.Add(FeedEvent.Info("  " + Coach.Hint(_inner.Engine)));
            return true;
        }
        if (picked.IsQuit)
            return !AnsiConsole.Confirm("Abandon the game?", defaultValue: false);
        if (picked.IsCustomBid)
        {
            var auction = _inner.Engine.Auction!;
            var cash = _inner.Engine.State.GetPlayer(pending.PlayerId).Cash;
            var amount = AnsiConsole.Prompt(new TextPrompt<int>($"Bid amount (> {auction.HighBid}, ≤ {cash}):")
                .Validate(a => a > auction.HighBid && a <= cash
                    ? ValidationResult.Success()
                    : ValidationResult.Error($"must be > {auction.HighBid} and within your {cash} cash")));
            Submit(new BidMove(pending.PlayerId, amount));
            return true;
        }
        if (picked.IsRearrange)
        {
            var line = AnsiConsole.Ask<string>("move <count> <resource> <fromTier> <toTier>:");
            var parsed = CommandParser.Parse("move " + line.Trim().TrimStart("move ".ToCharArray()),
                pending, _inner.Engine.State);
            if (parsed.Move != null) Submit(parsed.Move);
            else _log.Add(FeedEvent.Error($"! {parsed.Error}"));
            return true;
        }
        Submit(picked.Move!);
        return true;
    }

    private bool ServePrompt(InputRequest pending)
    {
        var player = _inner.Engine.State.GetPlayer(pending.PlayerId);
        var options = TuiChoices.ServeOptions(player);
        if (options.Count == 0)
        {
            Submit(new ServeMove(pending.PlayerId));
            var starved = string.Join(" · ", player.Facilities
                .Where(f => f.Consumption > 0 && !f.CanActivate)
                .Select(f => $"t{f.Tier:D2} needs {f.Consumption}, has {f.TotalStored}"));
            _log.Add(FeedEvent.Info(starved.Length > 0
                ? $"  (income floor — nothing can activate: {starved}; fuel burns whole, never partially)"
                : "  (no fueled facilities — income floor)"));
            return true;
        }
        var prompt = new MultiSelectionPrompt<TuiChoices.ServeOption>()
            .Title($"{Render.Theme.Attention.Mark(pending.PlayerId)} — pick facilities to activate "
                   + $"(you're connected to {player.ConnectedRegionCount} cities; income = min of both):")
            .NotRequired()
            .UseConverter(o => o.Label)
            .AddChoices(options);
        foreach (var o in options)
            prompt.Select(o); // default: serve everything
        var picked = AnsiConsole.Prompt(prompt);
        Submit(new ServeMove(pending.PlayerId, picked.Select(o => o.Activation).ToList()));
        return true;
    }

    private void Submit(Move move)
    {
        _inner.SubmitNarrated(move);
        _saveLog?.Append(move); // after Submit succeeded — rejected moves don't pollute the log
        _flashRegion = (move as ConnectMove)?.RegionId;
        DrainNarration();
    }

    /// <summary>3 screens, ~45 seconds, once per profile (the onboarding design).</summary>
    private void ShowPrimerOnce()
    {
        if (_profile == null || _profile.PrimerSeen || _coachLevel != CoachLevel.Full)
            return;
        foreach (var screen in GuidanceTexts.PrimerScreens(_inner.Engine.Data,
                     _inner.Engine.State.Players.Count))
        {
            AnsiConsole.Write(new Panel(new Text(screen)).Header("AI GRID — the short version"));
            var answer = AnsiConsole.Prompt(new TextPrompt<string>(
                Render.Theme.Dim.Mark("Enter to continue · type skip to jump in")).AllowEmpty());
            if (answer.Trim().Equals("skip", StringComparison.OrdinalIgnoreCase))
                break;
        }
        _profile.PrimerSeen = true;
        _profile.Save(_profilePath);
    }

    /// <summary>First-encounter coach cards, rendered right above the prompt the player is
    /// already blocked on — never in the event feed (the onboarding design).</summary>
    private void ShowCoachCards(InputRequest pending)
    {
        if (_profile == null || _coachLevel == CoachLevel.Off)
            return;
        var cards = Coach.Cards(_inner.Engine, pending, _coachLevel, _profile.SeenConcepts);
        if (cards.Count == 0)
            return;
        foreach (var card in cards)
            AnsiConsole.Write(new Panel(new Text(card.Text)) { BorderStyle = Style.Parse(Render.Theme.Dim.Color) });
        _profile.Save(_profilePath); // the seen-set advanced
    }

    /// <summary>The `? Help & rules` hub: quick-reference topics + glossary, then back.</summary>
    private void HelpBrowser()
    {
        while (true)
        {
            var back = new RulesDigest.Topic("back", "← back to the game", _ => "");
            var topic = AnsiConsole.Prompt(new SelectionPrompt<RulesDigest.Topic>()
                .Title("[bold]HELP & RULES[/] — pick a topic:")
                .PageSize(10)
                .UseConverter(tp => tp.Title)
                .AddChoices(RulesDigest.Topics.Append(back)));
            if (topic.Id == "back")
                return;
            AnsiConsole.Write(new Panel(new Text(topic.Body(_inner.Engine))).Header(topic.Title));
            AnsiConsole.Prompt(new TextPrompt<string>(
                Render.Theme.Dim.Mark("Enter to go back")).AllowEmpty());
        }
    }

    private int _consumed; // cursor into _inner.Events (client-side Info/Error lines also live in _log)

    private void DrainNarration()
    {
        // The typed feed is the source of truth; the plain buffer is only drained to keep
        // it from growing (its strings are the same events' ToPlain forms).
        _buffer.GetStringBuilder().Clear();
        while (_consumed < _inner.Events.Count)
        {
            var evt = _inner.Events[_consumed];
            _log.Add(evt);
            // Table talk (owner engagement feature): deterministic, cooldown-gated,
            // always healthy — seasoning between the receipts.
            var chat = _banter.React(evt, _inner.Engine, _consumed);
            if (chat != null)
                _log.Add(chat);
            _consumed++;
        }
    }
}
