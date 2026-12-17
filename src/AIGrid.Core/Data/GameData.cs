using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AIGrid.Core.Model;
using Newtonsoft.Json.Linq;

namespace AIGrid.Core.Data
{
    /// <summary>Immutable facility card definition from the data file; stamps fresh instances per game.</summary>
    public sealed class FacilityDefinition
    {
        public FacilityDefinition(int tier, FuelKind fuel, int consumption, int regionsServed)
        {
            Tier = tier;
            Fuel = fuel;
            Consumption = consumption;
            RegionsServed = regionsServed;
        }

        public int Tier { get; }
        public FuelKind Fuel { get; }
        public int Consumption { get; }
        public int RegionsServed { get; }

        public Facility CreateInstance() => new Facility(Tier, Fuel, Consumption, RegionsServed);
    }

    /// <summary>One resource's market ladder structure (the rules).</summary>
    public sealed class LadderConfig
    {
        public LadderConfig(IReadOnlyList<int> prices, int slotsPerPrice, int totalTokens, int initialFill)
        {
            Prices = prices;
            SlotsPerPrice = slotsPerPrice;
            TotalTokens = totalTokens;
            InitialFill = initialFill;
        }

        public IReadOnlyList<int> Prices { get; }
        public int SlotsPerPrice { get; }
        public int TotalTokens { get; }
        public int InitialFill { get; }
    }

    /// <summary>Per-player-count setup values (the rules/the rules, baseline doc the rules).</summary>
    public sealed class PlayerCountConfig
    {
        public PlayerCountConfig(int areasUsed, int maxFacilitiesPerPlayer, int step2Trigger, int endTrigger,
            int removePlugFacilities, int removeSocketFacilities)
        {
            AreasUsed = areasUsed;
            MaxFacilitiesPerPlayer = maxFacilitiesPerPlayer;
            Step2Trigger = step2Trigger;
            EndTrigger = endTrigger;
            RemovePlugFacilities = removePlugFacilities;
            RemoveSocketFacilities = removeSocketFacilities;
        }

        public int AreasUsed { get; }
        public int MaxFacilitiesPerPlayer { get; }
        public int Step2Trigger { get; }
        public int EndTrigger { get; }
        public int RemovePlugFacilities { get; }
        public int RemoveSocketFacilities { get; }
    }

    /// <summary>
    /// Presentation-adjacent city placement: x/y for map layout and an optional sparse curated
    /// 3-char code (e.g. "sfo"). Deliberately NOT on <see cref="Region"/> or GameState — the
    /// engine core stays free of presentation data (the rules/M4, locked).
    /// </summary>
    public sealed class CityLayout
    {
        public CityLayout(string id, int area, int x, int y, string? code)
        {
            Id = id;
            Area = area;
            X = x;
            Y = y;
            Code = code;
        }

        public string Id { get; }
        public int Area { get; }
        public int X { get; }
        public int Y { get; }
        public string? Code { get; }
    }

    /// <summary>
    /// The typed view of the game's numbers file (data/game-data.json).
    /// Zero magic numbers live in code — everything numeric is read from here (the design plan).
    /// Parsing takes a JSON string, not a path: callers (tests, sim, a text asset) own the I/O.
    /// The file's market/resupply sections use legacy resource names; this loader translates
    /// them via the AI Grid resource names (electricity, water, bandwidth, chips).
    /// </summary>
    public sealed class GameData
    {
        private static readonly IReadOnlyDictionary<string, ResourceType> ResourceNames =
            new Dictionary<string, ResourceType>
            {
                ["electricity"] = ResourceType.Electricity,
                ["water"] = ResourceType.Water,
                ["bandwidth"] = ResourceType.Bandwidth,
                ["chips"] = ResourceType.Chips,
            };

        private readonly IReadOnlyList<int> _payment;
        private readonly IReadOnlyDictionary<int, FacilityDefinition> _facilitiesByTier;
        private readonly IReadOnlyDictionary<int, IReadOnlyDictionary<ResourceType, IReadOnlyList<int>>> _resupply;
        private readonly IReadOnlyDictionary<int, PlayerCountConfig> _playerCounts;
        private readonly IReadOnlyDictionary<ResourceType, LadderConfig> _ladders;
        private readonly IReadOnlyList<Region> _regions;
        private readonly IReadOnlyList<RegionEdge> _edges;

        /// <summary>Sparse per-city presentation layout (x/y + optional curated code), same map.</summary>
        public IReadOnlyList<CityLayout> Layouts { get; }

