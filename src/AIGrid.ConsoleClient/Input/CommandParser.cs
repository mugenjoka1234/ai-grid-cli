using AIGrid.Core.Engine;
using AIGrid.Core.Model;
using AIGrid.Sim.Bots;

namespace AIGrid.ConsoleClient.Input;

/// <summary>A prompt command that isn't a game move: redisplay something, ask for help, or quit.</summary>
public enum MetaCommand
{
    Help,
    Board,
    Market,
    Players,
    Quit,
}

/// <summary>Outcome of parsing one line: exactly one of a Move, a MetaCommand, or an error.</summary>
public sealed class ParseResult
{
    private ParseResult(Move? move, MetaCommand? meta, string? error)
    {
        Move = move;
        Meta = meta;
        Error = error;
    }

    public Move? Move { get; }
    public MetaCommand? Meta { get; }
    public string? Error { get; }

    public bool IsMove => Move != null;
    public bool IsMeta => Meta != null;

    public static ParseResult OfMove(Move move) => new(move, null, null);
    public static ParseResult OfMeta(MetaCommand meta) => new(null, meta, null);
    public static ParseResult Fail(string error) => new(null, null, error);
}

/// <summary>
/// Turns one line of player input into a Move for the engine (or a meta command / error).
/// Only *shape* is validated here — affordability, turn legality, etc. stay with the engine,
/// which throws a human-readable message the loop shows before re-prompting.
/// </summary>
public static class CommandParser
{
    public static ParseResult Parse(string input, InputRequest request, GameState state)
    {
        // The parser must never throw on hostile input (round-1 Breaker finding: zero/negative
        // counts reached Core move ctors and crashed the client). Guards below catch the known
        // cases; this catch-all keeps any future gap from killing the session.
        try
        {
            return ParseCore(input, request, state);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            return ParseResult.Fail($"Invalid input: {e.Message}");
        }
    }

    private static ParseResult ParseCore(string input, InputRequest request, GameState state)
    {
        // Commas are separators everywhere ("serve 16,24" — first human session typed them).
        var words = input.Replace(',', ' ').Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
            return ParseResult.Fail("Type a command ('help' lists them).");

        var verb = words[0].ToLowerInvariant();
        var meta = verb switch
        {
            "help" or "?" => MetaCommand.Help,
            "board" => MetaCommand.Board,
            "market" => MetaCommand.Market,
            "players" => MetaCommand.Players,
            "quit" or "exit" => MetaCommand.Quit,
            _ => (MetaCommand?)null,
        };
        if (meta != null)
            return ParseResult.OfMeta(meta.Value);

        var player = request.PlayerId;
        return request.Kind switch
        {
            InputKind.NominateOrPass => verb switch
            {
                "nominate" or "n" => Int(words, 1, "tier")
                    .Map(tier => (Move)new NominateMove(player, tier)),
                "pass" or "p" => ParseResult.OfMove(new PassMove(player)),
                _ => Unknown(verb, "nominate <tier> | pass"),
            },
            InputKind.BidOrPass => verb switch
            {
                "bid" or "b" => Int(words, 1, "amount").Map(amount => amount < 1
                    ? ParseResult.Fail("A bid must be a positive amount.")
                    : ParseResult.OfMove(new BidMove(player, amount))),
                "pass" or "p" => ParseResult.OfMove(new PassBidMove(player)),
                _ => Unknown(verb, "bid <amount> | pass"),
            },
            InputKind.ScrapFacility => verb switch
            {
                "scrap" or "s" => ParseScrap(words, player),
                _ => Unknown(verb, "scrap <tier> [move <count> <resource> <toTier>]..."),
            },
            InputKind.BuyOrDone => verb switch
            {
                "buy" => ParseBuy(words, player, state),
                "move" or "m" => ParseRearrange(words, player),
                "done" or "d" => ParseResult.OfMove(new EndTurnMove(player)),
                _ => Unknown(verb, "buy <count> <resource> <tier> | move <count> <resource> <from> <to> | done"),
            },
            InputKind.ConnectOrDone => verb switch
            {
                "connect" or "c" => ParseConnect(words, player, state),
                "done" or "d" => ParseResult.OfMove(new EndTurnMove(player)),
                _ => Unknown(verb, "connect <region> | done"),
            },
            InputKind.DeclareService => verb switch
            {
                "serve" => ParseServe(words, player, state),
                _ => Unknown(verb, "serve <tier> [<tier>...] | serve none"),
            },
            _ => ParseResult.Fail($"No input is accepted right now ({request.Kind})."),
        };
    }

    private static ParseResult ParseScrap(string[] words, string player)
    {
        var tier = Int(words, 1, "tier");
        if (tier.Error != null)
            return tier.Fail!;

        var transfers = new List<ResourceTransfer>();
        var i = 2;
        while (i < words.Length)
        {
            if (!words[i].Equals("move", StringComparison.OrdinalIgnoreCase))
                return ParseResult.Fail(
                    $"Expected 'move <count> <resource> <toTier>' at '{words[i]}'.");
            if (i + 3 >= words.Length)
                return ParseResult.Fail("Each transfer needs: move <count> <resource> <toTier>.");
            if (!int.TryParse(words[i + 1], out var count) || count < 1)
                return ParseResult.Fail($"Transfer count must be a positive number (got '{words[i + 1]}').");
            var resource = ResolveResource(words[i + 2]);
            if (resource == null)
                return ParseResult.Fail($"Unknown resource '{words[i + 2]}' (electricity/water/chips/bandwidth).");
            if (!int.TryParse(words[i + 3], out var toTier))
                return ParseResult.Fail($"'{words[i + 3]}' is not a number (destination tier).");
            transfers.Add(new ResourceTransfer(toTier, resource.Value, count));
            i += 4;
        }
        return ParseResult.OfMove(new ScrapMove(player, tier.Value, transfers));
    }

