using AIGrid.Core.Engine;

namespace AIGrid.Narration
{
    /// <summary>Event type — picks the glyph rail character and the line's weight.</summary>
    public enum FeedKind
    {
        Chatter,  // bids, passes, done, rearrange — born dim
        Nominate, // ▶ a card goes on the block
        Win,      // ★ auction resolved
        Buy,      // fuel glyph — resource purchase
        Connect,  // ⌂ network expansion
        Serve,    // $ income declaration
        Scrap,    // × facility scrapped
        Market,   // » card arrivals
        Danger,   // × purge / destruction
        Banner,   // round/step rhythm markers
        Info,     // client-side notes (auto-pass, resume, sub-receipts)
        Error,    // rejected input
        Chat,     // bot table talk — flavor, never mechanics
    }

    /// <summary>
    /// One timeline event, two sinks (TUI_DESIGN_LANGUAGE.md the rules): ToPlain is the line-mode
    /// contract (wording unchanged from the pre-feed client); ToMarkup (client-side extension
    /// in AIGrid.ConsoleClient, Spectre-dependent) renders the TUI grammar — glyph rail ·
    /// actor+seat subscript · body · right-aligned money tail. This typed record is the
    /// graphical client event-ticker contract.
    /// </summary>
    public sealed record FeedEvent(FeedKind Kind, string Actor, string Plain,
        Move? Move = null, int? Delta = null, int? Balance = null, int? LotTier = null,
        bool Child = false, ExplainKey? Explain = null)
    {
        public static FeedEvent Info(string plain) => new(FeedKind.Info, "", plain);
        public static FeedEvent Error(string plain) => new(FeedKind.Error, "", plain);

        public string ToPlain() => Plain;
    }
}