        private GameData(
            IReadOnlyList<int> payment,
            IReadOnlyList<FacilityDefinition> facilities,
            IReadOnlyDictionary<int, IReadOnlyDictionary<ResourceType, IReadOnlyList<int>>> resupply,
            IReadOnlyDictionary<int, PlayerCountConfig> playerCounts,
            IReadOnlyDictionary<ResourceType, LadderConfig> ladders,
            IReadOnlyList<int> buildCostByOccupant,
            int startingCash, int activeMarketSize, int futureMarketSize, int step3MarketSize,
            int plugTierMax, int discountMinimumBid,
            IReadOnlyList<Region> regions, IReadOnlyList<RegionEdge> edges,
            IReadOnlyList<CityLayout> layouts,
            string mapId, string mapName)
        {
            MapId = mapId;
            MapName = mapName;
            _payment = payment;
            Facilities = facilities;
            _facilitiesByTier = facilities.ToDictionary(f => f.Tier);
            _resupply = resupply;
            _playerCounts = playerCounts;
            _ladders = ladders;
            BuildCostByOccupant = buildCostByOccupant;
            StartingCash = startingCash;
            ActiveMarketSize = activeMarketSize;
            FutureMarketSize = futureMarketSize;
            Step3MarketSize = step3MarketSize;
            PlugTierMax = plugTierMax;
            DiscountMinimumBid = discountMinimumBid;
            _regions = regions;
            _edges = edges;
            Layouts = layouts;
        }

        /// <summary>Which map from the data file's `maps` collection this instance plays on.</summary>
        public string MapId { get; }
        public string MapName { get; }

        public IReadOnlyList<FacilityDefinition> Facilities { get; }
        public IReadOnlyList<int> BuildCostByOccupant { get; }
        public int StartingCash { get; }
        public int ActiveMarketSize { get; }
        public int FutureMarketSize { get; }
        public int Step3MarketSize { get; }

        /// <summary>Tiers ≤ this form the low-tier ("plug") pile the initial market draws from (the rules).</summary>
        public int PlugTierMax { get; }

        /// <summary>Minimum opening bid for the facility holding the discount marker (the rules).</summary>
        public int DiscountMinimumBid { get; }

        /// <summary>Highest regions-served count the payment table pays for (income clamps here).</summary>
        public int MaxPayableRegions => _payment.Count - 1;

        public int IncomeFor(int regionsServed) =>
            regionsServed >= 0 && regionsServed < _payment.Count
                ? _payment[regionsServed]
                : throw new ArgumentOutOfRangeException(nameof(regionsServed),
                    $"Payment table covers 0–{_payment.Count - 1} regions served.");

        public Facility CreateFacility(int tier) =>
            _facilitiesByTier.TryGetValue(tier, out var def)
                ? def.CreateInstance()
                : throw new InvalidOperationException($"No facility of tier {tier} in the roster.");

        public int ResupplyFor(int playerCount, ResourceType resource, GameStep step) =>
            _resupply.TryGetValue(playerCount, out var byResource)
                ? byResource[resource][(int)step - 1]
                : throw new ArgumentOutOfRangeException(nameof(playerCount),
                    $"No resupply data for {playerCount} players.");

        public PlayerCountConfig ForPlayers(int playerCount) =>
            _playerCounts.TryGetValue(playerCount, out var config)
                ? config
                : throw new ArgumentOutOfRangeException(nameof(playerCount),
                    $"No setup data for {playerCount} players.");

        public LadderConfig LadderFor(ResourceType resource) => _ladders[resource];

        public RegionGraph BuildRegionGraph() => new RegionGraph(_regions, _edges);

        /// <summary>One entry in the data file's `maps` collection (the map plan).</summary>
        public sealed class MapInfo
        {
            public MapInfo(string id, string name, string blurb, bool devBaseline)
            {
                Id = id;
                Name = name;
                Blurb = blurb;
                DevBaseline = devBaseline;
            }

            public string Id { get; }
            public string Name { get; }
            public string Blurb { get; }
            public bool DevBaseline { get; }
        }

        /// <summary>The maps available in a data file — the client's map picker.</summary>
        public static IReadOnlyList<MapInfo> ListMaps(string json)
        {
            var maps = (JObject?)JObject.Parse(json)["maps"]
                ?? throw new InvalidDataException("Data file is missing required section 'maps'.");
            return maps.Properties()
                .Select(m => new MapInfo(m.Name,
                    m.Value.Value<string>("name") ?? m.Name,
                    m.Value.Value<string>("blurb") ?? "",
                    m.Value.Value<bool?>("devBaseline") ?? false))
                .ToList();
        }

