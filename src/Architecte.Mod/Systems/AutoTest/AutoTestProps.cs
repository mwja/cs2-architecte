using System.Collections.Generic;
using System.Linq;
using Architecte.Mod.Prefabs;
using Game.Common;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Runtime check of a placed building's props: its live sub-objects (Game.Objects.SubObject buffer)
    /// by kind (PropCatalog's mapping, else the prefab name), against the number its prefab's ObjectSubObjects
    /// asks for. Appended to the AutoTest "found" lines.</summary>
    public static class AutoTestProps
    {
        public static string Describe(EntityManager em, PrefabSystem prefabs, Entity building)
        {
            try
            {
                if (building == Entity.Null || !em.Exists(building) || !em.HasComponent<PrefabRef>(building)) return "props: -";
                var expected = 0;
                var prefabEntity = em.GetComponentData<PrefabRef>(building).m_Prefab;
                if (prefabs.TryGetPrefab<BuildingPrefab>(prefabEntity, out var bp) && bp != null && bp.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
                    expected = so.m_SubObjects.Length;
                var byKind = new Dictionary<string, int>();
                var live = 0;
                if (em.HasBuffer<Game.Objects.SubObject>(building))
                {
                    var subs = em.GetBuffer<Game.Objects.SubObject>(building, true);
                    for (var i = 0; i < subs.Length; i++)
                    {
                        var e = subs[i].m_SubObject;
                        if (!em.Exists(e) || em.HasComponent<Deleted>(e) || !em.HasComponent<PrefabRef>(e)) continue;
                        live++;
                        var name = prefabs.TryGetPrefab<PrefabBase>(em.GetComponentData<PrefabRef>(e).m_Prefab, out var p) && p != null ? p.name : "?";
                        var key = PropCatalog.TryKindOf(name, out var kind) ? kind.ToString() : name;
                        byKind.TryGetValue(key, out var n);
                        byKind[key] = n + 1;
                    }
                }
                var uc = em.HasComponent<Game.Objects.UnderConstruction>(building) ? " (under construction: props appear when it completes)" : "";
                return $"props: live={live} expected={expected}{uc}" + (byKind.Count > 0 ? " [" + string.Join(", ", byKind.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")) + "]" : "");
            }
            catch (System.Exception e) { return "props: error " + e.Message; }
        }
    }
}
