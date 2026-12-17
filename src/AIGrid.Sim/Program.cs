using AIGrid.Core.Data;
using AIGrid.Sim.Runner;

// AIGrid.Sim — headless batch simulator (the design plan).
// Usage:
//   dotnet run --project core/AIGrid.Sim -- --players 4 --bots greedy,heuristic --games 1000 \
//       --seed 42 --out sim-out/4p --curves
// Bot kinds cycle across seats when fewer kinds than players are given.

var config = new SimConfig();
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--players": config.Players = int.Parse(args[++i]); break;
        case "--bots": config.Bots = args[++i].Split(',').Select(b => b.Trim()).ToList(); break;
        case "--games": config.Games = int.Parse(args[++i]); break;
        case "--seed": config.Seed = ulong.Parse(args[++i]); break;
        case "--out": config.OutDir = args[++i]; break;
        case "--curves": config.Curves = true; break;
        case "--round-cap": config.RoundCap = int.Parse(args[++i]); break;
        case "--map": config.MapId = args[++i]; break;
        default:
            Console.Error.WriteLine($"Unknown argument '{args[i]}'.");
            return 1;
    }
}

var dataPath = Path.Combine(AppContext.BaseDirectory, "game-data.json");
var data = GameData.FromJson(File.ReadAllText(dataPath), config.MapId);

Console.WriteLine($"AI Grid sim: {config.Games} games, {config.Players} players, " +
                  $"bots [{string.Join(", ", config.Bots)}], seed {config.Seed} → {config.OutDir}");
var started = DateTime.UtcNow;
var summaryPath = SimBattery.Run(data, config, Console.WriteLine);
Console.WriteLine($"Done in {(DateTime.UtcNow - started).TotalSeconds:F1}s.");
Console.WriteLine(File.ReadAllText(summaryPath));
return 0;
