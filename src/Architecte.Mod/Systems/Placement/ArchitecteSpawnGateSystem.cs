using System;
using Architecte.Mod.Prefabs;
using Game;
using Game.Prefabs;
using Game.Zones;
using Unity.Entities;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>Keeps place-only designs out of the game's zone spawner without touching vanilla code.
    ///
    /// The mechanism: ZoneSpawnSystem.SelectBuilding only picks LEVEL 1 prefabs, and only from prefab chunks
    /// whose shared BuildingSpawnGroupData.m_ZoneType equals the lot's zone. BuildingUpkeepSystem's level-up
    /// (LevelupJob.SelectSpawnableBuilding) picks a level+1 prefab from the same chunks. So for a place-only design
    /// we set the L1 prefab's BuildingSpawnGroupData to ZoneType.None. This is the same value vanilla leaves on
    /// signature buildings (PlaceableZonedBuildingData, see BuildingInitializeSystem, which skips
    /// SetSharedComponent for them). L2–L5 keep their real zone type, so when a placed L1 levels up the game still
    /// finds candidates and ArchitecteLevelupRemapSystem steers it to the same design's next level. SpawnableBuildingData,
    /// zone, lot and properties are untouched, so ZoneCheckSystem, renters, upkeep and condemnation treat the
    /// building like any growable. A design marked "also grow naturally" gets its real zone type back.
    ///
    /// BuildingInitializeSystem (PrefabUpdate) writes the real zone type whenever a prefab entity is
    /// (re)initialised, so this system runs right after it: on every registry or policy change, and on a slow
    /// periodic re-check as a safety net.</summary>
    public partial class ArchitecteSpawnGateSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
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
        }

        protected override void OnUpdate()
        {
            if (m_Failed || !ArchitectePrefabSystem.Done) return;
            SpawnPolicy.Refresh();
            m_Frame++;
            var due = s_Dirty || m_PolicyVersion != SpawnPolicy.Version || m_RegistryCount != PrefabRegistry.Count || (m_Frame & 31) == 0;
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
            int placeOnly = 0, natural = 0, changed = 0;
            foreach (var d in PrefabRegistry.Designs)
            {
                var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, 1);
                if (l1 == Entity.Null || !EntityManager.HasComponent<BuildingSpawnGroupData>(l1) || !EntityManager.HasComponent<SpawnableBuildingData>(l1)) continue;
                var isNatural = SpawnPolicy.IsNatural(d);
                if (isNatural) natural++; else placeOnly++;
                var want = isNatural ? RealZoneType(l1) : ZoneType.None;
                if (isNatural && want.Equals(ZoneType.None)) continue; // zone data not ready yet; BuildingInitializeSystem sets it
                var have = EntityManager.GetSharedComponent<BuildingSpawnGroupData>(l1).m_ZoneType;
                if (have.Equals(want)) continue;
                EntityManager.SetSharedComponent(l1, new BuildingSpawnGroupData(want));
                changed++;
            }
            if (changed > 0 || placeOnly != m_LastPlaceOnly || natural != m_LastNatural)
                Mod.Log.Info($"[Architecte] Spawn gate: {placeOnly} place-only design variant(s) hidden from the zone spawner (L1 spawn group = None), {natural} growing naturally; {changed} prefab(s) changed this pass");
            m_LastPlaceOnly = placeOnly;
            m_LastNatural = natural;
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
