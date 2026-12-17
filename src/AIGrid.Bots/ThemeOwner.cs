using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// Ownership classification, from the viewer's perspective (the spec, coherence 2.1/I4/I11).
    /// The single seam the map, connect list, and event feed all resolve region ownership
    /// through, so they can never disagree. Pure C# — no engine APIs. Classify is the real
    /// seam; ColorClass/ColorToken derive from it and return strings only (a USS class name /
    /// a token id) — Color resolution happens graphical client-side later (theme colors, the theme lookup).
    /// </summary>
    public enum OwnerKind
    {
        Self,
        SharedWithRival,
        Rival,
        Area
    }

    public static class ThemeOwner
    {
        /// <summary>
        /// Classifies <paramref name="regionId"/> by its occupant seats (derived from
        /// <see cref="Player.IsConnectedTo"/>, never tracked separately): no occupants → Area
        /// (areaIndex is the region's map area); viewer + any rival present → SharedWithRival;
        /// only the viewer → Self; otherwise → Rival.
        /// </summary>
        public static OwnerKind Classify(GameState s, string regionId, string viewerId, out int areaIndex)
        {
            var occupantIds = s.Players.Where(p => p.IsConnectedTo(regionId)).Select(p => p.Id).ToList();
            if (occupantIds.Count == 0)
            {
                areaIndex = s.Graph.GetRegion(regionId).Area;
                return OwnerKind.Area;
            }

            areaIndex = 0;
            var viewerPresent = occupantIds.Contains(viewerId);
            var rivalPresent = occupantIds.Any(id => id != viewerId);
            if (viewerPresent && rivalPresent) return OwnerKind.SharedWithRival;
            return viewerPresent ? OwnerKind.Self : OwnerKind.Rival;
        }

        public static OwnerKind Classify(GameState s, string regionId, string viewerId) =>
            Classify(s, regionId, viewerId, out _);

        /// <summary>USS class name for the region: "t-self" | "t-shared" | "t-rival" | "t-area-N".</summary>
        public static string ColorClass(GameState s, string regionId, string viewerId)
        {
            var kind = Classify(s, regionId, viewerId, out var areaIndex);
            return kind switch
            {
                OwnerKind.Self => "t-self",
                OwnerKind.SharedWithRival => "t-shared",
                OwnerKind.Rival => "t-rival",
                OwnerKind.Area => $"t-area-{areaIndex}",
                _ => $"t-area-{areaIndex}"
            };
        }

        /// <summary>
        /// Token id for map paint, resolved to a Color graphical client-side via the theme colors lookup.
        /// SharedWithRival still resolves to the viewer's own token — the node UI layers a
        /// ring/marker on top to signal co-occupancy, rather than inventing a third color.
        /// </summary>
        public static string ColorToken(GameState s, string regionId, string viewerId)
        {
            var kind = Classify(s, regionId, viewerId, out var areaIndex);
            return kind switch
            {
                OwnerKind.Self => "player.self",
                OwnerKind.SharedWithRival => "player.self",
                OwnerKind.Rival => "player.rival",
                OwnerKind.Area => $"map.area.{areaIndex}",
                _ => $"map.area.{areaIndex}"
            };
        }
    }
}
