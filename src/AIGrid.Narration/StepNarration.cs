using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Narration
{
    /// <summary>
    /// Shared narration text (the narration design): the single source both AIGrid.ConsoleClient and
    /// graphical client's the graphical session render from, so a rule explanation reads identically everywhere —
    /// the same discipline MoveDescription.Of already enforces for move lines. Pure text +
    /// ExplainKey tag; no side effects, no engine APIs.
    /// </summary>
    public static class StepNarration
    {
        public static (string Text, ExplainKey? Key) StepBanner(GameStep step) => step switch
        {
            GameStep.Step2 => ("▲ Step 2 begins — cities can now host a 2nd operator (higher build cost), "
                               + "and the lowest active facility was purged from the market.", ExplainKey.Step2Begins),
            GameStep.Step3 => ("▲ Step 3 begins — cities open to all operators and the facility market "
                               + "shrinks to its endgame size.", ExplainKey.Step3Begins),
            _ => ($"▲ {step} begins.", null),
        };

        /// <summary>Banners for every step between `from` (exclusive) and `to` (inclusive),
        /// each individually tagged — a Step 1→3 jump narrates as two separate lines/events,
        /// not one joined string with one key.</summary>
        public static IReadOnlyList<(string Text, ExplainKey? Key)> StepBanners(GameStep from, GameStep to) =>
            Enumerable.Range((int)from + 1, (int)to - (int)from)
                .Select(s => StepBanner((GameStep)s))
                .ToList();

        /// <summary>Null outside Phases 3/4 — callers append this only when non-null.</summary>
        public static string? ReverseOrderSuffix(GamePhase phase) =>
            phase is GamePhase.BuyResources or GamePhase.NetworkExpansion
                ? " (reverse order — worst position goes first)"
                : null;

        public static (string Text, ExplainKey Key) PurgeLabel() =>
            ("left the market (purged — lowest unsold, every round)", ExplainKey.Purge);

        public static (string Text, ExplainKey Key) RotationLabel() =>
            ("left the market (highest future facility, rotated to reserve until Step 3)", ExplainKey.RotationToReserve);

        public static (string Text, ExplainKey Key) ForcedScrapNote(int cap) =>
            ($"Facility cap is {cap} — winning a {cap + 1}th means scrapping one now.", ExplainKey.ForcedScrap);

        public static (string Text, ExplainKey Key) IncomeFloorNote(int floor) =>
            ($"Serving 0 still pays the income floor of {floor}.", ExplainKey.IncomeFloor);
    }
}