        public static GameData FromJson(string json, string mapId = "uscorridor")
        {
            var root = JObject.Parse(json);

            JToken Require(string name) =>
                root[name] ?? throw new InvalidDataException($"Data file is missing required section '{name}'.");

            var payment = Require("payment").ToObject<List<int>>()!;
            if (payment.Count != 21)
                throw new InvalidDataException($"Payment table must cover 0–20 regions served; got {payment.Count} entries.");

            var facilities = Require("plants").Select(p => new FacilityDefinition(
                tier: p.Value<int>("number"),
                fuel: ParseFuel(p.Value<string>("aiGridResource")!),
                consumption: p.Value<int>("consumption"),
                regionsServed: p.Value<int>("cities"))).ToList();

            var resupply = new Dictionary<int, IReadOnlyDictionary<ResourceType, IReadOnlyList<int>>>();
            foreach (var byPlayers in (JObject)Require("resupplyByPlayersResourceStep"))
            {
                var perResource = new Dictionary<ResourceType, IReadOnlyList<int>>();
                foreach (var (resourceName, resource) in ResourceNames)
                {
                    var steps = byPlayers.Value![resourceName]!.ToObject<List<int>>()!;
                    if (steps.Count != 3)
                        throw new InvalidDataException($"Resupply for {byPlayers.Key}p/{resourceName} must have 3 step values.");
                    perResource[resource] = steps;
                }
                resupply[int.Parse(byPlayers.Key)] = perResource;
            }

            var standardCounts = (JObject?)Require("playerCounts")["standard"]
                ?? throw new InvalidDataException("Data file is missing playerCounts.standard.");
            var playerCounts = new Dictionary<int, PlayerCountConfig>();
            foreach (var entry in standardCounts)
            {
                var v = entry.Value!;
                playerCounts[int.Parse(entry.Key)] = new PlayerCountConfig(
                    areasUsed: v.Value<int>("areasUsed"),
                    maxFacilitiesPerPlayer: v.Value<int>("maxPlantsPerPlayer"),
                    step2Trigger: v.Value<int>("step2Trigger"),
                    endTrigger: v.Value<int>("endTrigger"),
                    removePlugFacilities: v.Value<int>("removePlugPlants"),
                    removeSocketFacilities: v.Value<int>("removeSocketPlants"));
            }

            var marketSection = Require("resourceMarket");
            var ladders = new Dictionary<ResourceType, LadderConfig>();
            foreach (var (resourceName, resource) in ResourceNames)
            {
                var ladder = marketSection["ladder"]![resourceName]!;
                ladders[resource] = new LadderConfig(
                    prices: ladder["prices"]!.ToObject<List<int>>()!,
                    slotsPerPrice: ladder.Value<int>("slotsPerPrice"),
                    totalTokens: marketSection["totalTokens"]!.Value<int>(resourceName),
                    initialFill: marketSection["initialFill"]!.Value<int>(resourceName));
            }

            var map = Require("maps")[mapId]
                ?? throw new InvalidDataException($"Data file has no map '{mapId}' in its 'maps' section.");
            var regions = map["cities"]!
                .Select(c => new Region(c.Value<string>("id")!, c.Value<int>("area")))
                .ToList();
            var edges = map["edges"]!
                .Select(e => new RegionEdge(e.Value<string>("a")!, e.Value<string>("b")!, e.Value<int>("cost")))
                .ToList();
            var layouts = map["cities"]!
                .Select(c => new CityLayout(
                    c.Value<string>("id")!,
                    c.Value<int>("area"),
                    c.Value<int>("x"),
                    c.Value<int>("y"),
                    c.Value<string>("code")))
                .ToList();

            return new GameData(
                payment, facilities, resupply, playerCounts, ladders,
                Require("buildCostByOccupant").ToObject<List<int>>()!,
                Require("startingCash").Value<int>(),
                Require("market").Value<int>("active"),
                Require("market").Value<int>("future"),
                Require("market").Value<int>("step3Active"),
                Require("market").Value<int>("plugTierMax"),
                Require("market").Value<int>("discountMinimumBid"),
                regions, edges, layouts,
                mapId, map.Value<string>("name") ?? mapId);
        }

        private static FuelKind ParseFuel(string aiGridResource) => aiGridResource switch
        {
            "electricity" => FuelKind.Electricity,
            "water" => FuelKind.Water,
            "chips" => FuelKind.Chips,
            "bandwidth" => FuelKind.Bandwidth,
            "electricity|water" => FuelKind.ElectricityOrWater,
            "none" => FuelKind.None,
            _ => throw new InvalidDataException($"Unknown aiGridResource '{aiGridResource}'."),
        };
    }
}
