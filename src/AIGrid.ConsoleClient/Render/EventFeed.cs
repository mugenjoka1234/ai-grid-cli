using System.Text.RegularExpressions;
using AIGrid.Core.Engine;
using AIGrid.Narration;
using Spectre.Console;

namespace AIGrid.ConsoleClient.Render;

/// <summary>
/// Renders a <see cref="FeedEvent"/> (defined in the portable AIGrid.Narration
/// package) into the TUI grammar (TUI_DESIGN_LANGUAGE.md the rules) — glyph rail · actor+seat
/// subscript · body · right-aligned money tail. Spectre-dependent, so it stays client-side
/// as an extension method rather than moving with the record.
/// </summary>
public static class FeedEventMarkup
{
    private const string Subscripts = "₁₂₃₄₅₆";

    public static string ToMarkup(this FeedEvent e, GameEngine engine, string viewerId, int width)
    {
        switch (e.Kind)
        {
            case FeedKind.Banner:
                return $"[bold {Theme.Banner.Color}]{Markup.Escape(e.Compact())}[/]";
            case FeedKind.Info or FeedKind.Chatter when e.Move == null:
                return Theme.Dim.Mark(Markup.Escape((e.Child ? "    " : "") + e.Compact()));
            case FeedKind.Error:
                return Theme.Danger.Mark(Markup.Escape(e.Compact()));
            case FeedKind.Danger:
                return $"[{Theme.Danger.Color}]{Theme.Danger.Glyph}[/] "
                       + Theme.Dim.Mark(Markup.Escape(e.Compact()));
            case FeedKind.Market:
                return Theme.Dim.Mark("+ " + Markup.Escape(e.Compact()));
            case FeedKind.Chat:
                // Table talk: italic, dim-adjacent — seasoning, not signal.
                return $"[italic {Theme.Dim.Color}]{Markup.Escape(e.Compact())}[/]";
        }

        // Structured rows: rail(1) · actor(padded 12 + subscript) · body … tail(right).
        var (railP, railM) = e.Rail(engine);
        var (bodyP, bodyM) = e.Body(engine, viewerId);
        var (actorP, actorM) = e.ActorLabel(engine, viewerId);
        var (tailP, tailM) = e.MoneyTail();
        // the rules: the body truncates before the tail ever wraps — long US city names must
        // never push the money tail past its right-aligned column.
        if (tailP.Length > 0)
        {
            var maxBody = width - tailP.Length - 1 - (railP.Length + 1 + actorP.Length + 1);
            if (bodyP.Length > maxBody && maxBody > 1)
            {
                bodyP = bodyP[..(maxBody - 1)] + "…";
                bodyM = TruncateMarkup(bodyM, maxBody - 1) + "…";
            }
        }
        var leftP = $"{railP} {actorP} {bodyP}";
        var leftM = $"{railM} {actorM} {bodyM}";
        if (tailP.Length == 0)
            return e.Kind == FeedKind.Chatter ? Theme.Dim.Mark(Markup.Escape(leftP)) : leftM;
        var pad = Math.Max(1, width - leftP.Length - tailP.Length);
        return leftM + new string(' ', pad) + tailM;
    }

    /// <summary>The narration line without its indentation/receipt scaffolding.</summary>
    private static string Compact(this FeedEvent e) => Regex.Replace(e.Plain.Trim(), @"^»\s*", "");

    /// <summary>Visible form of a markup fragment — the width-measurement side.</summary>
    private static string Strip(string markup) => Regex.Replace(markup, @"\[[^\]]*\]", "");

    /// <summary>Cut a markup string to at most <paramref name="visible"/> visible chars,
    /// keeping tags balanced (any span still open at the cut is closed).</summary>
    private static string TruncateMarkup(string markup, int visible)
    {
        var sb = new System.Text.StringBuilder();
        var open = 0;
        for (var i = 0; i < markup.Length; i++)
        {
            var ch = markup[i];
            if (ch is '[' or ']' && i + 1 < markup.Length && markup[i + 1] == ch)
            {
                if (visible == 0) break;
                sb.Append(ch).Append(ch); // escaped literal bracket — one visible char
                i++;
                visible--;
                continue;
            }
            if (ch == '[')
            {
                var close = markup.IndexOf(']', i);
                var tag = markup[i..(close + 1)];
                open += tag == "[/]" ? -1 : 1;
                sb.Append(tag);
                i = close;
                continue;
            }
            if (visible == 0) break;
            sb.Append(ch);
            visible--;
        }
        for (; open > 0; open--)
            sb.Append("[/]");
        return sb.ToString();
    }

