using AIGrid.ConsoleClient.Guidance;
using AIGrid.ConsoleClient.HotSeat;
using AIGrid.Core.Data;
using AIGrid.Sim.Bots;

// AI Grid text hot-seat client (the design plan).
//   dotnet run                               interactive setup (players, difficulty, seed)
//   dotnet run -- human,planner              explicit seats: you + the strong bot
//   dotnet run -- human,human,greedy         hot-seat pair + an easy bot
//   dotnet run -- planner,planner --seed 42  all-bot spectator game
string? seatsArg = null;
ulong? seed = null;
var plain = false;
var paceMs = 650;
var resume = false;
var banter = false;
string? mapArg = null;
string? coachArg = null;
var tutorial = false;
var savePath = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".aigrid", "current-game.log");
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seed" when i + 1 < args.Length && ulong.TryParse(args[i + 1], out var s):
            seed = s;
            i++;
            break;
        case "--plain":
            plain = true;
            break;
        case "--fast":
            paceMs = 0;
            break;
        case "--resume":
            resume = true;
            break;
        case "--map" when i + 1 < args.Length:
            mapArg = args[++i].ToLowerInvariant();
            break;
        case "--coach" when i + 1 < args.Length:
            coachArg = args[++i].ToLowerInvariant();
            break;
        case "--tutorial":
            tutorial = true;
            break;
        case "--banter":
            banter = true;
            break;
        case "--help" or "-h":
            Console.WriteLine("usage: AIGrid.ConsoleClient [seat,seat,...] [--seed N] [--plain] [--resume]");
            Console.WriteLine($"  seats: human | {string.Join(" | ", BotFactory.Kinds)}  (2–6 seats)");
            Console.WriteLine("  no seat argument → interactive setup; --plain = line-mode (pipes/agents)");
            Console.WriteLine("  --resume = continue the last unfinished game (auto-saved every move)");
            Console.WriteLine("  --tutorial = guided first game (primer + coach, medium bot)");
            Console.WriteLine("  --coach full|tips|off|reset = guidance level (default fades over your first games)");
            Console.WriteLine("  --map <id> = board to play on (see the setup wizard for the list)");
            return 0;
        default:
            seatsArg = args[i];
            break;
    }
}

// --resume restores the last unfinished game from the auto-save (seed + seats + moves).
List<AIGrid.Core.Engine.Move>? replayMoves = null;
if (resume)
{
    if (!File.Exists(savePath))
    {
        Console.Error.WriteLine($"No unfinished game to resume ({savePath} not found).");
        return 1;
    }
    var saved = SaveLog.Load(savePath);
    seed = saved.Seed;
    seatsArg = string.Join(",", saved.Seats);
    mapArg = saved.MapId;
    replayMoves = saved.Moves.ToList();
    Console.WriteLine($"Resuming: {saved.Seats.Count} seats on '{saved.MapId}', {saved.Moves.Count} moves replayed.");
}

var profilePath = PlayerProfile.DefaultPath;
var profile = PlayerProfile.Load(profilePath);
if (coachArg == "reset")
{
    profile = new PlayerProfile();
    profile.Save(profilePath);
    Console.WriteLine("Guidance profile reset — next game gets the full coach.");
}
CoachLevel? coachLevel = coachArg switch
{
    "full" => CoachLevel.Full,
    "tips" => CoachLevel.Tips,
    "off" => CoachLevel.Off,
    _ => null,
};
if (tutorial)
{
    // The guided preset (the onboarding design): a fairer teacher than hard mode.
    seatsArg ??= "human,heuristic";
    coachLevel = CoachLevel.Full;
}

// Interactive setup when no seat spec was given on a real console (first human session:
// "I didn't get an option to choose how many bot players there were" + difficulty choice).
if (seatsArg == null && !Console.IsInputRedirected)
{
    var humans = AskInt("How many human players? (1-5)", 1, 5);
    var bots = AskInt($"How many bot opponents? ({Math.Max(2 - humans, 0)}-{6 - humans})",
        Math.Max(2 - humans, 0), 6 - humans);
    var kind = "planner";
    if (bots > 0)
    {
        Console.Write("Difficulty — (e)asy, (m)edium, (h)ard [h]: ");
        kind = (Console.ReadLine()?.Trim().ToLowerInvariant()) switch
        {
            "e" or "easy" => "greedy",
            "m" or "medium" => "heuristic",
            _ => "planner",
        };
    }
    seatsArg = string.Join(",",
        Enumerable.Repeat("human", humans).Concat(Enumerable.Repeat(kind, bots)));
    if (coachLevel == null)
    {
        // The derived default follows the fade ladder — a veteran just hits Enter.
        var def = profile.DerivedLevel switch
        {
            CoachLevel.Full => "g", CoachLevel.Tips => "t", _ => "n",
        };
        Console.Write($"Guidance — (g)uided, (t)ips only, (n)one [{def}]: ");
        var pick = Console.ReadLine()?.Trim().ToLowerInvariant();
        coachLevel = (string.IsNullOrEmpty(pick) ? def : pick) switch
        {
            "g" or "guided" => CoachLevel.Full,
            "t" or "tips" => CoachLevel.Tips,
            _ => CoachLevel.Off,
        };
    }
}
seatsArg ??= "human,planner";

