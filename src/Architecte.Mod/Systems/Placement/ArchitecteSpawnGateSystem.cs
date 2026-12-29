using System;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Game;
using Game.Common;
using Game.Simulation;
using Game.Prefabs;
using Game.Zones;
using Unity.Entities;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>Writes the spawn group (shared BuildingSpawnGroupData.m_ZoneType) of every Architecte level prefab,
    /// without touching vanilla code.
    ///
    /// ZoneSpawnSystem.SelectBuilding only picks LEVEL 1 prefabs, from prefab chunks whose spawn group equals the
    /// lot's zone; BuildingUpkeepSystem's level-up (LevelupJob.SelectSpawnableBuilding) picks a level+1 prefab from
    /// the same chunks. Every level prefab carries the plopped-growable tag (<see cref="ArchitecteProtectedGrowable"/>),
    /// and for tagged prefabs BuildingInitializeSystem writes NO spawn group: they stay at ZoneType.None. So:
    /// - L1 of a place-only design: None (never picked by the zone spawner);
    /// - L1 of a "grow naturally" design: the real zone;
    /// - L2–L5: the real zone, always. This is load-bearing: without it a placed building finds no level-up
    ///   candidate of its own lot size and silently stops levelling (ArchitecteLevelupRemapSystem then steers the
    ///   game's pick to the same design's next level).
    /// (Core: <see cref="ProtectedLevelling.SpawnGroupUsesRealZone"/>.) It also corrects the upkeep, which
    /// BuildingInitializeSystem computes as level 2 for tagged prefabs.
    ///
    /// A prefab entity loses these values whenever it is (re)initialised: first load, and PrefabSystem.UpdatePrefab
    /// (library Save), which creates a fresh entity. This system runs right after BuildingInitializeSystem
    /// (PrefabUpdate) and re-applies in the same frame when a growable prefab entity was Created, on registry or
    /// policy changes, and on a slow periodic re-check as a safety net.</summary>
    public partial class ArchitecteSpawnGateSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_CreatedQuery, m_EconomyQuery;
        private int m_PolicyVersion = -1;
        private int m_RegistryCount = -1;
        private int m_Frame;
        private bool m_Failed;
        private int m_LastPlaceOnly = -1, m_LastNatural = -1;

        /// <summary>Set by anyone who (re)registers or updates prefabs.</summary>
        public static void MarkDirty() => s_Dirty = true;
        private static bool s_Dirty = true;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            // Growable prefab entities initialised this frame: first load, and PrefabSystem.UpdatePrefab (library
            // Save), which replaces the entity with a fresh one whose spawn group is back to None.
            m_CreatedQuery = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<Created>());
            m_EconomyQuery = GetEntityQuery(ComponentType.ReadOnly<EconomyParameterData>());
        }

        protected override void OnUpdate()
        {
            if (m_Failed || !ArchitectePrefabSystem.Done) return;
            SpawnPolicy.Refresh();
            m_Frame++;
            var created = !m_CreatedQuery.IsEmptyIgnoreFilter;
            if (created) PrefabRegistry.InvalidateEntityMap(); // UpdatePrefab gave a design prefab a new entity
            var due = created || s_Dirty || m_PolicyVersion != SpawnPolicy.Version || m_RegistryCount != PrefabRegistry.Count || (m_Frame & 31) == 0;
            if (!due) return;
            s_Dirty = false;
            m_PolicyVersion = SpawnPolicy.Version;
            m_RegistryCount = PrefabRegistry.Count;
            try { Apply(); }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error(e, "[Architecte] Spawn gate failed; place-only designs may be picked by the zone spawner this session");
            }
        }

        private void Apply()
        {
            int placeOnly = 0, natural = 0, changed = 0, levelGroups = 0, upkeepFixed = 0, tagged = 0, untagged = 0;
            var haveEcon = m_EconomyQuery.TryGetSingleton<EconomyParameterData>(out var econ);
            foreach (var d in PrefabRegistry.Growables)
            {
                var isNatural = SpawnPolicy.IsNatural(d);
                var counted = false;
                for (var level = 1; level <= 5; level++)
                {
                    var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, level);
                    if (e == Entity.Null || !EntityManager.HasComponent<BuildingSpawnGroupData>(e) || !EntityManager.HasComponent<SpawnableBuildingData>(e)) continue;
                    var isTagged = EntityManager.HasComponent<PlaceableZonedBuildingData>(e);
                    if (isTagged) tagged++; else untagged++;
                    if (level == 1 && !counted) { counted = true; if (isNatural) natural++; else placeOnly++; }
                    // Untagged prefabs (none today): BuildingInitializeSystem already wrote the real zone on L2–L5.
                    if (level > 1 && !isTagged) continue;
                    var real = ProtectedLevelling.SpawnGroupUsesRealZone(level, isNatural);
                    var want = real ? RealZoneType(e) : ZoneType.None;
                    if (real && want.Equals(ZoneType.None)) continue; // zone data not ready yet
                    if (isTagged && haveEcon && FixUpkeep(e, level, ref econ)) upkeepFixed++;
                    var have = EntityManager.GetSharedComponent<BuildingSpawnGroupData>(e).m_ZoneType;
                    if (have.Equals(want)) continue;
                    EntityManager.SetSharedComponent(e, new BuildingSpawnGroupData(want));
                    changed++;
                    if (level > 1) levelGroups++;
                }
            }
            if (changed > 0 || upkeepFixed > 0 || placeOnly != m_LastPlaceOnly || natural != m_LastNatural)
                Mod.Log.Info($"[Architecte] Spawn gate: {placeOnly} place-only design variant(s) hidden from the zone spawner (L1 spawn group = None), {natural} growing naturally; " +
                             $"{tagged} protected level prefab(s){(untagged > 0 ? $", {untagged} untagged" : "")}; {changed} spawn group(s) written this pass ({levelGroups} on L2–L5), {upkeepFixed} upkeep(s) corrected");
            m_LastPlaceOnly = placeOnly;
            m_LastNatural = natural;
        }

        /// <summary>BuildingInitializeSystem computes a tagged prefab's upkeep as if it were level 2 (signature
        /// rule). Recompute it with the real level, the way it does for ordinary growables
        /// (PropertyRenterSystem.GetUpkeep from the zone's ZoneServiceConsumptionData). True when changed.</summary>
        private bool FixUpkeep(Entity prefab, int level, ref EconomyParameterData econ)
        {
            if (!EntityManager.HasComponent<ConsumptionData>(prefab) || !EntityManager.HasComponent<BuildingData>(prefab)) return false;
            var zonePrefab = EntityManager.GetComponentData<SpawnableBuildingData>(prefab).m_ZonePrefab;
            if (zonePrefab == Entity.Null || !EntityManager.HasComponent<ZoneServiceConsumptionData>(zonePrefab) || !EntityManager.HasComponent<ZoneData>(zonePrefab)) return false;
            var zsc = EntityManager.GetComponentData<ZoneServiceConsumptionData>(zonePrefab);
            var zone = EntityManager.GetComponentData<ZoneData>(zonePrefab);
            var lot = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize;
            var storage = EntityManager.HasComponent<BuildingPropertyData>(prefab) && EntityManager.GetComponentData<BuildingPropertyData>(prefab).m_AllowedStored != Game.Economy.Resource.NoResource;
            var want = PropertyRenterSystem.GetUpkeep(level, zsc.m_Upkeep, lot.x * lot.y, zone.m_AreaType, ref econ, storage);
            var c = EntityManager.GetComponentData<ConsumptionData>(prefab);
            if (c.m_Upkeep == want) return false;
            c.m_Upkeep = want;
            EntityManager.SetComponentData(prefab, c);
            return true;
        }

        private ZoneType RealZoneType(Entity prefab)
        {
            var zonePrefab = EntityManager.GetComponentData<SpawnableBuildingData>(prefab).m_ZonePrefab;
            return zonePrefab != Entity.Null && EntityManager.HasComponent<ZoneData>(zonePrefab)
                ? EntityManager.GetComponentData<ZoneData>(zonePrefab).m_ZoneType
                : ZoneType.None;
        }

        /// <summary>Spawn group zone index of a prefab (for logs and the test harness); -1 = no component.</summary>
        public static int SpawnGroupIndex(EntityManager em, Entity prefab)
            => prefab != Entity.Null && em.HasComponent<BuildingSpawnGroupData>(prefab) ? em.GetSharedComponent<BuildingSpawnGroupData>(prefab).m_ZoneType.m_Index : -1;
    }
}
