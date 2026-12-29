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
    /// building mesh) at their height.
    ///
    /// Activity props (benches, swings, playground sets, picnic tables) are pedestrian spawn locations; those
    /// out of the sidewalk's reach use their decorative copy (<see cref="PropAccess"/>, <see cref="PropCatalog.Decorative"/>).</summary>
    public static class PropAttacher
    {
        /// <summary>The design's plan, or null when props are off (setting, catalog not read, or the design's
        /// "props" style option).</summary>
        public static PropPlan Plan(GeneratedBuilding gen)
        {
            if (!PropCatalog.Enabled || !(PropCatalog.Ready || BoundaryCatalog.Ready) || gen == null) return null;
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
                // Benches, swings ... deep in the lot can't reach a sidewalk: decorative copy, else the game shows
                // its "no pedestrian access" icon on them (PropAccess / PropCatalog.Decorative).
                if (!PropAccess.ReachableFromStreet(p)) prefab = PropCatalog.Decorative(prefab);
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

        /// <summary>Set, replace or remove the prefab's ObjectSubObjects for one building level. This OWNS
        /// ObjectSubObjects (reset on every registration, a null plan removes it); BasementParkingBuilder.Apply runs
        /// right after and appends the parking markers.</summary>
        public static void Apply(BuildingPrefab prefab, PropPlan plan, int level, BuildingSpace space, ZoneInfo zone, ZoneKind kind)
        {
            ObjectSubObjectInfo[] infos = null;
            if (plan != null)
            {
                var skipped = new Dictionary<PropKind, int>();
                infos = Build(plan.ForLevel(level), space, PropCatalog.ThemeKey(zone?.Theme), kind, skipped);
                if (infos.Length == 0) infos = null;
                if (level == 5)
                    Mod.LogVerbose($"[Architecte]   {prefab.name}: {infos?.Length ?? 0} props at level 5 ({Describe(plan.ForLevel(5))})" +
                                 (skipped.Count > 0 ? $"; no vanilla prefab for: {string.Join(", ", skipped.Select(kv => $"{kv.Key} {kv.Value}"))}" : ""));
            }
            if (prefab.TryGet<ObjectSubObjects>(out var so))
            {
                if (infos == null) prefab.Remove<ObjectSubObjects>();
                else so.m_SubObjects = infos;
            }
            else if (infos != null) prefab.AddComponent<ObjectSubObjects>().m_SubObjects = infos;
            ApplyBoundaries(prefab, plan, level, space, zone);
        }

        /// <summary>Hedge / fence runs -> fence-type lanes APPENDED to the prefab's ObjectSubLanes.
        /// ORDER MATTERS: SiteLaneBuilder.Apply (called just before, in DesignRegistrar) owns ObjectSubLanes and
        /// resets it to the parking lanes (or removes it) on every registration, so appending here never doubles
        /// up. Node indices start above the parking lanes' (an object sub-lane's node index is a PathNode of the
        /// building, LaneSystem.cs:4584; sharing one with a parking lane would join unrelated lanes). Runs that
        /// share a node index are joined corners/continuations, like vanilla's hedge lanes. Lanes are generic:
        /// Game.Net.LaneSystem builds object lanes for ANY object with a SubLane buffer that is Updated
        /// (owner query LaneSystem.cs:9268, object branch :698-760), which is how our parking lanes already work
        /// for LotSpawner-placed buildings.</summary>
        private static void ApplyBoundaries(BuildingPrefab prefab, PropPlan plan, int level, BuildingSpace space, ZoneInfo zone)
        {
            if (plan == null || !BoundaryCatalog.Ready) return;
            var segs = plan.SegmentsForLevel(level);
            if (segs.Count == 0) return;
            var theme = PropCatalog.ThemeKey(zone?.Theme);
            var existing = prefab.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null ? sl.m_SubLanes : new ObjectSubLaneInfo[0];
            var baseNode = 0;
            foreach (var l in existing) if (l != null) baseNode = math.max(baseNode, math.cmax(l.m_NodeIndex) + 1);
            var list = new List<ObjectSubLaneInfo>(existing);
            int added = 0, skipped = 0;
            foreach (var s in segs)
            {
                var lane = BoundaryCatalog.Pick(s.Kind, theme, s.Variant);
                if (lane == null) { skipped++; continue; }
                var a = space.Point(s.Start); var d = space.Point(s.End);
                float3 fa = new float3(a.x, 0f, a.z), fd = new float3(d.x, 0f, d.z);
                list.Add(new ObjectSubLaneInfo
                {
                    m_LanePrefab = lane,
                    m_BezierCurve = new Colossal.Mathematics.Bezier4x3(fa, math.lerp(fa, fd, 1f / 3f), math.lerp(fa, fd, 2f / 3f), fd),
                    m_NodeIndex = new int2(baseNode + s.StartNode, baseNode + s.EndNode),
                    m_ParentMesh = new int2(-1, -1),
                });
                added++;
            }
            if (added == 0) return;
            if (sl == null) sl = prefab.AddComponent<ObjectSubLanes>();
            sl.m_SubLanes = list.ToArray();
            if (level == 5)
                Mod.LogVerbose($"[Architecte]   {prefab.name}: {added} boundary lanes at level 5 ({segs[0].Kind} -> '{BoundaryCatalog.Pick(segs[0].Kind, theme, segs[0].Variant)?.name}', node base {baseNode}, after {existing.Length} site lanes)" +
                             (skipped > 0 ? $"; {skipped} skipped (no lane prefab)" : ""));
        }

        public static string Describe(IReadOnlyList<PropPlacement> props)
            => string.Join(", ", props.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()}"));
    }
}
