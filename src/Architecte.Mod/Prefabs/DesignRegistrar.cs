using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Massing;
using Architecte.Core.Placement;
using Architecte.Core.Stats;
using Architecte.Mod.Assets;
using Colossal.IO.AssetDatabase;
using Game.Prefabs;
using Unity.Mathematics;
using MeshData = Architecte.Core.Geometry.MeshData;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Typical company MaxWorkersPerCell per zone kind, averaged from the game's company prefabs at
    /// registration (logged). Defaults are the core's provisional value.</summary>
    public static class CompanyWorkers
    {
        public static float Commercial = 4f;
        public static float Industrial = 4f;
        public static float Office = 4f;

        public static float For(ZoneKind kind)
        {
            switch (kind)
            {
                case ZoneKind.Commercial: case ZoneKind.MixedUse: return Commercial;
                case ZoneKind.Office: return Office;
                case ZoneKind.Industrial: return Industrial;
                default: return Commercial;
            }
        }
    }

    /// <summary>BuildingConfig -> core BuildingGenerator -> shared theme surface + per-geometry-level RenderPrefabs
    /// (with LODs) -> per zone variant five BuildingPrefabs "{Id}_{zoneSlug}_L{n}" with BuildingProperties from
    /// core FloorAreaStats (computed with that zone's real ZoneParams). Which zones get a variant: Core VariantPlan
    /// (<see cref="SelectVariants"/>): one base-game zone per city theme for place-only designs, every base-game zone of
    /// the type for grow-naturally ones, plus the variants placed buildings use (<see cref="VariantStore"/>). Main thread only.
    ///
    /// Re-registering an existing design (library Save): new RenderPrefabs under a new revision folder (files in
    /// use are never overwritten), existing BuildingPrefabs get the new meshes/properties and are returned so the
    /// caller can PrefabSystem.UpdatePrefab them on a LATER frame. A lot-size change can't be applied to existing
    /// prefabs safely: those are left as they are until the next restart (logged).</summary>
    public static class DesignRegistrar
    {
        public static readonly BuildingGenerator Generator = new BuildingGenerator();
        private static readonly Dictionary<string, int> s_Revisions = new Dictionary<string, int>(StringComparer.Ordinal);

        public sealed class Result
        {
            public int Created, Updated, Zones;
            /// <summary>Variants registered only because placed buildings use them (variant index).</summary>
            public int KeptForSaves;
            public bool RestartRequired;
            public string Skipped; // reason, when nothing was registered
            /// <summary>Zone variants this save retired (the design now matches other zones): their placed copies
            /// must be rebuilt (Systems.DesignMigrationSystem).</summary>
            public readonly List<string> Retired = new List<string>();
            public readonly List<BuildingPrefab> ToUpdate = new List<BuildingPrefab>();
            public long GenerateMs, AssetsMs, PrefabsMs;
        }

        public static GenerationOptions Options(BuildingConfig cfg, ZoneInfo zone, bool meshes, bool lods) => new GenerationOptions
        {
            AtlasTileSize = ThemeAssets.TileSize,
            IncludeMeshes = meshes,
            IncludeLods = lods,
            ZoneParams = zone?.Params,
            TypicalMaxWorkersPerCell = CompanyWorkers.For(cfg.Zone),
            Tuning = TuningFor(cfg, zone),
        };

        /// <summary>Clamp references from the zone's REAL values, so a design never exceeds ~1.5x what a vanilla
        /// building of the same zone, lot and level would house/employ (the core's built-in references are placeholders).</summary>
        public static StatsTuning TuningFor(BuildingConfig cfg, ZoneInfo zone)
        {
            var t = new StatsTuning();
            if (zone == null || !zone.HasProps) return t;
            if (zone.Props.m_ResidentialProperties > 0)
                t.ReferenceHighDensityResidentialProperties = Math.Max(1, (int)Math.Ceiling(zone.Props.m_ResidentialProperties));
            var wpc = CompanyWorkers.For(cfg.Zone) * Math.Max(0.01f, zone.Props.m_SpaceMultiplier);
            if (wpc > 0) t.ReferenceHighDensityWorkersPerCell = wpc;
            return t;
        }

        public static Result Register(BuildingConfig cfg, PrefabSystem prefabSystem, List<ZoneInfo> allZones)
        {
            var r = new Result();
            var service = BuildingProfile.ServiceTypeOf(cfg);
            ServiceTemplate template = null;
            if (service != null)
            {
                template = ServicePrefabBuilder.TemplateFor(cfg);
                if (template == null)
                {
                    r.Skipped = $"service template '{BuildingProfile.TemplateName(cfg)}' not found in this game";
                    Mod.Log.Warn($"[Architecte] Design '{cfg.Id}' ({cfg.Name}): {r.Skipped}; not registered");
                    return r;
                }
            }
            var zones = service != null ? ZoneCatalog.For(allZones, service.AppearanceZone, service.AppearanceDensity) : ZoneCatalog.For(allZones, cfg.Zone, cfg.Density);
            if (zones.Count == 0 && service == null)
            {
                r.Skipped = $"no zone matches {cfg.Zone}/{cfg.Density}";
                Mod.Log.Warn($"[Architecte] Design '{cfg.Id}' ({cfg.Name}): {r.Skipped}; not registered");
                return r;
            }
            if (service == null) zones = SelectVariants(cfg, zones, r);
            else zones = zones.OrderBy(z => VariantPlan.Rank(z.Name)).ToList(); // appearance zone: base zones first
            r.Zones = zones.Count;

            var sw = Stopwatch.StartNew();
            var gen = Generator.Generate(cfg, Options(cfg, zones.FirstOrDefault(), meshes: true, lods: true));
            r.GenerateMs = sw.ElapsedMilliseconds;
            DesignThumbnails.Write(cfg, gen);

            sw.Restart();
            var materialVariant = cfg.StyleOptions != null && cfg.StyleOptions.TryGetValue(ThemeAssets.VariantOption, out var mv) ? mv : "";
            var surface = ThemeAssets.GetSurface(gen.TextureThemeId, materialVariant);
            // Colour variation: the design's colour sets on every mesh (Assets/ColorMasks); null = painted albedo as in 1.1.0.
            var themeTints = ThemeAssets.UsesColorMask(materialVariant) ? ThemeAssets.DefaultTints(gen.TextureThemeId, materialVariant) : null;
            s_Revisions.TryGetValue(cfg.Id, out var rev);
            var isUpdate = PrefabRegistry.ForConfigAll(cfg.Id).Count > 0;
            if (isUpdate) rev++;
            s_Revisions[cfg.Id] = rev;
            var folder = $"Designs/{cfg.Id}/r{rev}";
            var suffix = rev > 0 ? $"_r{rev}" : "";
            var space = new BuildingSpace(cfg.Width, cfg.Depth);
            var renders = new Dictionary<int, RenderPrefab>();
            foreach (var kv in gen.Geometries)
            {
                var g = kv.Value;
                if (g.Lod0 == null || g.Lod0.TriangleCount == 0) throw new InvalidOperationException($"geometry level {kv.Key} has an empty mesh");
                var windows = WindowSurfaceFor(cfg);
                var render = RuntimeAssetFactory.CreateRenderPrefab(folder, $"{cfg.Id}_G{kv.Key}{suffix}", g.Lod0, space,
                    Surfaces(surface, windows, g.Lod0), g.Lods, null, interiorWindows: windows != null);
                if (themeTints != null) ColorMasks.Apply(render, cfg, gen.TextureThemeId, themeTints);
                if (render.TryGet<LodProperties>(out var lp) && lp.m_LodMeshes != null)
                    foreach (var lod in lp.m_LodMeshes)
                        if (!prefabSystem.AddPrefab(lod)) throw new InvalidOperationException($"AddPrefab rejected {lod.name}");
                if (!prefabSystem.AddPrefab(render)) throw new InvalidOperationException($"AddPrefab rejected {render.name}");
                renders[kv.Key] = render;
            }
            r.AssetsMs = sw.ElapsedMilliseconds;

            sw.Restart();
            var massingByLevel = new BuildingMassing[5];
            for (var i = 0; i < 5; i++) massingByLevel[i] = gen.ForLevel(i + 1).Massing;

            var siteLanes = SiteLaneBuilder.Build(gen.Site, space, out var siteSummary);
            if (siteSummary != null) Mod.LogVerbose($"[Architecte] Design '{cfg.Id}': {siteSummary}");
            else if (gen.Site.HasLanes) Mod.LogVerbose($"[Architecte] Design '{cfg.Id}': {gen.ParkingSpots} parking spots planned; in-game lanes off (setting 'Experimental: lanes for road and parking cells')");
            var propPlan = PropAttacher.Plan(gen); // vanilla props as sub-objects (Prefabs/PropAttacher)
            if (service != null)
            {
                RegisterService(cfg, gen, template, renders[gen.Envelopes[0].GeometryLevel], siteLanes, propPlan, space, zones.FirstOrDefault(), prefabSystem, r, rev);
                r.PrefabsMs = sw.ElapsedMilliseconds;
                return r;
            }

            var live = new HashSet<string>(StringComparer.Ordinal);
            // Asset titles (menus, Find It): the zone only where it tells variants apart (grow-naturally designs, or a
            // place-only design that also has variants for another theme / for saves).
            var withZone = GrowthPolicy.IsNatural(cfg) || zones.Count > 1;
            foreach (var zone in zones)
            {
                var stats = zone == zones[0] ? gen.Stats
                    : FloorAreaStats.ComputeLevels(massingByLevel, cfg.Width, cfg.Depth, cfg.Zone, cfg.Density, zone.Params, CompanyWorkers.For(cfg.Zone), TuningFor(cfg, zone));
                var variantId = $"{cfg.Id}_{zone.Slug}";
                PrefabRegistry.TryGet(variantId, out var design);
                if (design != null && design.Retired)
                {
                    design.Retired = false; // saved back to a zone it had before: the old variant is live again
                    Mod.Log.Info($"[Architecte] Design '{cfg.Id}': zone variant '{variantId}' is live again");
                }
                var lotChanged = design != null && (design.LotWidth != cfg.Width || design.LotDepth != cfg.Depth);
                if (lotChanged)
                {
                    live.Add(variantId);
                    r.RestartRequired = true;
                    Mod.Log.Warn($"[Architecte] Design '{cfg.Id}': lot size changed {design.LotWidth}x{design.LotDepth} -> {cfg.Width}x{cfg.Depth}; zone '{zone.Name}' keeps the old prefabs until the game is restarted");
                    continue;
                }
                var isNew = design == null;
                var basement = BasementParkingBuilder.Plan(gen, stats, zone, siteLanes != null); // markers per level (Prefabs/BasementParkingBuilder)
                if (isNew) design = new RegisteredDesign { DesignId = variantId, ConfigId = cfg.Id, ZoneName = zone.Name, LotWidth = cfg.Width, LotDepth = cfg.Depth };

                var levelLog = new List<string>();
                for (var level = 1; level <= 5; level++)
                {
                    var geo = gen.ForLevel(level);
                    var render = renders[gen.Envelopes[level - 1].GeometryLevel];
                    var st = stats[level - 1];
                    var prefab = design.Levels[level - 1];
                    if (prefab == null)
                    {
                        prefab = Systems.ArchitectePrefabSystem.CreateBuildingPrefab(RegisteredDesign.PrefabName(variantId, level), zone.Prefab, (byte)level, cfg.Width, cfg.Depth, render);
                        SetIcon(prefab, cfg.Id);
                        ApplyProperties(prefab, zone, st);
                        SiteLaneBuilder.Apply(prefab, siteLanes);
                        PropAttacher.Apply(prefab, propPlan, level, space, zone, cfg.Zone);
                        BasementParkingBuilder.Apply(prefab, basement?[level - 1], space); // AFTER PropAttacher: appends to ObjectSubObjects
                        if (!prefabSystem.AddPrefab(prefab)) throw new InvalidOperationException($"AddPrefab rejected {prefab.name}");
                        design.Levels[level - 1] = prefab;
                        r.Created++;
                    }
                    else
                    {
                        prefab.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = render, m_Position = float3.zero, m_Rotation = quaternion.identity } };
                        SetIcon(prefab, cfg.Id);
                        ApplyProperties(prefab, zone, st);
                        SiteLaneBuilder.Apply(prefab, siteLanes);
                        PropAttacher.Apply(prefab, propPlan, level, space, zone, cfg.Zone);
                        BasementParkingBuilder.Apply(prefab, basement?[level - 1], space); // AFTER PropAttacher: appends to ObjectSubObjects
                        r.ToUpdate.Add(prefab);
                        r.Updated++;
                    }
                    PrefabLocale.SetZonedDesign(prefab.name, DisplayName(cfg.Name, zone, level, withZone));
                    levelLog.Add($"L{level}:{geo.Floors}fl/{geo.HeightMeters:0.#}m hh={st.Households} jobs={st.Jobs} sm={st.SpaceMultiplier:0.##}" +
                                 (basement != null ? $" parking={gen.ParkingSpots}+{basement[level - 1].Capacity}b" : ""));
                    if (zone.HasZoneData && zone.Data.m_MaxHeight > 0 && geo.HeightMeters > zone.Data.m_MaxHeight)
                        Mod.Log.Warn($"[Architecte] {prefab.name}: height {geo.HeightMeters:0.#} m exceeds zone max height {zone.Data.m_MaxHeight}; it won't spawn/level up where the limit applies");
                }
                if (isNew) PrefabRegistry.Add(design);
                live.Add(variantId);
                Mod.LogVerbose($"[Architecte]   {variantId} zone='{zone.Name}' theme='{zone.Theme}' zoneParams=(rp {zone.Params.ResidentialProperties}, sm {zone.Params.SpaceMultiplier}, scale {zone.Params.ScaleResidentials}) {string.Join(" | ", levelLog)}");
            }
            RetireOthers(cfg.Id, live, r);
            PrefabRegistry.InvalidateEntityMap();
            r.PrefabsMs = sw.ElapsedMilliseconds;
            Mod.Log.Info($"[Architecte] Design '{cfg.Id}' ('{cfg.Name}', {cfg.StyleId}, {cfg.Zone}/{cfg.Density} {cfg.Width}x{cfg.Depth}, rev {rev}): {r.Zones} zone(s), {r.Created} created, {r.Updated} updated" +
                (r.KeptForSaves > 0 ? $", {r.KeptForSaves} kept for saves" : "") +
                (r.Retired.Count > 0 ? $", {r.Retired.Count} old zone variant(s) retired (placed copies get rebuilt)" : "") + $"; generate {r.GenerateMs} ms, assets {r.AssetsMs} ms, prefabs {r.PrefabsMs} ms" +
                (gen.LayoutIssues.Count > 0 ? $"; layout issues: {string.Join("; ", gen.LayoutIssues.Select(i => i.Message))}" : ""));
            return r;
        }

        /// <summary>The zones a growable design registers (Core <see cref="VariantPlan.Select"/>) among the zones that
        /// match its kind and density: one base-game variant per city theme for place-only designs, every base-game zone
        /// for grow-naturally ones, plus the variants placed buildings use (variant index) and whatever this session already registered live (a variant never disappears mid-session).</summary>
        private static List<ZoneInfo> SelectVariants(BuildingConfig cfg, List<ZoneInfo> matching, Result r)
        {
            var index = VariantStore.Index;
            var natural = GrowthPolicy.IsNatural(cfg);
            var used = new List<string>();
            foreach (var slug in index.UsedZoneSlugs(cfg.Id))
            {
                var z = matching.Find(x => x.Slug == slug);
                if (z != null) used.Add(z.Name);
            }
            foreach (var d in PrefabRegistry.ForConfig(cfg.Id))
                if (!d.IsService && matching.Exists(x => x.Name == d.ZoneName)) used.Add(d.ZoneName);
            var names = VariantPlan.Select(ZoneCatalog.Candidates(matching), natural, index.Themes, used);
            var plain = VariantPlan.Select(ZoneCatalog.Candidates(matching), natural, index.Themes);
            r.KeptForSaves = names.Count(n => !plain.Contains(n));
            var selected = new List<ZoneInfo>();
            foreach (var n in names) { var z = matching.Find(x => x.Name == n); if (z != null) selected.Add(z); }
            Mod.LogVerbose($"[Architecte] Design '{cfg.Id}': {(natural ? "grow-naturally" : "place-only")}; zones [{string.Join(", ", selected.Select(z => z.Name))}] of {matching.Count} matching; {r.KeptForSaves} kept for saves");
            return selected;
        }

        /// <summary>Asset title of a level prefab: "Building 18", "Building 18 (L3)", "Building 18 (EU Commercial Low)",
        /// "Building 18 (EU Commercial Low, L3)".</summary>
        public static string DisplayName(string designName, ZoneInfo zone, int level, bool withZone)
        {
            var name = string.IsNullOrWhiteSpace(designName) ? "Architecte building" : designName.Trim();
            var parts = new List<string>();
            if (withZone && zone != null) parts.Add(PrefabLocale.Localized(PrefabLocale.NameKey(zone.Name), zone.Name));
            if (level > 1) parts.Add($"L{level}");
            return parts.Count == 0 ? name : $"{name} ({string.Join(", ", parts)})";
        }

        /// <summary>Marks the config's growable variants that this registration didn't produce as retired (the design
        /// now matches other zones). Their prefabs stay registered for the rest of the session.</summary>
        private static void RetireOthers(string configId, HashSet<string> live, Result r)
        {
            foreach (var d in PrefabRegistry.ForConfigAll(configId))
            {
                if (d.IsService || d.Retired || live.Contains(d.DesignId)) continue;
                d.Retired = true;
                r.Retired.Add(d.DesignId);
            }
            if (r.Retired.Count > 0)
            {
                Mod.Log.Info($"[Architecte] Design '{configId}': retired {r.Retired.Count} zone variant(s) it no longer matches: [{string.Join(", ", r.Retired)}]");
                Systems.Placement.ArchitecteSpawnGateSystem.MarkDirty();
            }
        }

        /// <summary>Service design: one BuildingPrefab "{Id}_Service" (Prefabs/ServicePrefabBuilder), registered as a
        /// single-level <see cref="RegisteredDesign"/> with IsService (inspector section, save embedding and site nets
        /// find it like any design; growable-only code iterates <see cref="PrefabRegistry.Growables"/>).</summary>
        private static void RegisterService(BuildingConfig cfg, GeneratedBuilding gen, ServiceTemplate template, RenderPrefab render, SiteNetPlan siteLanes,
            Architecte.Core.Props.PropPlan propPlan, BuildingSpace space, ZoneInfo zone, PrefabSystem prefabSystem, Result r, int rev)
        {
            r.Zones = 1;
            var design = PrefabRegistry.ServiceFor(cfg.Id);
            if (design != null && (design.LotWidth != cfg.Width || design.LotDepth != cfg.Depth))
            {
                r.RestartRequired = true;
                Mod.Log.Warn($"[Architecte] Service design '{cfg.Id}': lot size changed {design.LotWidth}x{design.LotDepth} -> {cfg.Width}x{cfg.Depth}; the old prefab stays until the game is restarted");
                return;
            }
            var figures = ServicePrefabBuilder.Figures(cfg, gen, template);
            if (gen.Service.SolarField) // panel rows stand on the Garden cells: no trees there
                propPlan = propPlan.Without(p => p.Anchor == Architecte.Core.Props.PropAnchor.Ground && InGarden(gen.Layout, p.Position));
            var markers = ServicePrefabBuilder.ElectricityMarkers(template, cfg.Width, cfg.Depth, ServicePrefabBuilder.NextNodeIndex(siteLanes), out var markerLog);
            var isNew = design == null;
            if (isNew) design = new RegisteredDesign { DesignId = cfg.Id + "_svc", ConfigId = cfg.Id, ZoneName = "", LotWidth = cfg.Width, LotDepth = cfg.Depth, IsService = true };
            design.ServiceTypeId = gen.Service.Id;
            design.Figures = figures;
            var prefab = design.Levels[0];
            if (prefab == null) prefab = ServicePrefabBuilder.Create(RegisteredDesign.ServicePrefabName(cfg.Id), cfg.Width, cfg.Depth, render);
            else ServicePrefabBuilder.SetMesh(prefab, render);
            var copyLog = ServicePrefabBuilder.ApplyComponents(prefab, template, figures.Ratio, figures);
            ServicePrefabBuilder.ApplyToolbar(prefab, template, cfg.Id);
            ServicePrefabBuilder.ApplySubNets(prefab, siteLanes, markers);
            // Bay lanes after the site parking lanes, before PropAttacher's boundary lanes; only with site nets (the
            // drive pathway they hook onto).
            var bayLanes = siteLanes != null ? ServiceVehicleCatalog.Apply(prefab, figures.Bays, figures.BayLane, space) : 0;
            var bayLog = !figures.Bays.HasBays ? "" : $"; service bays: {figures.Bays.BayCells} cells, {figures.Bays.Count} slots {figures.Bays.Footprint} ({figures.Bays.UnusedCells} cells unused), " +
                         $"{bayLanes} lanes '{figures.BayLane?.name ?? "-"}'{(siteLanes == null ? " (no site nets: bays not built)" : "")}";
            PropAttacher.Apply(prefab, propPlan, 1, space, zone, gen.Service.AppearanceZone);
            PrefabLocale.SetDesign(prefab.name, cfg.Name, gen.Service, template.Name);
            RetireOthers(cfg.Id, new HashSet<string>(StringComparer.Ordinal) { design.DesignId }, r);
            if (isNew)
            {
                if (!prefabSystem.AddPrefab(prefab)) throw new InvalidOperationException($"AddPrefab rejected {prefab.name}");
                design.Levels[0] = prefab;
                PrefabRegistry.Add(design);
                r.Created++;
            }
            else
            {
                r.ToUpdate.Add(prefab);
                r.Updated++;
            }
            PrefabRegistry.InvalidateEntityMap();
            var g = gen.ForLevel(1);
            Mod.Log.Info($"[Architecte] Service design '{cfg.Id}' ('{cfg.Name}', {gen.Service.Id}, {cfg.StyleId}, {cfg.Width}x{cfg.Depth}, rev {rev}): prefab '{prefab.name}' {(isNew ? "created" : "updated")}; " +
                         $"{g.Floors}fl/{g.HeightMeters:0.#}m floorArea={gen.FloorArea:0} m²{(gen.SolarRows > 0 ? $" solarRows={gen.SolarRows}" : "")}; {figures.Describe()}; {copyLog}; " +
                         $"toolbar group '{(template.Group != null ? template.Group.name : "-")}' prio {template.Priority + 1}; electricity markers: {markerLog}{bayLog}" +
                         (gen.LayoutIssues.Count > 0 ? $"; layout issues: {string.Join("; ", gen.LayoutIssues.Select(i => i.Message))}" : ""));
        }

        private static bool InGarden(Architecte.Core.Layout.LotLayout layout, Architecte.Core.Math.Vec3 p)
        {
            var x = (int)Math.Floor(p.X / Architecte.Core.Layout.LotLayout.CellSize);
            var z = (int)Math.Floor(p.Z / Architecte.Core.Layout.LotLayout.CellSize);
            return layout.InBounds(x, z) && layout[x, z] == Architecte.Core.Layout.CellFunction.Garden;
        }

        /// <summary>One surface per material slot: the theme surface, and for the glass submesh (if it has triangles)
        /// the shared interior-mapped window surface, or the theme surface again when that is unavailable.</summary>
        private static IReadOnlyList<SurfaceAsset> Surfaces(SurfaceAsset s, SurfaceAsset windows, MeshData m)
        {
            var w = MeshData.WindowSubMesh;
            var hasGlass = m.SubMeshes.Count > w && m.SubMeshes[w].Count > 0;
            var n = hasGlass ? m.SubMeshes.Count : Math.Max(1, Math.Min(m.SubMeshes.Count, w));
            var arr = new SurfaceAsset[n];
            for (var i = 0; i < n; i++) arr[i] = i == w && windows != null ? windows : s;
            return arr;
        }

        /// <summary>The interior-mapped window surface, unless the design opts out (StyleOptions "dev.windows" = "off").</summary>
        private static SurfaceAsset WindowSurfaceFor(BuildingConfig cfg)
            => cfg.StyleOptions != null && cfg.StyleOptions.TryGetValue(WindowAssets.Option, out var v) && v == "off" ? null : WindowAssets.GetSurface();

        /// <summary>BuildingProperties is all-or-nothing (it replaces the zone's data): copy the zone's resource
        /// lists so level-up's "identical resources" check still matches vanilla, and set the counts from core
        /// stats. NOTE: the game uses BuildingProperties.m_ResidentialProperties VERBATIM (no level/lot scale),
        /// so it gets the final household count (BuildingStats.Households), not BuildingStats.ResidentialProperties.</summary>
        /// <summary>Prefab icon = the design's thumbnail (shown by the info panel and any asset menu).</summary>
        private static void SetIcon(BuildingPrefab prefab, string id)
        {
            if (!prefab.TryGet<UIObject>(out var ui)) ui = prefab.AddComponent<UIObject>();
            ui.m_Icon = DesignThumbnails.IconUrl(id);
        }

        private static void ApplyProperties(BuildingPrefab prefab, ZoneInfo zone, BuildingStats st)
        {
            if (!zone.Prefab.TryGet<ZoneProperties>(out var zp)) return; // keep zone-derived data
            if (!prefab.TryGet<BuildingProperties>(out var bp)) bp = prefab.AddComponent<BuildingProperties>();
            bp.m_ResidentialProperties = st.Households;
            bp.m_SpaceMultiplier = st.SpaceMultiplier > 0 ? st.SpaceMultiplier : zp.m_SpaceMultiplier;
            bp.m_AllowedSold = zp.m_AllowedSold;
            bp.m_AllowedInput = zp.m_AllowedInput;
            bp.m_AllowedManufactured = zp.m_AllowedManufactured;
            bp.m_AllowedStored = zp.m_AllowedStored;
        }
    }
}
