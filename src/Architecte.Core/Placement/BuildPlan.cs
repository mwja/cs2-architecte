using System;
using System.Collections.Generic;
using System.Globalization;

namespace Architecte.Core.Placement
{
    /// <summary>One zone a design is registered for (a design matches several game zones, e.g. the EU and NA
    /// variants of "residential medium").</summary>
    public struct ZoneVariant
    {
        public string ZoneName;
        /// <summary>Theme prefab name of the zone ("" when it has none).</summary>
        public string Theme;

        public ZoneVariant(string? zoneName, string? theme)
        {
            ZoneName = zoneName ?? "";
            Theme = theme ?? "";
        }
    }

    /// <summary>Pure rules for "build on an unzoned lot": which zone the lot gets and the default design name.</summary>
    public static class BuildPlan
    {
        /// <summary>Index of the variant whose zone the lot is given when the design is built there:
        /// 1. the zone the lot cells already have, when the design is registered for it (no visible change);
        /// 2. else the first variant of the city's theme (an EU city gets the EU zone);
        /// 3. else a variant with no theme, else the first one. -1 when there are none.</summary>
        public static int ChooseZone(IReadOnlyList<ZoneVariant>? variants, string? currentZoneName, string? cityTheme)
        {
            if (variants == null || variants.Count == 0) return -1;
            if (!string.IsNullOrEmpty(currentZoneName))
                for (var i = 0; i < variants.Count; i++)
                    if (string.Equals(variants[i].ZoneName, currentZoneName, StringComparison.Ordinal)) return i;
            if (!string.IsNullOrEmpty(cityTheme))
                for (var i = 0; i < variants.Count; i++)
                    if (string.Equals(variants[i].Theme, cityTheme, StringComparison.Ordinal)) return i;
            for (var i = 0; i < variants.Count; i++)
                if (string.IsNullOrEmpty(variants[i].Theme)) return i;
            return 0;
        }

        /// <summary>"{prefix} N" with the lowest N ≥ count+1 not used by an existing name (case-insensitive), so
        /// a unique building gets a unique default name.</summary>
        public static string DefaultName(IEnumerable<string?>? existingNames, string prefix = "Building")
        {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (existingNames != null)
                foreach (var n in existingNames)
                    if (n != null) taken.Add(n.Trim());
            var i = taken.Count + 1;
            while (taken.Contains(prefix + " " + i.ToString(CultureInfo.InvariantCulture))) i++;
            return prefix + " " + i.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Row-major cell array resized to a new lot, keeping each cell at the same (x, z); new cells are
        /// 0 (auto). Null in, null out.</summary>
        public static T[]? ResizeCells<T>(T[]? cells, int oldWidth, int oldDepth, int newWidth, int newDepth)
        {
            if (cells == null) return null;
            var output = new T[newWidth * newDepth];
            for (var z = 0; z < System.Math.Min(oldDepth, newDepth); z++)
                for (var x = 0; x < System.Math.Min(oldWidth, newWidth); x++)
                {
                    var i = z * oldWidth + x;
                    if (i < cells.Length) output[z * newWidth + x] = cells[i];
                }
            return output;
        }
    }
}
