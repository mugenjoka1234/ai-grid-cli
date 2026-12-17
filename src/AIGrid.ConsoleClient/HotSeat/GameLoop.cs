using AIGrid.ConsoleClient.Input;
using AIGrid.ConsoleClient.Render;
using AIGrid.Core.Data;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Narration;
using AIGrid.Sim.Bots;

namespace AIGrid.ConsoleClient.HotSeat;

/// <summary>
/// The hot-seat driver (the design plan): humans get rendered context + a prompt and
/// their input is parsed/validated via Core; bot seats (any Sim bot kind) play automatically
/// with one narration line per move. Reader/writer are injected so full games are testable.
/// </summary>
public sealed class GameLoop
{
    private readonly GameEngine _engine;
    private readonly IReadOnlyDictionary<string, IBot> _bots;
    private readonly TextReader _input;
    private readonly TextWriter _out;
    private (int Round, GamePhase Phase, string PlayerId, InputKind Kind) _lastContext = (0, 0, "", 0);
    private readonly Dictionary<string, int> _lastServed = new();

    /// <summary>The typed timeline (design language the rules): every narrated line, as a
    /// FeedEvent. Plain mode keeps writing the same strings to the writer; the TUI renders
    /// these through the markup grammar instead of re-parsing text.</summary>
    internal List<FeedEvent> Events { get; } = new();

    /// <summary>Optional bot table talk in plain mode (--banter): chat lines print to the
    /// writer and join the feed. Null (the default) = silent, exactly as before.</summary>
    internal Banter? Banter { get; set; }
    private int _banterCursor;
    private bool _signedOff;

    private void EmitBanter()
    {
        if (Banter == null)
            return;
        for (; _banterCursor < Events.Count; _banterCursor++)
        {
            var chat = Banter.React(Events[_banterCursor], _engine, _banterCursor);
            if (chat == null)
                continue;
            _out.WriteLine(chat.Plain);
            Events.Add(chat);
        }
        _banterCursor = Events.Count;
        if (_engine.IsGameOver && !_signedOff)
        {
            _signedOff = true;
            foreach (var signOff in Banter.GameOver(_engine))
            {
                _out.WriteLine(signOff.Plain);
                Events.Add(signOff);
            }
            _banterCursor = Events.Count;
        }
    }

    private static FeedKind KindOf(Move move) => move switch
    {
        NominateMove => FeedKind.Nominate,
        BuyResourceMove => FeedKind.Buy,
        ConnectMove => FeedKind.Connect,
        ServeMove => FeedKind.Serve,
        ScrapMove => FeedKind.Scrap,
        _ => FeedKind.Chatter, // bid / pass / done / rearrange
    };

    private GameLoop(GameEngine engine, IReadOnlyDictionary<string, IBot> bots,
        TextReader input, TextWriter output)
    {
        _engine = engine;
        _bots = bots;
        _input = input;
        _out = output;
    }

    public IReadOnlyList<string> PlayerIds { get; private init; } = Array.Empty<string>();

    // The TUI shell reuses this loop's engine, bot table, and narration so plain and
    // rich modes stay behaviorally identical.
    internal GameEngine Engine => _engine;
    internal IReadOnlyDictionary<string, IBot> Bots => _bots;

    /// <summary>
    /// Build a game from seat specs: "human" per hot-seat player, or a Sim bot kind
    /// ("random"/"greedy"/"heuristic") to fill the chair. Ids are "{spec}-{seat}".
    /// Bot seeds follow the Sim convention so a seed reproduces the same bot play.
    /// </summary>
    public static GameLoop Create(GameData data, IReadOnlyList<string> seats, ulong seed,
        TextReader input, TextWriter output)
    {
        var ids = seats.Select((spec, i) => $"{spec.ToLowerInvariant()}-{i + 1}").ToList();
        var bots = new Dictionary<string, IBot>();
        foreach (var (spec, i) in seats.Select((s, i) => (s.ToLowerInvariant(), i)))
        {
            if (spec != "human")
                bots[ids[i]] = BotFactory.Create(spec, seed * 1_000_003UL + (ulong)i);
        }
        var engine = GameEngine.StartNew(data, ids, new XorShiftRng(seed));
        return new GameLoop(engine, bots, input, output) { PlayerIds = ids };
    }

