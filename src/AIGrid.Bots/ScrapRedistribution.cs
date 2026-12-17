using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Engine;
using AIGrid.Core.Model;

namespace AIGrid.Sim.Bots
{
    /// <summary>
    /// The auto-max token-redistribution policy for a mandatory scrap (E5): when a facility is
    /// scrapped, move as much of its stored fuel as will legally fit onto the player's surviving
    /// facilities (walked in facility-list/insertion order), never overflowing a survivor's
    /// storage limit or moving a resource a survivor can't accept; whatever doesn't fit is lost
    /// to the off-market supply pool. This is a bot/UX policy, NOT an engine rule — the engine
    /// only validates and applies whatever `ScrapMove.Transfers` it's given (the rules).
    ///
    /// a later phase task 5: extracted out of `PlannerBot.ScrapChoice` (the bot's own redistribution
    /// choice when it auto-picks the "worst" facility to scrap) and `AuctionScreenLogic
    /// .AutoMaxTransfers` (the graphical client human-scrap default, parameterized by whichever tier the
    /// player tapped) so both — and the `ScrapVm` preview built by `ViewModelBuilder` — share one
    /// implementation instead of three copies of the same loop.
    /// </summary>
    public static class ScrapRedistribution
    {
        public static IReadOnlyList<ResourceTransfer> AutoMax(Player player, int tierToScrap)
        {
            var doomed = player.Facilities.First(f => f.Tier == tierToScrap);
            var transfers = new List<ResourceTransfer>();
            var headroom = player.Facilities
                .Where(f => f.Tier != doomed.Tier)
                .ToDictionary(f => f, f => f.StorageLimit - f.TotalStored);

            foreach (ResourceType resource in Enum.GetValues(typeof(ResourceType)))
            {
                var remaining = doomed.Stored(resource);
                foreach (var survivor in player.Facilities.Where(f =>
                             f.Tier != doomed.Tier && f.Fuel.Accepts(resource)))
                {
                    if (remaining == 0) break;
                    var take = Math.Min(remaining, headroom[survivor]);
                    if (take <= 0) continue;
                    transfers.Add(new ResourceTransfer(survivor.Tier, resource, take));
                    headroom[survivor] -= take;
                    remaining -= take;
                }
            }
            return transfers;
        }
    }
}
