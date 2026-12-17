using System.Collections.Generic;

namespace AIGrid.Core.Model
{
    /// <summary>
    /// Display names for the 42 facility cards, keyed by tier (the plant number — still the
    /// mechanical ID everywhere). Naming scheme:
    /// value-chain names, one vocabulary domain per fuel family. Static because the deck is
    /// fixed game data; move into the data file if decks ever diverge per map.
    /// </summary>
    public static class FacilityNames
    {
        private static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string>
        {
            // Electricity — the power hookup
            [4] = "Diesel Genset",
            [8] = "Pylon Yard",
            [10] = "Substation Annex",
            [15] = "Transformer Row",
            [20] = "Turbine Hall",
            [25] = "Grid Intertie",
            [31] = "Megawatt Row",
            [42] = "Express Feeder",
            [36] = "Gigawatt Campus",
            // Water — the cooling loop
            [3] = "Rooftop Chiller",
            [9] = "Creekside Pod",
            [7] = "Swamp Cooler",
            [16] = "Cooling Stack",
            [26] = "Riverbank Halls",
            [35] = "Immersion Vault",
            [32] = "Evaporator Field",
            [40] = "Fjord Campus",
            // Chips — the token economy
            [11] = "GPU Barn",
            [17] = "Token Mill",
            [23] = "Inference Bay",
            [28] = "Prompt Foundry",
            [34] = "Agent Hive",
            [39] = "Frontier Fab",
            // Bandwidth — the network edge
            [6] = "Last-Mile PoP",
            [14] = "Fiber Spur",
            [19] = "Peering Point",
            [24] = "Dark Fiber Loop",
            [30] = "Backbone Exchange",
            [38] = "Landing Station",
            // Fuel-free — self-sufficient
            [13] = "Solar Canopy",
            [18] = "Wind Ridge",
            [22] = "Heat-Reuse Loop",
            [27] = "Geothermal Well",
            [33] = "Passive Halls",
            [37] = "SMR Pad",
            [44] = "Solar Steppe",
            [50] = "Fusion Pilot",
            // Hybrid E/W — eats both
            [5] = "Cogen Shed",
            [12] = "Dual Manifold",
            [21] = "Combined Works",
            [29] = "Load Balancer",
            [46] = "The Omnivore",
        };

        /// <summary>Name for a tier, falling back to the bare tier label for unknown tiers.</summary>
        public static string For(int tier) =>
            Names.TryGetValue(tier, out var name) ? name : $"t{tier}";
    }
}