    /// <summary>Play until the game ends (returns the result) or the human quits/EOF (returns null).</summary>
    public GameResult? Run(int moveCap = 500_000)
    {
        _out.WriteLine(StateRenderer.StartBanner(_engine.Data, _engine.State.Players.Count));
        var moves = 0;
        while (!_engine.IsGameOver)
        {
            if (++moves > moveCap)
                throw new InvalidOperationException($"Move cap {moveCap} exceeded — runaway game.");
            var pending = _engine.PendingInput;
            if (_bots.TryGetValue(pending.PlayerId, out var bot))
                SubmitNarrated(bot.ChooseMove(_engine));
            else if (!HumanTurn(pending))
            {
                _out.WriteLine("Quitting — game abandoned.");
                return null;
            }
        }

        _out.WriteLine(StateRenderer.Banner(_engine));
        _out.WriteLine(FinalStandings(_engine.Result!));
        return _engine.Result;
    }

    /// <summary>
    /// Submit + narrate with receipts (round-1 findings: no purchase/income amounts were ever
    /// shown, auction resolutions were silent, and round/step changes passed unannounced).
    /// </summary>
    internal void SubmitNarrated(Move move)
    {
        var phaseBefore = _engine.State.Phase;
        var lotBefore = _engine.Auction?.LotTier ?? (move as NominateMove)?.Tier;
        var cashBefore = _engine.State.Players.ToDictionary(p => p.Id, p => p.Cash);
        var marketBefore = MarketTiers();

        if (move is ServeMove serve)
        {
            var owner = _engine.State.GetPlayer(move.PlayerId);
            var activated = serve.Activations
                .Sum(a => owner.Facilities.First(f => f.Tier == a.Tier).RegionsServed);
            _lastServed[move.PlayerId] = Math.Min(activated, owner.ConnectedRegionCount);
        }

        _engine.Submit(move);

        if (move is ScrapMove)
        {
            var cap = _engine.State.GetPlayer(move.PlayerId).MaxFacilities;
            var (scrapText, scrapKey) = StepNarration.ForcedScrapNote(cap);
            Events.Add(new FeedEvent(FeedKind.Info, move.PlayerId, scrapText, Explain: scrapKey, Child: true));
        }
        if (move is ServeMove serveForFloor && serveForFloor.Activations.Count == 0)
        {
            var floor = _engine.Data.IncomeFor(0);
            var (floorText, floorKey) = StepNarration.IncomeFloorNote(floor);
            Events.Add(new FeedEvent(FeedKind.Info, move.PlayerId, floorText, Explain: floorKey, Child: true));
        }

        var line = "  " + StateRenderer.Describe(move);
        var winReceipts = new List<(string Line, string Winner, int Delta, int Cash)>();
        int? actorDelta = null, actorBalance = null;
        foreach (var p in _engine.State.Players)
        {
            var delta = p.Cash - cashBefore[p.Id];
            if (delta == 0)
                continue;
            if (phaseBefore == GamePhase.Auction && delta < 0)
                winReceipts.Add(($"  » {p.Id} wins tier {lotBefore} for {-delta} (cash {p.Cash})",
                    p.Id, delta, p.Cash));
            else if (p.Id == move.PlayerId && delta < 0)
            {
                line += $" (paid {-delta}, cash {p.Cash})";
                (actorDelta, actorBalance) = (delta, p.Cash);
            }
            else if (p.Id == move.PlayerId)
            {
                line += $" (+{delta} income, cash {p.Cash})";
                (actorDelta, actorBalance) = (delta, p.Cash);
            }
        }
        _out.WriteLine(line);
        Events.Add(new FeedEvent(KindOf(move), move.PlayerId, line, move, actorDelta, actorBalance));
        foreach (var (winLine, winner, delta, cash) in winReceipts)
        {
            _out.WriteLine(winLine);
            Events.Add(new FeedEvent(FeedKind.Win, winner, winLine,
                Delta: delta, Balance: cash, LotTier: lotBefore));
        }
        if (move is BuyResourceMove buy && _engine.State.Resources is { } resources)
        {
            var receipt = $"    {buy.Resource} now: next price {resources.NextPrice(buy.Resource)?.ToString() ?? "SOLD OUT"}"
                          + $" · in market {resources.TokensInMarket(buy.Resource)} · pool {resources.PoolOf(buy.Resource)}";
            _out.WriteLine(receipt);
            Events.Add(new FeedEvent(FeedKind.Info, "", receipt, Child: true));
        }
        NarrateMarketChanges(marketBefore, phaseBefore,
            soldTier: phaseBefore == GamePhase.Auction ? lotBefore : null);
        AnnounceProgress();
        EmitBanter();
    }

