using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Read-only snapshot of the live auction (Phase 2): what a bidder needs to see to act.
    /// Null on GameEngine.Auction whenever no auction is running.
    /// </summary>
    public sealed class AuctionView
    {
        internal AuctionView(int lotTier, int highBid, string highBidder, string nominator,
            IEnumerable<string> activeBidders)
        {
            LotTier = lotTier;
            HighBid = highBid;
            HighBidder = highBidder;
            Nominator = nominator;
            ActiveBidders = activeBidders.ToList();
        }

        /// <summary>Tier of the facility on the block.</summary>
        public int LotTier { get; }

        /// <summary>The current high bid; a raise must exceed it.</summary>
        public int HighBid { get; }

        /// <summary>Player currently holding the high bid (never asked to bid against themselves).</summary>
        public string HighBidder { get; }

        /// <summary>Player who put this lot on the block (they may since have been outbid).</summary>
        public string Nominator { get; }

        /// <summary>Players still in this auction (includes the high bidder). Everyone else
        /// has passed out of it or already bought a facility this phase.</summary>
        public IReadOnlyList<string> ActiveBidders { get; }
    }
}
