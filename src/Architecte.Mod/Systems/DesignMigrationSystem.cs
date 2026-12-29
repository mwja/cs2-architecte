using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems
{
    /// <summary>Keeps placed copies of a design valid when the design's zone changes (core
    /// <see cref="DesignMigration"/>).
    ///
    /// Growable prefab names carry the zone ("{configId}_{zoneSlug}_L{n}"). Saving a design with another zone or
    /// density registers new prefabs and retires the old zone variants (<see cref="RegisteredDesign.Retired"/>); after
    /// a restart the old names don't exist at all, so a save referencing them loads those buildings as grey
    /// placeholders ("Unknown prefab ID"). Each such building gets core <see cref="DesignMigration.Fate"/>:
    /// - Rebuild ONLY when the variant's zone exists in this session and no longer accepts the design's kind/density
    ///   (retired variants right after such a library Save, or their placeholders after a restart): a construction
    ///   site of the design's current variant at the same spot (LotSpawnSystem rebuild order);
    /// - Register: the zone still accepts the design but the variant isn't registered (one variant per design, a pack
    ///   zone's variant): registered, recorded in variants.txt, and the player is asked to load the save again;
    /// - LeaveAlone: the zone doesn't exist in this session (pack, DLC or mod zone not loaded): recorded, not touched.
    /// A rebuilt copy's old building is deleted like a demolished growable: residents and companies move out, as
    /// when the game replaces a building after rezoning. Designs that are now city services are left alone; designs
    /// this session just added from the save register the variant their buildings use (they bind on the next load).</summary>
    public partial class DesignMigrationSystem : GameSystemBase
    {
        private static bool s_Requested;
        private static string s_Reason = "";
        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_Buildings;
        private int m_ScanInFrames = -1;
        private readonly HashSet<Entity> m_Pending = new HashSet<Entity>();
        private readonly HashSet<string> m_Warned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Total rebuild orders issued this session (AutoTest).</summary>
        public static int Issued { get; private set; }
        /// <summary>Rebuild orders that spawned their building / failed (AutoTest).</summary>
        public static int Spawned { get; private set; }
        public static int Failed { get; private set; }

        /// <summary>Main thread: scan the city for copies to rebuild on the next update (after a library Save that
        /// retired zone variants).</summary>
        public static void Request(string reason)
        {
            s_Requested = true;
            s_Reason = reason ?? "";
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Buildings = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
            });
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            m_Pending.Clear();
            m_ScanInFrames = -1;
            ReloadPrompt.Clear(); // a new load: whatever the previous city reported is moot
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            // A few frames later: the entity map is rebuilt lazily and the save's embedded designs are added first.
            m_ScanInFrames = mode == GameMode.Game ? 8 : -1;
        }

        protected override void OnUpdate()
        {
            if (!ArchitectePrefabSystem.Done || GameManager.instance == null || GameManager.instance.gameMode != GameMode.Game || GameManager.instance.isGameLoading) return;
            var scan = false;
            var reason = "";
            if (m_ScanInFrames >= 0 && m_ScanInFrames-- == 0) { scan = true; reason = "save loaded"; }
            if (s_Requested && !ArchitectePrefabSystem.AnyQueued) { s_Requested = false; scan = true; reason = s_Reason; }
            if (scan)
            {
                try { Scan(reason); }
                catch (Exception e) { Mod.Log.Error(e, "[Architecte] Design migration: scanning the city failed"); }
            }
            // After the post-load scan (it may add zone variants), once the registrations it waits for are done.
            if (m_ScanInFrames < 0) ReloadPrompt.TryShow();
        }

        private void Scan(string reason)
        {
            var lib = DesignLibrary.Instance;
            if (lib == null || PrefabRegistry.Count == 0) return;
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var ids = lib.StoredConfigs.Select(c => c.Id).ToList();
            var perDesign = new Dictionary<string, int>(StringComparer.Ordinal);
            int retiredCopies = 0, placeholders = 0;
            var used = new HashSet<string>(StringComparer.Ordinal);
            var missing = new HashSet<string>(StringComparer.Ordinal);
            var toRegister = new HashSet<string>(StringComparer.Ordinal);
            var newDesignVariants = new HashSet<string>(StringComparer.Ordinal);
            var absent = new HashSet<string>(StringComparer.Ordinal);
            using (var entities = m_Buildings.ToEntityArray(Allocator.Temp))
            using (var refs = m_Buildings.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                for (var i = 0; i < entities.Length; i++)
                {
                    var e = entities[i];
                    if (m_Pending.Contains(e)) continue;
                    var prefab = refs[i].m_Prefab;
                    string configId, oldName;
                    int oldDepth;
                    if (PrefabRegistry.TryGetByEntity(prefab, out var variant, out _))
                    {
                        if (!variant.IsService && variant.ConfigId != null) used.Add(variant.DesignId);
                        if (!variant.Retired || variant.IsService || variant.ConfigId == null || !lib.Contains(variant.ConfigId)) continue;
                        // Retired this session: rebuild only if its zone really no longer takes the design.
                        var fate = DesignMigration.Fate(true, true, ZoneMatches(lib.Get(variant.ConfigId), variant.ZoneName, byName: true), false);
                        if (fate != VariantFate.Rebuild) continue;
                        configId = variant.ConfigId;
                        oldName = variant.DesignId;
                        oldDepth = variant.LotDepth;
                        retiredCopies++;
                    }
                    else
                    {
                        if (!EntityManager.HasComponent<PrefabData>(prefab) || EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0) continue;
                        string name;
                        try { name = m_PrefabSystem.GetObsoleteID(prefab).GetName(); }
                        catch { continue; }
                        if (!DesignMigration.TryParseLevelPrefabName(name, ids, out configId, out var variantId, out _)) continue;
                        PrefabRegistry.TryGet(variantId, out var named);
                        var cfg = lib.Get(configId);
                        var slug = variantId.Substring(configId.Length + 1);
                        var fate = DesignMigration.Fate(named != null, named != null && named.Retired,
                            ZoneMatches(cfg, slug, byName: false), named == null && ReloadPrompt.IsNewDesign(configId));
                        if (fate == VariantFate.Keep) continue; // a live variant of that name: reloading binds it (the dialog covers it)
                        if (fate == VariantFate.LeaveAlone)
                        {
                            // Its zone (a region pack's, a DLC's or a mod's) isn't in this session: no way to tell whether
                            // the design still fits it, and rebuilding would cost the building its level and residents.
                            used.Add(variantId);
                            if (absent.Add(variantId)) Mod.Log.Info($"[Architecte] Design migration ({reason}): buildings on '{variantId}' are left as they are: zone '{slug}' isn't loaded in this session (pack, DLC or mod zone); they load again once it is");
                            continue;
                        }
                        if (fate == VariantFate.Register)
                        {
                            used.Add(variantId);
                            // A design added from this save (maybe not registered yet): make sure the registration includes
                            // the variant its buildings use; the dialog counts the design, not the variant.
                            if (named == null && ReloadPrompt.IsNewDesign(configId)) { if (newDesignVariants.Add(variantId)) toRegister.Add(configId); }
                            // A variant the design still matches but that isn't registered (one variant per design: this
                            // city uses another theme's / a pack zone's variant the index didn't know yet): register it and
                            // ask for a reload, which binds the building with its level and residents. No rebuild.
                            else if (missing.Add(variantId)) toRegister.Add(configId);
                            continue;
                        }
                        oldName = name;
                        oldDepth = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize.y : 0;
                        placeholders++;
                    }
                    if (TryOrder(e, configId, oldName, oldDepth, lib))
                        perDesign[configId] = perDesign.TryGetValue(configId, out var n) ? n + 1 : 1;
                }
            }
            RecordUsage(used, reason, missing, toRegister, lib);
            if (perDesign.Count == 0)
            {
                if (retiredCopies + placeholders > 0) Mod.Log.Info($"[Architecte] Design migration ({reason}): {retiredCopies} building(s) on retired zone variants, {placeholders} missing-prefab building(s) of library designs; none could be rebuilt (see above)");
                return;
            }
            var total = perDesign.Values.Sum();
            var names = string.Join(", ", perDesign.Select(kv => $"'{lib.Get(kv.Key)?.Name ?? kv.Key}' x{kv.Value}"));
            Mod.Log.Info($"[Architecte] Design migration ({reason}): rebuilding {total} placed copy(ies) on the designs' current zone: {names} ({retiredCopies} on retired zone variants, {placeholders} missing-prefab placeholders)");
            Mod.SetStatus($"Rebuilding {total} placed building(s) for their design's new zone: {names}. They restart as construction sites.");
        }

        /// <summary>Does the variant's zone (by zone slug, or by zone name for registered variants) accept the design's
        /// current kind and density? Null when no such zone exists in this session (a pack / DLC / mod zone that isn't
        /// loaded): core <see cref="DesignMigration.Fate"/> then leaves the building alone. Service designs: false.</summary>
        private static bool? ZoneMatches(Architecte.Core.Config.BuildingConfig cfg, string zoneKey, bool byName)
        {
            if (cfg == null || string.IsNullOrEmpty(zoneKey)) return null;
            var zone = ZoneCatalog.Snapshot.Find(z => byName ? z.Name == zoneKey : z.Slug == zoneKey);
            if (zone == null) return null;
            return !cfg.IsService && ZoneCatalog.Matches(zone, cfg.Zone, cfg.Density);
        }

        /// <summary>Variant index upkeep after a load / library save: the variants this city's buildings use and the
        /// city theme are recorded (they stay registered at the next boot); variants it needs that aren't registered are
        /// registered now and the player is asked to load the save again.</summary>
        private void RecordUsage(HashSet<string> used, string reason, HashSet<string> missing, HashSet<string> toRegister, DesignLibrary lib)
        {
            try
            {
                var theme = reason == "save loaded" ? LotAnalyzer.CityTheme(World, m_PrefabSystem) : null;
                var added = VariantStore.Record(used, theme);
                if (added > 0 || theme != null) Mod.Log.Info($"[Architecte] Variant index ({reason}): city uses {used.Count} variant(s), {added} new; city theme '{theme ?? "-"}'");
                if (missing.Count + toRegister.Count == 0) return;
                // Recorded above, so the registration below picks these variants (VariantPlan: used zones are kept) and
                // every later boot registers them before any save is read: this city asks only once.
                foreach (var id in toRegister) { var cfg = lib.Get(id); if (cfg != null) ArchitectePrefabSystem.EnqueueRegistration(cfg); }
                Mod.Log.Info($"[Architecte] Design migration ({reason}): {missing.Count} zone variant(s) of library designs used here weren't registered: [{string.Join(", ", missing)}]; registering them with {toRegister.Count} design(s) (no rebuild), the save must be loaded again");
                if (missing.Count > 0 && GameManager.instance?.gameMode == GameMode.Game) ReloadPrompt.AddVariants(missing.Count);
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Variant index update failed"); }
        }

        private bool TryOrder(Entity building, string configId, string oldName, int oldDepth, DesignLibrary lib)
        {
            var cfg = lib.Get(configId);
            if (cfg == null) return false;
            if (cfg.IsService)
            {
                if (m_Warned.Add(configId)) Mod.Log.Warn($"[Architecte] Design migration: '{cfg.Name}' ({configId}) is now a city service; its placed growable copies (e.g. on '{oldName}') are left as they are");
                return false;
            }
            var lots = PrefabRegistry.ForConfig(configId).Where(d => !d.IsService).Select(d => (d.LotWidth, d.LotDepth)).Distinct().ToList();
            var lot = DesignMigration.RebuildLot(cfg.Width, cfg.Depth, lots);
            if (lot == null)
            {
                if (m_Warned.Add(configId)) Mod.Log.Warn($"[Architecte] Design migration: '{cfg.Name}' ({configId}) has no registered zone variant ({cfg.Zone}/{cfg.Density}); its copies on '{oldName}' can't be rebuilt");
                return false;
            }
            m_Pending.Add(building);
            Issued++;
            LotSpawnSystem.Enqueue(new LotOrder
            {
                ConfigId = configId,
                Name = cfg.Name,
                Rebuild = building,
                RebuildOldDepth = oldDepth,
                Width = lot.Value.width,
                Depth = lot.Value.depth,
                ZoneLot = false,
                Construction = true,
                Seed = (int)(cfg.Seed & 0x7fffffff) ^ building.Index,
                Source = "rebuild",
                OnSpawned = o => { Spawned++; m_Pending.Remove(o.Rebuild); },
                OnFailed = (o, why) => { Failed++; m_Pending.Remove(o.Rebuild); },
            });
            Mod.Log.Info($"[Architecte] Design migration: building {building.Index}:{building.Version} on '{oldName}' -> rebuild as '{cfg.Name}' ({configId}, {cfg.Zone}/{cfg.Density} {lot.Value.width}x{lot.Value.depth})");
            return true;
        }
    }
}
