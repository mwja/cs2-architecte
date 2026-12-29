using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Architecte.Core.Props;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Maps <see cref="BoundaryKind"/> (hedge, residential fence, industrial fence) to vanilla fence-type
    /// net lanes, the way vanilla growables draw them: in their ObjectSubLanes (e.g. 'HedgeLow Placeholder',
    /// 'HedgeLow01', EU_FenceResidentialHigh01, FenceIndustrialHigh01 seen in the vanilla dump).
    /// <list type="number">
    /// <item>Candidates: reachable <see cref="NetLanePrefab"/>s that are fences (UtilityLane.m_UtilityType has
    /// <see cref="UtilityTypes.Fence"/>) or are named *Hedge* / *Fence*; no DLC ContentPrerequisite. Named Hedge ->
    /// Hedge, named *Industrial* -> FenceIndustrial, other fences -> FenceResidential.</item>
    /// <item>Ranking: usage in vanilla growables' ObjectSubLanes (per theme), then 'Placeholder' variants first
    /// (they pick a random model per lane, as vanilla does), then name. Top 3 are a kind's variants; a design
    /// uses one of them for all its runs.</item>
    /// <item>Theme: EU_ / NA_ prefixed lanes only for that theme.</item>
    /// </list></summary>
    public static class BoundaryCatalog
    {
        public const int MaxVariants = 3;

        private sealed class Candidate
        {
            public NetLanePrefab Prefab;
            public string Name;
            public bool Placeholder;
            public int Used, UsedEU, UsedNA;
        }

        private static readonly Dictionary<BoundaryKind, List<Candidate>> s_ByKind = new Dictionary<BoundaryKind, List<Candidate>>();
        private static readonly Dictionary<string, List<NetLanePrefab>> s_Cache = new Dictionary<string, List<NetLanePrefab>>(StringComparer.Ordinal);

        public static bool Ready { get; private set; }
        public static string Summary { get; private set; } = "not read";

        public static void Read(EntityManager em, PrefabSystem prefabSystem)
        {
            s_ByKind.Clear(); s_Cache.Clear();
            Ready = false;
            if (!VanillaPrefabIndex.Built) VanillaPrefabIndex.Build(em, prefabSystem);

            var used = new Dictionary<NetLanePrefab, int[]>(); // total, EU, NA
            int growables = 0, withLanes = 0;
            foreach (var b in VanillaPrefabIndex.OfType<BuildingPrefab>())
            {
                if (!b.TryGet<SpawnableBuilding>(out _)) continue;
                growables++;
                if (!b.TryGet<ObjectSubLanes>(out var sl) || sl.m_SubLanes == null) continue;
                withLanes++;
                var theme = b.TryGet<ThemeObject>(out var th) && th.m_Theme != null ? PropCatalog.ThemeKey(th.m_Theme.name) : "";
                foreach (var l in sl.m_SubLanes)
                {
                    if (l?.m_LanePrefab == null) continue;
                    if (!used.TryGetValue(l.m_LanePrefab, out var u)) used[l.m_LanePrefab] = u = new int[3];
                    u[0]++;
                    if (theme == "EU") u[1]++; else if (theme == "NA") u[2]++;
                }
            }

            foreach (var p in VanillaPrefabIndex.OfType<NetLanePrefab>())
            {
                if (string.IsNullOrEmpty(p.name) || p.TryGet<ContentPrerequisite>(out _)) continue;
                var fence = p.TryGet<Game.Prefabs.UtilityLane>(out var ul) && (ul.m_UtilityType & UtilityTypes.Fence) != 0;
                var hedgeName = p.name.IndexOf("Hedge", StringComparison.OrdinalIgnoreCase) >= 0;
                var fenceName = p.name.IndexOf("Fence", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!fence && !hedgeName && !fenceName) continue;
                if (!(p is NetLaneGeometryPrefab)) continue; // must have a visible mesh
                BoundaryKind kind = hedgeName ? BoundaryKind.Hedge
                    : p.name.IndexOf("Industrial", StringComparison.OrdinalIgnoreCase) >= 0 ? BoundaryKind.FenceIndustrial
                    : BoundaryKind.FenceResidential;
                var c = new Candidate { Prefab = p, Name = p.name, Placeholder = p.name.IndexOf("Placeholder", StringComparison.OrdinalIgnoreCase) >= 0 };
                if (used.TryGetValue(p, out var u)) { c.Used = u[0]; c.UsedEU = u[1]; c.UsedNA = u[2]; }
                if (!s_ByKind.TryGetValue(kind, out var list)) s_ByKind[kind] = list = new List<Candidate>();
                list.Add(c);
            }
            foreach (var kv in s_ByKind) kv.Value.Sort(Compare(""));
            Ready = true;
            var missing = Enum.GetValues(typeof(BoundaryKind)).Cast<BoundaryKind>().Where(k => !s_ByKind.ContainsKey(k)).ToList();
            Summary = $"{s_ByKind.Count}/3 boundary kinds mapped" + (missing.Count > 0 ? $", none for: {string.Join(", ", missing)}" : "");

            try
            {
                var sb = new StringBuilder($"[Architecte] Boundary lanes: {Summary}; {growables} vanilla growables ({withLanes} with ObjectSubLanes, {used.Count} distinct lane prefabs)");
                sb.Append("\n    most used sub-lanes in vanilla growables (total/EU/NA): ");
                sb.Append(string.Join(", ", used.OrderByDescending(kv => kv.Value[0]).Take(30).Select(kv => $"{kv.Key.name} [{kv.Key.GetType().Name}] {kv.Value[0]}/{kv.Value[1]}/{kv.Value[2]}")));
                foreach (var k in Enum.GetValues(typeof(BoundaryKind)).Cast<BoundaryKind>())
                {
                    if (!s_ByKind.TryGetValue(k, out var list)) { sb.Append($"\n    {k}: NONE (segments of this kind are skipped)"); continue; }
                    sb.Append($"\n    {k}: {list.Count} candidate(s): ");
                    sb.Append(string.Join(", ", list.Take(12).Select(c => $"{c.Name} (used {c.Used}, EU {c.UsedEU}, NA {c.UsedNA}{(c.Placeholder ? ", placeholder" : "")})")));
                    sb.Append($"\n        chosen EU: [{string.Join(", ", Variants(k, "EU").Select(x => x.name))}] NA: [{string.Join(", ", Variants(k, "NA").Select(x => x.name))}]");
                }
                Mod.LogVerbose(sb.ToString());
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Boundary lanes: logging the mapping failed"); }
        }

        private static Comparison<Candidate> Compare(string themeKey) => (a, b) =>
        {
            int ta = themeKey == "EU" ? a.UsedEU : themeKey == "NA" ? a.UsedNA : a.Used;
            int tb = themeKey == "EU" ? b.UsedEU : themeKey == "NA" ? b.UsedNA : b.Used;
            if (ta != tb) return tb.CompareTo(ta);
            if (a.Used != b.Used) return b.Used.CompareTo(a.Used);
            if (a.Placeholder != b.Placeholder) return a.Placeholder ? -1 : 1;
            return string.CompareOrdinal(a.Name, b.Name);
        };

        public static IReadOnlyList<NetLanePrefab> Variants(BoundaryKind kind, string themeKey)
        {
            var key = $"{(int)kind}|{themeKey}";
            if (s_Cache.TryGetValue(key, out var cached)) return cached;
            var result = new List<NetLanePrefab>();
            if (s_ByKind.TryGetValue(kind, out var all))
            {
                IEnumerable<Candidate> pool = all;
                if (themeKey == "EU") pool = pool.Where(c => !c.Name.StartsWith("NA_", StringComparison.Ordinal));
                else if (themeKey == "NA") pool = pool.Where(c => !c.Name.StartsWith("EU_", StringComparison.Ordinal));
                var list = pool.ToList();
                list.Sort(Compare(themeKey));
                // Prefer prefabs vanilla actually uses; only fall back to unused ones when nothing is used.
                var usedOnes = list.Where(c => c.Used > 0).ToList();
                foreach (var c in (usedOnes.Count > 0 ? usedOnes : list).Take(MaxVariants)) result.Add(c.Prefab);
            }
            s_Cache[key] = result;
            return result;
        }

        public static NetLanePrefab Pick(BoundaryKind kind, string themeKey, byte variant)
        {
            var v = Variants(kind, themeKey);
            if (v.Count == 0 && kind == BoundaryKind.FenceResidential) v = Variants(BoundaryKind.Hedge, themeKey); // residential: hedge instead
            return v.Count == 0 ? null : v[variant % v.Count];
        }
    }
}