    private static ParseResult ParseBuy(string[] words, string player, GameState state)
    {
        if (words.Length < 3)
            return ParseResult.Fail("Usage: buy <count> <resource> [facilityTier].");
        if (!int.TryParse(words[1], out var count) || count < 1)
            return ParseResult.Fail($"Count must be a positive number (got '{words[1]}').");
        var resource = ResolveResource(words[2]);
        if (resource == null)
            return ParseResult.Fail($"Unknown resource '{words[2]}' (electricity/water/chips/bandwidth).");
        int tier;
        if (words.Length >= 4)
        {
            if (!int.TryParse(words[3], out tier))
                return ParseResult.Fail($"'{words[3]}' is not a number (facility tier).");
        }
        else
        {
            // Tier omitted: route to the player's facility that accepts this resource with the
            // most room, preferring one still short of a full activation (first human session:
            // "no point choosing" — usually true, so make it optional).
            var target = state.GetPlayer(player).Facilities
                .Where(f => f.Fuel.Accepts(resource.Value) && f.TotalStored < f.StorageLimit)
                .OrderBy(f => f.TotalStored >= f.Consumption)
                .ThenByDescending(f => f.StorageLimit - f.TotalStored)
                .FirstOrDefault();
            if (target == null)
                return ParseResult.Fail(
                    $"No facility of yours can store {resource.Value} right now — buy <count> <resource> <facilityTier> to place explicitly.");
            tier = target.Tier;
        }
        return ParseResult.OfMove(new BuyResourceMove(player, resource.Value, count, tier));
    }

    private static ParseResult ParseRearrange(string[] words, string player)
    {
        if (words.Length < 5)
            return ParseResult.Fail("Usage: move <count> <resource> <fromTier> <toTier>.");
        if (!int.TryParse(words[1], out var count) || count < 1)
            return ParseResult.Fail($"Count must be a positive number (got '{words[1]}').");
        var resource = ResolveResource(words[2]);
        if (resource == null)
            return ParseResult.Fail($"Unknown resource '{words[2]}' (electricity/water/chips/bandwidth).");
        if (!int.TryParse(words[3], out var from) || !int.TryParse(words[4], out var to))
            return ParseResult.Fail("From/to facility tiers must be numbers.");
        return ParseResult.OfMove(new RearrangeMove(player, from, to, resource.Value, count));
    }

    private static ParseResult ParseConnect(string[] words, string player, GameState state)
    {
        if (words.Length < 2)
            return ParseResult.Fail("Usage: connect <region>.");
        var query = words[1].ToLowerInvariant();
        var exact = state.Graph.Regions.FirstOrDefault(r => r.Id == query);
        if (exact != null)
            return ParseResult.OfMove(new ConnectMove(player, exact.Id));

        var matches = state.Graph.Regions
            .Where(r => r.Id.StartsWith(query, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Id)
            .OrderBy(id => id)
            .ToList();
        return matches.Count switch
        {
            0 => ParseResult.Fail($"No region matches '{query}' — 'board' lists them."),
            1 => ParseResult.OfMove(new ConnectMove(player, matches[0])),
            _ => ParseResult.Fail($"'{query}' is ambiguous: {string.Join(", ", matches)}."),
        };
    }

    private static ParseResult ParseServe(string[] words, string player, GameState state)
    {
        if (words.Length == 1 || (words.Length == 2 && words[1].Equals("none", StringComparison.OrdinalIgnoreCase)))
            return ParseResult.OfMove(new ServeMove(player));

        var owned = state.GetPlayer(player).Facilities;
        var activations = new List<FacilityActivation>();
        foreach (var word in words.Skip(1))
        {
            if (!int.TryParse(word, out var tier))
                return ParseResult.Fail($"'{word}' is not a facility tier.");
            var facility = owned.FirstOrDefault(f => f.Tier == tier);
            if (facility == null)
                return ParseResult.Fail($"You don't own facility tier {tier}.");
            // Hybrids get the shared auto-mix (richer-stocked fuel first); others need no mix.
            activations.Add(MoveCandidates.ActivationFor(facility));
        }
        return ParseResult.OfMove(new ServeMove(player, activations));
    }

    /// <summary>Case-insensitive prefix match over the four resource names.</summary>
    private static ResourceType? ResolveResource(string word)
    {
        var matches = Enum.GetValues<ResourceType>()
            .Where(r => r.ToString().StartsWith(word, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count == 1 ? matches[0] : null;
    }

    private static ParseResult Unknown(string verb, string usage) =>
        ParseResult.Fail($"Unknown command '{verb}' here. Options: {usage} (or help/board/market/players/quit).");

    // Small helper so single-int commands read declaratively above.
    private readonly struct IntArg
    {
        public IntArg(int value, ParseResult? fail)
        {
            Value = value;
            Fail = fail;
        }

        public int Value { get; }
        public ParseResult? Fail { get; }
        public string? Error => Fail?.Error;

        public ParseResult Map(Func<int, Move> make) => Fail ?? ParseResult.OfMove(make(Value));

        public ParseResult Map(Func<int, ParseResult> make) => Fail ?? make(Value);
    }

    private static IntArg Int(string[] words, int index, string what)
    {
        if (words.Length <= index)
            return new IntArg(0, ParseResult.Fail($"Missing {what} — usage: {words[0]} <{what}>."));
        if (!int.TryParse(words[index], out var value))
            return new IntArg(0, ParseResult.Fail($"'{words[index]}' is not a number ({what})."));
        return new IntArg(value, null);
    }
}
