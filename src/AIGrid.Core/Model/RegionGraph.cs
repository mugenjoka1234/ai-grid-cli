using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>A region node: abstract id plus the map area it belongs to (the rules).</summary>
    public sealed class Region
    {
        public Region(string id, int area)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Region id required.", nameof(id));
            Id = id;
            Area = area;
        }

        public string Id { get; }
        public int Area { get; }
    }

    /// <summary>An undirected weighted connection between two regions. Cost 0 is legal (metropolis pairs).</summary>
    public sealed class RegionEdge
    {
        public RegionEdge(string a, string b, int cost)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b))
                throw new ArgumentException("Edge endpoints required.");
            A = a;
            B = b;
            Cost = cost;
        }

        public string A { get; }
        public string B { get; }
        public int Cost { get; }
    }

    /// <summary>
    /// The immutable board: abstract nodes + weighted edges, no geography (locked design).
    /// Occupancy lives on players, not here — the graph never changes during a game.
    /// </summary>
    public sealed class RegionGraph
    {
        private readonly Dictionary<string, Region> _regions;
        private readonly Dictionary<string, List<(string RegionId, int Cost)>> _adjacency;

        public RegionGraph(IEnumerable<Region> regions, IEnumerable<RegionEdge> edges)
        {
            _regions = new Dictionary<string, Region>();
            foreach (var region in regions)
            {
                if (_regions.ContainsKey(region.Id))
                    throw new ArgumentException($"Duplicate region id '{region.Id}'.", nameof(regions));
                _regions[region.Id] = region;
            }

            _adjacency = _regions.Keys.ToDictionary(id => id, _ => new List<(string, int)>());
            foreach (var edge in edges)
            {
                if (edge.A == edge.B)
                    throw new ArgumentException($"Self-loop on '{edge.A}'.", nameof(edges));
                if (!_regions.ContainsKey(edge.A) || !_regions.ContainsKey(edge.B))
                    throw new ArgumentException($"Edge {edge.A}–{edge.B} references unknown region.", nameof(edges));
                if (edge.Cost < 0)
                    throw new ArgumentException($"Edge {edge.A}–{edge.B} has negative cost.", nameof(edges));
                _adjacency[edge.A].Add((edge.B, edge.Cost));
                _adjacency[edge.B].Add((edge.A, edge.Cost));
            }
        }

        public IReadOnlyCollection<Region> Regions => _regions.Values;

        public Region GetRegion(string id) =>
            _regions.TryGetValue(id, out var region)
                ? region
                : throw new InvalidOperationException($"Unknown region '{id}'.");

        public IEnumerable<(string RegionId, int Cost)> Neighbors(string id)
        {
            GetRegion(id);
            return _adjacency[id];
        }

        /// <summary>Direct edge cost, or null when the regions are not adjacent (0 is a real cost).</summary>
        public int? EdgeCost(string a, string b)
        {
            GetRegion(a);
            GetRegion(b);
            foreach (var (regionId, cost) in _adjacency[a])
                if (regionId == b) return cost;
            return null;
        }

        /// <summary>The playable board for a session: only regions in the chosen areas, with internal edges (the rules).</summary>
        public RegionGraph SubgraphByAreas(IEnumerable<int> areas)
        {
            var areaSet = new HashSet<int>(areas);
            var keptRegions = _regions.Values.Where(r => areaSet.Contains(r.Area)).ToList();
            var keptIds = new HashSet<string>(keptRegions.Select(r => r.Id));
            var keptEdges = new List<RegionEdge>();
            foreach (var (from, neighbors) in _adjacency)
            {
                if (!keptIds.Contains(from)) continue;
                foreach (var (to, cost) in neighbors)
                    if (keptIds.Contains(to) && string.CompareOrdinal(from, to) < 0) // each undirected edge once
                        keptEdges.Add(new RegionEdge(from, to, cost));
            }
            return new RegionGraph(keptRegions, keptEdges);
        }

        /// <summary>
        /// Cheapest total edge cost from any of <paramref name="sources"/> to <paramref name="target"/>
        /// (the rules Phase 4 step 2.2). Routing may pass through any region freely — occupancy
        /// never blocks an edge (step 2.5). Null when unreachable. Dijkstra; the board is ≤42 nodes,
        /// so a linear extract-min is plenty.
        /// </summary>
        public int? CheapestPathCost(IEnumerable<string> sources, string target)
        {
            GetRegion(target);
            var distance = new Dictionary<string, int>();
            foreach (var source in sources)
            {
                GetRegion(source);
                distance[source] = 0;
            }
            if (distance.Count == 0)
                throw new ArgumentException("At least one source region is required.", nameof(sources));

            var settled = new HashSet<string>();
            while (true)
            {
                var current = distance.Where(kv => !settled.Contains(kv.Key))
                    .OrderBy(kv => kv.Value)
                    .Select(kv => kv.Key)
                    .FirstOrDefault();
                if (current is null)
                    return null; // frontier exhausted without reaching the target
                if (current == target)
                    return distance[current];
                settled.Add(current);
                foreach (var (neighbor, cost) in _adjacency[current])
                {
                    var candidate = distance[current] + cost;
                    if (!distance.TryGetValue(neighbor, out var known) || candidate < known)
                        distance[neighbor] = candidate;
                }
            }
        }

        /// <summary>Whether every region is reachable from every other (setup requirement, the rules).</summary>
        public bool IsConnected()
        {
            if (_regions.Count == 0) return true;
            var visited = new HashSet<string>();
            var stack = new Stack<string>();
            stack.Push(_regions.Keys.First());
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                if (!visited.Add(current)) continue;
                foreach (var (neighbor, _) in _adjacency[current])
                    stack.Push(neighbor);
            }
            return visited.Count == _regions.Count;
        }
    }
}