    private static (string P, string M) Rail(this FeedEvent e, GameEngine engine) => e.Kind switch
    {
        FeedKind.Win => ("★", $"[{Theme.Attention.Color}]★[/]"),
        FeedKind.Nominate => ("▶", Theme.Body.Mark("▶")),
        FeedKind.Buy when e.Move is BuyResourceMove b =>
            (Theme.For(b.Resource).Glyph, Theme.For(b.Resource).Mark(Theme.For(b.Resource).Glyph)),
        FeedKind.Connect => ("⌂", Theme.Body.Mark("⌂")),
        FeedKind.Serve => ("$", Theme.Gain.Mark("$")),
        FeedKind.Scrap => ("×", Theme.Danger.Mark("×")),
        _ => ("·", Theme.Dim.Mark("·")),
    };

    private static (string P, string M) ActorLabel(this FeedEvent e, GameEngine engine, string viewerId)
    {
        var seat = engine.State.Players.ToList().FindIndex(p => p.Id == e.Actor);
        var sub = seat is >= 0 and < 6 ? Subscripts[seat].ToString() : "";
        var padded = $"{e.Actor + sub,-13}";
        return (padded, e.Actor == viewerId ? $"[bold]{Theme.Self.Mark(padded)}[/]" : Theme.Body.Mark(padded));
    }

    private static (string P, string M) Body(this FeedEvent e, GameEngine engine, string viewerId)
    {
        switch (e.Move)
        {
            case null when e.Kind == FeedKind.Win && e.LotTier.HasValue:
            {
                var chip = Theme.CardChip(engine.Data.CreateFacility(e.LotTier.Value));
                return ($"wins {Strip(chip)}", $"wins {chip}");
            }
            case BuyResourceMove b:
            {
                var t = Theme.For(b.Resource);
                return ($"buys {b.Count}{t.Glyph} → t{b.ToFacilityTier:D2}",
                    $"buys {t.Mark($"{b.Count}{t.Glyph}")} → t{b.ToFacilityTier:D2}");
            }
            case ConnectMove c:
            {
                var n = engine.State.GetPlayer(e.Actor).ConnectedRegionCount;
                var color = Theme.Owner(engine.State, c.RegionId, viewerId);
                return ($"links {c.RegionId} · {n} cities",
                    $"links [{color}]{c.RegionId}[/] · {n} cities");
            }
            case ServeMove s:
            {
                var tiers = string.Join(" ", s.Activations.Select(a => $"t{a.Tier:D2}"));
                var text = s.Activations.Count == 0 ? "serves nothing (floor)" : $"serves ({tiers})";
                return (text, text);
            }
            case ScrapMove sc:
                return ($"scraps t{sc.TierToScrap:D2}", $"scraps t{sc.TierToScrap:D2}");
            case NominateMove nm:
            {
                var chip = Theme.CardChip(engine.Data.CreateFacility(nm.Tier));
                return ($"puts {Strip(chip)} on the block", $"puts {chip} on the block");
            }
            default:
            {
                // Chatter and anything unstructured: the plain wording minus the actor name.
                var body = e.Compact();
                if (body.StartsWith(e.Actor + " "))
                    body = body[(e.Actor.Length + 1)..];
                return (body, Markup.Escape(body));
            }
        }
    }

    private static (string P, string M) MoneyTail(this FeedEvent e)
    {
        if (e.Delta is not { } d || e.Balance is not { } bal)
            return ("", "");
        var deltaText = d < 0 ? $"-{-d}" : $"+{d}";
        var deltaMark = d < 0 ? Theme.Spend.Mark(deltaText) : $"[bold]{Theme.Gain.Mark(deltaText)}[/]";
        return ($"{deltaText} → {bal}", $"{deltaMark} {Theme.Dim.Mark($"→ {bal}")}");
    }
}
