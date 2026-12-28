using System;
using Architecte.Mod.Prefabs;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems
{
    /// <summary>Level-up steering (research §6). Vanilla BuildingUpkeepSystem picks a RANDOM same-zone/same-lot
    /// level+1 prefab and writes it into UnderConstruction.m_NewPrefab; BuildingConstructionSystem (interval 64)
    /// then swaps the prefab. We run every GameSimulation frame before BuildingConstructionSystem and rewrite
    /// m_NewPrefab so that an Architecte building at level N becomes the same design's level N+1 prefab.
    /// Vanilla buildings are left alone (even if the random pick was one of ours).</summary>
    public partial class ArchitecteLevelupRemapSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_Query;
        private bool m_Failed;
        private int m_Remapped;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Query = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadWrite<UnderConstruction>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Building>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            // Only chunks where UnderConstruction was added/written since our last run.
            m_Query.SetChangedVersionFilter(ComponentType.ReadWrite<UnderConstruction>());
            RequireForUpdate(m_Query);
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            PrefabRegistry.InvalidateEntityMap();
        }

        protected override void OnUpdate()
        {
            if (m_Failed || PrefabRegistry.Count == 0) return;
            try
            {
                if (m_Query.IsEmpty) return;
                PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
                using (var entities = m_Query.ToEntityArray(Allocator.Temp))
                {
                    foreach (var e in entities)
                    {
                        var current = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                        if (!PrefabRegistry.TryGetByEntity(current, out var design, out var level)) continue;
                        var uc = EntityManager.GetComponentData<UnderConstruction>(e);
                        // m_NewPrefab == Null / == current: initial construction, not a level-up.
                        if (uc.m_NewPrefab == Entity.Null || uc.m_NewPrefab == current) continue;
                        var target = PrefabRegistry.GetLevelEntity(m_PrefabSystem, design, level + 1);
                        if (target == Entity.Null || target == uc.m_NewPrefab) continue;
                        var from = m_PrefabSystem.GetPrefabName(uc.m_NewPrefab);
                        uc.m_NewPrefab = target;
                        EntityManager.SetComponentData(e, uc);
                        m_Remapped++;
                        Mod.Log.Info($"[Architecte] Level-up remap: building {e.Index}:{e.Version} '{design.DesignId}' L{level} -> L{level + 1} (game had picked '{from}'); total remaps {m_Remapped}");
                    }
                }
            }
            catch (Exception ex)
            {
                m_Failed = true;
                Mod.Log.Error(ex, "[Architecte] Level-up remap failed; steering disabled for this session (vanilla random level-ups apply)");
            }
        }
    }
}
