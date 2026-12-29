using System;
using Architecte.Core.Config;

namespace Architecte.Core.Generation
{
    /// <summary>Player-chosen floor range of a growable design (<see cref="BuildingConfig.MinFloors"/> /
    /// <see cref="BuildingConfig.MaxFloors"/>): level 1 gets the minimum, level 5 the maximum, levels in between are
    /// linearly interpolated (rounded half up, so non-decreasing). Floors are looked up by geometry level, like the
    /// envelopes: with the default geometry levels 1, 3, 5 the L2 prefab shares L1's floors and L4 shares L3's.
    /// <para>Both values 0 = automatic: the <see cref="LevelProgression"/> table and the seed decide, exactly as before
    /// the setting existed (old designs regenerate byte-identically).</para>
    /// <para>"Floors" is the storey count of the tallest stack, ground floor included (mixed use: the shop floor
    /// counts; podium styles: podium + tower), i.e. what the preview reports as Floors.</para></summary>
    public static class FloorRange
    {
        public const int Lowest = 1;

        /// <summary>Highest maximum the editor allows for a zone/density. Industrial sheds stay at most 3 storeys (the
        /// styles cap them there anyway); the high-density cap keeps LOD0 inside the tower triangle budget.</summary>
        public static int Cap(ZoneKind zone, Density density)
        {
            if (zone == ZoneKind.Industrial) return 3;
            switch (density)
            {
                case Density.Low: return 5;
                case Density.Medium: return 15;
                default: return 40;
            }
        }

        /// <summary>True when the config pins its floors (both values set). Service designs never do.</summary>
        public static bool IsSet(BuildingConfig config)
            => config != null && !config.IsService && config.MinFloors > 0 && config.MaxFloors > 0;

        /// <summary>Floors of a geometry level (1..5) for a range: min at 1, max at 5, rounded half up in between.</summary>
        public static int ForGeometryLevel(int min, int max, int geometryLevel)
        {
            if (geometryLevel < 1 || geometryLevel > 5) throw new ArgumentOutOfRangeException(nameof(geometryLevel), geometryLevel, "Level must be 1..5");
            if (max < min) max = min;
            return min + ((max - min) * (geometryLevel - 1) * 2 + 4) / 8;
        }

        /// <summary>Floors of levels 1..5 (index = level - 1) for a range and the design's geometry levels.</summary>
        public static int[] PerLevel(int min, int max, int[]? geometryLevels = null)
        {
            var r = new int[5];
            for (var l = 1; l <= 5; l++) r[l - 1] = ForGeometryLevel(min, max, LevelProgression.GetGeometryLevel(l, geometryLevels));
            return r;
        }

        /// <summary>Validation messages for the range (empty when valid or automatic).</summary>
        public static string? Validate(BuildingConfig c)
        {
            if (c.IsService || (c.MinFloors == 0 && c.MaxFloors == 0)) return null; // services ignore the range
            var cap = Cap(c.Zone, c.Density);
            if (c.MinFloors < Lowest || c.MaxFloors < Lowest)
                return "Floor range needs both a minimum and a maximum of at least 1 (or both 0 for automatic)";
            if (c.MaxFloors < c.MinFloors) return $"Maximum floors ({c.MaxFloors}) must be at least the minimum ({c.MinFloors})";
            if (c.MaxFloors > cap) return $"Maximum floors ({c.MaxFloors}) must be at most {cap} for {c.Zone} / {c.Density}";
            return null;
        }

        /// <summary>The range clamped into what <see cref="Validate"/> accepts for the config's zone/density (0/0 stays
        /// automatic; a half-set range becomes automatic).</summary>
        public static void Clamp(BuildingConfig c)
        {
            if (c.MinFloors <= 0 || c.MaxFloors <= 0) { c.MinFloors = 0; c.MaxFloors = 0; return; }
            var cap = Cap(c.Zone, c.Density);
            c.MaxFloors = System.Math.Min(cap, c.MaxFloors);
            c.MinFloors = System.Math.Max(Lowest, System.Math.Min(c.MinFloors, c.MaxFloors));
        }

        /// <summary>Pins every envelope to the range's floors for its geometry level (in place). Coverage, podium and tower
        /// permissions stay the table's.</summary>
        internal static void Apply(LevelEnvelope[] envelopes, int min, int max)
        {
            foreach (var e in envelopes)
            {
                var f = ForGeometryLevel(min, max, e.GeometryLevel);
                e.MinFloors = f;
                e.MaxFloors = f;
                e.FloorsPinned = true;
            }
        }
    }
}
