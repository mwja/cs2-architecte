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
                var uc = em.HasComponent<Game.Objects.UnderConstruction>(building) ? " (under construction: props and hedges appear when it completes)" : "";
                // Live sub-lanes by prefab (hedges / fences from BoundaryCatalog, plus site parking lanes etc.)
                var expectedLanes = bp != null && bp.TryGet<ObjectSubLanes>(out var osl) && osl.m_SubLanes != null ? osl.m_SubLanes.Length : 0;
                var lanesByPrefab = new Dictionary<string, int>();
                var liveLanes = 0;
                if (em.HasBuffer<Game.Net.SubLane>(building))
                {
                    var lanes = em.GetBuffer<Game.Net.SubLane>(building, true);
                    for (var i = 0; i < lanes.Length; i++)
                    {
                        var e = lanes[i].m_SubLane;
                        if (!em.Exists(e) || em.HasComponent<Deleted>(e) || !em.HasComponent<PrefabRef>(e)) continue;
                        liveLanes++;
                        var name = prefabs.TryGetPrefab<PrefabBase>(em.GetComponentData<PrefabRef>(e).m_Prefab, out var lp) && lp != null ? lp.name : "?";
                        lanesByPrefab.TryGetValue(name, out var n);
                        lanesByPrefab[name] = n + 1;
                    }
                }
                return $"props: live={live} expected={expected}{uc}" + (byKind.Count > 0 ? " [" + string.Join(", ", byKind.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")) + "]" : "")
                    + $" | subLanes: live={liveLanes} prefabLanes={expectedLanes}" + (lanesByPrefab.Count > 0 ? " [" + string.Join(", ", lanesByPrefab.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value}")) + "]" : "");
            }
            catch (System.Exception e) { return "props: error " + e.Message; }
        }
    }
}