var seats = seatsArg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var valid = BotFactory.Kinds.Append("human").ToHashSet();
if (seats.Length is < 2 or > 6 || seats.Any(s => !valid.Contains(s.ToLowerInvariant())))
{
    Console.Error.WriteLine($"Bad seat spec '{seatsArg}' — need 2–6 of: human, {string.Join(", ", BotFactory.Kinds)}.");
    return 1;
}

var dataJson = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "game-data.json"));
var availableMaps = GameData.ListMaps(dataJson);
if (mapArg == null && !Console.IsInputRedirected && !plain)
{
    // Curated map choice (the map plan): originals first, .
    var ordered = availableMaps.OrderBy(m => m.DevBaseline).ToList();
    Console.WriteLine("Which map?");
    for (var i = 0; i < ordered.Count; i++)
        Console.WriteLine($"  {i + 1}. {ordered[i].Name} — {ordered[i].Blurb}");
    Console.Write($"Map (1-{ordered.Count}) [1]: ");
    var pick = int.TryParse(Console.ReadLine(), out var n) && n >= 1 && n <= ordered.Count ? n : 1;
    mapArg = ordered[pick - 1].Id;
}
mapArg ??= "uscorridor"; // pipes/tests and all default board
if (availableMaps.All(m => m.Id != mapArg))
{
    Console.Error.WriteLine($"Unknown map '{mapArg}' — available: {string.Join(", ", availableMaps.Select(m => m.Id))}.");
    return 1;
}
var data = GameData.FromJson(dataJson, mapArg);
var actualSeed = seed ?? (ulong)Environment.TickCount64;
Console.WriteLine($"AI Grid — text hot-seat prototype · map {data.MapName} · seats [{string.Join(", ", seats)}] · seed {actualSeed}");
Console.WriteLine("(replay any game exactly by passing the same seed and seats)");

// Rich TUI on a real console; plain line-mode when piped (tests, agent driver) or --plain.
if (plain || Console.IsInputRedirected || Console.IsOutputRedirected)
{
    var plainLoop = GameLoop.Create(data, seats, actualSeed, Console.In, Console.Out);
    if (banter)
        plainLoop.Banter = new AIGrid.ConsoleClient.Render.Banter(actualSeed,
            plainLoop.Bots.ToDictionary(kv => kv.Key, kv => kv.Value.Kind));
    var result = plainLoop.Run();
    return result == null ? 130 : 0;
}
// Terminal citizenship: the TUI lives on the alternate screen buffer and the player's
// terminal is restored on EVERY exit path — normal end, quit, Ctrl-C, crash.
AIGrid.Core.Engine.GameResult? tuiResult;
Console.CancelKeyPress += (_, _) => AIGrid.ConsoleClient.Tui.TerminalSession.Exit(Console.Out);
// Crash-only persistence: every move appends to the save log; --resume replays it.
var saveLog = resume ? SaveLog.Open(savePath) : SaveLog.Start(savePath, actualSeed, seats, mapArg);
AIGrid.ConsoleClient.Tui.TerminalSession.Enter(Console.Out);
try
{
    tuiResult = AIGrid.ConsoleClient.Tui.TuiGameLoop
        .Create(data, seats, actualSeed, paceMs, saveLog, replayMoves,
            profile, profilePath, coachLevel).Run();
}
finally
{
    AIGrid.ConsoleClient.Tui.TerminalSession.Exit(Console.Out);
}
if (tuiResult != null)
    Console.WriteLine(GameLoop.FinalStandings(tuiResult)); // survives on the main buffer
return tuiResult == null ? 130 : 0;

static int AskInt(string prompt, int min, int max)
{
    while (true)
    {
        Console.Write($"{prompt}: ");
        if (int.TryParse(Console.ReadLine(), out var n) && n >= min && n <= max)
            return n;
        Console.WriteLine($"  Enter a number between {min} and {max}.");
    }
}