    private HashSet<int> MarketTiers()
    {
        var market = _engine.State.Market;
        return market == null
            ? new HashSet<int>()
            : market.Active.Concat(market.Future).Select(f => f.Tier).ToHashSet();
    }

    /// <summary>Market lifecycle events (purge, discount removal, rotation to reserve, Step-3
    /// release) were spec-correct but invisible — and identical narration for different rules
    /// read as a bug in the first human session. Label the cause by phase: end-of-Phase-2
    /// departures are the D1 purge of the lowest unsold; Phase-5 departures are the
    /// highest-future rotation to reserve (returns in Step 3).</summary>
    private void NarrateMarketChanges(HashSet<int> before, GamePhase phaseBefore, int? soldTier)
    {
        var after = MarketTiers();
        var gone = before.Except(after).Where(t => t != soldTier).OrderBy(t => t).ToList();
        var arrived = after.Except(before).OrderBy(t => t).ToList();
        if (gone.Count == 0 && arrived.Count == 0)
            return;
        ExplainKey? explainKey = phaseBefore switch
        {
            GamePhase.Auction when gone.Count > 0 => StepNarration.PurgeLabel().Key,
            GamePhase.Bureaucracy when gone.Count > 0 => StepNarration.RotationLabel().Key,
            _ => null,
        };
        var goneLabel = phaseBefore switch
        {
            GamePhase.Auction => StepNarration.PurgeLabel().Text,
            GamePhase.Bureaucracy => StepNarration.RotationLabel().Text,
            _ => "left the market",
        };
        var parts = new List<string>();
        if (gone.Count > 0)
            parts.Add($"tier {string.Join(", ", gone)} {goneLabel}");
        if (arrived.Count > 0)
            parts.Add($"tier {string.Join(", ", arrived)} entered the market");
        var marketLine = $"  » market: {string.Join(" · ", parts)}";
        _out.WriteLine(marketLine);
        // Purges are destruction (× rail, danger); pure arrivals are market news.
        Events.Add(new FeedEvent(gone.Count > 0 ? FeedKind.Danger : FeedKind.Market, "", marketLine,
            Explain: explainKey));
    }

    /// <summary>True when ending the turn is effectively the only sensible input: no
    /// affordable buys (and nothing stored to rearrange), or no affordable connects
    /// (first human session: "if no more affordable region or resources, end turn").</summary>
    public static bool ShouldAutoDone(GameState state, string playerId, InputKind kind)
    {
        var player = state.GetPlayer(playerId);
        return kind switch
        {
            InputKind.BuyOrDone => state.Resources != null
                && Sim.Bots.MoveCandidates.Buys(state, player).Count == 0
                && (player.Facilities.Count <= 1 || player.Facilities.All(f => f.TotalStored == 0)),
            InputKind.ConnectOrDone => false, // needs GameData for costs; handled by caller
            _ => false,
        };
    }

    private int _lastRound = 1;
    private GameStep _lastStep = GameStep.Step1;

