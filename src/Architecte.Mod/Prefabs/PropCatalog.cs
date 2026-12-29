using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Architecte.Core.Config;
using Architecte.Core.Props;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Maps the core's abstract <see cref="PropKind"/>s to real vanilla prop prefabs.
    ///
    /// How a kind's prefabs are chosen (read once at registration, managed prefab components only):
    /// <list type="number">
    /// <item>Candidates: every reachable <see cref="StaticObjectPrefab"/> (not a building / extension, no DLC
    /// <see cref="ContentPrerequisite"/>) whose name matches the kind's name pattern (see <see cref="Rules"/>; names
    /// taken from the vanilla asset list: GardenBench01, SwingSet01, ACVentRoof01, LightpolePark01, EU_WallLight03 ...),
    /// and whose mesh is not much bigger than the planner assumed (<see cref="PropKinds.MaxExtent"/>).</item>
    /// <item>Ranking: how often vanilla growables use the prefab in their own ObjectSubObjects (counted per
    /// theme), so our buildings get the props vanilla buildings actually carry. The top 4 become the variants
    /// (<see cref="PropPlacement.Variant"/> picks one); kinds vanilla growables never use fall back to the
    /// matching names in name order.</item>
    /// <item>Theme: EU_ / NA_ prefixed prefabs only go to designs of that theme (unprefixed ones go everywhere).
    /// Street lamps follow the zone (LightpolePark for residential, Commercial, Industrial).</item>
    /// <item>Rooftop vents with no named match fall back to the props vanilla growables most often put on roofs.</item>
    /// </list>
    /// Everything chosen, and the most-used vanilla sub-objects, are logged ("[Architecte] Props: ...").
    ///
    /// Decorative copies: candidates that are pedestrian spawn locations (ActivityLocation: benches, swings,
    /// playground sets, picnic tables ...) also get an "Architecte_Deco_&lt;name&gt;" copy without the activity /
    /// spawn-location components (same meshes, so no extra VRAM). Props deep in the lot use it, see
    /// <see cref="Architecte.Core.Props.PropAccess"/> for why (vanilla "no pedestrian access" icons).</summary>
    public static class PropCatalog
    {
        private sealed class Rule
        {
            public PropKind Kind;
            public Regex Pattern;
            public Regex Exclude;
            public Rule(PropKind k, string pattern, string exclude = null)
            {
                Kind = k;
                Pattern = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                Exclude = exclude == null ? null : new Regex(exclude, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }

        private static readonly Rule[] Rules =
        {
            new Rule(PropKind.TreeDeciduous, @"^(EU_|NA_)?(Oak|Linden|LondonPlane|Chestnut|Alder|Birch|Poplar|Hickory|Apple|Maple|Elm|Beech|Ash|Lime|Plane)\w*Tree\d+$|^CherryBlossom\d+$"),
            new Rule(PropKind.TreeConifer, @"^(EU_|NA_)?(Pine|Spruce|Fir|Cypress|StonePine|Cedar|Larch)\w*\d+$", @"Palm|Pillar|Pier|Fire"),
            new Rule(PropKind.Shrub, @"^(GreenBushCity|FlowerBushCity|GreenBushWild|FlowerBushWild)\d+$"),
            new Rule(PropKind.Hedge, @"^HedgePiece(Low|High)\d+$"),
            new Rule(PropKind.Bench, @"^(GardenBench|ParkBench|Bench)\d+$"),
            new Rule(PropKind.Swing, @"^SwingSet\d+$"),
            new Rule(PropKind.PlaygroundSet, @"^(PlaygroundPlayset|ClimbingFrame)\d+$"),
            new Rule(PropKind.Slide, @"^Slide\d+$"),
            new Rule(PropKind.PicnicTable, @"^(CampgroundTableset|PicnicTable)\d+$"),
            new Rule(PropKind.StreetLamp, @"^Lightpole(Park|Commercial|Industrial)\d+$"),
            new Rule(PropKind.Bollard, @"^Bollard\d+$"),
            new Rule(PropKind.Planter, @"^(PotRandom|Planter|FlowerPot|PlantPot)\w*\d+$|^Flowerbed\d+$"),
            new Rule(PropKind.BikeRack, @"^(BikeRack|CommercialBikeRack)\d+$"),
            new Rule(PropKind.TrashBin, @"^(Trashbin|TrashBin|TrashCan)\d+$"),
            new Rule(PropKind.RoofAC, @"^(ACVentRoof|RoofAC|AirConditioner|ACUnit|RooftopAC)\w*\d+$"),
            new Rule(PropKind.RoofVent, @"^(RoofVent|VentRoof|RooftopVent|Chimney|VentilationPipe|Ventilator)\w*\d+$"),
            new Rule(PropKind.RoofAntenna, @"^(Antenna|RoofAntenna|TVAntenna|SatelliteDish|RooftopAntenna)\w*\d+$"),
            new Rule(PropKind.RoofWaterTank, @"^(WaterTank|RoofTank|RooftopWaterTank|RoofWaterTank)\w*\d+$"),
            new Rule(PropKind.Awning, @"^(EU_|NA_)?\w*Awning\w*\d+$"),
            new Rule(PropKind.ShopSign, @"^(SignNeonSmall|SignSidewaySmall|SignSideway|ShopSign)\w*\d+$"),
            new Rule(PropKind.EntranceLamp, @"^(EU_|NA_)?WallLight\d+$"),
            new Rule(PropKind.Fountain, @"^SmallFountain\d+$"),
        };

        public const int MaxVariants = 4;

        private sealed class Candidate
        {
            public StaticObjectPrefab Prefab;
            public string Name;
            public float Extent; // 0 = unknown (placeholder without mesh)
            public int Used, UsedEU, UsedNA, UsedRoof;
        }

        private static readonly Dictionary<PropKind, List<Candidate>> s_ByKind = new Dictionary<PropKind, List<Candidate>>();
        private static readonly Dictionary<string, List<StaticObjectPrefab>> s_Cache = new Dictionary<string, List<StaticObjectPrefab>>(StringComparer.Ordinal);
        private static readonly Dictionary<string, PropKind> s_KindByName = new Dictionary<string, PropKind>(StringComparer.Ordinal);

        public const string DecoPrefix = "Architecte_Deco_";
        /// <summary>vanilla prefab -> its decorative copy. Kept across Read calls: a prefab can only be added to the
        /// PrefabSystem once.</summary>
        private static readonly Dictionary<StaticObjectPrefab, StaticObjectPrefab> s_Deco = new Dictionary<StaticObjectPrefab, StaticObjectPrefab>();

        public static bool Ready { get; private set; }
        /// <summary>Set at boot from the settings ("Generate props"); off = no ObjectSubObjects on our prefabs.</summary>
        public static bool Enabled = true;
        public static string Summary { get; private set; } = "not read";

        /// <summary>"EU", "NA" or "" from a zone's theme prefab name ('European', 'North American').</summary>
        public static string ThemeKey(string theme)
        {
            if (string.IsNullOrEmpty(theme)) return "";
            if (theme.IndexOf("Europe", StringComparison.OrdinalIgnoreCase) >= 0 || theme.StartsWith("EU", StringComparison.OrdinalIgnoreCase)) return "EU";
            if (theme.IndexOf("North", StringComparison.OrdinalIgnoreCase) >= 0 || theme.StartsWith("NA", StringComparison.OrdinalIgnoreCase)) return "NA";
            return "";
        }

        /// <summary>The kind a prefab name was chosen for (autotest reporting), if any.</summary>
        public static bool TryKindOf(string prefabName, out PropKind kind)
        {
            var n = prefabName ?? "";
            if (n.StartsWith(DecoPrefix, StringComparison.Ordinal)) n = n.Substring(DecoPrefix.Length);
            return s_KindByName.TryGetValue(n, out kind);
        }

        public static void Read(EntityManager em, PrefabSystem prefabSystem)
        {
            s_ByKind.Clear(); s_Cache.Clear(); s_KindByName.Clear();
            Ready = false;
            if (!VanillaPrefabIndex.Built) VanillaPrefabIndex.Build(em, prefabSystem);

            // 1) usage of each object prefab in vanilla growables' sub-objects
            var used = new Dictionary<ObjectPrefab, int[]>(); // [total, EU, NA, roof]
            int growables = 0, withSubs = 0;
            foreach (var b in VanillaPrefabIndex.OfType<BuildingPrefab>())
            {
                if (!b.TryGet<SpawnableBuilding>(out _)) continue;
                growables++;
                if (!b.TryGet<ObjectSubObjects>(out var so) || so.m_SubObjects == null) continue;
                withSubs++;
                var theme = b.TryGet<ThemeObject>(out var th) && th.m_Theme != null ? ThemeKey(th.m_Theme.name) : "";
                foreach (var s in so.m_SubObjects)
                {
                    if (s?.m_Object == null) continue;
                    if (!used.TryGetValue(s.m_Object, out var u)) used[s.m_Object] = u = new int[4];
                    u[0]++;
                    if (theme == "EU") u[1]++; else if (theme == "NA") u[2]++;
                    if (s.m_ParentMesh >= 0 && s.m_Position.y > 2.5f) u[3]++;
                }
            }

            // 2) candidates by name pattern
            var matched = new HashSet<StaticObjectPrefab>();
            int scanned = 0;
            foreach (var p in VanillaPrefabIndex.OfType<StaticObjectPrefab>())
            {
                if (p is BuildingPrefab || p is BuildingExtensionPrefab || string.IsNullOrEmpty(p.name)) continue;
                if (p.TryGet<ContentPrerequisite>(out _)) continue;
                scanned++;
                foreach (var r in Rules)
                {
                    if (!r.Pattern.IsMatch(p.name) || (r.Exclude != null && r.Exclude.IsMatch(p.name))) continue;
                    var c = MakeCandidate(p, used);
                    if (c.Extent > 0f && c.Extent > PropKinds.MaxExtent(r.Kind)) continue;
                    if (!s_ByKind.TryGetValue(r.Kind, out var list)) s_ByKind[r.Kind] = list = new List<Candidate>();
                    list.Add(c);
                    matched.Add(p);
                    break; // first rule wins
                }
            }

            // 3) rooftop fallback: the props vanilla growables put on roofs most often
            var roofTop = used.Where(kv => kv.Value[3] > 0 && kv.Key is StaticObjectPrefab sp && !(kv.Key is BuildingPrefab) && !matched.Contains(sp))
                .OrderByDescending(kv => kv.Value[3]).ThenBy(kv => kv.Key.name, StringComparer.Ordinal).Take(20).ToList();
            if (!s_ByKind.ContainsKey(PropKind.RoofVent))
            {
                var list = new List<Candidate>();
                foreach (var kv in roofTop)
                {
                    var c = MakeCandidate((StaticObjectPrefab)kv.Key, used);
                    if (c.Extent > 0f && c.Extent <= 3.5f) list.Add(c);
                    if (list.Count >= MaxVariants) break;
                }
                if (list.Count > 0) s_ByKind[PropKind.RoofVent] = list;
            }

            foreach (var kv in s_ByKind)
            {
                kv.Value.Sort((a, b) => b.Used != a.Used ? b.Used.CompareTo(a.Used) : string.CompareOrdinal(a.Name, b.Name));
                foreach (var c in kv.Value.Take(MaxVariants * 3)) if (!s_KindByName.ContainsKey(c.Name)) s_KindByName[c.Name] = kv.Key;
            }
            var decoLog = MakeDecorativeCopies(prefabSystem);
            Ready = true;
            var missing = Enum.GetValues(typeof(PropKind)).Cast<PropKind>().Where(k => !s_ByKind.ContainsKey(k)).ToList();
            Summary = $"{s_ByKind.Count}/{PropKinds.Count} kinds mapped" + (missing.Count > 0 ? $", none for: {string.Join(", ", missing)}" : "");

            try
            {
                var sb = new StringBuilder($"[Architecte] Props: {Summary}; scanned {scanned} static objects, {growables} vanilla growables ({withSubs} with sub-objects, {used.Count} distinct sub-object prefabs)");
                sb.Append("\n    most used in vanilla growables (total/EU/NA/roof): ");
                sb.Append(string.Join(", ", used.OrderByDescending(kv => kv.Value[0]).Take(40).Select(kv => $"{kv.Key.name} {kv.Value[0]}/{kv.Value[1]}/{kv.Value[2]}/{kv.Value[3]}")));
                sb.Append("\n    most used on roofs (not matched by a kind): ");
                sb.Append(string.Join(", ", roofTop.Select(kv => $"{kv.Key.name} {kv.Value[3]}")));
                foreach (var k in Enum.GetValues(typeof(PropKind)).Cast<PropKind>())
                {
                    if (!s_ByKind.TryGetValue(k, out var list)) { sb.Append($"\n    {k}: NONE (placements of this kind are skipped)"); continue; }
                    sb.Append($"\n    {k}: {list.Count} candidate(s): ");
                    sb.Append(string.Join(", ", list.Take(10).Select(c => $"{c.Name} (used {c.Used}, EU {c.UsedEU}, NA {c.UsedNA}, size {(c.Extent > 0 ? c.Extent.ToString("0.0") + " m" : "?")})")));
                }
                sb.Append("\n    decorative copies (activity props deep in the lot): ").Append(decoLog);
                Mod.LogVerbose(sb.ToString());
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Props: logging the mapping failed"); }
        }

        /// <summary>True when placing the prefab makes a pedestrian spawn location (or brings its own pedestrian
        /// lanes), i.e. ConnectionWarningSystem wants it connected to a sidewalk.</summary>
        public static bool NeedsPedestrianAccess(StaticObjectPrefab p)
        {
            if (p == null) return false;
            if (p.Has<Game.Prefabs.ActivityLocation>() || p.Has<Game.Prefabs.SpawnLocation>()) return true;
            return p.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null && sl.m_SubLanes.Any(IsPedestrianLane);
        }

        private static bool IsPedestrianLane(ObjectSubLaneInfo l) =>
            l?.m_LanePrefab != null && (l.m_LanePrefab.Has<Game.Prefabs.PedestrianLane>() || l.m_LanePrefab.Has<Game.Prefabs.ConnectionLane>());

        /// <summary>The prop as pure decoration: its decorative copy when it needs pedestrian access (and the copy
        /// exists), otherwise the prefab itself.</summary>
        public static StaticObjectPrefab Decorative(StaticObjectPrefab p)
            => p != null && s_Deco.TryGetValue(p, out var d) && d != null ? d : p;

        private static string MakeDecorativeCopies(PrefabSystem prefabSystem)
        {
            var failed = new List<string>();
            foreach (var c in s_ByKind.Values.SelectMany(l => l))
            {
                var p = c.Prefab;
                if (s_Deco.ContainsKey(p) || !NeedsPedestrianAccess(p)) continue;
                StaticObjectPrefab copy = null;
                try
                {
                    copy = (StaticObjectPrefab)p.Clone(DecoPrefix + p.name);
                    copy.Remove<Game.Prefabs.ActivityLocation>();
                    copy.Remove<Game.Prefabs.SpawnLocation>();
                    copy.Remove<ObsoleteIdentifiers>(); // they belong to the vanilla prefab (duplicate IDs otherwise)
                    copy.Remove<UIObject>();            // never offered in any menu
                    if (copy.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null && sl.m_SubLanes.Any(IsPedestrianLane))
                    {
                        var rest = sl.m_SubLanes.Where(l => !IsPedestrianLane(l)).ToArray();
                        if (rest.Length == 0) copy.Remove<ObjectSubLanes>(); else sl.m_SubLanes = rest;
                    }
                    if (!prefabSystem.AddPrefab(copy)) copy = null;
                    else
                    {
                        // Asset browsers (Find It) list it: same title as the vanilla prop it decorates with.
                        PrefabLocale.Set(PrefabLocale.NameKey(copy.name), PrefabLocale.Localized(PrefabLocale.NameKey(p.name), p.name));
                        PrefabLocale.Set(PrefabLocale.DescriptionKey(copy.name), PrefabLocale.Localized(PrefabLocale.DescriptionKey(p.name), "Decorative copy used by Architecte buildings."));
                    }
                }
                catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Props: decorative copy of '{p.name}' failed; it stays usable everywhere"); copy = null; }
                s_Deco[p] = copy; // null = tried and failed: Decorative() falls back to the vanilla prefab
                if (copy == null) failed.Add(p.name);
            }
            var done = s_Deco.Where(kv => kv.Value != null).Select(kv => kv.Key.name).OrderBy(n => n, StringComparer.Ordinal).ToList();
            return done.Count == 0 && failed.Count == 0 ? "none needed"
                : $"{done.Count}: {string.Join(", ", done)}" + (failed.Count > 0 ? $"; FAILED: {string.Join(", ", failed)}" : "");
        }

        private static Candidate MakeCandidate(StaticObjectPrefab p, Dictionary<ObjectPrefab, int[]> used)
        {
            var c = new Candidate { Prefab = p, Name = p.name };
            if (used.TryGetValue(p, out var u)) { c.Used = u[0]; c.UsedEU = u[1]; c.UsedNA = u[2]; c.UsedRoof = u[3]; }
            try
            {
                if (p.m_Meshes != null && p.m_Meshes.Length > 0 && p.m_Meshes[0].m_Mesh is RenderPrefab rp)
                {
                    var b = rp.bounds;
                    c.Extent = Math.Max(b.max.x - b.min.x, b.max.z - b.min.z);
                }
            }
            catch { c.Extent = 0f; }
            return c;
        }

        private static string LampGroup(ZoneKind zone)
        {
            switch (zone)
            {
                case ZoneKind.Industrial: return "Industrial";
                case ZoneKind.Residential: return "Park";
                default: return "Commercial";
            }
        }

        /// <summary>The variants used for a kind in a theme ("EU"/"NA"/"") and zone (ordered, at most
        /// <see cref="MaxVariants"/>); empty if vanilla has nothing fitting.</summary>
        public static IReadOnlyList<StaticObjectPrefab> Variants(PropKind kind, string themeKey, ZoneKind zone)
        {
            var key = $"{(int)kind}|{themeKey}|{(kind == PropKind.StreetLamp ? LampGroup(zone) : "")}";
            if (s_Cache.TryGetValue(key, out var cached)) return cached;
            var result = new List<StaticObjectPrefab>();
            if (s_ByKind.TryGetValue(kind, out var all))
            {
                IEnumerable<Candidate> pool = all;
                if (themeKey == "EU") pool = pool.Where(c => !c.Name.StartsWith("NA_", StringComparison.Ordinal));
                else if (themeKey == "NA") pool = pool.Where(c => !c.Name.StartsWith("EU_", StringComparison.Ordinal));
                var list = pool.ToList();
                if (kind == PropKind.StreetLamp)
                {
                    var g = LampGroup(zone);
                    var byZone = list.Where(c => c.Name.IndexOf(g, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                    if (byZone.Count > 0) list = byZone;
                }
                int ThemeUse(Candidate c) => themeKey == "EU" ? c.UsedEU : themeKey == "NA" ? c.UsedNA : c.Used;
                list.Sort((a, b) =>
                {
                    int ta = ThemeUse(a), tb = ThemeUse(b);
                    if (ta != tb) return tb.CompareTo(ta);
                    if (a.Used != b.Used) return b.Used.CompareTo(a.Used);
                    return string.CompareOrdinal(a.Name, b.Name);
                });
                foreach (var c in list.Take(MaxVariants)) result.Add(c.Prefab);
            }
            s_Cache[key] = result;
            return result;
        }

        public static StaticObjectPrefab Pick(PropKind kind, string themeKey, ZoneKind zone, byte variant)
        {
            var v = Variants(kind, themeKey, zone);
            return v.Count == 0 ? null : v[variant % v.Count];
        }
    }
}
