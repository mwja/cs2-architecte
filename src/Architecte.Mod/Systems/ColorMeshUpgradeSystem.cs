using System;
using Architecte.Mod.Assets;
using Architecte.Mod.Prefabs;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Colossal.Entities;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems
{
    /// <summary>Buildings placed before our meshes had ColorProperties (saves from 1.1.0 and earlier, or made with the
    /// colour variation switched off) were created without the MeshColor / CustomMeshColor buffers that
    /// ObjectGeometryPrefab adds for coloured meshes, and the game adds them on load only for trees, plants and people
    /// (RequiredComponentSystem). Without MeshColor the shader gets white for every channel, so such a building would
    /// show the neutral albedo (pale walls). After each load this adds both buffers to our buildings that lack them and
    /// marks them BatchesUpdated, so MeshColorSystem picks their colours like a freshly placed copy.</summary>
    public partial class ColorMeshUpgradeSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_Missing;
        private int m_ScanInFrames = -1;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Missing = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<MeshColor>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            m_ScanInFrames = mode == GameMode.Game && ColorMasks.Enabled ? 4 : -1;
        }

        protected override void OnUpdate()
        {
            if (m_ScanInFrames < 0 || m_ScanInFrames-- > 0) return;
            if (!ArchitectePrefabSystem.Done || GameManager.instance == null || GameManager.instance.isGameLoading) { m_ScanInFrames = 30; return; }
            try { Upgrade(); }
            catch (Exception e) { Mod.Log.Error(e, "[Architecte] Adding colour buffers to older buildings failed"); }
        }

        private void Upgrade()
        {
            if (m_Missing.IsEmptyIgnoreFilter) return;
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var upgraded = 0;
            using (var entities = m_Missing.ToEntityArray(Allocator.Temp))
            using (var refs = m_Missing.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (var i = 0; i < entities.Length; i++)
                {
                    if (!PrefabRegistry.TryGetByEntity(refs[i].m_Prefab, out _, out _) || !HasColoredMesh(refs[i].m_Prefab)) continue;
                    var e = entities[i];
                    EntityManager.AddBuffer<MeshColor>(e);
                    if (!EntityManager.HasBuffer<CustomMeshColor>(e))
                    {
                        EntityManager.AddBuffer<CustomMeshColor>(e);
                        EntityManager.SetComponentEnabled<CustomMeshColor>(e, false);
                    }
                    EntityManager.AddComponent<BatchesUpdated>(e);
                    upgraded++;
                }
            }
            if (upgraded > 0) Mod.Log.Info($"[Architecte] Colour variation: added colour buffers to {upgraded} building(s) placed before their design had colours");
        }

        private bool HasColoredMesh(Entity prefab)
        {
            if (!EntityManager.TryGetBuffer(prefab, true, out DynamicBuffer<SubMesh> subMeshes)) return false;
            for (var i = 0; i < subMeshes.Length; i++)
                if (EntityManager.HasBuffer<ColorVariation>(subMeshes[i].m_SubMesh)) return true;
            return false;
        }
    }
}
