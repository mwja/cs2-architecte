using System.Collections.Generic;
using Architecte.Mod.Prefabs;
using Game.Buildings;
using Game.Objects;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>The other half of place-only: our L2–L5 prefabs stay in the level-up pool (so our own placed
    /// buildings can level up). That means a VANILLA building of the same zone and lot size could randomly level
    /// into one of our designs. When BuildingUpkeepSystem picked a place-only Architecte prefab for a building that
    /// isn't ours, we re-roll among the remaining candidates with vanilla's own filter
    /// (BuildingUpkeepSystem.LevelupJob.SelectSpawnableBuilding: same zone type, level, lot size, access flags,
    /// resources, at least as many households). For the height limit we only accept candidates no taller than the
    /// picked prefab, which the game already checked against the zone cells. If nothing is left, the level-up is
    /// cancelled: m_NewPrefab = the current prefab, so the building stays at its level, the same as vanilla
    /// when it finds no candidate.</summary>
    public sealed class VanillaLevelupGuard
    {
        private readonly EntityManager m_EM;
        private readonly EntityQuery m_Candidates;
        private Unity.Mathematics.Random m_Random = new Unity.Mathematics.Random(0x5EEDu);
        public int Rerolled { get; private set; }
        public int Cancelled { get; private set; }

        public VanillaLevelupGuard(EntityManager em, EntityQuery candidates)
        {
            m_EM = em;
            m_Candidates = candidates;
        }

        /// <summary>Query to create in the owning system's OnCreate.</summary>
        public static EntityQueryDesc CandidateQuery => new EntityQueryDesc
        {
            All = new[]
            {
                ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<BuildingSpawnGroupData>(),
                ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<BuildingPropertyData>(), ComponentType.ReadOnly<ObjectGeometryData>(),
            },
        };

        /// <summary>Returns true and rewrites uc.m_NewPrefab when the building (not ours) was about to become a
        /// place-only Architecte prefab.</summary>
        public bool TryFix(Entity current, ref UnderConstruction uc, out string log)
        {
            log = null;
            if (!PrefabRegistry.TryGetByEntity(uc.m_NewPrefab, out var target, out _) || SpawnPolicy.IsNatural(target)) return false;
            if (!m_EM.HasComponent<SpawnableBuildingData>(current) || !m_EM.HasComponent<BuildingData>(current) || !m_EM.HasComponent<BuildingPropertyData>(current))
            {
                uc.m_NewPrefab = current;
                Cancelled++;
                log = "current prefab has no growable data; level-up cancelled";
                return true;
            }
            var level = m_EM.GetComponentData<SpawnableBuildingData>(uc.m_NewPrefab).m_Level;
            var zoneType = m_EM.GetSharedComponent<BuildingSpawnGroupData>(uc.m_NewPrefab).m_ZoneType;
            var maxHeight = m_EM.GetComponentData<ObjectGeometryData>(uc.m_NewPrefab).m_Size.y;
            var bd = m_EM.GetComponentData<BuildingData>(current);
            var bp = m_EM.GetComponentData<BuildingPropertyData>(current);
            var access = bd.m_Flags & (Game.Prefabs.BuildingFlags.LeftAccess | Game.Prefabs.BuildingFlags.RightAccess);

            var picks = new List<Entity>();
            m_Candidates.ResetFilter();
            m_Candidates.SetSharedComponentFilter(new BuildingSpawnGroupData(zoneType));
            using (var ents = m_Candidates.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in ents)
                {
                    if (PrefabRegistry.TryGetByEntity(e, out var d, out _) && !SpawnPolicy.IsNatural(d)) continue;
                    var s = m_EM.GetComponentData<SpawnableBuildingData>(e);
                    if (s.m_Level != level) continue;
                    var b = m_EM.GetComponentData<BuildingData>(e);
                    if (!b.m_LotSize.Equals(bd.m_LotSize) || (b.m_Flags & (Game.Prefabs.BuildingFlags.LeftAccess | Game.Prefabs.BuildingFlags.RightAccess)) != access) continue;
                    if (m_EM.GetComponentData<ObjectGeometryData>(e).m_Size.y > maxHeight) continue;
                    var p = m_EM.GetComponentData<BuildingPropertyData>(e);
                    if (bp.m_ResidentialProperties > p.m_ResidentialProperties || bp.m_AllowedManufactured != p.m_AllowedManufactured || bp.m_AllowedInput != p.m_AllowedInput
                        || bp.m_AllowedSold != p.m_AllowedSold || bp.m_AllowedStored != p.m_AllowedStored) continue;
                    picks.Add(e);
                }
            }
            m_Candidates.ResetFilter();
            if (picks.Count == 0)
            {
                uc.m_NewPrefab = current;
                Cancelled++;
                log = $"no other L{level} candidate for lot {bd.m_LotSize.x}x{bd.m_LotSize.y}; level-up cancelled (building keeps its level)";
                return true;
            }
            uc.m_NewPrefab = picks[m_Random.NextInt(picks.Count)];
            Rerolled++;
            log = $"re-rolled among {picks.Count} candidate(s)";
            return true;
        }
    }
}
