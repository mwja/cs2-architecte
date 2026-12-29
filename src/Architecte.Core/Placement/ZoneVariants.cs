using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Architecte.Core.Placement
{
    /// <summary>A game zone a design could be registered for (the game layer fills it from the zone prefabs that match
    /// the design's kind and density).</summary>
    public struct ZoneCandidate
    {
        public string Name;
        /// <summary>Theme prefab name ("European", "North American"; "" when the zone has none).</summary>
        public string Theme;
        /// <summary>A zone of the base game (<see cref="VariantPlan.IsBaseZoneName"/>, and not tagged as DLC / asset
        /// pack content by the game layer). Region packs, DLC and other mods' zones are not.</summary>
        public bool IsBase;

        public ZoneCandidate(string? name, string? theme, bool isBase)
        {
            Name = name ?? "";
            Theme = theme ?? "";
            IsBase = isBase;
        }

        public override string ToString() => $"{Name} ({(Theme.Length > 0 ? Theme : "no theme")}{(IsBase ? ", base" : "")})";
    }

    /// <summary>Which zone variants a design registers (5 level prefabs each, "{configId}_{zoneSlug}_L{n}").
    ///
    /// - Place-only designs (built on Architecte plots, never spawned by the game): ONE variant per city theme the
    ///   player plays (<paramref name="themes"/>, from the cities seen; both base themes until one is known): the
    ///   base-game zone of that theme (EU or NA). Office and industrial base zones have no theme: the one base zone.
    /// - Grow-naturally designs: every base-game zone of the design's type and density (the zone spawner needs the
    ///   zone), never a region pack's, a DLC's or another mod's zone.
    /// - Always: the variants placed buildings use (<see cref="VariantIndex"/>), so saves keep loading, and while a
    ///   design is "legacy" (it existed before this rule, the index can't know every city yet) every base variant.
    /// The candidates are the zones that already match the design's kind/density (same type only).</summary>
    public static class VariantPlan
    {
        public const string European = "European";
        public const string NorthAmerican = "North American";
        public static readonly string[] BaseThemes = { European, NorthAmerican };

        /// <summary>The base game's zones Architecte builds for, in preference order (the first match of a theme is its
        /// place-only variant: plain zones before their row / special forms). Waterfront, old town, region-pack
        /// ("Residential Low" without a theme, "UbPr …", "CCP5 …", "Pack9-…") and mod zones are not in it.</summary>
        public static readonly string[] BaseZoneNames =
        {
            "EU Residential Low", "NA Residential Low",
            "EU Residential Medium", "NA Residential Medium",
            "EU Residential Medium Row", "NA Residential Medium Row",
            "EU Residential High", "NA Residential High",
            "EU Residential Mixed", "NA Residential Mixed",
            "EU Commercial Low", "NA Commercial Low",
            "EU Commercial High", "NA Commercial High",
            "Office Low", "Office High",
            "Industrial Manufacturing",
        };

        public static bool IsBaseZoneName(string? name) => name != null && Array.IndexOf(BaseZoneNames, name) >= 0;

        /// <summary>Preference rank of a zone name (base zones in list order, everything else after them).</summary>
        public static int Rank(string? name)
        {
            var i = name == null ? -1 : Array.IndexOf(BaseZoneNames, name);
            return i >= 0 ? i : BaseZoneNames.Length;
        }

        /// <summary>The place-only variant for a city theme: the most preferred base zone of that theme; else (office,
        /// industrial: no themed zones) the most preferred base zone without a theme; else the most preferred base
        /// zone; else (no base zone matches at all) the first candidate. Null when there are no candidates.</summary>
        public static string? PickForTheme(IReadOnlyList<ZoneCandidate>? candidates, string? theme)
        {
            if (candidates == null || candidates.Count == 0) return null;
            var sorted = Sorted(candidates);
            if (!string.IsNullOrEmpty(theme))
                foreach (var c in sorted)
                    if (c.IsBase && c.Theme == theme) return c.Name;
            foreach (var c in sorted)
                if (c.IsBase && c.Theme.Length == 0) return c.Name;
            foreach (var c in sorted)
                if (c.IsBase) return c.Name;
            return sorted[0].Name;
        }

        /// <summary>Zone names to register for a design (candidate order: preference). <paramref name="usedZones"/>:
        /// zones of this design's variants that placed buildings use (kept when they still match: a variant whose zone
        /// no longer matches the design is a retired one, see DesignMigration). <paramref name="themes"/>: city themes
        /// to cover for place-only designs; null/empty = both base themes.</summary>
        public static List<string> Select(IReadOnlyList<ZoneCandidate>? candidates, bool natural, IEnumerable<string>? themes,
            IEnumerable<string>? usedZones = null, bool legacy = false)
        {
            var result = new List<string>();
            if (candidates == null || candidates.Count == 0) return result;
            var sorted = Sorted(candidates);
            var want = new HashSet<string>(StringComparer.Ordinal);
            if (natural || legacy)
                foreach (var c in sorted)
                    if (c.IsBase) want.Add(c.Name);
            if (!natural)
            {
                var list = themes?.Where(t => !string.IsNullOrEmpty(t)).Distinct().ToList() ?? new List<string>();
                if (list.Count == 0) list.AddRange(BaseThemes);
                foreach (var t in list)
                {
                    var pick = PickForTheme(sorted, t);
                    if (pick != null) want.Add(pick);
                }
            }
            if (want.Count == 0) want.Add(sorted[0].Name); // nothing base matches: still register one variant
            if (usedZones != null)
                foreach (var z in usedZones)
                    if (z != null) want.Add(z);
            foreach (var c in sorted)
                if (want.Contains(c.Name)) result.Add(c.Name);
            return result;
        }

        private static List<ZoneCandidate> Sorted(IReadOnlyList<ZoneCandidate> candidates)
        {
            var list = new List<ZoneCandidate>(candidates);
            // Stable: preference rank, then name.
            return list.Select((c, i) => (c, i)).OrderBy(x => Rank(x.c.Name)).ThenBy(x => x.c.Name, StringComparer.Ordinal).ThenBy(x => x.i).Select(x => x.c).ToList();
        }
    }

    /// <summary>ModsData/Architecte/variants.txt: what the game layer must keep registering across restarts.
    /// - variants used by placed buildings ("{configId}_{zoneSlug}"), recorded when a building of a variant is spawned,
    ///   when a city is saved and when one is loaded; never pruned (a deleted design's entries are simply ignored);
    /// - the city themes seen (which place-only variant(s) to register at boot, before a city is loaded);
    /// - legacy designs: designs that existed before the one-variant rule. Cities saved before it may use any of
    ///   their base variants, and the index can only learn them city by city, so while the file's legacy generation
    ///   equals <see cref="CurrentLegacyGeneration"/> these designs keep all base variants. Bumping the constant in a
    ///   later version ends that window (anything still missing then is caught on load: see DesignMigrationSystem).
    /// Text format, one entry per line: "theme=…", "legacy=…", "legacy-generation=N", anything else = a variant id;
    /// '#' starts a comment.</summary>
    public sealed class VariantIndex
    {
        public const int CurrentLegacyGeneration = 1;

        private readonly SortedSet<string> m_Variants = new SortedSet<string>(StringComparer.Ordinal);
        private readonly SortedSet<string> m_Themes = new SortedSet<string>(StringComparer.Ordinal);
        private readonly SortedSet<string> m_Legacy = new SortedSet<string>(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Variants => m_Variants;
        public IReadOnlyCollection<string> Themes => m_Themes;
        public IReadOnlyCollection<string> Legacy => m_Legacy;
        public int LegacyGeneration { get; private set; } = CurrentLegacyGeneration;
        /// <summary>Changed since it was parsed / last marked saved.</summary>
        public bool Dirty { get; private set; }

        public bool Add(string? variantId)
        {
            if (string.IsNullOrWhiteSpace(variantId)) return false;
            var added = m_Variants.Add(variantId!.Trim());
            Dirty |= added;
            return added;
        }

        public int AddRange(IEnumerable<string>? variantIds)
        {
            var n = 0;
            if (variantIds != null) foreach (var v in variantIds) if (Add(v)) n++;
            return n;
        }

        public bool AddTheme(string? theme)
        {
            if (string.IsNullOrWhiteSpace(theme)) return false;
            var added = m_Themes.Add(theme!.Trim());
            Dirty |= added;
            return added;
        }

        public bool AddLegacy(string? configId)
        {
            if (string.IsNullOrWhiteSpace(configId)) return false;
            var added = m_Legacy.Add(configId!.Trim());
            Dirty |= added;
            return added;
        }

        public bool Contains(string variantId) => m_Variants.Contains(variantId);

        /// <summary>True while the design keeps every base variant (listed as legacy, window still open).</summary>
        public bool IsLegacy(string? configId) => configId != null && LegacyGeneration == CurrentLegacyGeneration && m_Legacy.Contains(configId);

        /// <summary>Zone slugs of the recorded variants of a config ("{configId}_{slug}").</summary>
        public List<string> UsedZoneSlugs(string configId)
        {
            var prefix = configId + "_";
            var list = new List<string>();
            foreach (var v in m_Variants)
                if (v.Length > prefix.Length && v.StartsWith(prefix, StringComparison.Ordinal)) list.Add(v.Substring(prefix.Length));
            return list;
        }

        public void MarkSaved() => Dirty = false;

        /// <summary>First run of the one-variant rule (no index file yet): every design already in the library is legacy.</summary>
        public static VariantIndex Seed(IEnumerable<string>? existingConfigIds)
        {
            var i = new VariantIndex();
            if (existingConfigIds != null) foreach (var id in existingConfigIds) i.AddLegacy(id);
            i.Dirty = true;
            return i;
        }

        public static VariantIndex Parse(string? text)
        {
            var i = new VariantIndex { LegacyGeneration = 0 };
            if (text != null)
                foreach (var raw in text.Split('\n'))
                {
                    var hash = raw.IndexOf('#');
                    var line = (hash >= 0 ? raw.Substring(0, hash) : raw).Trim();
                    if (line.Length == 0) continue;
                    if (line.StartsWith("theme=", StringComparison.Ordinal)) i.m_Themes.Add(line.Substring(6).Trim());
                    else if (line.StartsWith("legacy=", StringComparison.Ordinal)) i.m_Legacy.Add(line.Substring(7).Trim());
                    else if (line.StartsWith("legacy-generation=", StringComparison.Ordinal))
                        i.LegacyGeneration = int.TryParse(line.Substring(18).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var g) ? g : 0;
                    else if (line.IndexOf('=') < 0) i.m_Variants.Add(line);
                }
            i.Dirty = false;
            return i;
        }

        public string ToText()
        {
            var sb = new StringBuilder();
            sb.Append("# Architecte zone variants. Variants listed here stay registered so the cities that use them load.\n");
            sb.Append("# Don't edit while the game runs. Deleting this file makes every current design legacy again.\n");
            sb.Append("legacy-generation=").Append(LegacyGeneration.ToString(CultureInfo.InvariantCulture)).Append('\n');
            foreach (var t in m_Themes) sb.Append("theme=").Append(t).Append('\n');
            foreach (var l in m_Legacy) sb.Append("legacy=").Append(l).Append('\n');
            foreach (var v in m_Variants) sb.Append(v).Append('\n');
            return sb.ToString();
        }
    }
}
