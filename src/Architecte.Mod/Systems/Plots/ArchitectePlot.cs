using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Colossal.Serialization.Entities;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>On every placed Architecte plot (added through the plot prefab's archetype, see
    /// <see cref="Prefabs.ArchitectePlotMarker"/>). Written into the save together with the plot's draft
    /// (the BuildingConfig JSON being designed for it), so a placed but not yet built plot keeps its design.</summary>
    public struct ArchitectePlot : IComponentData, ISerializable
    {
        public const ushort kVersion = 1;
        public int Width;
        public int Depth;
        /// <summary>Key of the plot's draft in <see cref="PlotDrafts"/> ("" until <see cref="PlotSystem"/> sees the
        /// new plot).</summary>
        public FixedString64Bytes DraftId;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            var id = DraftId.ToString();
            writer.Write(kVersion);
            writer.Write(Width);
            writer.Write(Depth);
            writer.Write(id);
            writer.Write(PlotDrafts.JsonFor(id));
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out ushort version);
            reader.Read(out int width);
            reader.Read(out int depth);
            reader.Read(out string id);
            reader.Read(out string json);
            Width = width;
            Depth = depth;
            DraftId = id ?? "";
            PlotDrafts.OnDeserialized(id, json);
            PlotSaveSystem.OnPlotDeserialized(width, depth);
        }
    }

    /// <summary>The drafts of the placed plots, by draft id, as BuildingConfig JSON. Lives with the city: filled by
    /// <see cref="PlotSystem"/> when a plot is placed and by the deserializer when a save is read, cleared when a
    /// game is (pre)loaded. Not part of the design library: a draft becomes a library design only on Build.
    /// Thread-safe (the deserializer may run off the main thread).</summary>
    public static class PlotDrafts
    {
        private static readonly object s_Lock = new object();
        private static readonly Dictionary<string, string> s_Json = new Dictionary<string, string>(StringComparer.Ordinal);

        public static int Count { get { lock (s_Lock) return s_Json.Count; } }

        public static string NewId() => "plot-" + Guid.NewGuid().ToString("N").Substring(0, 12);

        internal static string JsonFor(string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            lock (s_Lock) return s_Json.TryGetValue(id, out var j) ? j : "";
        }

        internal static void OnDeserialized(string id, string json)
        {
            if (string.IsNullOrEmpty(id)) return;
            lock (s_Lock) s_Json[id] = json ?? "";
        }

        public static bool Has(string id) { lock (s_Lock) return !string.IsNullOrEmpty(id) && s_Json.ContainsKey(id); }

        /// <summary>The draft (validated; Id "" = an unsaved design), or null when missing or invalid.</summary>
        public static BuildingConfig Get(string id)
        {
            var json = JsonFor(id);
            if (string.IsNullOrEmpty(json)) return null;
            if (!BuildingConfigSerializer.TryFromJson(json, out var cfg, out var error) || cfg == null)
            {
                Mod.Log.Warn($"[Architecte] Plot draft '{id}' is invalid: {error}");
                return null;
            }
            cfg.Id = "";
            return cfg;
        }

        /// <summary>Stores a copy of the draft. The stored JSON carries the draft id as its Id (the serializer's
        /// validation wants a safe id); <see cref="Get"/> hands it back without.</summary>
        public static void Set(string id, BuildingConfig cfg)
        {
            if (string.IsNullOrEmpty(id) || cfg == null) return;
            var keep = cfg.Id;
            cfg.Id = id;
            string json;
            try { json = BuildingConfigSerializer.ToJson(cfg, pretty: false); }
            finally { cfg.Id = keep; }
            lock (s_Lock) s_Json[id] = json;
        }

        public static void Remove(string id) { lock (s_Lock) s_Json.Remove(id ?? ""); }

        public static void Clear() { lock (s_Lock) s_Json.Clear(); }
    }
}
