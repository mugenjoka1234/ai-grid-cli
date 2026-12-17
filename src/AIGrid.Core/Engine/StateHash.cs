using System;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Bumped whenever the Move set, GameData shape, or the StateHash codec changes in a way
    /// that would make an old client's hash meaningless to compare against a new one. Networked
    /// clients should refuse to sync (or force a data refresh) on a version mismatch rather than
    /// silently comparing hashes that were never meant to agree.
    /// </summary>
    public static class RulesVersion
    {
        public const int Current = 1;
    }

    /// <summary>
    /// A canonical, cross-platform-stable hash of <see cref="GameState"/> — the determinism
    /// contract networked multiplayer relies on (every client must hash the same state to the
    /// same value across .NET / IL2CPP / WebGL).
    ///
    /// The Core game state has no float/double/decimal, no GetHashCode/DateTime/Guid/System.Random
    /// — the only cross-platform hazard is collection iteration order (HashSet/Dictionary under
    /// Player.ConnectedRegions and Facility's stored-resource map). This builds a canonical string
    /// with every such collection explicitly sorted, then hashes it with SHA-256 (a fixed,
    /// well-specified algorithm — not object.GetHashCode()/string.GetHashCode(), which are not
    /// stable across runtimes or even across process runs on the same runtime).
    /// </summary>
    public static class StateHash
    {
        public static string Of(GameState state)
        {
            if (state is null) throw new ArgumentNullException(nameof(state));

            var sb = new StringBuilder();
            sb.Append("v").Append(I(RulesVersion.Current)).Append(';');
            sb.Append("round=").Append(I(state.Round)).Append(';');
            sb.Append("step=").Append(I((int)state.Step)).Append(';');
            sb.Append("phase=").Append(I((int)state.Phase)).Append(';');

            // Turn order is the one piece of "pending turn state" GameState itself carries
            // (seat order is implicit in Players' existing order and never changes).
            sb.Append("turnOrder=[").Append(string.Join(",", state.TurnOrder)).Append("];");

            AppendPlayers(sb, state);
            AppendMarket(sb, state.Market);
            AppendResources(sb, state.Resources);

            using var sha256 = SHA256.Create();
            var hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            return ToHex(hash);
        }

        private static void AppendPlayers(StringBuilder sb, GameState state)
        {
            sb.Append("players=[");
            // Players enumerate in seat order (GameState's own invariant — never reordered),
            // so no sort is needed here; TurnOrder above separately captures acting order.
            foreach (var player in state.Players)
            {
                sb.Append('{');
                sb.Append("id=").Append(player.Id).Append(';');
                sb.Append("cash=").Append(I(player.Cash)).Append(';');
                sb.Append("maxFacilities=").Append(I(player.MaxFacilities)).Append(';');

                // ConnectedRegions is a HashSet<string> under the hood — iteration order is not
                // guaranteed stable across runtimes. Ordinal sort makes it canonical.
                var regions = player.ConnectedRegions.OrderBy(r => r, StringComparer.Ordinal);
                sb.Append("regions=[").Append(string.Join(",", regions)).Append("];");

                // Facilities sorted by Tier (each tier exists exactly once in circulation, so
                // this is a total order — see FacilityMarket's uniqueness invariant).
                sb.Append("facilities=[");
                foreach (var facility in player.Facilities.OrderBy(f => f.Tier))
                    AppendFacility(sb, facility);
                sb.Append(']');

                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void AppendFacility(StringBuilder sb, Facility facility)
        {
            sb.Append('{');
            sb.Append("tier=").Append(I(facility.Tier)).Append(';');
            sb.Append("fuel=").Append(I((int)facility.Fuel)).Append(';');
            sb.Append("consumption=").Append(I(facility.Consumption)).Append(';');
            sb.Append("regionsServed=").Append(I(facility.RegionsServed)).Append(';');

            // Stored resources live in a Dictionary<ResourceType,int> internally. Enum.GetValues
            // gives a fixed, declared order (Electricity, Water, Chips, Bandwidth) — deterministic
            // across runtimes regardless of the dictionary's internal bucket order.
            sb.Append("stored=[");
            foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
                sb.Append(I((int)resource)).Append(':').Append(I(facility.Stored(resource))).Append(',');
            sb.Append(']');
            sb.Append('}');
        }

        private static void AppendMarket(StringBuilder sb, FacilityMarket? market)
        {
            sb.Append("market=");
            if (market is null)
            {
                sb.Append("null;");
                return;
            }

            sb.Append('{');
            // Active/Future are already maintained sorted ascending by Tier (FacilityMarket's own
            // invariant); OrderBy here is defense-in-depth, not correcting an actual hazard.
            sb.Append("active=[");
            foreach (var f in market.Active.OrderBy(f => f.Tier))
                AppendFacility(sb, f);
            sb.Append("];");

            sb.Append("future=[");
            foreach (var f in market.Future.OrderBy(f => f.Tier))
                AppendFacility(sb, f);
            sb.Append("];");

            sb.Append("discountedTier=").Append(market.DiscountedTier.HasValue ? I(market.DiscountedTier.Value) : "none").Append(';');
            sb.Append("drawPileCount=").Append(I(market.DrawPileCount)).Append(';');
            sb.Append("step3CardPending=").Append(market.Step3CardPending ? "1" : "0").Append(';');
            sb.Append('}').Append(';');
        }

        private static void AppendResources(StringBuilder sb, ResourceMarket? resources)
        {
            sb.Append("resources=");
            if (resources is null)
            {
                sb.Append("null;");
                return;
            }

            sb.Append('{');
            // Iterate ResourceType via its fixed declared order (Electricity, Water, Chips,
            // Bandwidth) — deterministic across runtimes; not driven by any dictionary order.
            foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
            {
                var ladder = resources.Ladder(resource);
                sb.Append(I((int)resource)).Append(":{");
                sb.Append("market=").Append(I(ladder.TokensInMarket)).Append(',');
                sb.Append("pool=").Append(I(ladder.SupplyPool)).Append(',');
                sb.Append("total=").Append(I(ladder.TotalTokens));
                sb.Append("};");
            }
            sb.Append('}');
        }

        private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

        private static string ToHex(byte[] bytes)
        {
            var hex = new StringBuilder(bytes.Length * 2);
            foreach (var b in bytes)
                hex.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }
    }
}
