using System;
using System.Collections.Generic;
using System.Text;
using Architecte.Mod.Assets;
using Architecte.Mod.Prefabs;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems
{
    /// <summary>Logs, once after each city load (a few frames later): zone prefabs with their properties, the
    /// surface template in use, our registered prefabs with entity indices and initialised data (lot, height,
    /// level, households), and how many Architecte buildings exist in the city. Then every ~5 real minutes a
    /// one-line count of Architecte buildings by level.</summary>
    public partial class ArchitecteDiagnosticsSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_ZoneQuery;
        private EntityQuery m_BuildingQuery;
        private int m_Countdown = -1;
        private DateTime m_NextCount = DateTime.MaxValue;
        private bool m_Failed;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_ZoneQuery = GetEntityQuery(ComponentType.ReadOnly<ZoneData>(), ComponentType.ReadOnly<PrefabData>());
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (mode == GameMode.Game) { m_Countdown = 30; m_NextCount = DateTime.MaxValue; }
            else { m_Countdown = -1; m_NextCount = DateTime.MaxValue; }
        }

        protected override void OnUpdate()
        {
            if (m_Failed) return;
            try
            {
                if (m_Countdown > 0 && --m_Countdown == 0)
                {
                    m_Countdown = -1;
                    LogFull();
                    m_NextCount = DateTime.UtcNow.AddMinutes(5);
                }
                else if (DateTime.UtcNow >= m_NextCount)
                {
                    m_NextCount = DateTime.UtcNow.AddMinutes(5);
                    Mod.Log.Info("[Architecte] " + CountBuildings());
                }
            }
            catch (Exception e)
            {
                m_Failed = true;
                Mod.Log.Error(e, "[Architecte] Diagnostics failed; disabled for this session");
            }
        }

        private void LogFull()
        {
            var sb = new StringBuilder("[Architecte] ===== Diagnostics after city load =====");
            sb.Append($"\n  Status: {Mod.Status}");
            sb.Append($"\n  Database: {ArchitecteDatabase.RootPath} ({ArchitecteDatabase.DiskBytes() / 1024} KiB)");
            sb.Append($"\n  Main surface template: {ArchitectePrefabSystem.MainTemplate}");

            var zones = ZoneCatalog.Read(EntityManager, m_PrefabSystem, m_ZoneQuery);
            sb.Append($"\n  Zone prefabs ({zones.Count}):");
            foreach (var z in zones) sb.Append("\n    ").Append(z.Describe());

            PrefabRegistry.InvalidateEntityMap();
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            sb.Append($"\n  Registered designs ({PrefabRegistry.Count}):");
            foreach (var d in PrefabRegistry.Designs)
            {
                sb.Append($"\n    {d.DesignId} zone='{d.ZoneName}' lot={d.LotWidth}x{d.LotDepth}");
                for (var i = 0; i < 5; i++)
                {
                    var p = d.Levels[i];
                    if (p == null) continue;
                    if (!m_PrefabSystem.TryGetEntity(p, out var e)) { sb.Append($"\n      {p.name}: NOT IN PREFAB SYSTEM"); continue; }
                    sb.Append($"\n      {p.name}: entity={e.Index}:{e.Version}");
                    if (EntityManager.HasComponent<PrefabData>(e)) sb.Append($" prefabIndex={EntityManager.GetComponentData<PrefabData>(e).m_Index}");
                    if (EntityManager.HasComponent<BuildingData>(e)) sb.Append($" lotSize={EntityManager.GetComponentData<BuildingData>(e).m_LotSize}");
                    if (EntityManager.HasComponent<ObjectGeometryData>(e)) sb.Append($" geomSize={EntityManager.GetComponentData<ObjectGeometryData>(e).m_Size}");
                    if (EntityManager.HasComponent<SpawnableBuildingData>(e))
                    {
                        var s = EntityManager.GetComponentData<SpawnableBuildingData>(e);
                        sb.Append($" level={s.m_Level} zoneEntity={s.m_ZonePrefab.Index}");
                    }
                    if (EntityManager.HasComponent<BuildingPropertyData>(e))
                    {
                        var bp = EntityManager.GetComponentData<BuildingPropertyData>(e);
                        sb.Append($" households={bp.m_ResidentialProperties} spaceMult={bp.m_SpaceMultiplier}");
                    }
                    sb.Append(EntityManager.HasComponent<BuildingSpawnGroupData>(e) ? " spawnGroup=yes" : " spawnGroup=NO");
                }
            }
            sb.Append("\n  ").Append(CountBuildings());
            Mod.Log.Info(sb.ToString());
        }

        private string CountBuildings()
        {
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var byLevel = new int[6];
            var total = 0;
            var all = 0;
            using (var entities = m_BuildingQuery.ToEntityArray(Allocator.Temp))
            {
                all = entities.Length;
                foreach (var e in entities)
                {
                    var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (PrefabRegistry.TryGetByEntity(prefab, out _, out var level)) { byLevel[level]++; total++; }
                }
            }
            var parts = new List<string>();
            for (var l = 1; l <= 5; l++) parts.Add($"L{l}={byLevel[l]}");
            return $"Architecte buildings in city: {total} of {all} buildings ({string.Join(" ", parts)})";
        }
    }
}
