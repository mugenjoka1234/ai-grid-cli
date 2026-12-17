using System;
using System.Collections.Generic;
using System.Linq;
using AIGrid.Core.Model;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Base type for every player input the engine accepts. A completed game is fully
    /// described by (data, seed, ordered move list) — that tuple is the multiplayer sync +
    /// replay format (see DECISIONS.md).
    /// </summary>
    public abstract class Move
    {
        protected Move(string playerId)
        {
            if (string.IsNullOrWhiteSpace(playerId))
                throw new ArgumentException("Move requires the acting player's id.", nameof(playerId));
            PlayerId = playerId;
        }

        public string PlayerId { get; }
    }

    /// <summary>What category of move the engine is waiting for.</summary>
    public enum InputKind
    {
        /// <summary>Phase 2 turn choice: nominate an active-market facility or pass out of the phase.</summary>
        NominateOrPass,

        /// <summary>Phase 2, live auction: raise the current bid or pass out of this auction.</summary>
        BidOrPass,

        /// <summary>Phase 2: a 4th-facility purchase is pending; the buyer must scrap first (the rules step 2.ii.5).</summary>
        ScrapFacility,

        /// <summary>Phase 3 turn: buy resource tokens / rearrange storage, or end the turn.</summary>
        BuyOrDone,

        /// <summary>Phase 4 turn: connect regions, or end the turn.</summary>
        ConnectOrDone,

        /// <summary>Phase 5 income: declare which facilities to activate (empty = serve nothing).</summary>
        DeclareService,

        /// <summary>The game is over — no input is accepted (see GameEngine.Result).</summary>
        GameOver,

        /// <summary>No handler could be created for this phase (missing market in a partial state).</summary>
        Unspecified,
    }

    /// <summary>What the engine is waiting for: which phase, whose move, and of what kind.</summary>
    public sealed class InputRequest
    {
        public InputRequest(GamePhase phase, string playerId, InputKind kind)
        {
            Phase = phase;
            PlayerId = playerId;
            Kind = kind;
        }

        public GamePhase Phase { get; }
        public string PlayerId { get; }
        public InputKind Kind { get; }
    }

    // --- Phase 2 moves (the rules Phase 2) ---

    /// <summary>Put an active-market facility up for auction; the nominator opens at its minimum bid.</summary>
    public sealed class NominateMove : Move
    {
        public NominateMove(string playerId, int tier) : base(playerId) => Tier = tier;
        public int Tier { get; }
    }

    /// <summary>Raise the current auction's bid (any amount above the current high, affordable).</summary>
    public sealed class BidMove : Move
    {
        public BidMove(string playerId, int amount) : base(playerId) => Amount = amount;
        public int Amount { get; }
    }

    /// <summary>Pass out of the current auction only — the player may still nominate/bid later this phase.</summary>
    public sealed class PassBidMove : Move
    {
        public PassBidMove(string playerId) : base(playerId) { }
    }

    /// <summary>Pass out of Phase 2 entirely (no facility this round). Illegal in round 1 (step 0).</summary>
    public sealed class PassMove : Move
    {
        public PassMove(string playerId) : base(playerId) { }
    }

    /// <summary>One redistribution step when scrapping: move stored tokens to a remaining facility (E5).</summary>
    public sealed class ResourceTransfer
    {
        public ResourceTransfer(int toTier, ResourceType resource, int count)
        {
            if (count < 1) throw new ArgumentException("Transfer count must be positive.", nameof(count));
            ToTier = toTier;
            Resource = resource;
            Count = count;
        }

        public int ToTier { get; }
        public ResourceType Resource { get; }
        public int Count { get; }
    }

    /// <summary>
    /// Resolve the mandatory scrap after winning a 4th facility (E4): choose which owned
    /// facility to scrap and optionally redistribute its stored tokens (E5). Tokens not
    /// redistributed return to the off-market supply pool.
    /// </summary>
    public sealed class ScrapMove : Move
    {
        public ScrapMove(string playerId, int tierToScrap, IReadOnlyList<ResourceTransfer>? transfers = null)
            : base(playerId)
        {
            TierToScrap = tierToScrap;
            Transfers = transfers?.ToList() ?? new List<ResourceTransfer>();
        }

        public int TierToScrap { get; }
        public IReadOnlyList<ResourceTransfer> Transfers { get; }
    }

    // --- Phase 3 moves (the rules Phase 3) ---

    /// <summary>Buy tokens from a resource ladder onto one owned facility (storage checked now — E6).</summary>
    public sealed class BuyResourceMove : Move
    {
        public BuyResourceMove(string playerId, ResourceType resource, int count, int toFacilityTier)
            : base(playerId)
        {
            if (count < 1) throw new ArgumentException("Count must be positive.", nameof(count));
            Resource = resource;
            Count = count;
            ToFacilityTier = toFacilityTier;
        }

        public ResourceType Resource { get; }
        public int Count { get; }
        public int ToFacilityTier { get; }
    }

    /// <summary>Freely move already-owned tokens between own facilities (the rules Phase 3 step 2.4).</summary>
    public sealed class RearrangeMove : Move
    {
        public RearrangeMove(string playerId, int fromTier, int toTier, ResourceType resource, int count)
            : base(playerId)
        {
            if (count < 1) throw new ArgumentException("Count must be positive.", nameof(count));
            FromTier = fromTier;
            ToTier = toTier;
            Resource = resource;
            Count = count;
        }

        public int FromTier { get; }
        public int ToTier { get; }
        public ResourceType Resource { get; }
        public int Count { get; }
    }

    /// <summary>End the acting player's turn in a buy/build phase (buying nothing is a no-op turn).</summary>
    public sealed class EndTurnMove : Move
    {
        public EndTurnMove(string playerId) : base(playerId) { }
    }

    // --- Phase 4 move (the rules Phase 4) ---

    /// <summary>Connect one region: pay cheapest-path + occupancy premium. Repeatable within a turn.</summary>
    public sealed class ConnectMove : Move
    {
        public ConnectMove(string playerId, string regionId) : base(playerId)
        {
            if (string.IsNullOrWhiteSpace(regionId))
                throw new ArgumentException("Region id required.", nameof(regionId));
            RegionId = regionId;
        }

        public string RegionId { get; }
    }

    // --- Phase 5 move (the rules Phase 5 sub-phase 1) ---

    /// <summary>One facility to activate. Mix may be omitted for single-fuel and zero-fuel
    /// facilities; dual-fuel facilities must declare their Electricity/Water split.</summary>
    public sealed class FacilityActivation
    {
        public FacilityActivation(int tier, IReadOnlyDictionary<ResourceType, int>? mix = null)
        {
            Tier = tier;
            Mix = mix;
        }

        public int Tier { get; }
        public IReadOnlyDictionary<ResourceType, int>? Mix { get; }
    }

    /// <summary>
    /// Declare this round's service: which facilities to activate (consuming their fuel).
    /// Regions served = min(total activated capacity, connected regions) — serving is always
    /// a choice, never forced (E12); an empty declaration still earns the income floor.
    /// </summary>
    public sealed class ServeMove : Move
    {
        public ServeMove(string playerId, IReadOnlyList<FacilityActivation>? activations = null)
            : base(playerId)
        {
            Activations = activations?.ToList() ?? new List<FacilityActivation>();
        }

        public IReadOnlyList<FacilityActivation> Activations { get; }
    }
}
