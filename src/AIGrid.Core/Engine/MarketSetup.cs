using System.Linq;
using AIGrid.Core.Data;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Facility deck construction per the rules Kept out of FacilityMarket so the
    /// market itself stays a pure state container with no GameData/IRng dependency.
    /// </summary>
    public static class MarketSetup
    {
        /// <summary>Resource ladders at their real initial fills (the rules, the rules).</summary>
        public static ResourceMarket BuildResourceMarket(GameData data)
        {
            var ladders = new System.Collections.Generic.Dictionary<ResourceType, ResourceLadder>();
            foreach (ResourceType resource in System.Enum.GetValues(typeof(ResourceType)))
            {
                var config = data.LadderFor(resource);
                var slotPrices = config.Prices
                    .SelectMany(p => Enumerable.Repeat(p, config.SlotsPerPrice));
                ladders[resource] = new ResourceLadder(slotPrices, config.InitialFill, config.TotalTokens);
            }
            return new ResourceMarket(ladders);
        }

        public static FacilityMarket Build(GameData data, int playerCount, IRng rng)
        {
            var config = data.ForPlayers(playerCount);

            var plugs = data.Facilities.Where(f => f.Tier <= data.PlugTierMax)
                .Select(f => f.CreateInstance()).ToList();
            var sockets = data.Facilities.Where(f => f.Tier > data.PlugTierMax)
                .Select(f => f.CreateInstance()).ToList();
            rng.Shuffle(plugs);
            rng.Shuffle(sockets);

            // the rules–4: draw 8 plugs; the 4 lowest open the active market, the rest the future.
            var initialEight = plugs.Take(8).OrderBy(f => f.Tier).ToList();
            var active = initialEight.Take(data.ActiveMarketSize);
            var future = initialEight.Skip(data.ActiveMarketSize);

            // the rules: one more plug set aside — it becomes the top of the draw pile.
            var topOfPile = plugs[8];

            // the rules: random per-player-count removals (lists are shuffled, so take from the front).
            var remainingPlugs = plugs.Skip(9).Skip(config.RemovePlugFacilities);
            var remainingSockets = sockets.Skip(config.RemoveSocketFacilities);

            // the rules: shuffle the rest together; Step 3 card (null sentinel) at the bottom.
            var body = remainingPlugs.Concat(remainingSockets).ToList();
            rng.Shuffle(body);
            var pile = new Facility?[] { topOfPile }.Concat(body).Append(null);

            return new FacilityMarket(active, future, pile,
                data.ActiveMarketSize, data.FutureMarketSize, data.DiscountMinimumBid);
        }
    }
}