    private void AnnounceProgress()
    {
        if (_engine.State.Step != _lastStep)
        {
            foreach (var (text, key) in StepNarration.StepBanners(_lastStep, _engine.State.Step))
            {
                _out.WriteLine(text);
                Events.Add(new FeedEvent(FeedKind.Banner, "", text, Explain: key));
            }
            _lastStep = _engine.State.Step;
        }
        if (_engine.State.Round != _lastRound && !_engine.IsGameOver)
        {
            _lastRound = _engine.State.Round;
            var rule = $"── Round {_lastRound} · Step {(int)_engine.State.Step} " + new string('─', 40);
            var order = $"  Turn order: {string.Join(" → ", _engine.State.TurnOrder)}"
                        + " (phases 3–4 run in reverse)";
            _out.WriteLine();
            _out.WriteLine(rule);
            _out.WriteLine(order);
            _out.WriteLine(StateRenderer.RoundStandings(_engine.State, _lastServed));
            Events.Add(new FeedEvent(FeedKind.Banner, "", rule));
            Events.Add(FeedEvent.Info(order));
        }
    }

    /// <summary>True when passing is the player's only legal Phase-2 turn choice (empty or
    /// unaffordable market past round 1) — the mp1 Economist sat through three rounds of
    /// pass ceremony. The move is still submitted and logged; only the prompt is skipped.</summary>
    public static bool ShouldAutoPass(GameState state, string playerId) =>
        state.Round > 1
        && Sim.Bots.MoveCandidates.Nominations(state, state.GetPlayer(playerId)).Count == 0;

    /// <summary>One human prompt-parse-submit cycle. False means quit/EOF.</summary>
    private bool HumanTurn(InputRequest pending)
    {
        if (pending.Kind == InputKind.NominateOrPass && ShouldAutoPass(_engine.State, pending.PlayerId))
        {
            SubmitNarrated(new PassMove(pending.PlayerId));
            _out.WriteLine("  (auto-pass: no facility you can nominate this round)");
            return true;
        }
        if (ShouldAutoDone(_engine.State, pending.PlayerId, pending.Kind)
            || (pending.Kind == InputKind.ConnectOrDone
                && Sim.Bots.MoveCandidates.Connections(_engine.State, _engine.Data,
                    _engine.State.GetPlayer(pending.PlayerId)).Count == 0))
        {
            SubmitNarrated(new EndTurnMove(pending.PlayerId));
            _out.WriteLine("  (auto-done: nothing affordable this turn)");
            return true;
        }
        RenderContextIfChanged(pending);
        _out.Write($"{pending.PlayerId} ({KindShort(pending.Kind)})> ");
        var line = _input.ReadLine();
        if (line == null)
            return false;

        // Seat-tagged commands (mp2 finding — "turn theft"): in multi-agent games every
        // seat shares one stdin, so a late line from seat A used to execute as seat B's
        // move. `as <seat> <command>` binds a line to its sender; a mismatch bounces
        // WITHOUT consuming the prompt. Untagged lines keep working (single human).
        if (line.TrimStart().StartsWith("as ", StringComparison.OrdinalIgnoreCase))
        {
            var rest = line.TrimStart()[3..].TrimStart();
            var space = rest.IndexOf(' ');
            var seat = space < 0 ? rest : rest[..space];
            if (!seat.Equals(pending.PlayerId, StringComparison.OrdinalIgnoreCase))
            {
                _out.WriteLine($"  ! ignored: line tagged for {seat}, but it is {pending.PlayerId}'s turn");
                return true; // re-prompt; the turn is NOT consumed
            }
            line = space < 0 ? "" : rest[(space + 1)..];
        }

        var parsed = CommandParser.Parse(line, pending, _engine.State);
        if (parsed.Error != null)
        {
            _out.WriteLine($"! {parsed.Error}");
            return true;
        }
        if (parsed.IsMeta)
            return parsed.Meta switch
            {
                MetaCommand.Quit => false,
                MetaCommand.Help => Show(StateRenderer.Help(pending.Kind)),
                MetaCommand.Board => Show(StateRenderer.Board(_engine.State)),
                MetaCommand.Market => Show(StateRenderer.FacilityMarket(_engine.State, _engine.Auction?.LotTier) + "\n\n"
                                           + StateRenderer.ResourceMarket(_engine.State, _engine.Data)),
                MetaCommand.Players => Show(StateRenderer.Players(_engine.State, _engine.Data)),
                _ => true,
            };

        try
        {
            SubmitNarrated(parsed.Move!);
            // Costs re-price as the player's own network grows mid-turn (round-2 finding:
            // a stale preview can break a tight budget) — refresh after every connect.
            if (parsed.Move is ConnectMove && !_engine.IsGameOver
                && _engine.PendingInput.PlayerId == pending.PlayerId)
                _out.WriteLine(StateRenderer.ConnectPreview(_engine.State, _engine.Data,
                    _engine.State.GetPlayer(pending.PlayerId)));
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or NotSupportedException)
        {
            _out.WriteLine($"! {e.Message}");
        }
        return true;
    }

