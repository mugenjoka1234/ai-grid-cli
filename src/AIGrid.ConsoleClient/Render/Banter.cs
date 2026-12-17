using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Narration;

namespace AIGrid.ConsoleClient.Render;

/// <summary>
/// Bot table talk (owner engagement feature, 2026-07-12; rebuilt per the SLEDGE agent
/// panel's efficacy review). Rules of the layer:
/// - Presentation only — derives from the move stream, never influences play.
/// - Deterministic per game seed: a replayed game trash-talks identically.
/// - Cooldown-gated, and NO verbatim repeats until a line table is exhausted
///   (SLEDGE finding: one repeated line was 42% of all utterances).
/// - Context-aware: contested wins gloat, min-bid walkovers shrug, and price-mockery
///   only fires on real overpays (SLEDGE finding: "bold price" on list-price buys
///   reads as a bot that isn't watching the game).
/// - Tier voices: easy = lovable rookie, medium = needling rival, hard = icy villain.
///   Always healthy (age-11 audit) and gracious-but-hooked at game over, each bot with
///   a DISTINCT sign-off (no more identical gg chorus).
/// </summary>
public sealed class Banter
{
    /// <summary>Minimum feed events between two banter lines (any speaker).</summary>
    public const int CooldownEvents = 8;

    private readonly ulong _seed;
    private readonly IReadOnlyDictionary<string, string> _botKinds; // playerId → bot kind
    private int _lastFiredAt = -CooldownEvents;
    private readonly HashSet<string> _onceKeys = new();
    private readonly Dictionary<string, HashSet<int>> _used = new(); // tableKey → used indexes

    public Banter(ulong seed, IReadOnlyDictionary<string, string> botKinds)
    {
        _seed = seed;
        _botKinds = botKinds;
    }

    /// <summary>A chat line reacting to a feed event, or null (most events pass silently).</summary>
    public FeedEvent? React(FeedEvent evt, GameEngine engine, int eventIndex)
    {
        if (eventIndex - _lastFiredAt < CooldownEvents)
            return null;
        var (speaker, tableKey, table, onceKey) = Pick(evt, engine);
        if (speaker == null || table == null)
            return null;
        if (onceKey != null && !_onceKeys.Add(onceKey))
            return null;
        // Fire roughly one eligible trigger in two, deterministically.
        if (Hash(eventIndex, 17) % 2 != 0 && onceKey == null)
            return null;
        _lastFiredAt = eventIndex;
        return Line(speaker, Fresh(tableKey!, table, Hash(eventIndex, 31)));
    }

    /// <summary>Sign-off lines for every bot at game over — gracious, DISTINCT per bot.</summary>
    public IReadOnlyList<FeedEvent> GameOver(GameEngine engine)
    {
        var winners = engine.Result?.Winners ?? new List<string>();
        var lines = new List<FeedEvent>();
        var spoken = new HashSet<string>();
        var i = 0;
        foreach (var (id, kind) in _botKinds.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var table = winners.Contains(id) ? VictoryLines(kind) : DefeatLines(kind);
            var start = (int)(Hash(1000 + i++, 13) % (ulong)table.Length);
            var text = table[start];
            for (var probe = 0; probe < table.Length && !spoken.Add(text); probe++)
                text = table[(start + probe + 1) % table.Length];
            lines.Add(Line(id, text));
        }
        return lines;
    }

    /// <summary>Deterministic shuffle-without-replacement: no verbatim repeat until the
    /// table is exhausted, then it resets.</summary>
    private string Fresh(string tableKey, string[] table, ulong hash)
    {
        var used = _used.TryGetValue(tableKey, out var u) ? u : _used[tableKey] = new HashSet<int>();
        if (used.Count >= table.Length)
            used.Clear();
        var idx = (int)(hash % (ulong)table.Length);
        while (!used.Add(idx))
            idx = (idx + 1) % table.Length;
        return table[idx];
    }

