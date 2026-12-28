using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Props;
using Architecte.Mod.Assets;
using Game.Prefabs;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Core <see cref="PropPlan"/> -> the BuildingPrefab's <see cref="ObjectSubObjects"/>: vanilla props as
    /// sub-objects, the way vanilla growables carry their trees, benches and rooftop clutter (instanced vanilla
    /// meshes: next to no extra VRAM).
    ///
    /// Placement path (decomp): ObjectInitializeSystem turns ObjectSubObjects into the prefab's Prefabs.SubObject
    /// buffer (parent mesh -1 -> SubObjectFlags.OnGround, ObjectInitializeSystem.cs:720-760), and
    /// Game.Objects.SubObjectSystem creates/updates the sub-objects of ANY object with a Game.Objects.SubObject buffer
    /// that is Created/Updated (SubObjectSystem.cs:4116-4124, CreateSubObjects :1594). Unlike sub-nets (see
    /// SiteNetSystem) nothing is zone-spawn specific, so buildings placed by LotSpawner / the build tool get their
    /// props too. While a building is under construction only marker-type sub-objects are made (:2584); the props
    /// appear when it completes. Level-up swaps the prefab and SubObjectSystem rebuilds them from the new level's list.
    ///
    /// Space: core lot space -> building-local via <see cref="BuildingSpace"/> (180° about Y), so yaw + 180°.
    /// Ground props: parent mesh -1 (follow the terrain, y = 0). Roof / facade props: parent mesh 0 (our single
    /// building mesh) at their height.</summary>
    public static class PropAttacher
    {
        /// <summary>The design's plan, or null when props are off (setting, catalog not read, or the design's
        /// "props" style option).</summary>
        public static PropPlan Plan(GeneratedBuilding gen)
        {
            if (!PropCatalog.Enabled || !PropCatalog.Ready || gen == null) return null;
            try { return PropPlanner.Plan(gen); }
            catch (Exception e)
            {
                Mod.Log.Warn(e, $"[Architecte] Design '{gen.Config?.Id}': prop planning failed; no props");
                return null;
            }
        }

        public static ObjectSubObjectInfo[] Build(IReadOnlyList<PropPlacement> props, BuildingSpace space, string themeKey, ZoneKind zone, Dictionary<PropKind, int> skipped)
        {
            var list = new List<ObjectSubObjectInfo>(props.Count);
            foreach (var p in props)
            {
                var prefab = PropCatalog.Pick(p.Kind, themeKey, zone, p.Variant);
                if (prefab == null)
                {
                    if (skipped != null) { skipped.TryGetValue(p.Kind, out var n); skipped[p.Kind] = n + 1; }
                    continue;
                }
                var g = space.Point(p.Position);
                var ground = p.Anchor == PropAnchor.Ground;
                list.Add(new ObjectSubObjectInfo
                {
                    m_Object = prefab,
                    m_Position = new float3(g.x, ground ? 0f : g.y, g.z),
                    m_Rotation = quaternion.RotateY(math.radians(p.Yaw + 180f)),
                    m_ParentMesh = ground ? -1 : 0,
                    m_GroupIndex = 0,
                    m_Probability = 100,
                    m_Age = PropKinds.IsTree(p.Kind) ? p.Age : 0f,
                    m_PreserveAge = false,
                });
            }
            return list.ToArray();
        }

        /// <summary>Set, replace or remove the prefab's ObjectSubObjects for one building level. Architecte
        /// prefabs use ObjectSubObjects only for props, so a null plan removes it.</summary>
        public static void Apply(BuildingPrefab prefab, PropPlan plan, int level, BuildingSpace space, ZoneInfo zone, ZoneKind kind)
        {
            ObjectSubObjectInfo[] infos = null;
            if (plan != null)
            {
                var skipped = new Dictionary<PropKind, int>();
                infos = Build(plan.ForLevel(level), space, PropCatalog.ThemeKey(zone?.Theme), kind, skipped);
                if (infos.Length == 0) infos = null;
                if (level == 5)
                    Mod.Log.Info($"[Architecte]   {prefab.name}: {infos?.Length ?? 0} props at level 5 ({Describe(plan.ForLevel(5))})" +
                                 (skipped.Count > 0 ? $"; no vanilla prefab for: {string.Join(", ", skipped.Select(kv => $"{kv.Key} {kv.Value}"))}" : ""));
            }
            if (prefab.TryGet<ObjectSubObjects>(out var so))
            {
                if (infos == null) prefab.Remove<ObjectSubObjects>();
                else so.m_SubObjects = infos;
            }
            else if (infos != null) prefab.AddComponent<ObjectSubObjects>().m_SubObjects = infos;
        }

        public static string Describe(IReadOnlyList<PropPlacement> props)
            => string.Join(", ", props.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
    }
}
