using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Colossal.Serialization.Entities;
using Game;
using Game.Buildings;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems
{
    /// <summary>One per design used in the city, written into the save (Road Builder's NetworkConfigComponent
    /// pattern: an entity carrying an ISerializable component whose Serialize writes the full config JSON).</summary>
    public struct ArchitecteDesignRecord : IComponentData, ISerializable
    {
        public const ushort kVersion = 1;
        public FixedString128Bytes DesignId;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            var id = DesignId.ToString();
            writer.Write(kVersion);
            writer.Write(id);
            writer.Write(ArchitecteSerializeSystem.JsonFor(id));
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out ushort version);
            reader.Read(out string id);
            reader.Read(out string json);
            DesignId = id ?? "";
            ArchitecteSerializeSystem.OnDeserialized(version, id, json);
        }
    }

    /// <summary>Before each save: replaces the record entities with one per Architecte design used by a building in
    /// the city (including buildings whose prefab is a placeholder). After a load: designs found in the save but
    /// missing from the local library are added to it (JSON + prefabs). Their buildings can only bind to the new
    /// prefabs on the next load, so the player is asked to reload once.</summary>
    public partial class ArchitecteSerializeSystem : GameSystemBase
    {
        private static readonly object s_Lock = new object();
        private static readonly List<(string id, string json)> s_Loaded = new List<(string, string)>();

        private PrefabSystem m_PrefabSystem;
        private EntityQuery m_RecordQuery;
        private EntityQuery m_BuildingQuery;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_RecordQuery = GetEntityQuery(ComponentType.ReadOnly<ArchitecteDesignRecord>());
            m_BuildingQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>() },
            });
        }

        /// <summary>The JSON of each embedded design, made on the main thread in <see cref="OnUpdate"/> right before
        /// the save. The serializer may call <see cref="ArchitecteDesignRecord.Serialize"/> on another thread, so it
        /// only reads this snapshot (never the library, never the disk) and can't block or race the main thread.</summary>
        private static volatile Dictionary<string, string> s_JsonForSave = new Dictionary<string, string>(StringComparer.Ordinal);

        internal static string JsonFor(string id)
        {
            var snapshot = s_JsonForSave;
            return id != null && snapshot.TryGetValue(id, out var json) ? json : "";
        }

        private static string ToJson(string id)
        {
            try
            {
                var cfg = DesignLibrary.Instance?.Get(id);
                return cfg == null ? "" : BuildingConfigSerializer.ToJson(cfg, pretty: false);
            }
            catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Save: could not serialize design '{id}'"); return ""; }
        }

        // May be called off the main thread by the deserializer: only queue.
        internal static void OnDeserialized(ushort version, string id, string json)
        {
            lock (s_Lock) s_Loaded.Add((id, json));
        }

        protected override void OnUpdate()
        {
            try
            {
                EntityManager.DestroyEntity(m_RecordQuery);
                var used = UsedDesignIds(out var variants);
                // The variants this save references stay registered at the next boot (one variant per design otherwise).
                try { var n = VariantStore.Record(variants); if (n > 0) Mod.Log.Info($"[Architecte] Save: {n} new zone variant(s) recorded in the variant index"); }
                catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Save: recording zone variants failed"); }
                var snapshot = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var id in used) snapshot[id] = ToJson(id);
                s_JsonForSave = snapshot;
                foreach (var id in used)
                {
                    var e = EntityManager.CreateEntity();
                    EntityManager.AddComponentData(e, new ArchitecteDesignRecord { DesignId = id });
                }
                Mod.Log.Info($"[Architecte] Save: embedding {used.Count} design(s): [{string.Join(", ", used)}]");
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, "[Architecte] Save: embedding designs failed (the save itself is unaffected)");
            }
        }

        private SortedSet<string> UsedDesignIds(out List<string> variants)
        {
            var ids = new SortedSet<string>(StringComparer.Ordinal);
            variants = new List<string>();
            var lib = DesignLibrary.Instance;
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            var seen = new HashSet<Entity>();
            using (var refs = m_BuildingQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                foreach (var r in refs)
                {
                    if (!seen.Add(r.m_Prefab)) continue;
                    if (PrefabRegistry.TryGetByEntity(r.m_Prefab, out var d, out _))
                    {
                        if (d.ConfigId != null && lib != null && lib.Contains(d.ConfigId)) ids.Add(d.ConfigId);
                        if (d.ConfigId != null && !d.IsService) variants.Add(d.DesignId);
                        continue;
                    }
                    // Placeholder (prefab missing at load): keep its design if we know it by name.
                    if (lib != null && EntityManager.HasComponent<PrefabData>(r.m_Prefab) && EntityManager.GetComponentData<PrefabData>(r.m_Prefab).m_Index < 0)
                    {
                        var name = m_PrefabSystem.GetObsoleteID(r.m_Prefab).GetName() ?? "";
                        foreach (var cfg in lib.StoredConfigs)
                            if (name.StartsWith(cfg.Id + "_", StringComparison.Ordinal))
                            {
                                ids.Add(cfg.Id);
                                var lv = name.LastIndexOf("_L", StringComparison.Ordinal); // "{variant}_L{n}": keep its variant too
                                if (lv > cfg.Id.Length) variants.Add(name.Substring(0, lv));
                                break;
                            }
                    }
                }
            }
            return ids;
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            lock (s_Lock) s_Loaded.Clear();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            List<(string id, string json)> loaded;
            lock (s_Lock) { loaded = new List<(string, string)>(s_Loaded); s_Loaded.Clear(); }
            if (loaded.Count == 0) return;
            var added = new List<string>();
            foreach (var (id, json) in loaded)
            {
                try
                {
                    if (string.IsNullOrEmpty(json)) { Mod.Log.Warn($"[Architecte] Load: design '{id}' was saved without its configuration"); continue; }
                    if (!BuildingConfigSerializer.TryFromJson(json, out var cfg, out var error) || cfg == null) { Mod.Log.Warn($"[Architecte] Load: embedded design '{id}' is invalid: {error}"); continue; }
                    if (DesignLibrary.Instance != null && DesignLibrary.Instance.AddEmbedded(cfg)) added.Add(cfg.Id);
                }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Load: could not add embedded design '{id}'"); }
            }
            Mod.Log.Info($"[Architecte] Load: save embeds {loaded.Count} design(s); {added.Count} were new and added to the library: [{string.Join(", ", added)}]");
            // One dialog for everything this load had to set up (ReloadPrompt, shown by DesignMigrationSystem once the
            // new designs are registered).
            if (added.Count > 0 && mode == GameMode.Game) ReloadPrompt.AddDesigns(added);
        }
    }
}
