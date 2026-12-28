using System;
using System.Collections.Generic;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Every vanilla prefab reachable at our registration time, by name (managed objects only).
    ///
    /// Why not just ask the PrefabSystem: we register in the first PrefabUpdate after WorldReady, BEFORE
    /// PrefabInitializeSystem. GameManager.LoadPrefabs / AssetLibrary.Load only AddPrefab the top-level assets;
    /// everything that is only referenced by another prefab (lane prefabs inside net pieces, the invisible parking
    /// lane inside a parking decal, pathway nets used only as building sub-nets...) is added later by
    /// PrefabInitializeSystem.OnUpdate, which walks ComponentBase.GetDependencies and AddPrefab's the result
    /// (decomp Game.Prefabs/PrefabInitializeSystem.cs:105-115, 137, 151-158). That is why the first in-game
    /// LaneCatalog saw only 145 lane prefabs and no car lane at all. We do the same walk ourselves, read-only:
    /// referencing such a prefab from our BuildingPrefab is fine, PrefabInitializeSystem adds it as our dependency
    /// (ObjectSubNets/ObjectSubLanes.GetDependencies) before ObjectInitializeSystem resolves it.</summary>
    public static class VanillaPrefabIndex
    {
        private static readonly Dictionary<string, List<PrefabBase>> s_ByName = new Dictionary<string, List<PrefabBase>>(StringComparer.Ordinal);
        private static readonly List<PrefabBase> s_All = new List<PrefabBase>();

        public static IReadOnlyList<PrefabBase> All => s_All;
        public static int RegisteredCount { get; private set; }
        public static bool Built { get; private set; }

        public static void Build(EntityManager em, PrefabSystem prefabSystem)
        {
            s_ByName.Clear();
            s_All.Clear();
            var seen = new HashSet<PrefabBase>();
            var queue = new Queue<PrefabBase>();
            var q = em.CreateEntityQuery(ComponentType.ReadOnly<PrefabData>());
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                    if (prefabSystem.TryGetPrefab<PrefabBase>(e, out var p) && p != null && seen.Add(p)) queue.Enqueue(p);
            RegisteredCount = seen.Count;

            var deps = new List<PrefabBase>();
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                s_All.Add(p);
                if (!string.IsNullOrEmpty(p.name))
                {
                    if (!s_ByName.TryGetValue(p.name, out var list)) s_ByName[p.name] = list = new List<PrefabBase>(1);
                    list.Add(p);
                }
                deps.Clear();
                try { p.GetDependencies(deps); } catch { /* broken third-party prefab: ignore */ }
                if (p.components != null)
                    foreach (var c in p.components)
                    {
                        if (c == null || ReferenceEquals(c, p)) continue;
                        try { c.GetDependencies(deps); } catch { }
                    }
                foreach (var d in deps)
                    if (d != null && seen.Add(d)) queue.Enqueue(d);
            }
            Built = true;
        }

        /// <summary>First prefab of type T with exactly this name (null if none).</summary>
        public static T Find<T>(string name) where T : PrefabBase
        {
            if (name == null || !s_ByName.TryGetValue(name, out var list)) return null;
            foreach (var p in list)
                if (p is T t) return t;
            return null;
        }

        public static IEnumerable<T> OfType<T>() where T : PrefabBase
        {
            foreach (var p in s_All)
                if (p is T t) yield return t;
        }
    }
}
