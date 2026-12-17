using System;
using System.Collections.Generic;
using System.Linq;

namespace AIGrid.Core.Model
{
    /// <summary>
    /// A player: cash, owned facilities (capped, cap comes from game data), and connected regions.
    /// All state changes go through methods that preserve invariants — cash never negative,
    /// facility cap never exceeded, a region never connected twice (the rules Phase 4).
    /// </summary>
    public sealed class Player
    {
        private readonly List<Facility> _facilities = new();
        private readonly HashSet<string> _connectedRegions = new();

        public Player(string id, int startingCash, int maxFacilities)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("Id required.", nameof(id));
            if (startingCash < 0) throw new ArgumentException("Starting cash cannot be negative.", nameof(startingCash));
            if (maxFacilities < 1) throw new ArgumentException("Facility cap must be positive.", nameof(maxFacilities));

            Id = id;
            Cash = startingCash;
            MaxFacilities = maxFacilities;
        }

        public string Id { get; }
        public int Cash { get; private set; }
        public int MaxFacilities { get; }

        public IReadOnlyList<Facility> Facilities => _facilities;
        public IReadOnlyCollection<string> ConnectedRegions => _connectedRegions;
        public int ConnectedRegionCount => _connectedRegions.Count;

        /// <summary>0 when the player owns no facilities (see the rules E8 for that tiebreak case).</summary>
        public int HighestFacilityTier => _facilities.Count == 0 ? 0 : _facilities.Max(f => f.Tier);

        public void Credit(int amount)
        {
            if (amount < 1) throw new ArgumentException("Amount must be positive.", nameof(amount));
            Cash += amount;
        }

        public void Debit(int amount)
        {
            if (amount < 1) throw new ArgumentException("Amount must be positive.", nameof(amount));
            if (amount > Cash)
                throw new InvalidOperationException($"Player {Id} has {Cash}, cannot pay {amount}.");
            Cash -= amount;
        }

        public void AddFacility(Facility facility)
        {
            if (_facilities.Count >= MaxFacilities)
                throw new InvalidOperationException(
                    $"Player {Id} already owns {MaxFacilities} facilities; scrap one first (the rules Phase 2 scrap rule).");
            _facilities.Add(facility);
        }

        public Facility RemoveFacility(int tier)
        {
            var facility = _facilities.FirstOrDefault(f => f.Tier == tier)
                ?? throw new InvalidOperationException($"Player {Id} owns no facility of tier {tier}.");
            _facilities.Remove(facility);
            return facility;
        }

        public bool IsConnectedTo(string regionId) => _connectedRegions.Contains(regionId);

        public void ConnectRegion(string regionId)
        {
            if (string.IsNullOrWhiteSpace(regionId)) throw new ArgumentException("Region id required.", nameof(regionId));
            if (!_connectedRegions.Add(regionId))
                throw new InvalidOperationException($"Player {Id} is already connected to {regionId}.");
        }
    }
}
