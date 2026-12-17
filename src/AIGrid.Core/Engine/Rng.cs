using System;
using System.Collections.Generic;

namespace AIGrid.Core.Engine
{
    /// <summary>
    /// Seedable randomness source for everything the engine randomizes (seat order, round-1
    /// re-randomization, deck shuffles). Injected, never ambient: a seed + a move log must
    /// replay to the identical game for multiplayer sync and simulation repeatability.
    /// </summary>
    public interface IRng
    {
        /// <summary>Uniform value in [0, maxExclusive).</summary>
        int Next(int maxExclusive);
    }

    /// <summary>
    /// xorshift64* PRNG. Core owns its PRNG instead of using System.Random because Random's
    /// algorithm is not guaranteed identical between .NET 8 (tests/sim) and graphical client's Mono —
    /// cross-platform replay requires bit-identical sequences from the same seed.
    /// </summary>
    public sealed class XorShiftRng : IRng
    {
        private ulong _state;

        public XorShiftRng(ulong seed)
        {
            // xorshift is stuck forever at an all-zero state; substitute a fixed nonzero seed.
            _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed;
        }

        public int Next(int maxExclusive)
        {
            if (maxExclusive < 1)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive), "Bound must be at least 1.");
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            var value = _state * 0x2545F4914F6CDD1DUL;
            // Modulo bias is negligible at game-sized ranges (players, cards, areas).
            return (int)(value % (ulong)maxExclusive);
        }
    }

    public static class RngExtensions
    {
        /// <summary>In-place Fisher–Yates shuffle.</summary>
        public static void Shuffle<T>(this IRng rng, IList<T> list)
        {
            for (var i = list.Count - 1; i > 0; i--)
            {
                var j = rng.Next(i + 1);
                (list[i], list[j]) = (list[j], list[i]);
            }
        }
    }
}
