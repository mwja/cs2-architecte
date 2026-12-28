namespace Architecte.Core.Math
{
    /// <summary>SplitMix64-based RNG. Use this everywhere instead of System.Random: generation must be
    /// bit-identical across runtimes (Unity Mono vs .NET 8) and mod versions, because buildings are
    /// regenerated from their saved config + seed on every load.</summary>
    public sealed class DeterministicRandom
    {
        private ulong _state;

        public DeterministicRandom(ulong seed) { _state = seed; }

        /// <summary>Derive an independent stream (e.g. per level, per facade) without disturbing this one.</summary>
        public DeterministicRandom Fork(ulong salt) => new DeterministicRandom(Mix(_state ^ Mix(salt + 0x9E3779B97F4A7C15UL)));

        public ulong NextULong()
        {
            _state += 0x9E3779B97F4A7C15UL;
            return Mix(_state);
        }

        /// <summary>Uniform float in [0, 1).</summary>
        public float NextFloat() => (NextULong() >> 40) * (1.0f / (1UL << 24));

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        /// <summary>Uniform int in [minInclusive, maxExclusive).</summary>
        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextULong() % (ulong)(maxExclusive - minInclusive));
        }

        public bool Chance(float p) => NextFloat() < p;

        public static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>Stable 64-bit hash of a string (FNV-1a), for deriving seeds from ids.</summary>
        public static ulong HashString(string s)
        {
            ulong h = 14695981039346656037UL;
            foreach (var c in s) { h ^= c; h *= 1099511628211UL; }
            return h;
        }
    }
}
