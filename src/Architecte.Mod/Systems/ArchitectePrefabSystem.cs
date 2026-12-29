using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Math;
using Architecte.Mod.Assets;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Spike;
using Colossal.IO.AssetDatabase;
using Game;
using Game.Companies;
using Game.Economy;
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
        private EntityQuery m_ServiceCompanyQuery;
        private EntityQuery m_ProcessQuery;
        private int m_WaitFrames;
        private List<ZoneInfo> m_Zones = new List<ZoneInfo>();

        // Library saves waiting for registration, and prefabs waiting for UpdatePrefab (never in the frame
        // their new RenderPrefabs were added: same-frame use crashes, research §9.3).
        private static readonly List<BuildingConfig> s_Queue = new List<BuildingConfig>();
        private readonly List<(BuildingPrefab prefab, int frames)> m_PendingUpdates = new List<(BuildingPrefab, int)>();

        public static SurfaceTemplate MainTemplate { get; private set; }
        public static bool Done { get; private set; }

        /// <summary>Main thread. Before boot registration the config is simply registered with the library at boot.</summary>
        public static void EnqueueRegistration(BuildingConfig cfg)
        {
            if (!Done) return; // boot registration reads the whole library
            s_Queue.RemoveAll(c => c.Id == cfg.Id);
            s_Queue.Add(cfg);
            s_Outcome.Remove(cfg.Id);
        }

        // Outcome of the last runtime registration per config id: null = ok, else the reason it isn't usable
        // (the build-in-city flow waits on this before spawning).
        private static readonly Dictionary<string, string> s_Outcome = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>True while a runtime registration of this config is queued.</summary>
        public static bool IsQueued(string configId) => s_Queue.Exists(c => c.Id == configId);

        /// <summary>After a runtime registration: true + null when it registered, true + reason when it was skipped,
        /// needs a restart or failed. False when this session hasn't registered it at runtime.</summary>
        public static bool TryGetOutcome(string configId, out string problem) => s_Outcome.TryGetValue(configId ?? "", out problem);

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_ZoneQuery = GetEntityQuery(ComponentType.ReadOnly<ZoneData>(), ComponentType.ReadOnly<PrefabData>());
            m_GrowableQuery = GetEntityQuery(ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>());
            m_ServiceCompanyQuery = GetEntityQuery(ComponentType.ReadOnly<ServiceCompanyData>(), ComponentType.ReadOnly<PrefabData>());
            m_ProcessQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<IndustrialProcessData>(), ComponentType.ReadOnly<PrefabData>() },
                None = new[] { ComponentType.ReadOnly<ServiceCompanyData>() },
            });
            SiteLaneBuilder.ReadAutoTestFlagEarly(); // before AutoTestSystem arms and renames autotest.json (runOnce)
            Mod.Log.Info("[Architecte] PrefabSystem created (waiting for onWorldReady)");
        }

        protected override void OnUpdate()
        {
            if (Done) { ProcessQueues(); return; }
            // onWorldReady fires 4 frames after the state becomes WorldReady; either means vanilla prefabs are in.
            if (!Mod.WorldReady && Game.SceneFlow.GameManager.instance?.state != Game.SceneFlow.GameManager.State.WorldReady) return;
            if (m_ZoneQuery.IsEmptyIgnoreFilter)
            {
                if (++m_WaitFrames % 300 == 1) Mod.Log.Info("[Architecte] World ready but no zone prefabs yet; waiting");
                return;
            }

            Done = true;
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
            Library.DesignLibrary.Instance?.RaiseChanged();
        }

        private void ProcessQueues()
        {
            PlotPrefabFactory.ProcessRequests(m_PrefabSystem); // plot sizes requested at runtime (Prefabs/PlotPrefabFactory)
            for (var i = m_PendingUpdates.Count - 1; i >= 0; i--)
            {
                var (prefab, frames) = m_PendingUpdates[i];
                if (frames > 0) { m_PendingUpdates[i] = (prefab, frames - 1); continue; }
                m_PendingUpdates.RemoveAt(i);
                try
                {
                    m_PrefabSystem.UpdatePrefab(prefab);
                    Mod.Log.Info($"[Architecte] UpdatePrefab {prefab.name}");
                }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] UpdatePrefab {prefab.name} failed"); }
            }
            if (s_Queue.Count == 0) return;
            var cfg = s_Queue[0]; // one design per frame keeps hitches short
            s_Queue.RemoveAt(0);
            try
            {
                var r = DesignRegistrar.Register(cfg, m_PrefabSystem, m_Zones);
                foreach (var p in r.ToUpdate) m_PendingUpdates.Add((p, 2));
                Mod.SetStatus(r.Skipped != null ? $"Design '{cfg.Name}' saved but not registered: {r.Skipped}."
                    : r.RestartRequired ? $"Design '{cfg.Name}' saved. Its lot size changed: restart the game to apply it."
                    : $"Design '{cfg.Name}' registered in {r.Zones} zone(s).");
                s_Outcome[cfg.Id] = r.Skipped ?? (r.RestartRequired ? "lot size changed; restart needed" : null);
                PrefabLocale.Refresh();
            }
            catch (Exception e)
            {
                s_Outcome[cfg.Id] = "registration failed: " + e.Message;
                Mod.SetStatus($"Design '{cfg.Name}' could not be registered: {e.Message}");
                Mod.Log.Error(e, $"[Architecte] Registering design '{cfg.Id}' failed");
            }
        }

        private void RegisterAll()
        {
            LogMaterialLibrary();
            var zones = ZoneCatalog.Read(EntityManager, m_PrefabSystem, m_ZoneQuery);
            m_Zones = zones;
            ZoneCatalog.Snapshot = zones;
            var sb = new StringBuilder($"[Architecte] Zone prefabs ({zones.Count}):");
            foreach (var z in zones) sb.Append("\n    ").Append(z.Describe());
            Mod.Log.Info(sb.ToString());
            LogZoneMapping(zones);
            ReadCompanyWorkers();
            SiteLaneBuilder.Enabled = (Mod.Settings != null && Mod.Settings.SiteLanes) || SiteLaneBuilder.AutoTestWanted || AutoTest.AutoTestOptions.WantsSiteLanes();
            Mod.Log.Info($"[Architecte] Site lanes (road/parking cells -> sub-nets + parking lanes): {(SiteLaneBuilder.Enabled ? "ON" : "off")} (setting={(Mod.Settings != null && Mod.Settings.SiteLanes)}, autotest={SiteLaneBuilder.AutoTestWanted})");
            try { LaneCatalog.Read(EntityManager, m_PrefabSystem, logDiagnostics: true); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Reading lane prefabs failed; site lanes disabled"); }
            try { ParkingMarkerCatalog.Read(EntityManager, m_PrefabSystem); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Reading parking marker prefabs failed; no basement parking"); }
            PropCatalog.Enabled = Mod.Settings == null || Mod.Settings.GenerateProps;
            // Read even with props off: it also registers the decorative prop copies (Architecte_Deco_*), which
            // saves made with props on reference from their buildings' sub-objects. Plan() still checks Enabled.
            try { PropCatalog.Read(EntityManager, m_PrefabSystem); if (!PropCatalog.Enabled) Mod.Log.Info("[Architecte] Props off in settings (catalog read only for the decorative prop prefabs)"); }
            catch (Exception e) { PropCatalog.Enabled = false; Mod.Log.Warn(e, "[Architecte] Reading prop prefabs failed; props disabled"); }
            try { if (PropCatalog.Enabled) BoundaryCatalog.Read(EntityManager, m_PrefabSystem); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Reading hedge/fence lane prefabs failed; no boundary lanes"); }

            try
            {
                if (!VanillaPrefabIndex.Built) VanillaPrefabIndex.Build(EntityManager, m_PrefabSystem);
                ServicePrefabBuilder.LogTemplates();
                ShortcutTiles.Register(m_PrefabSystem);
                PlotTiles.Register(m_PrefabSystem); // Zones menu → Architecte tab → plot size picker
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Service templates / shortcut tiles failed; service designs may be unavailable"); }

            MainTemplate = FindVanillaMainTemplate();
            Mod.Log.Info($"[Architecte] Main surface template: {MainTemplate}");
            try { PlotPrefabFactory.RegisterKnown(m_PrefabSystem); } // placed plots in saves need their prefab before load
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Plot prefabs failed; saved plots may load as placeholders"); }

            var parts = new List<string>();
            if (Mod.Settings != null && Mod.Settings.RegisterTestBuilding) RegisterTestDesign(zones);
            else Mod.Log.Info("[Architecte] Test building disabled in settings");

            var lib = Library.DesignLibrary.Instance;
            int ok = 0, skipped = 0, failed = 0;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (lib != null)
                foreach (var cfg in lib.StoredConfigs)
                {
                    try
                    {
                        var r = DesignRegistrar.Register(cfg, m_PrefabSystem, zones);
                        if (r.Skipped != null) skipped++; else ok++;
                    }
                    catch (Exception e)
                    {
                        failed++;
                        Mod.Log.Error(e, $"[Architecte] Registering design '{cfg.Id}' failed; skipped");
                    }
                }
            PrefabLocale.Refresh();
            Mod.Log.Info($"[Architecte] Library registration: {ok} registered, {skipped} skipped (no zone), {failed} failed in {sw.ElapsedMilliseconds} ms; {ThemeAssets.Count} theme(s)");
            parts.Add($"{ok} design(s) registered" + (skipped > 0 ? $", {skipped} without a matching zone" : "") + (failed > 0 ? $", {failed} FAILED (see log)" : ""));
            if (Mod.Settings != null && Mod.Settings.RegisterTestBuilding) parts.Add("test building on");
            parts.Add($"database {ArchitecteDatabase.DiskBytes() / 1024} KiB");
            Mod.SetStatus(string.Join("; ", parts) + ".");
        }

        private static void LogZoneMapping(List<ZoneInfo> zones)
        {
            var sb = new StringBuilder("[Architecte] Zone mapping (BuildingConfig zone/density -> zones):");
            foreach (ZoneKind kind in new[] { ZoneKind.Residential, ZoneKind.MixedUse, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial })
                foreach (Density d in new[] { Density.Low, Density.Medium, Density.High })
                    sb.Append($"\n    {kind}/{d}: [{string.Join(", ", ZoneCatalog.For(zones, kind, d).Select(z => z.Name))}]");
            Mod.Log.Info(sb.ToString());
        }

        private void ReadCompanyWorkers()
        {
            try
            {
                // The company prefabs' ECS data is still zero here (we run before PrefabInitializeSystem), so read
                // the managed ServiceCompany / ProcessingCompany components instead. Office companies are the
                // processing companies that produce immaterial goods.
                float com = 0, ind = 0, off = 0; int nc = 0, ni = 0, no = 0;
                using (var es = m_ServiceCompanyQuery.ToEntityArray(Allocator.Temp))
                    foreach (var e in es)
                        if (m_PrefabSystem.TryGetPrefab<PrefabBase>(e, out var p) && p.TryGet<Game.Prefabs.ServiceCompany>(out var sc) && sc.m_MaxWorkersPerCell > 0) { com += sc.m_MaxWorkersPerCell; nc++; }
                using (var es = m_ProcessQuery.ToEntityArray(Allocator.Temp))
                    foreach (var e in es)
                    {
                        if (!m_PrefabSystem.TryGetPrefab<PrefabBase>(e, out var p) || !p.TryGet<Game.Prefabs.ProcessingCompany>(out var pc) || pc.process.m_MaxWorkersPerCell <= 0) continue;
                        var r = pc.process.m_Output.m_Resource;
                        if (r == ResourceInEditor.Software || r == ResourceInEditor.Telecom || r == ResourceInEditor.Financial || r == ResourceInEditor.Media) { off += pc.process.m_MaxWorkersPerCell; no++; }
                        else { ind += pc.process.m_MaxWorkersPerCell; ni++; }
                    }
                if (nc > 0) CompanyWorkers.Commercial = com / nc;
                if (ni > 0) CompanyWorkers.Industrial = ind / ni;
                if (no > 0) CompanyWorkers.Office = off / no;
                Mod.Log.Info($"[Architecte] TypicalMaxWorkersPerCell: commercial={CompanyWorkers.Commercial:0.###} ({nc} service companies), industrial={CompanyWorkers.Industrial:0.###} ({ni} processing companies), office={CompanyWorkers.Office:0.###} ({no} office companies)");
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Could not read company workers per cell; using defaults"); }
        }

        // ------------------------------------------------------------------ spike test design

        private void RegisterTestDesign(List<ZoneInfo> zones)
        {
            var targets = ZoneCatalog.ResidentialMedium(zones);
            Mod.Log.Info($"[Architecte] Test design target zones: [{string.Join(", ", targets.Select(z => z.Name))}]");
            if (targets.Count == 0)
            {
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
                    PrefabLocale.SetZonedDesign(prefab.name, "Architecte test building");
                    design.Levels[level - 1] = prefab;
                    count++;
                }
                PrefabRegistry.Add(design);
            }
            PrefabRegistry.InvalidateEntityMap();

            Mod.Log.Info($"[Architecte] Test building registered: {count} building prefabs in {targets.Count} zone(s), {renders.Count} meshes");
        }

        /// <summary>Minimal growable: BuildingPrefab (lot, access, mesh) + SpawnableBuilding (zone, level) +
        /// <see cref="Prefabs.ArchitecteProtectedGrowable"/> (the plopped-growable tag, on every level). No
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
            b.AddComponent<Prefabs.ArchitecteProtectedGrowable>(); // protected design: never condemned/abandoned (docs/PLATTER_PLAN.md P0)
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
                        WindowAssets.Consider(s, best.name);
                    }
                    Mod.Log.Info(sb.ToString());
                    if (main == null) main = render.GetSurfaceAsset(0);
                    if (main != null)
                    {
                        var t = SurfaceTemplate.FromVanilla(main, best.name);
                        LogTemplateMaterial(t.Hash);
                        LogTemplateMaterial(WindowAssets.WindowsTemplateHash);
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
                // Template defaults of the material scalars (surfaces without floats use these).
                var defaults = new List<string>();
                foreach (var p in new[] { "_Smoothness", "_Metallic", "_CoatStrength", "_Porosity", "_Wetness" })
                    if (mat.HasProperty(p)) defaults.Add($"{p}={mat.GetFloat(p)}");
                sb.Append($"\n    float defaults: {string.Join(", ", defaults)}");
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
