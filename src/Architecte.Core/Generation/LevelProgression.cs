using System;
using Architecte.Core.Config;

namespace Architecte.Core.Generation
{
    /// <summary>Per-level growth rules: how tall / dense a building may be at each CS2 level.
    /// Levels that share a geometry level (default geometry levels 1, 3, 5: L2 reuses L1, L4 reuses L3)
    /// get identical envelopes apart from <see cref="LevelEnvelope.Level"/>, because the envelope is looked
    /// up by GeometryLevel, never by Level.</summary>
    public static class LevelProgression
    {
        public static readonly int[] DefaultGeometryLevels = { 1, 3, 5 };

        private readonly struct Row
        {
            public readonly int Min, Max;
            public readonly float Coverage;
            public Row(int min, int max, float coverage) { Min = min; Max = max; Coverage = coverage; }
        }

        private static Row R(int min, int max, float cov) => new Row(min, max, cov);

        // ============================== THE TABLE ==============================
        // [zone][density][geometryLevel - 1] = (MinFloors, MaxFloors, Coverage of the Building cells).
        // Calibrated to the feel of CS2 vanilla growables. Every column must be non-decreasing with level
        // (tested). Medium commercial/office/industrial don't exist in vanilla; they interpolate.
        private static readonly Row[][][] Table =
        {
            // Residential
            new[]
            {
                new[] { R(1, 1, 0.50f), R(1, 2, 0.55f), R(2, 2, 0.60f), R(2, 3, 0.65f), R(2, 3, 0.70f) },      // low: houses
                new[] { R(3, 3, 0.60f), R(3, 4, 0.65f), R(4, 5, 0.70f), R(4, 5, 0.75f), R(5, 6, 0.80f) },      // medium: row / medium
                new[] { R(6, 8, 0.65f), R(6, 10, 0.70f), R(8, 16, 0.75f), R(10, 22, 0.80f), R(12, 30, 0.85f) }, // high: blocks, towers from GL3
            },
            // Commercial
            new[]
            {
                new[] { R(1, 1, 0.60f), R(1, 2, 0.65f), R(1, 2, 0.70f), R(2, 2, 0.75f), R(2, 2, 0.80f) },
                new[] { R(2, 3, 0.65f), R(2, 3, 0.70f), R(2, 4, 0.75f), R(3, 5, 0.80f), R(3, 6, 0.85f) },
                new[] { R(3, 4, 0.70f), R(3, 6, 0.75f), R(4, 8, 0.80f), R(5, 10, 0.85f), R(6, 12, 0.90f) },
            },
            // Office
            new[]
            {
                new[] { R(2, 3, 0.55f), R(2, 3, 0.60f), R(3, 4, 0.65f), R(3, 5, 0.70f), R(4, 5, 0.75f) },
                new[] { R(4, 6, 0.60f), R(4, 7, 0.65f), R(5, 8, 0.70f), R(6, 9, 0.75f), R(6, 10, 0.80f) },
                new[] { R(8, 10, 0.60f), R(8, 14, 0.65f), R(10, 20, 0.70f), R(12, 25, 0.75f), R(15, 30, 0.80f) },
            },
            // Industrial: tall single-storey sheds; a second floor (offices/mezzanine) at higher levels
            new[]
            {
                new[] { R(1, 1, 0.55f), R(1, 1, 0.60f), R(1, 2, 0.65f), R(1, 2, 0.70f), R(2, 2, 0.75f) },
                new[] { R(1, 1, 0.60f), R(1, 2, 0.65f), R(1, 2, 0.70f), R(2, 2, 0.75f), R(2, 2, 0.80f) },
                new[] { R(1, 2, 0.65f), R(1, 2, 0.70f), R(2, 2, 0.75f), R(2, 2, 0.80f), R(2, 2, 0.85f) },
            },
            // MixedUse: housing over a commercial ground floor (floor counts include the ground floor)
            new[]
            {
                new[] { R(2, 2, 0.55f), R(2, 3, 0.60f), R(3, 3, 0.65f), R(3, 4, 0.70f), R(3, 4, 0.75f) },
                new[] { R(3, 4, 0.60f), R(3, 4, 0.65f), R(4, 5, 0.70f), R(4, 6, 0.75f), R(5, 6, 0.80f) },
                new[] { R(6, 8, 0.65f), R(6, 10, 0.70f), R(8, 16, 0.75f), R(10, 20, 0.80f), R(12, 26, 0.85f) },
            },
        };
        // =======================================================================

        /// <summary>The largest listed geometry level ≤ level. Null/empty list → default {1,3,5}. If no listed
        /// level is ≤ level (an invalid list without 1), the smallest listed level is used.</summary>
        public static int GetGeometryLevel(int level, int[]? geometryLevels)
        {
            if (level < 1 || level > 5) throw new ArgumentOutOfRangeException(nameof(level), level, "Level must be 1..5");
            var list = geometryLevels == null || geometryLevels.Length == 0 ? DefaultGeometryLevels : geometryLevels;
            int best = 0, min = int.MaxValue;
            foreach (var g in list)
            {
                if (g < 1 || g > 5) continue;
                if (g < min) min = g;
                if (g <= level && g > best) best = g;
            }
            if (best > 0) return best;
            return min == int.MaxValue ? 1 : min;
        }

        public static LevelEnvelope GetEnvelope(ZoneKind zone, Density density, int level, int[]? geometryLevels = null)
        {
            var gl = GetGeometryLevel(level, geometryLevels);
            var zi = (int)zone;
            var di = (int)density;
            if (zi < 0 || zi >= Table.Length) throw new ArgumentOutOfRangeException(nameof(zone), zone, "Unknown zone");
            if (di < 0 || di > 2) throw new ArgumentOutOfRangeException(nameof(density), density, "Unknown density");
            var row = Table[zi][di][gl - 1];
            return new LevelEnvelope
            {
                Level = level,
                GeometryLevel = gl,
                MinFloors = row.Min,
                MaxFloors = row.Max,
                Coverage = row.Coverage,
                AllowPodium = zone != ZoneKind.Industrial && density != Density.Low,
                AllowTower = zone != ZoneKind.Industrial && density == Density.High && gl >= 3,
            };
        }

        /// <summary>Envelopes for levels 1..5 (index 0 = level 1).</summary>
        public static LevelEnvelope[] GetAllEnvelopes(ZoneKind zone, Density density, int[]? geometryLevels = null)
        {
            var result = new LevelEnvelope[5];
            for (var l = 1; l <= 5; l++) result[l - 1] = GetEnvelope(zone, density, l, geometryLevels);
            return result;
        }
    }
}