    private bool Show(string text)
    {
        _out.WriteLine(text);
        return true;
    }

    /// <summary>Full context (banner + the phase's tables) once per (round, phase, player) —
    /// re-prompts within the same turn stay quiet; meta commands re-show on demand.</summary>
    private void RenderContextIfChanged(InputRequest pending)
    {
        // Kind is part of the key: a scrap or bid prompt arriving mid-phase must render its
        // own context (round-2 finding: the scrap guidance never showed at the prompt).
        var key = (_engine.State.Round, pending.Phase, pending.PlayerId, pending.Kind);
        if (key == _lastContext)
        {
            // Same turn, but a live auction moves under the player — keep the bid line fresh.
            if (_engine.Auction != null)
                _out.WriteLine(
                    $"  [auction] tier {_engine.Auction.LotTier} — high bid {_engine.Auction.HighBid} by {_engine.Auction.HighBidder}");
            return;
        }
        _lastContext = key;

        _out.WriteLine();
        _out.WriteLine(StateRenderer.Banner(_engine));
        _out.WriteLine(StateRenderer.TurnOrderLine(_engine));
        switch (pending.Kind)
        {
            case InputKind.NominateOrPass:
            case InputKind.BidOrPass:
                _out.WriteLine(StateRenderer.FacilityMarket(_engine.State, _engine.Auction?.LotTier));
                // Fuel prices are half of a facility's value — keep them on screen while bidding.
                _out.WriteLine(StateRenderer.ResourceMarket(_engine.State, _engine.Data));
                break;
            case InputKind.ScrapFacility:
                _out.WriteLine(StateRenderer.FacilityMarket(_engine.State, _engine.Auction?.LotTier));
                _out.WriteLine(StateRenderer.ScrapContext(_engine.State.GetPlayer(pending.PlayerId)));
                break;
            case InputKind.BuyOrDone:
                _out.WriteLine(StateRenderer.ResourceMarket(_engine.State, _engine.Data));
                break;
            case InputKind.ConnectOrDone:
                _out.WriteLine(StateRenderer.Board(_engine.State));
                _out.WriteLine(StateRenderer.ConnectPreview(_engine.State, _engine.Data,
                    _engine.State.GetPlayer(pending.PlayerId)));
                break;
            case InputKind.DeclareService:
                _out.WriteLine(StateRenderer.IncomeLadder(_engine.Data));
                break;
        }
        _out.WriteLine(StateRenderer.Players(_engine.State, _engine.Data));
        _out.WriteLine("(help lists commands; board/market/players re-show tables; quit abandons)");
    }

    internal static string FinalStandings(GameResult result)
    {
        var lines = new List<string>
        {
            "FINAL STANDINGS (served → cash → connected → tier)",
        };
        foreach (var s in result.Standings)
        {
            var marker = result.Winners.Contains(s.PlayerId) ? "★" : " ";
            lines.Add($"  {marker} {s.PlayerId,-14} served {s.RegionsServed,2} · cash {s.Cash,4}"
                      + $" · connected {s.ConnectedRegions,2} · top tier {s.HighestFacilityTier}");
        }
        lines.Add(result.Winners.Count == 1
            ? $"Winner: {result.Winners[0]}"
            : $"Shared win: {string.Join(", ", result.Winners)}");
        return string.Join(Environment.NewLine, lines);
    }

    private static string KindShort(InputKind kind) => kind switch
    {
        InputKind.NominateOrPass => "nominate/pass",
        InputKind.BidOrPass => "bid/pass",
        InputKind.ScrapFacility => "scrap",
        InputKind.BuyOrDone => "buy/done",
        InputKind.ConnectOrDone => "connect/done",
        InputKind.DeclareService => "serve",
        _ => kind.ToString(),
    };
}
