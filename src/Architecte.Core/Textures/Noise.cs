namespace Architecte.Core.Textures
{
    /// <summary>Deterministic, PERIODIC 2D noise for procedural textures.
    /// <para>All functions take tile-normalised coordinates (u, v) in [0, 1) plus integer lattice periods
    /// (periodX, periodY): the lattice has exactly that many cells across the tile and wraps, so a tile
    /// painted with these functions repeats seamlessly. Pick periods from real-world sizes, e.g.
    /// <c>periodX = round(tileWidthMetres / featureMetres)</c>, so features stay roughly square.</para>
    /// <para>Determinism: lattice values come from integer hashing only (no System.Random, no
    /// transcendental Math calls); the float arithmetic is plain IEEE add/mul/floor, so results are
    /// identical on .NET and Unity Mono.</para></summary>
    public static class Noise
    {
        /// <summary>Integer hash of a lattice point (lowbias32-style finaliser).</summary>
        public static uint Hash(int x, int y, uint seed)
        {
            unchecked
            {
                uint h = seed ^ 0x9E3779B9u;
                h ^= (uint)x * 0x85EBCA6Bu;
                h = Mix(h);
                h ^= (uint)y * 0xC2B2AE35u;
                return Mix(h);
            }
        }

        /// <summary>Hash of a single value (e.g. an element index).</summary>
        public static uint Hash(uint a, uint seed) { unchecked { return Mix(seed ^ Mix(a + 0x9E3779B9u)); } }

        /// <summary>lowbias32 by Chris Wellons.</summary>
        public static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16; h *= 0x7FEB352Du;
                h ^= h >> 15; h *= 0x846CA68Bu;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>Hash mapped to [0, 1) using the top 24 bits (exact in float).</summary>
        public static float To01(uint h) => (h >> 8) * (1.0f / 16777216f);

        public static float Hash01(int x, int y, uint seed) => To01(Hash(x, y, seed));

        /// <summary>Positive modulo.</summary>
        public static int Wrap(int i, int period)
        {
            int r = i % period;
            return r < 0 ? r + period : r;
        }

        private static int FloorToInt(float f)
        {
            int i = (int)f;
            return f < i ? i - 1 : i;
        }

        private static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);

        /// <summary>Periodic value noise in [-1, 1].</summary>
        public static float Value(float u, float v, int periodX, int periodY, uint seed)
        {
            float X = u * periodX, Y = v * periodY;
            int ix = FloorToInt(X), iy = FloorToInt(Y);
            float fx = X - ix, fy = Y - iy;
            int x0 = Wrap(ix, periodX), x1 = Wrap(ix + 1, periodX);
            int y0 = Wrap(iy, periodY), y1 = Wrap(iy + 1, periodY);
            float a = To01(Hash(x0, y0, seed)), b = To01(Hash(x1, y0, seed));
            float c = To01(Hash(x0, y1, seed)), d = To01(Hash(x1, y1, seed));
            float sx = Fade(fx), sy = Fade(fy);
            float top = a + (b - a) * sx, bottom = c + (d - c) * sx;
            return (top + (bottom - top) * sy) * 2f - 1f;
        }

        // 8 gradient directions (unit length), indexed by hash bits.
        private static readonly float[] GradX = { 1f, -1f, 0f, 0f, 0.70710678f, -0.70710678f, 0.70710678f, -0.70710678f };
        private static readonly float[] GradY = { 0f, 0f, 1f, -1f, 0.70710678f, 0.70710678f, -0.70710678f, -0.70710678f };

        private static float GradDot(int x, int y, uint seed, float dx, float dy)
        {
            int g = (int)(Hash(x, y, seed) >> 29); // top 3 bits
            return GradX[g] * dx + GradY[g] * dy;
        }

        /// <summary>Periodic gradient (Perlin-style) noise, roughly in [-1, 1].</summary>
        public static float Gradient(float u, float v, int periodX, int periodY, uint seed)
        {
            float X = u * periodX, Y = v * periodY;
            int ix = FloorToInt(X), iy = FloorToInt(Y);
            float fx = X - ix, fy = Y - iy;
            int x0 = Wrap(ix, periodX), x1 = Wrap(ix + 1, periodX);
            int y0 = Wrap(iy, periodY), y1 = Wrap(iy + 1, periodY);
            float a = GradDot(x0, y0, seed, fx, fy);
            float b = GradDot(x1, y0, seed, fx - 1f, fy);
            float c = GradDot(x0, y1, seed, fx, fy - 1f);
            float d = GradDot(x1, y1, seed, fx - 1f, fy - 1f);
            float sx = Fade(fx), sy = Fade(fy);
            float top = a + (b - a) * sx, bottom = c + (d - c) * sx;
            float r = (top + (bottom - top) * sy) * 1.41421356f;
            return r > 1f ? 1f : (r < -1f ? -1f : r);
        }

        /// <summary>Periodic fractal Brownian motion of gradient noise, normalised to roughly [-1, 1].
        /// Each octave doubles both periods (so it stays periodic) and uses an independent seed.</summary>
        public static float Fbm(float u, float v, int periodX, int periodY, int octaves, uint seed, float gain = 0.5f)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            int px = periodX, py = periodY;
            for (int o = 0; o < octaves; o++)
            {
                sum += Gradient(u, v, px, py, seed + (uint)o * 0x632BE5ABu) * amp;
                norm += amp;
                amp *= gain;
                px *= 2; py *= 2;
            }
            return sum / norm;
        }

        /// <summary>Result of a cellular (Worley) noise lookup. Distances are in lattice-cell units.</summary>
        public readonly struct WorleyResult
        {
            public readonly float F1, F2;
            /// <summary>Hash of the (wrapped) nearest cell: a stable per-cell random id, e.g. for stone tint.</summary>
            public readonly uint CellId;
            public WorleyResult(float f1, float f2, uint cellId) { F1 = f1; F2 = f2; CellId = cellId; }
        }

        /// <summary>Periodic cellular noise: one jittered feature point per cell (jitter 0..1).</summary>
        public static WorleyResult Worley(float u, float v, int periodX, int periodY, uint seed, float jitter = 0.9f)
        {
            float X = u * periodX, Y = v * periodY;
            int ix = FloorToInt(X), iy = FloorToInt(Y);
            float best = float.MaxValue, second = float.MaxValue;
            uint bestId = 0;
            float off = (1f - jitter) * 0.5f;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int cx = ix + dx, cy = iy + dy;
                    uint h = Hash(Wrap(cx, periodX), Wrap(cy, periodY), seed);
                    float fpx = cx + off + jitter * To01(h);
                    float fpy = cy + off + jitter * To01(Mix(h ^ 0x5BD1E995u));
                    float ddx = X - fpx, ddy = Y - fpy;
                    float d2 = ddx * ddx + ddy * ddy;
                    if (d2 < best) { second = best; best = d2; bestId = h; }
                    else if (d2 < second) second = d2;
                }
            }
            return new WorleyResult((float)System.Math.Sqrt(best), (float)System.Math.Sqrt(second), bestId);
        }
    }
}
