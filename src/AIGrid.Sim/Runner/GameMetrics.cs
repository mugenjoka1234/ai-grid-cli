using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Runner;

/// <summary>One facility sold at auction: when, what, for how much, to whom.</summary>
public sealed record AuctionSale(int Round, int Tier, int Price, string Buyer);

/// <summary>One player's position at the end of a round.</summary>
public sealed record RoundSample(int Round, string PlayerId, int Cash, int ConnectedRegions, int Facilities);

/// <summary>A resource ladder's cheapest price at the end of a round (0 = sold out).</summary>
public sealed record PriceSample(int Round, ResourceType Resource, int NextPrice);

/// <summary>
/// Everything the design plan asks to record per game: outcome, length, per-round
/// player curves, resource price trajectories, auction sale prices, step-transition timing,
/// and end-trigger vs. winner divergence.
/// </summary>
public sealed class GameMetrics
{
    public ulong Seed { get; set; }
    public int PlayerCount { get; set; }

    /// <summary>False when the round/move cap was hit — a termination failure worth counting.</summary>
    public bool Completed { get; set; }

    public int Rounds { get; set; }
    public int Moves { get; set; }

    public List<string> Winners { get; set; } = new();
    public List<PlayerStanding> Standings { get; set; } = new();

    /// <summary>playerId → bot kind, so aggregate analysis can slice results by policy.</summary>
    public Dictionary<string, string> BotByPlayer { get; set; } = new();

    public int? Step2Round { get; set; }
    public int? Step3Round { get; set; }

    /// <summary>Players at/above the end-game threshold when the game ended.</summary>
    public List<string> TriggerPlayers { get; set; } = new();

    /// <summary>Did a trigger-er win? (the rules's "is the trigger a weapon or a formality" question.)</summary>
    public bool? TriggerWon { get; set; }

    public List<AuctionSale> AuctionSales { get; set; } = new();
    public List<RoundSample> RoundCurves { get; set; } = new();
    public List<PriceSample> PriceCurves { get; set; } = new();
}
