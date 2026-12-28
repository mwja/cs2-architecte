using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Architecte.Core.Config;
using Architecte.Mod.Assets;
using Architecte.Mod.Services;
using Architecte.Mod.Systems;

namespace Architecte.Mod.Library
{
    /// <summary>IDesignLibrary: designs stored as ModsData/Architecte/designs/{Id}.json (core
    /// BuildingConfigSerializer). Loaded at mod start; all are registered as prefabs at boot by
    /// ArchitectePrefabSystem. Save() persists and queues (re)registration. Main thread only.</summary>
    public sealed class DesignLibrary : IDesignLibrary
    {
        public static DesignLibrary Instance { get; private set; }

        private readonly Dictionary<string, BuildingConfig> m_ById = new Dictionary<string, BuildingConfig>(StringComparer.Ordinal);
        private List<BuildingConfig> m_View;

        public static string Folder => Path.Combine(ArchitecteDatabase.ModsDataPath, "designs");

        public event Action Changed;

        public static DesignLibrary Create()
        {
            Instance = new DesignLibrary();
            Instance.LoadFromDisk();
            return Instance;
        }

        private void LoadFromDisk()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var files = Directory.GetFiles(Folder, "*.json");
                Array.Sort(files, StringComparer.Ordinal);
                foreach (var f in files)
                {
                    string error;
                    BuildingConfig cfg;
                    try
                    {
                        if (!BuildingConfigSerializer.TryFromJson(File.ReadAllText(f, Encoding.UTF8), out cfg, out error)) cfg = null;
                    }
                    catch (Exception e) { cfg = null; error = e.Message; }
                    if (cfg == null) { Mod.Log.Warn($"[Architecte] Library: skipping invalid design file {Path.GetFileName(f)}: {error}"); continue; }
                    if (m_ById.ContainsKey(cfg.Id)) Mod.Log.Warn($"[Architecte] Library: duplicate id '{cfg.Id}' in {Path.GetFileName(f)}; the later file wins");
                    m_ById[cfg.Id] = cfg;
                }
                Mod.Log.Info($"[Architecte] Library: loaded {m_ById.Count} design(s) from {Folder}");
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, $"[Architecte] Library: could not read {Folder}");
            }
        }

        /// <summary>Internal stored configs (not copies) for registration at boot.</summary>
        internal IEnumerable<BuildingConfig> StoredConfigs => m_ById.Values.OrderBy(c => c.Id, StringComparer.Ordinal).ToList();

        public IReadOnlyList<BuildingConfig> Designs
        {
            get
            {
                if (m_View == null)
                    m_View = m_ById.Values.Select(Clone)
                        .OrderBy(c => c.Name ?? "", StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Id, StringComparer.Ordinal).ToList();
                return m_View;
            }
        }

        public bool Contains(string id) => id != null && m_ById.ContainsKey(id);

        public BuildingConfig Get(string id) => id != null && m_ById.TryGetValue(id, out var c) ? Clone(c) : null;

        public BuildingConfig Save(BuildingConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            var c = Clone(config);
            if (string.IsNullOrEmpty(c.Id)) c.Id = NewId();
            if (string.IsNullOrWhiteSpace(c.Name)) c.Name = "Design " + c.Id;
            var errors = BuildingConfigSerializer.Validate(c);
            if (errors.Count > 0) throw new ArgumentException("Invalid design: " + string.Join("; ", errors));

            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, c.Id + ".json");
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, BuildingConfigSerializer.ToJson(c, pretty: true), new UTF8Encoding(false));
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);

            m_ById[c.Id] = c;
            m_View = null;
            Mod.Log.Info($"[Architecte] Library: saved '{c.Id}' ('{c.Name}') to {path}");
            ArchitectePrefabSystem.EnqueueRegistration(Clone(c));
            RaiseChanged();
            return Clone(c);
        }

        public void Delete(string id)
        {
            if (id == null || !m_ById.Remove(id)) return;
            try
            {
                var path = Path.Combine(Folder, id + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Library: could not delete the file of '{id}'"); }
            m_View = null;
            Mod.Log.Info($"[Architecte] Library: deleted '{id}' (its prefabs stay registered until restart)");
            RaiseChanged();
        }

        public string ExportShareCode(string id)
        {
            if (id == null || !m_ById.TryGetValue(id, out var c)) throw new KeyNotFoundException($"Unknown design '{id}'");
            return ShareCode.Encode(c);
        }

        public BuildingConfig ImportShareCode(string code)
        {
            if (!ShareCode.TryDecode(code, out var cfg, out var error) || cfg == null) throw new FormatException(error);
            cfg.Id = NewId();
            return cfg;
        }

        /// <summary>A design found embedded in a loaded save. Persists it if unknown locally. True if added.</summary>
        public bool AddEmbedded(BuildingConfig cfg)
        {
            if (cfg == null || m_ById.ContainsKey(cfg.Id)) return false;
            Save(cfg);
            return true;
        }

        public void RaiseChanged()
        {
            try { Changed?.Invoke(); }
            catch (Exception e) { Mod.Log.Error(e, "[Architecte] Library: a Changed handler threw"); }
        }

        public static BuildingConfig Clone(BuildingConfig c) => BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c, pretty: false));

        public static string NewId() => "arch_" + Guid.NewGuid().ToString("N").Substring(0, 12);
    }
}