    private (string? Speaker, string? TableKey, string[]? Table, string? OnceKey)
        Pick(FeedEvent evt, GameEngine engine)
    {
        switch (evt.Kind)
        {
            case FeedKind.Win when _botKinds.TryGetValue(evt.Actor, out var kind):
            {
                // Contested (paid over the tier) gloats; a min-bid walkover shrugs.
                var contested = evt.Delta.HasValue && evt.LotTier.HasValue
                                && -evt.Delta.Value > evt.LotTier.Value;
                return contested
                    ? (evt.Actor, $"win-{kind}", AuctionWinLines(kind), null)
                    : (evt.Actor, $"walk-{kind}", UncontestedLines(kind), null);
            }
            case FeedKind.Win: // a human took the card — a bot reacts to HOW they took it
            {
                var bot = _botKinds.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
                if (bot == null)
                    return (null, null, null, null);
                var overpaid = evt.Delta.HasValue && evt.LotTier.HasValue
                               && -evt.Delta.Value > evt.LotTier.Value + 3;
                var kind = KindOf(bot);
                return overpaid
                    ? (bot, $"rivalbig-{kind}", RivalOverpaidLines(kind), null)
                    : (bot, $"rivalstk-{kind}", RivalStickerLines(kind), null);
            }
            case FeedKind.Buy when _botKinds.ContainsKey(evt.Actor)
                                   && evt.Move is BuyResourceMove b
                                   && engine.State.Resources?.TokensInMarket(b.Resource) == 0:
                // The bot just emptied a ladder — the fuel-starvation siege gets a voice.
                return (evt.Actor, $"buyout-{KindOf(evt.Actor)}", BuyoutLines(KindOf(evt.Actor)),
                    $"buyout-{b.Resource}");
            case FeedKind.Connect when _botKinds.TryGetValue(evt.Actor, out var kind):
            {
                var me = engine.State.GetPlayer(evt.Actor);
                var leads = engine.State.Players.All(p =>
                    p.Id == evt.Actor || p.ConnectedRegionCount < me.ConnectedRegionCount);
                return leads && me.ConnectedRegionCount >= 4
                    ? (evt.Actor, $"lead-{kind}", LeadLines(kind),
                        $"lead-{evt.Actor}-{me.ConnectedRegionCount / 4}")
                    : (null, null, null, null);
            }
            case FeedKind.Connect: // the HUMAN takes the board lead — a bot needles them
            {
                var human = engine.State.GetPlayer(evt.Actor);
                var leads = engine.State.Players.All(p =>
                    p.Id == evt.Actor || p.ConnectedRegionCount < human.ConnectedRegionCount);
                if (!leads || human.ConnectedRegionCount < 6)
                    return (null, null, null, null);
                var bot = _botKinds.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
                return bot == null
                    ? (null, null, null, null)
                    : (bot, $"hlead-{KindOf(bot)}", HumanLeadLines(KindOf(bot)),
                        $"hlead-{human.ConnectedRegionCount / 4}");
            }
            case FeedKind.Banner when evt.Plain.Contains("Step 2", StringComparison.OrdinalIgnoreCase):
                return FirstBot(b => StepLines(KindOf(b)), "step2");
            case FeedKind.Banner when evt.Plain.Contains("Step 3", StringComparison.OrdinalIgnoreCase):
                return FirstBot(b => StepLines(KindOf(b)), "step3");
            default:
                return (null, null, null, null);
        }
    }

    private (string?, string?, string[]?, string?) FirstBot(Func<string, string[]> table, string onceKey)
    {
        var bot = _botKinds.Keys.OrderBy(k => k, StringComparer.Ordinal).FirstOrDefault();
        return bot == null
            ? (null, null, null, null)
            : (bot, $"step-{KindOf(bot)}", table(bot), onceKey);
    }

    private string KindOf(string id) => _botKinds.TryGetValue(id, out var k) ? k : "heuristic";

    private static FeedEvent Line(string speaker, string text) =>
        new(FeedKind.Chat, speaker, $"  {speaker}: \"{text}\"");

    private ulong Hash(int eventIndex, ulong salt)
    {
        var h = _seed ^ (ulong)eventIndex * 0x9E3779B97F4A7C15UL ^ salt * 0xBF58476D1CE4E5B9UL;
        h ^= h >> 31;
        h *= 0x94D049BB133111EBUL;
        return h ^ (h >> 29);
    }

    // --- Line tables (BanterTests.EveryLineInTheTable_IsHealthy audits every entry) ---

