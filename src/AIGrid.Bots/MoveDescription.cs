using System.Linq;
using AIGrid.Core.Engine;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// The single canonical one-line narration of a submitted `Move` — consumed by the CLI
    /// feed (`StateRenderer`), the graphical feed (`the graphical session`), and (a later phase) `Coach.Hint` and
    /// the ghost-highlight, so all four surfaces describe a move identically (the coaching layer,
    /// the rules feasibility-G). `StateRenderer.Describe`'s wording is canonical (playtested CLI
    /// wording); `the graphical session.Describe` had drifted slightly and now delegates here.
    /// </summary>
    public static class MoveDescription
    {
        public static string Of(Move move) => move switch
        {
            NominateMove m => $"{m.PlayerId} nominates tier {m.Tier} for auction",
            BidMove m => $"{m.PlayerId} bids {m.Amount}",
            PassBidMove m => $"{m.PlayerId} passes on this auction",
            PassMove m => $"{m.PlayerId} passes (no facility this round)",
            ScrapMove m => $"{m.PlayerId} scraps tier {m.TierToScrap}"
                           + (m.Transfers.Count > 0 ? $" (moving {m.Transfers.Sum(t => t.Count)} stored tokens)" : ""),
            BuyResourceMove m => $"{m.PlayerId} buys {m.Count} {m.Resource} onto tier {m.ToFacilityTier}",
            RearrangeMove m => $"{m.PlayerId} moves {m.Count} {m.Resource} from tier {m.FromTier} to {m.ToTier}",
            ConnectMove m => $"{m.PlayerId} connects {m.RegionId}",
            EndTurnMove m => $"{m.PlayerId} ends turn",
            ServeMove m => m.Activations.Count == 0
                ? $"{m.PlayerId} serves nothing (income floor)"
                : $"{m.PlayerId} serves with tiers {string.Join(", ", m.Activations.Select(a => a.Tier))}",
            _ => $"{move.PlayerId} moves ({move.GetType().Name})",
        };
    }
}
