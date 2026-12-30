using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Stats;
using Architecte.Mod.Assets;
using Game.Prefabs;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>The vanilla spawn-location markers basement parking is built from (managed prefabs, found through
    /// <see cref="VanillaPrefabIndex"/>: they are only referenced by vanilla buildings, e.g. AutomatedParkingBuilding01).
    /// <list type="bullet">
    /// <item><b>Car Garage Location</b>: MarkerObjectPrefab + SpawnLocation(Parking, Car). RoadConnectionSystem
    /// (UpdateSecondaryLanesJob.UpdateLanes) makes one GarageLane per such marker, linked to the building's nearest
    /// pedestrian spawn location; with none, no garage lane at all.</item>
    /// <item><b>Pedestrian Spawn Location</b>: SpawnLocation(Pedestrian). Its access restriction becomes the owner
    /// building (RouteDataSystem, RestrictedPedestrian), and PathfindTargetSeeker.FindTargets adds it as the
    /// building's end target (instead of the public kerbside front connection), so trips to the building may enter
    /// the building's private parking (garages and surface lots).</item>
    /// </list></summary>
    public static class ParkingMarkerCatalog
    {
        public const string GarageName = "Car Garage Location";
        public const string PedestrianName = "Pedestrian Spawn Location";
        public const string RestrictedName = "Restricted Spawn Location";

        public static ObjectPrefab Garage { get; private set; }
        public static ObjectPrefab Pedestrian { get; private set; }
        public static string Summary { get; private set; } = "not read";
        public static bool Ready => Garage != null && Pedestrian != null;

        public static void Read(Unity.Entities.EntityManager em, PrefabSystem prefabSystem)
        {
            if (!VanillaPrefabIndex.Built) VanillaPrefabIndex.Build(em, prefabSystem);
            Garage = VanillaPrefabIndex.Find<ObjectPrefab>(GarageName);
            if (!IsSpawn(Garage, RouteConnectionType.Parking, true))
                Garage = VanillaPrefabIndex.OfType<ObjectPrefab>().Where(p => IsSpawn(p, RouteConnectionType.Parking, true))
                    .OrderBy(p => p.name, StringComparer.Ordinal).FirstOrDefault();
            Pedestrian = VanillaPrefabIndex.Find<ObjectPrefab>(PedestrianName);
            if (!IsSpawn(Pedestrian, RouteConnectionType.Pedestrian, false))
                Pedestrian = null;
            var restricted = VanillaPrefabIndex.Find<ObjectPrefab>(RestrictedName);

            // Precedent scan: vanilla growables that carry a car garage marker.
            var growablesWithGarage = new List<string>();
            foreach (var b in VanillaPrefabIndex.OfType<BuildingPrefab>())
            {
                if (b.name == null || b.name.StartsWith("Architecte", StringComparison.Ordinal) || !b.Has<SpawnableBuilding>()) continue;
                if (b.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null &&
                    so.m_SubObjects.Any(x => x?.m_Object != null && IsSpawn(x.m_Object, RouteConnectionType.Parking, true)))
                    growablesWithGarage.Add(b.name);
            }
            Summary = $"garage='{Garage?.name}' {Describe(Garage)}, pedestrian='{Pedestrian?.name}' {Describe(Pedestrian)}, restricted='{restricted?.name}' {Describe(restricted)}";
            Mod.Log.Info($"[Architecte] Parking markers: {Summary}; vanilla growables with a car garage marker: {growablesWithGarage.Count}" +
                         (growablesWithGarage.Count > 0 ? " (e.g. " + string.Join(", ", growablesWithGarage.Take(10)) + ")" : ""));
        }

        private static bool IsSpawn(PrefabBase p, RouteConnectionType type, bool car)
            => p != null && p.TryGet<SpawnLocation>(out var s) && s.m_ConnectionType == type
               && (!car || (s.m_RoadTypes & Game.Net.RoadTypes.Car) != 0) && !s.m_RequireAuthorization;

        private static string Describe(PrefabBase p)
            => p == null ? "(missing)" : p.TryGet<SpawnLocation>(out var s)
                ? $"({p.GetType().Name} SpawnLocation[{s.m_ConnectionType} road={s.m_RoadTypes} requireAuth={s.m_RequireAuthorization} hangaround={s.m_HangaroundOnLane}])"
                : $"({p.GetType().Name}, no SpawnLocation)";
    }

    /// <summary>Core <see cref="BasementParking"/> plan -> "Car Garage Location" markers + one "Pedestrian Spawn Location"
    /// per door, as sub-objects APPENDED to the BuildingPrefab's ObjectSubObjects.
    /// ORDER MATTERS: PropAttacher.Apply (called just before, in DesignRegistrar) owns ObjectSubObjects and resets it
    /// (or removes it) on every registration, so appending here never doubles up.
    /// Capacity is the game's: per marker max(1, round(BuildingPropertyData.m_SpaceMultiplier))
    /// (ParkingLaneDataSystem.GetParkingStats, growable branch). We never change SpaceMultiplier for it (it also
    /// drives apartment space/wellbeing and worker counts).</summary>
    public static class BasementParkingBuilder
    {
        /// <summary>The SpaceMultiplier DesignRegistrar.ApplyProperties writes for a level (st, else the zone's).</summary>
        public static float SpaceMultiplierFor(ZoneInfo zone, BuildingStats st)
        {
            if (st != null && st.SpaceMultiplier > 0) return st.SpaceMultiplier;
            return zone != null && zone.Prefab != null && zone.Prefab.TryGet<ZoneProperties>(out var zp) ? zp.m_SpaceMultiplier : 1f;
        }

        /// <summary>Plan for one zone variant (null when the marker prefabs are missing). siteLanesBuilt = the
        /// prefab gets drive/parking lanes. Every level also gets the building's doors as pedestrian spawns
        /// (core <see cref="BuildingEntrances"/>: spread on the facade, so citizens don't all come and go through one point).</summary>
        public static BasementLevelPlan[] Plan(GeneratedBuilding gen, BuildingStats[] stats, ZoneInfo zone, bool siteLanesBuilt)
        {
            if (gen == null || stats == null || !ParkingMarkerCatalog.Ready) return null;
            try
            {
                var per = new int[5];
                for (var i = 0; i < 5; i++) per[i] = BasementParking.PerMarker(SpaceMultiplierFor(zone, stats[i]));
                var site = siteLanesBuilt ? gen.Site : SitePlan.Empty;
                var doors = BuildingEntrances.Plan(gen.Layout, site);
                Mod.LogVerbose($"[Architecte][Doors] Design '{gen.Config?.Id}' zone '{zone?.Name}': {doors.Count} door(s) (lot space, main first): " +
                               (doors.Count > 0 ? string.Join("; ", doors.Select(d => d.ToString())) : "none in the sidewalk's reach (single fallback spawn if the design needs one)"));
                return BasementParking.Plan(gen.Config, gen.Layout, site, stats, per);
            }
            catch (Exception e)
            {
                Mod.Log.Warn(e, $"[Architecte] Design '{gen.Config?.Id}': basement parking planning failed; none");
                return null;
            }
        }

        /// <summary>Append the level's markers. Reads the prefab's real BuildingProperties.m_SpaceMultiplier (written
        /// by ApplyProperties just before) and warns if the plan assumed another per-marker capacity.</summary>
        public static void Apply(BuildingPrefab prefab, BasementLevelPlan plan, BuildingSpace space)
        {
            if (plan == null || prefab == null || !ParkingMarkerCatalog.Ready) return;
            var realSm = prefab.TryGet<BuildingProperties>(out var bp) ? bp.m_SpaceMultiplier : float.NaN;
            var realPer = float.IsNaN(realSm) ? plan.PerMarker : BasementParking.PerMarker(realSm);
            var add = new List<ObjectSubObjectInfo>(plan.MarkerCount + 1);
            foreach (var m in plan.Markers)
            {
                var g = space.Point(m);
                add.Add(new ObjectSubObjectInfo
                {
                    m_Object = ParkingMarkerCatalog.Garage,
                    m_Position = new float3(g.x, BasementParking.MarkerDepth, g.z),
                    m_Rotation = quaternion.identity,
                    m_ParentMesh = 0,      // like AutomatedParkingBuilding01's garage marker; y below the building
                    m_GroupIndex = 0,
                    m_Probability = 100,
                });
            }
            foreach (var door in plan.PedestrianSpawns)
            {
                var g = space.Point(door);
                add.Add(new ObjectSubObjectInfo
                {
                    m_Object = ParkingMarkerCatalog.Pedestrian,
                    m_Position = new float3(g.x, 0f, g.z),
                    m_Rotation = quaternion.identity,
                    m_ParentMesh = -1,     // on the ground, like the vanilla gas stations' spawn locations
                    m_GroupIndex = 0,
                    m_Probability = 100,
                });
            }
            Mod.LogVerbose($"[Architecte][Basement] {prefab.name}: levels={plan.BasementLevels} target={plan.Target} surface={plan.SurfaceSpots} max={plan.MaxCapacity} " +
                         $"wanted={plan.WantedCapacity} markers={plan.MarkerCount} perMarker={plan.PerMarker} (prefab sm={realSm:0.###} -> {realPer}) " +
                         $"expectedCapacity={plan.MarkerCount * realPer} doors={plan.PedestrianSpawns.Count} [{string.Join(" ", plan.PedestrianSpawns.Select(d => $"({d.X:0.#},{d.Z:0.#})"))}]" +
                         (realPer != plan.PerMarker ? " WARNING: per-marker capacity differs from the plan" : ""));
            if (add.Count == 0) return;
            if (prefab.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
                so.m_SubObjects = so.m_SubObjects.Concat(add).ToArray();
            else if (so != null) so.m_SubObjects = add.ToArray();
            else prefab.AddComponent<ObjectSubObjects>().m_SubObjects = add.ToArray();
        }

        /// <summary>Expected garage capacity of a placed building's prefab: garage markers × per-marker capacity
        /// from its BuildingProperties (autotest).</summary>
        public static int ExpectedCapacity(BuildingPrefab prefab, out int markers, out int perMarker, out int pedSpawns)
        {
            markers = 0; pedSpawns = 0;
            perMarker = prefab != null && prefab.TryGet<BuildingProperties>(out var bp) ? BasementParking.PerMarker(bp.m_SpaceMultiplier) : 1;
            if (prefab != null && prefab.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
                foreach (var o in so.m_SubObjects)
                {
                    if (o?.m_Object == null) continue;
                    if (o.m_Object == ParkingMarkerCatalog.Garage) markers++;
                    else if (o.m_Object == ParkingMarkerCatalog.Pedestrian) pedSpawns++;
                }
            return markers * perMarker;
        }
    }
}