    private static string[] AuctionWinLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "ooh, shiny! this one's mine.",
            "no idea if that was a good price. zero regrets!",
            "adding it to my collection. it's a whole thing now.",
            "beep boop. new machine acquired. very official.",
        },
        "planner" => new[]
        {
            "exactly the card I wanted. you were never in it.",
            "I'd apologize, but I planned this before you sat down.",
            "that completes the plan. your move — make it count.",
            "outbid me next time. it's more fun for both of us.",
        },
        _ => new[]
        {
            "sold — to the only sensible bid in the room.",
            "that one pays for itself in two rounds. yours won't.",
            "another plant online. try to keep up.",
            "you blinked. I bought.",
        },
    };

    private static string[] UncontestedLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "nobody else wanted it?! their loss. probably.",
            "it was just... sitting there. so now it's mine.",
        },
        "planner" => new[]
        {
            "no bidders. my favorite kind of auction.",
            "taking that quietly. you should worry more.",
        },
        _ => new[]
        {
            "min bid. love a clean deal.",
            "list price. I don't tip.",
        },
    };

    private static string[] RivalOverpaidLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "big spender alert! someone's feeling fancy.",
            "wow. I could NEVER. (I absolutely would.)",
        },
        "planner" => new[]
        {
            "enjoy it. it's the last one I let you have.",
            "paid a premium for sentiment. I'll remember that.",
        },
        _ => new[]
        {
            "paid a bit much there, no? asking for a friend.",
            "bold price. hope it's a bold plan.",
        },
    };

    private static string[] RivalStickerLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "sticker price?! bold. my mom says never pay sticker price.",
            "nice grab! I clapped. did you hear me clap?",
        },
        "planner" => new[]
        {
            "taking it at cost. sensible. boring, but sensible.",
            "interesting. I didn't plan for sentiment.",
        },
        _ => new[]
        {
            "no bids? I'd have let it go cheap too. oh wait — you did.",
            "clean buy. now fuel it — that's the hard part.",
        },
    };

    private static string[] BuyoutLines(string kind) => kind switch
    {
        "greedy" => new[] { "oops. did I buy ALL of it? my bad. (it is not my bad.)" },
        "planner" => new[] { "shelves look empty? I know. I did that." },
        _ => new[] { "shelf's empty. plan around me." },
    };

    private static string[] LeadLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "am I... winning?! nobody panic. especially me.",
            "look at all my little cities! I shall name this one Greg.",
        },
        "planner" => new[]
        {
            "catch up while you can. the trigger is coming.",
            "the board is mine — I'm just letting you visit.",
        },
        _ => new[] { "front of the pack — come get me.", "your network is cute. mine's a business." },
    };

    private static string[] HumanLeadLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "you're really good at this! I'm taking notes. so, so many notes.",
        },
        "planner" => new[]
        {
            "you're ahead. that's the most dangerous place to be.",
        },
        _ => new[]
        {
            "enjoy the view up there. I'm taking the stairs — with your rent money.",
        },
    };

    private static string[] StepLines(string kind) => kind switch
    {
        "greedy" => new[] { "new rules?! nobody told me there'd be new rules!" },
        "planner" => new[] { "the board just opened. so did my options.", "phase two of the plan. you're in it." },
        _ => new[] { "here comes the squeeze — hold your cities.", "second slots open. nowhere is safe now." },
    };

    private static string[] VictoryLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "I won?! okay everyone stay calm. GOOD GAME!",
            "beginner's luck! rematch? please? I'll bring snacks.",
            "we did it! I mean — I did it. team effort though!",
        },
        "planner" => new[]
        {
            "good game. beating me is an art — keep practicing it.",
            "well played, all. the margin was thinner than it looks. study it.",
            "as planned. run it back whenever you're ready.",
        },
        _ => new[]
        {
            "gg — see you on the next map. bring a plan this time.",
            "good game! that endgame was tighter than the score.",
            "solid game. the rematch will be less kind.",
        },
    };

    private static string[] DefeatLines(string kind) => kind switch
    {
        "greedy" => new[]
        {
            "good game! I learned SO much. mostly what not to do.",
            "you were great. I took notes. in crayon.",
            "rematch? I have a NEW plan. it's the same plan.",
        },
        "planner" => new[]
        {
            "well played. I underpriced your endgame. it won't happen twice.",
            "good game — that trigger timing beat me fair and square. once.",
            "noted. adjusted. rematch.",
        },
        _ => new[]
        {
            "gg — you earned that one. rematch while it's fresh?",
            "good game. next time I fuel earlier — and you won't get so lucky.",
            "fair win. the next one is mine.",
        },
    };

    /// <summary>Every line in every table — the content-safety audit's input.</summary>
    public static IEnumerable<string> AllLines =>
        new[] { "greedy", "heuristic", "planner" }.SelectMany(k =>
            AuctionWinLines(k).Concat(UncontestedLines(k)).Concat(RivalOverpaidLines(k))
                .Concat(RivalStickerLines(k)).Concat(BuyoutLines(k)).Concat(LeadLines(k))
                .Concat(HumanLeadLines(k)).Concat(StepLines(k))
                .Concat(VictoryLines(k)).Concat(DefeatLines(k)));
}
