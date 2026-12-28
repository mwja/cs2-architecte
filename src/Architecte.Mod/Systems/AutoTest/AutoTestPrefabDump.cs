using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Read-only prefab dump for the service-building research (docs/SERVICES_DESIGN.md).
    /// Writes ModsData/Architecte/autotest/prefab_dump.txt:
    /// <list type="number">
    /// <item>Index by component: for each requested ComponentBase type name (Game.Prefabs.*), every prefab that has
    /// it, with prefab type, lot size, UI group (+ menu), service, construction cost, upgrade marker and the
    /// component's own fields on one line.</item>
    /// <item>UI groups used by service buildings, and the ServicePrefabs.</item>
    /// <item>Full dumps of the selected prefabs: every ComponentBase with all public fields (recursive, depth/size
    /// limited, prefab references by name), the prefab entity's ECS components (data struct values, buffers up to
    /// a few elements), and the ServiceUpgrade prefabs that list it.</item>
    /// <item>The prefabs referenced by their ObjectSubObjects / ObjectSubNets / ObjectSubLanes / ObjectSubAreas
    /// (spawn locations, markers, electricity connection nets...), shallow.</item>
    /// </list>
    /// Every field read is wrapped: one bad getter or third-party prefab only costs its own line.</summary>
    public static class AutoTestPrefabDump
    {
        public const string FileName = "prefab_dump.txt";

        /// <summary>Default component list for "dumpPrefabsByComponent": true.</summary>
        public static readonly string[] DefaultComponents =
        {
            "PoliceStation", "FireStation", "PowerPlant", "Hospital", "GarbageFacility", "WaterPumpingStation",
            "SewageOutlet", "School", "Transformer", "SolarPowered", "WindPowered", "GarbagePowered",
            "GroundWaterPowered", "WaterPowered", "Battery", "Prison", "DeathcareFacility", "EmergencyShelter",
            "ServiceFeeCollector", "ResourceConsumer", "CityServiceBuilding",
        };

        /// <summary>Components whose prefabs "auto" picks (first N non-upgrade BuildingPrefabs each).</summary>
        public static readonly string[] AutoComponents =
        {
            "PoliceStation", "FireStation", "PowerPlant", "Hospital", "GarbageFacility", "WaterPumpingStation",
            "SewageOutlet", "School", "Transformer", "DeathcareFacility",
        };

        private const int MaxDepth = 5;
        private const int MaxArray = 48;
        private const int MaxBufferElements = 12;

        public sealed class Request
        {
            /// <summary>Component type names for the index (empty = no index).</summary>
            public List<string> ByComponent = new List<string>();
            /// <summary>Prefab names, or "re:&lt;regex&gt;", or "auto".</summary>
            public List<string> Prefabs = new List<string>();
            public int AutoPerComponent = 2;
            /// <summary>PowerPlant producers are varied (coal, gas, solar, wind, ...): auto takes up to this many.</summary>
            public int AutoPowerPlants = 14;
        }

        public static string Run(EntityManager em, PrefabSystem prefabSystem, Request req, out string path)
        {
            path = Path.Combine(AutoTestOptions.OutputFolder, FileName);
            var sb = new StringBuilder(1 << 20);
            var all = AllPrefabs(em, prefabSystem);
            sb.AppendLine($"# Architecte prefab dump, {DateTime.Now:s}, game {SafeGameVersion()}, {all.Count} prefabs with an entity");
            sb.AppendLine($"# request: byComponent=[{string.Join(",", req.ByComponent)}] prefabs=[{string.Join(",", req.Prefabs)}] autoPerComponent={req.AutoPerComponent}");
            sb.AppendLine();

            var upgradesOf = UpgradeMap(all);

            // ---- 1. index by component
            var componentTypes = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (var n in req.ByComponent.Concat(req.Prefabs.Any(IsAuto) ? AutoComponents : new string[0]))
                if (!componentTypes.ContainsKey(n)) componentTypes[n] = ResolveComponentType(n);
            var byComponent = new Dictionary<string, List<PrefabBase>>(StringComparer.Ordinal);
            foreach (var kv in componentTypes)
            {
                var list = kv.Value == null ? new List<PrefabBase>() : all.Where(p => HasComponent(p, kv.Value)).OrderBy(p => p.name, StringComparer.Ordinal).ToList();
                byComponent[kv.Key] = list;
            }
            if (req.ByComponent.Count > 0)
            {
                sb.AppendLine("################################################################ INDEX BY COMPONENT");
                foreach (var n in req.ByComponent)
                {
                    var t = componentTypes[n];
                    var list = byComponent[n];
                    sb.AppendLine();
                    sb.AppendLine($"== {n} ({(t == null ? "TYPE NOT FOUND in Game.Prefabs" : t.FullName)}): {list.Count} prefab(s)");
                    foreach (var p in list)
                    {
                        sb.Append("  ").Append(IndexLine(p, upgradesOf));
                        if (t != null && p.TryGet(t, out var c) && c != null) sb.Append(" | ").Append(Inline(c));
                        sb.AppendLine();
                    }
                }
                sb.AppendLine();
                AppendUiGroups(sb, all);
                sb.AppendLine();
            }

            // ---- 2. selection
            var selected = new List<PrefabBase>();
            var seen = new HashSet<PrefabBase>();
            void Pick(PrefabBase p) { if (p != null && seen.Add(p)) selected.Add(p); }
            var missing = new List<string>();
            foreach (var entry in req.Prefabs)
            {
                if (IsAuto(entry))
                {
                    foreach (var comp in AutoComponents)
                    {
                        if (!byComponent.TryGetValue(comp, out var list)) continue;
                        var n = comp == "PowerPlant" ? req.AutoPowerPlants : req.AutoPerComponent;
                        foreach (var p in list.Where(IsMainServiceBuilding).Take(n)) Pick(p);
                    }
                    continue;
                }
                if (entry.StartsWith("re:", StringComparison.OrdinalIgnoreCase))
                {
                    Regex re;
                    try { re = new Regex(entry.Substring(3), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant); }
                    catch (Exception e) { missing.Add($"{entry} (bad regex: {e.Message})"); continue; }
                    var hits = all.Where(p => p.name != null && re.IsMatch(p.name)).OrderBy(p => p.name, StringComparer.Ordinal).Take(40).ToList();
                    if (hits.Count == 0) missing.Add(entry);
                    foreach (var p in hits) Pick(p);
                    continue;
                }
                var exact = all.Where(p => string.Equals(p.name, entry, StringComparison.OrdinalIgnoreCase)).ToList();
                if (exact.Count == 0) missing.Add(entry);
                foreach (var p in exact) Pick(p);
            }

            sb.AppendLine("################################################################ FULL DUMPS");
            sb.AppendLine($"# {selected.Count} prefab(s): {string.Join(", ", selected.Select(p => p.name))}");
            if (missing.Count > 0) sb.AppendLine($"# NOT FOUND: {string.Join(", ", missing)}");
            var referenced = new List<PrefabBase>();
            var refSeen = new HashSet<PrefabBase>(selected);
            foreach (var p in selected)
            {
                sb.AppendLine();
                try { DumpPrefab(sb, em, prefabSystem, p, upgradesOf, full: true); }
                catch (Exception e) { sb.AppendLine($"  !! dump failed: {e.GetType().Name}: {e.Message}"); }
                foreach (var r in ReferencedPrefabs(p))
                    if (refSeen.Add(r)) referenced.Add(r);
            }

            sb.AppendLine();
            sb.AppendLine("################################################################ REFERENCED SUB-OBJECT / SUB-NET / SUB-LANE / SUB-AREA PREFABS");
            foreach (var r in referenced.OrderBy(x => x.name, StringComparer.Ordinal))
            {
                sb.AppendLine();
                try { DumpPrefab(sb, em, prefabSystem, r, upgradesOf, full: false); }
                catch (Exception e) { sb.AppendLine($"  !! dump failed: {e.GetType().Name}: {e.Message}"); }
            }

            Directory.CreateDirectory(AutoTestOptions.OutputFolder);
            File.WriteAllText(path, sb.ToString());
            var counts = string.Join(", ", req.ByComponent.Select(n => $"{n}={byComponent[n].Count}"));
            return $"{selected.Count} prefab(s) dumped, {referenced.Count} referenced; index: {(counts.Length > 0 ? counts : "-")}" +
                   (missing.Count > 0 ? $"; not found: {string.Join(", ", missing)}" : "") + $"; {sb.Length / 1024} KiB";
        }

        public static bool IsAuto(string s) => string.Equals(s?.Trim(), "auto", StringComparison.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ discovery

        private static List<PrefabBase> AllPrefabs(EntityManager em, PrefabSystem prefabSystem)
        {
            var result = new List<PrefabBase>();
            var seen = new HashSet<PrefabBase>();
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>());
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    try { if (prefabSystem.TryGetPrefab<PrefabBase>(e, out var p) && p != null && seen.Add(p)) result.Add(p); }
                    catch { /* skip */ }
                }
            return result;
        }

        private static Type ResolveComponentType(string name)
        {
            var asm = typeof(PrefabBase).Assembly;
            var t = asm.GetType(name.Contains(".") ? name : "Game.Prefabs." + name, false, true);
            if (t != null && typeof(ComponentBase).IsAssignableFrom(t)) return t;
            try { return asm.GetTypes().FirstOrDefault(x => typeof(ComponentBase).IsAssignableFrom(x) && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase)); }
            catch { return null; }
        }

        private static bool HasComponent(PrefabBase p, Type t)
        {
            try
            {
                if (t.IsInstanceOfType(p)) return true;
                if (p.components == null) return false;
                foreach (var c in p.components) if (c != null && t.IsInstanceOfType(c)) return true;
            }
            catch { }
            return false;
        }

        /// <summary>A placeable top-level service building (BuildingPrefab, not an upgrade/extension).</summary>
        private static bool IsMainServiceBuilding(PrefabBase p)
        {
            try { return p is BuildingPrefab && !p.Has<ServiceUpgrade>(); }
            catch { return false; }
        }

        private static Dictionary<PrefabBase, List<PrefabBase>> UpgradeMap(List<PrefabBase> all)
        {
            var map = new Dictionary<PrefabBase, List<PrefabBase>>();
            foreach (var p in all)
            {
                try
                {
                    if (!p.TryGet<ServiceUpgrade>(out var su) || su.m_Buildings == null) continue;
                    foreach (var b in su.m_Buildings)
                    {
                        if (b == null) continue;
                        if (!map.TryGetValue(b, out var l)) map[b] = l = new List<PrefabBase>();
                        l.Add(p);
                    }
                }
                catch { }
            }
            return map;
        }

        private static IEnumerable<PrefabBase> ReferencedPrefabs(PrefabBase p)
        {
            var r = new List<PrefabBase>();
            try
            {
                if (p.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
                    foreach (var s in so.m_SubObjects) if (s?.m_Object != null) r.Add(s.m_Object);
                if (p.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null)
                    foreach (var s in sn.m_SubNets) if (s?.m_NetPrefab != null) r.Add(s.m_NetPrefab);
                if (p.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null)
                    foreach (var s in sl.m_SubLanes) if (s?.m_LanePrefab != null) r.Add(s.m_LanePrefab);
                if (p.TryGet<ObjectSubAreas>(out var sa) && sa.m_SubAreas != null)
                    foreach (var s in sa.m_SubAreas) if (s?.m_AreaPrefab != null) r.Add(s.m_AreaPrefab);
            }
            catch { }
            return r.Distinct();
        }

        // ------------------------------------------------------------------ index lines

        private static string IndexLine(PrefabBase p, Dictionary<PrefabBase, List<PrefabBase>> upgradesOf)
        {
            var sb = new StringBuilder();
            sb.Append('\'').Append(p.name).Append("' ").Append(p.GetType().Name);
            try
            {
                if (p is BuildingPrefab b) sb.Append($" lot={b.m_LotWidth}x{b.m_LotDepth} access={b.m_AccessType}");
                else if (p is BuildingExtensionPrefab) sb.Append(" (extension)");
                if (p.TryGet<UIObject>(out var ui) && ui.m_Group != null)
                    sb.Append($" ui='{ui.m_Group.name}'{(ui.m_Group is UIAssetCategoryPrefab cat && cat.m_Menu != null ? $"<'{cat.m_Menu.name}'" : "")} prio={ui.m_Priority}");
                else sb.Append(" ui=-");
                if (p.TryGet<ServiceObject>(out var so)) sb.Append($" service='{so.m_Service?.name}'");
                if (p.TryGet<PlaceableObject>(out var po)) sb.Append($" cost={po.m_ConstructionCost} xp={po.m_XPReward}");
                if (p.TryGet<ServiceUpgrade>(out var su)) sb.Append($" UPGRADE(cost={su.m_UpgradeCost}, of {su.m_Buildings?.Length ?? 0}: {string.Join("/", (su.m_Buildings ?? new BuildingPrefab[0]).Where(x => x != null).Take(4).Select(x => x.name))})");
                if (p.TryGet<ServiceConsumption>(out var sc)) sb.Append($" upkeep={sc.m_Upkeep} elec={sc.m_ElectricityConsumption} water={sc.m_WaterConsumption} garbage={sc.m_GarbageAccumulation}");
                if (p.TryGet<Workplace>(out var wp)) sb.Append($" workers={wp.m_Workplaces}");
                if (upgradesOf.TryGetValue(p, out var ups)) sb.Append($" upgrades={ups.Count}");
            }
            catch (Exception e) { sb.Append($" !!{e.GetType().Name}"); }
            return sb.ToString();
        }

        private static void AppendUiGroups(StringBuilder sb, List<PrefabBase> all)
        {
            sb.AppendLine("################################################################ UI GROUPS OF SERVICE BUILDINGS (CityServiceBuilding or ServiceObject)");
            var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var p in all)
            {
                try
                {
                    if (!(p is BuildingPrefab) || !(p.Has<CityServiceBuilding>() || p.Has<ServiceObject>())) continue;
                    var key = "-";
                    if (p.TryGet<UIObject>(out var ui) && ui.m_Group != null)
                        key = $"'{ui.m_Group.name}' ({ui.m_Group.GetType().Name}{(ui.m_Group is UIAssetCategoryPrefab cat && cat.m_Menu != null ? $", menu '{cat.m_Menu.name}'" : "")})";
                    if (!groups.TryGetValue(key, out var l)) groups[key] = l = new List<string>();
                    l.Add(p.name);
                }
                catch { }
            }
            foreach (var kv in groups.OrderBy(k => k.Key, StringComparer.Ordinal))
                sb.AppendLine($"  {kv.Key}: {kv.Value.Count}: {string.Join(", ", kv.Value.OrderBy(x => x, StringComparer.Ordinal).Take(30))}{(kv.Value.Count > 30 ? ", ..." : "")}");
            sb.AppendLine();
            sb.AppendLine("  ServicePrefabs: " + string.Join(", ", all.OfType<ServicePrefab>().Select(s => s.name).OrderBy(x => x, StringComparer.Ordinal)));
            sb.AppendLine("  UIAssetMenuPrefabs: " + string.Join(", ", all.OfType<UIAssetMenuPrefab>().Select(s => s.name).OrderBy(x => x, StringComparer.Ordinal)));
            // Every category with its menu, icon and member count: where a shortcut tile (docs/SERVICES_DESIGN.md
            // "Toolbar shortcut") would go, and how vanilla categories are named/iconed.
            sb.AppendLine("  UIAssetCategoryPrefabs (category < menu | icon | priority | members):");
            var members = new Dictionary<PrefabBase, int>();
            foreach (var p in all)
            {
                try { if (p.TryGet<UIObject>(out var ui) && ui.m_Group != null) { members.TryGetValue(ui.m_Group, out var n); members[ui.m_Group] = n + 1; } }
                catch { }
            }
            foreach (var cat in all.OfType<UIAssetCategoryPrefab>().OrderBy(c => c.m_Menu != null ? c.m_Menu.name : "", StringComparer.Ordinal).ThenBy(c => c.name, StringComparer.Ordinal))
            {
                try
                {
                    cat.TryGet<UIObject>(out var cui);
                    members.TryGetValue(cat, out var n);
                    sb.AppendLine($"    '{cat.name}' < '{cat.m_Menu?.name}' | icon={cui?.m_Icon} | prio={cui?.m_Priority} | {n}");
                }
                catch (Exception e) { sb.AppendLine($"    '{cat.name}' !!{e.GetType().Name}"); }
            }
            foreach (var menu in all.OfType<UIAssetMenuPrefab>().OrderBy(m => m.name, StringComparer.Ordinal))
            {
                try { menu.TryGet<UIObject>(out var mui); sb.AppendLine($"    menu '{menu.name}' | icon={mui?.m_Icon} | prio={mui?.m_Priority} | group={mui?.m_Group?.name}"); }
                catch { }
            }
        }

        // ------------------------------------------------------------------ full dump

        private static void DumpPrefab(StringBuilder sb, EntityManager em, PrefabSystem prefabSystem, PrefabBase p, Dictionary<PrefabBase, List<PrefabBase>> upgradesOf, bool full)
        {
            sb.AppendLine($"======== '{p.name}' [{p.GetType().FullName}]");
            sb.AppendLine("  " + IndexLine(p, upgradesOf));
            // The prefab's own fields (BuildingPrefab: lot, access, meshes...).
            sb.AppendLine($"  <{p.GetType().Name} fields>");
            AppendFields(sb, p, "    ", full ? 0 : 2, skipComponentsList: true);
            if (p.components != null)
                foreach (var c in p.components)
                {
                    if (c == null || ReferenceEquals(c, p)) continue;
                    sb.AppendLine($"  [{c.GetType().Name}]{(c.active ? "" : " (inactive)")}");
                    AppendFields(sb, c, "    ", full ? 0 : 2, skipComponentsList: false);
                }
            if (full && upgradesOf.TryGetValue(p, out var ups))
                sb.AppendLine($"  upgrades listing this building ({ups.Count}): {string.Join(", ", ups.Select(u => $"'{u.name}' {u.GetType().Name}"))}");
            if (full) AppendEcs(sb, em, prefabSystem, p);
        }

        private static readonly HashSet<Type> s_StopTypes = new HashSet<Type>
        {
            typeof(ComponentBase), typeof(UnityEngine.ScriptableObject), typeof(UnityEngine.Object), typeof(object),
        };

        private static void AppendFields(StringBuilder sb, object o, string indent, int depth, bool skipComponentsList)
        {
            foreach (var f in PublicFields(o.GetType()))
            {
                if (skipComponentsList && f.Name == "components") continue;
                object v;
                try { v = f.GetValue(o); }
                catch (Exception e) { sb.AppendLine($"{indent}{f.Name} = !!{e.GetType().Name}"); continue; }
                AppendValue(sb, f.Name, v, indent, depth);
            }
        }

        private static IEnumerable<FieldInfo> PublicFields(Type t)
        {
            // Base-first, so the BuildingPrefab dump reads ObjectGeometryPrefab fields, then BuildingPrefab's.
            var chain = new List<Type>();
            for (var x = t; x != null && !s_StopTypes.Contains(x); x = x.BaseType) chain.Add(x);
            chain.Reverse();
            foreach (var x in chain)
                foreach (var f in x.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    yield return f;
        }

        private static void AppendValue(StringBuilder sb, string label, object v, string indent, int depth)
        {
            if (IsLeaf(v)) { sb.AppendLine($"{indent}{label} = {Leaf(v)}"); return; }
            if (depth >= MaxDepth) { sb.AppendLine($"{indent}{label} = {v.GetType().Name} (depth limit)"); return; }
            if (v is IList list)
            {
                sb.AppendLine($"{indent}{label} = {v.GetType().Name}[{list.Count}]");
                var n = Math.Min(list.Count, MaxArray);
                for (var i = 0; i < n; i++)
                {
                    object item;
                    try { item = list[i]; } catch (Exception e) { sb.AppendLine($"{indent}  [{i}] !!{e.GetType().Name}"); continue; }
                    AppendValue(sb, $"[{i}]", item, indent + "  ", depth + 1);
                }
                if (list.Count > n) sb.AppendLine($"{indent}  ... {list.Count - n} more");
                return;
            }
            sb.AppendLine($"{indent}{label} = {v.GetType().Name}");
            AppendFields(sb, v, indent + "  ", depth + 1, skipComponentsList: true);
        }

        private static bool IsLeaf(object v)
        {
            if (v == null) return true;
            var t = v.GetType();
            if (t.IsPrimitive || t.IsEnum || v is string || v is decimal) return true;
            if (v is UnityEngine.Object) return true; // prefabs / assets: by name
            if (v is Entity) return true;
            var ns = t.Namespace ?? "";
            if (ns.StartsWith("Unity.Mathematics") || ns.StartsWith("Colossal.Mathematics") || t == typeof(UnityEngine.Color) || t == typeof(UnityEngine.Vector3) || t == typeof(UnityEngine.Vector2) || t == typeof(UnityEngine.Vector4)) return true;
            if (v is Delegate || v is Type) return true;
            return false;
        }

        private static string Leaf(object v)
        {
            switch (v)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case float f: return f.ToString("0.####", CultureInfo.InvariantCulture);
                case double d: return d.ToString("0.####", CultureInfo.InvariantCulture);
                case PrefabBase p: return $"<{p.GetType().Name} '{p.name}'>";
                case UnityEngine.Object uo: return uo == null ? "null(destroyed)" : $"<{uo.GetType().Name} '{uo.name}'>";
                case Entity e: return EntityName(e);
                case Enum en: return $"{en} ({Convert.ToInt64(en, CultureInfo.InvariantCulture)})";
                default: return Convert.ToString(v, CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The component's fields on one line (for the index).</summary>
        private static string Inline(object o)
        {
            var parts = new List<string>();
            foreach (var f in PublicFields(o.GetType()))
            {
                try
                {
                    var v = f.GetValue(o);
                    if (v is IList l) parts.Add($"{f.Name}=[{l.Count}]");
                    else if (IsLeaf(v)) parts.Add($"{f.Name}={Leaf(v)}");
                    else parts.Add($"{f.Name}={v.GetType().Name}");
                }
                catch { parts.Add($"{f.Name}=!!"); }
            }
            return string.Join(" ", parts);
        }

        // ------------------------------------------------------------------ ECS

        private static EntityManager s_Em;
        private static PrefabSystem s_PrefabSystem;

        private static string EntityName(Entity e)
        {
            if (e == Entity.Null) return "Entity.Null";
            try
            {
                if (s_PrefabSystem != null && s_Em.Exists(e) && s_Em.HasComponent<PrefabData>(e) && s_PrefabSystem.TryGetPrefab<PrefabBase>(e, out var p) && p != null)
                    return $"Entity({e.Index}:{e.Version}) '{p.name}'";
            }
            catch { }
            return $"Entity({e.Index}:{e.Version})";
        }

        private static MethodInfo s_GetComponentData, s_GetBuffer;

        private static void AppendEcs(StringBuilder sb, EntityManager em, PrefabSystem prefabSystem, PrefabBase p)
        {
            s_Em = em;
            s_PrefabSystem = prefabSystem;
            Entity entity;
            try { entity = prefabSystem.GetEntity(p); }
            catch (Exception e) { sb.AppendLine($"  <ECS> no entity: {e.Message}"); return; }
            if (entity == Entity.Null || !em.Exists(entity)) { sb.AppendLine("  <ECS> no entity"); return; }
            if (s_GetComponentData == null)
            {
                var emt = typeof(EntityManager);
                s_GetComponentData = emt.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "GetComponentData" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(Entity));
                s_GetBuffer = emt.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .FirstOrDefault(m => m.Name == "GetBuffer" && m.IsGenericMethodDefinition && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(Entity));
            }
            NativeArray<ComponentType> types;
            try { types = em.GetComponentTypes(entity, Allocator.Temp); }
            catch (Exception e) { sb.AppendLine($"  <ECS> GetComponentTypes failed: {e.Message}"); return; }
            try
            {
                var list = new List<ComponentType>();
                foreach (var ct in types) list.Add(ct);
                list.Sort((a, b) => string.CompareOrdinal(TypeName(a), TypeName(b)));
                sb.AppendLine($"  <ECS entity {entity.Index}:{entity.Version}: {list.Count} components>");
                object boxedEm = em;
                foreach (var ct in list)
                {
                    var t = SafeManagedType(ct);
                    var name = TypeName(ct);
                    try
                    {
                        if (t == null) { sb.AppendLine($"    {name}"); continue; }
                        if (ct.IsZeroSized) { sb.AppendLine($"    {name} (tag)"); continue; }
                        if (ct.IsBuffer)
                        {
                            var buf = s_GetBuffer?.MakeGenericMethod(t).Invoke(boxedEm, new object[] { entity, true });
                            var bt = buf?.GetType();
                            var len = (int)(bt?.GetProperty("Length")?.GetValue(buf) ?? -1);
                            sb.AppendLine($"    {name} buffer[{len}]");
                            var idx = bt?.GetProperty("Item");
                            for (var i = 0; idx != null && i < Math.Min(len, MaxBufferElements); i++)
                                AppendValue(sb, $"[{i}]", idx.GetValue(buf, new object[] { i }), "      ", 2);
                            if (len > MaxBufferElements) sb.AppendLine($"      ... {len - MaxBufferElements} more");
                            continue;
                        }
                        if (ct.IsSharedComponent || ct.IsManagedComponent || !typeof(IComponentData).IsAssignableFrom(t) || !t.IsValueType)
                        {
                            sb.AppendLine($"    {name} ({(ct.IsSharedComponent ? "shared" : "managed")})");
                            continue;
                        }
                        var data = s_GetComponentData?.MakeGenericMethod(t).Invoke(boxedEm, new object[] { entity });
                        if (data == null) { sb.AppendLine($"    {name}"); continue; }
                        var fields = PublicFields(t).ToList();
                        if (fields.Count == 0) { sb.AppendLine($"    {name}"); continue; }
                        sb.AppendLine($"    {name}");
                        AppendFields(sb, data, "      ", 2, skipComponentsList: true);
                    }
                    catch (Exception e)
                    {
                        var inner = e is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : e;
                        sb.AppendLine($"    {name} !!{inner.GetType().Name}: {inner.Message}");
                    }
                }
            }
            finally { types.Dispose(); }
        }

        private static Type SafeManagedType(ComponentType ct)
        {
            try { return ct.GetManagedType(); } catch { return null; }
        }

        private static string TypeName(ComponentType ct)
        {
            var t = SafeManagedType(ct);
            return t == null ? ct.ToString() : t.FullName;
        }

        private static string SafeGameVersion()
        {
            try { return UnityEngine.Application.version; } catch { return "?"; }
        }
    }
}
