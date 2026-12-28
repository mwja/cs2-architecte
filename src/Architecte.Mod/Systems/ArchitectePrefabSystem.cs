using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Architecte.Core.Math;
using Architecte.Mod.Assets;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Spike;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Prefabs;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems
{
    /// <summary>Registers Architecte's prefabs once per boot, after vanilla prefabs exist (GameManager.onWorldReady)
    /// and before any save is deserialized. Scheduled in PrefabUpdate before PrefabInitializeSystem, so the
    /// prefabs we add are initialised in the same PrefabSystem update (research §0.4, §4.3).</summary>
    public partial class ArchitectePrefabSystem : GameSystemBase
    {
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_ZoneQuery;
        private EntityQuery m_GrowableQuery;
        private int m_WaitFrames;

        public static SurfaceTemplate MainTemplate { get; private set; }
        public static bool Done { get; private set; }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_ZoneQuery = GetEntityQuery(ComponentType.ReadOnly<ZoneData>(), ComponentType.ReadOnly<PrefabData>());
            m_GrowableQuery = GetEntityQuery(ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>());
            Mod.Log.Info("[Architecte] PrefabSystem created (waiting for onWorldReady)");
        }

        protected override void OnUpdate()
        {
            if (Done) { Enabled = false; return; }
            // onWorldReady fires 4 frames after the state becomes WorldReady; either means vanilla prefabs are in.
            if (!Mod.WorldReady && Game.SceneFlow.GameManager.instance?.state != Game.SceneFlow.GameManager.State.WorldReady) return;
            if (m_ZoneQuery.IsEmptyIgnoreFilter)
            {
                if (++m_WaitFrames % 300 == 1) Mod.Log.Info("[Architecte] World ready but no zone prefabs yet; waiting");
                return;
            }

            Done = true;
            Enabled = false;
            var t0 = DateTime.UtcNow;
            try
            {
                RegisterAll();
                Mod.Log.Info($"[Architecte] Registration finished in {(DateTime.UtcNow - t0).TotalMilliseconds:0} ms. {Mod.Status}");
            }
            catch (Exception e)
            {
                Mod.SetStatus("Registration FAILED: " + e.GetType().Name + ": " + e.Message);
                Mod.Log.Error(e, "[Architecte] Registration failed; Architecte buildings are disabled for this session");
            }
        }

        private void RegisterAll()
        {
            LogMaterialLibrary();
            var zones = ZoneCatalog.Read(EntityManager, m_PrefabSystem, m_ZoneQuery);
            var sb = new StringBuilder($"[Architecte] Zone prefabs ({zones.Count}):");
            foreach (var z in zones) sb.Append("\n    ").Append(z.Describe());
            Mod.Log.Info(sb.ToString());

            MainTemplate = FindVanillaMainTemplate();
            Mod.Log.Info($"[Architecte] Main surface template: {MainTemplate}");

            if (Mod.Settings != null && !Mod.Settings.RegisterTestBuilding)
            {
                Mod.SetStatus("Test building disabled in settings; nothing registered.");
                return;
            }
            RegisterTestDesign(zones);
        }

        // ------------------------------------------------------------------ spike test design

        private void RegisterTestDesign(List<ZoneInfo> zones)
        {
            var targets = ZoneCatalog.ResidentialMedium(zones);
            Mod.Log.Info($"[Architecte] Test design target zones: [{string.Join(", ", targets.Select(z => z.Name))}]");
            if (targets.Count == 0)
            {
                Mod.SetStatus("No residential medium zone found; test building not registered (see log for zone names).");
                Mod.Log.Warn("[Architecte] No zone matched Residential + name contains 'Medium'");
                return;
            }

            const string folder = "Test";
            const int lotW = 2, lotD = 2;
            var space = new BuildingSpace(lotW, lotD);

            // Textures (shared by all levels and zones) -> one non-VT surface.
            var textures = new Dictionary<string, TextureAsset>
            {
                { "_BaseColorMap", RuntimeAssetFactory.CreateTexture(folder, "Test_BaseColor", TestBuilding.BuildAlbedo(), linear: false) },
                // Flat normal; A = 255 so both RGB and DXT5nm-style (x = R*A) unpacking give (0, 0, 1).
                { "_NormalMap", RuntimeAssetFactory.CreateTexture(folder, "Test_Normal", TestBuilding.Solid(16, new Rgba32(128, 128, 255, 255)), linear: true) },
                // HDRP-like mask (assumed): R metallic 0, G AO 1, B detail 0, A smoothness ~0.2.
                { "_MaskMap", RuntimeAssetFactory.CreateTexture(folder, "Test_Mask", TestBuilding.Solid(16, new Rgba32(0, 255, 0, 50)), linear: true) },
                // No colour-variation channel (assumed semantics) and no emission.
                { "_ControlMask", RuntimeAssetFactory.CreateTexture(folder, "Test_Control", TestBuilding.Solid(16, new Rgba32(0, 0, 0, 0)), linear: true) },
                { "_EmissiveColorMap", RuntimeAssetFactory.CreateTexture(folder, "Test_Emissive", TestBuilding.Solid(16, new Rgba32(0, 0, 0, 255)), linear: false) },
            };
            var surface = RuntimeAssetFactory.CreateSurface(folder, "Test_Main", MainTemplate, textures);
            var surfaces = new[] { surface };

            // Distinct geometry at L1 (3 storeys), L3 (4), L5 (5); L2/L4 reuse the level below (core GeometryLevels 1,3,5).
            var storeysByGeometry = new Dictionary<int, int> { { 1, 3 }, { 3, 4 }, { 5, 5 } };
            var renders = new Dictionary<int, RenderPrefab>();
            foreach (var kv in storeysByGeometry)
            {
                var mesh = TestBuilding.BuildMesh(lotW, lotD, kv.Value);
                var render = RuntimeAssetFactory.CreateRenderPrefab(folder, $"Architecte_Test_G{kv.Key}", mesh, space, surfaces);
                if (!m_PrefabSystem.AddPrefab(render)) throw new InvalidOperationException($"AddPrefab rejected {render.name}");
                renders[kv.Key] = render;
            }

            var count = 0;
            foreach (var zone in targets)
            {
                var design = new RegisteredDesign { DesignId = "Architecte_Test_" + ZoneCatalog.Slug(zone.Name), ZoneName = zone.Name, LotWidth = lotW, LotDepth = lotD };
                for (var level = 1; level <= 5; level++)
                {
                    var geometryLevel = level >= 5 ? 5 : level >= 3 ? 3 : 1;
                    var prefab = CreateBuildingPrefab(RegisteredDesign.PrefabName(design.DesignId, level), zone.Prefab, (byte)level, lotW, lotD, renders[geometryLevel]);
                    if (!m_PrefabSystem.AddPrefab(prefab)) throw new InvalidOperationException($"AddPrefab rejected {prefab.name}");
                    design.Levels[level - 1] = prefab;
                    count++;
                }
                PrefabRegistry.Add(design);
            }
            PrefabRegistry.InvalidateEntityMap();

            var bytes = ArchitecteDatabase.DiskBytes();
            Mod.SetStatus($"Test building registered: {count} building prefabs in {targets.Count} zone(s), {renders.Count} meshes; database {bytes / 1024} KiB.");
        }

        /// <summary>Minimal growable: BuildingPrefab (lot, access, mesh) + SpawnableBuilding (zone, level). No
        /// ContentPrerequisite/ObsoleteIdentifiers (research §4.1). BuildingPropertyData comes from the zone.</summary>
        public static BuildingPrefab CreateBuildingPrefab(string name, ZonePrefab zone, byte level, int lotW, int lotD, RenderPrefab mesh)
        {
            var b = UnityEngine.ScriptableObject.CreateInstance<BuildingPrefab>();
            b.name = name;
            b.m_LotWidth = lotW;
            b.m_LotDepth = lotD;
            b.m_AccessType = BuildingAccessType.Front;
            b.m_Circular = false;
            b.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = mesh, m_Position = float3.zero, m_Rotation = quaternion.identity } };
            var sp = b.AddComponent<SpawnableBuilding>();
            sp.m_ZoneType = zone;
            sp.m_Level = level;
            return b;
        }

        // ------------------------------------------------------------------ discovery

        private SurfaceTemplate FindVanillaMainTemplate()
        {
            BuildingPrefab best = null;
            using (var entities = m_GrowableQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in entities)
                {
                    if (!m_PrefabSystem.TryGetPrefab<BuildingPrefab>(e, out var b) || b == null) continue;
                    if (!b.TryGet<SpawnableBuilding>(out var sp) || sp.m_ZoneType == null || sp.m_ZoneType.m_AreaType != AreaType.Residential) continue;
                    if (b.m_Meshes == null || b.m_Meshes.Length == 0 || !(b.m_Meshes[0].m_Mesh is RenderPrefab r) || r.materialCount == 0) continue;
                    if (best == null) best = b;
                    if (b.name.IndexOf("ResidentialMedium", StringComparison.OrdinalIgnoreCase) >= 0) { best = b; break; }
                }
            }

            if (best != null)
            {
                try
                {
                    var render = (RenderPrefab)best.m_Meshes[0].m_Mesh;
                    var sb = new StringBuilder($"[Architecte] Vanilla growable '{best.name}' mesh '{render.name}' surfaces={render.materialCount} meshCount={render.meshCount} idx={render.indexCount} verts={render.vertexCount} bounds={render.bounds.min}..{render.bounds.max}");
                    SurfaceAsset main = null;
                    for (var i = 0; i < render.materialCount; i++)
                    {
                        var s = render.GetSurfaceAsset(i);
                        if (s == null) { sb.Append($"\n    surface[{i}] = null"); continue; }
                        var info = SurfaceTemplate.FromVanilla(s, $"{best.name}[{i}]");
                        var vt = s.isVTMaterial;
                        sb.Append($"\n    surface[{i}] '{s.name}' vt={vt} {info}");
                        sb.Append($"\n        floats: {string.Join(", ", info.Floats.Select(kv => kv.Key + "=" + kv.Value))}");
                        sb.Append($"\n        vectors: {string.Join(", ", info.Vectors.Select(kv => kv.Key + "=" + kv.Value))}");
                        sb.Append($"\n        colors: {string.Join(", ", info.Colors.Select(kv => kv.Key + "=" + kv.Value))}");
                        if (main == null && vt) main = s;
                    }
                    Mod.Log.Info(sb.ToString());
                    if (main == null) main = render.GetSurfaceAsset(0);
                    if (main != null)
                    {
                        var t = SurfaceTemplate.FromVanilla(main, best.name);
                        LogTemplateMaterial(t.Hash);
                        return t;
                    }
                }
                catch (Exception e)
                {
                    Mod.Log.Warn(e, "[Architecte] Reading the vanilla surface failed; falling back to the 'Default' template");
                }
            }
            else Mod.Log.Warn("[Architecte] No vanilla residential growable found for the surface template");

            var fallback = SurfaceTemplate.FromLibrary("Default");
            LogTemplateMaterial(fallback.Hash);
            return fallback;
        }

        private static void LogMaterialLibrary()
        {
            try
            {
                var lib = AssetDatabase.global.resources.materialLibrary;
                var sb = new StringBuilder($"[Architecte] Material library ({lib.m_Materials?.Count ?? 0} templates):");
                if (lib.m_Materials != null)
                    foreach (var m in lib.m_Materials)
                        sb.Append($"\n    hash={m.m_Hash} name='{(m.m_Material != null ? m.m_Material.name : "null")}' shader='{(m.m_Material != null && m.m_Material.shader != null ? m.m_Material.shader.name : "null")}' supportsVT={m.m_SupportsVT} stacks={(m.m_Stacks == null ? "null" : m.m_Stacks.Length.ToString())}");
                sb.Append($"\n    GetMaterialHash(\"Default\")={lib.GetMaterialHash("Default")} GetMaterialHash(\"Windows\")={lib.GetMaterialHash("Windows")}");
                Mod.Log.Info(sb.ToString());
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Could not log the material library"); }
        }

        private static void LogTemplateMaterial(int hash)
        {
            try
            {
                var mat = AssetDatabase.global.resources.materialLibrary.GetMaterial(hash);
                if (mat == null) { Mod.Log.Warn($"[Architecte] Template {hash}: no material"); return; }
                var sb = new StringBuilder($"[Architecte] Template {hash} '{mat.name}' shader='{mat.shader?.name}' keywords=[{string.Join(",", mat.shaderKeywords)}]");
                sb.Append($"\n    texture properties: [{string.Join(", ", mat.GetTexturePropertyNames())}]");
                var shader = mat.shader;
                if (shader != null)
                {
                    var props = new List<string>();
                    for (var i = 0; i < shader.GetPropertyCount(); i++) props.Add($"{shader.GetPropertyName(i)}:{shader.GetPropertyType(i)}");
                    sb.Append($"\n    shader properties ({props.Count}): {string.Join(", ", props)}");
                }
                Mod.Log.Info(sb.ToString());
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Could not log template {hash}"); }
        }
    }
}
