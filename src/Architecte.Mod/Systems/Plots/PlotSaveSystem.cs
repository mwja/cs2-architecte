using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Mod.Prefabs;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.Plots
{
    /// <summary>One entity per save: the sizes of the Architecte plots placed in the city ("4x4,12x10"). Saves refer to
    /// prefabs by name, and a plot prefab is created at runtime per size, so the sizes must be known before the next
    /// load (ModsData/Architecte/plot-sizes.txt, read at boot). When that file is missing (another computer, a deleted
    /// ModsData folder) the save itself still says which prefabs it needs.</summary>
    public struct ArchitectePlotSizesRecord : IComponentData, ISerializable
    {
        public const ushort kVersion = 1;
        public int Count;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            writer.Write(PlotSaveSystem.SizesForSave ?? "");
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out ushort version);
            reader.Read(out string sizes);
            PlotSaveSystem.OnDeserialized(sizes);
        }
    }

    /// <summary>Before each save: one <see cref="ArchitectePlotSizesRecord"/> with the sizes of the placed plots. After a
    /// load: every size the save mentions (the record, and the plots' own <see cref="ArchitectePlot"/> data) whose plot
    /// prefab doesn't exist yet is created and remembered in plot-sizes.txt. Plots that were read before their prefab
    /// existed are placeholders until the save is loaded again, so the player is asked to reload once (as for embedded
    /// designs, ArchitecteSerializeSystem).</summary>
    public partial class PlotSaveSystem : GameSystemBase
    {
        private static readonly object s_Lock = new object();
        private static readonly HashSet<int2> s_Loaded = new HashSet<int2>();

        /// <summary>Written by OnUpdate right before the save serializes the record.</summary>
        internal static string SizesForSave { get; private set; } = "";

        /// <summary>Last load (AutoTest): sizes the save mentioned, sizes that had no prefab, placeholder plots.</summary>
        public static List<int2> LastLoadedSizes { get; private set; } = new List<int2>();
        public static List<int2> LastMissingSizes { get; private set; } = new List<int2>();
        public static int LastPlaceholderPlots { get; private set; }
        public static int LoadCount { get; private set; }
        /// <summary>The last save written: sizes in its record.</summary>
        public static string LastSavedSizes { get; private set; } = "";

        private EntityQuery m_RecordQuery;
        private EntityQuery m_PlotQuery;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_RecordQuery = GetEntityQuery(ComponentType.ReadOnly<ArchitectePlotSizesRecord>());
            m_PlotQuery = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<ArchitectePlot>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() },
            });
        }

        internal static void OnDeserialized(string sizes)
        {
            lock (s_Lock)
                foreach (var s in Parse(sizes)) s_Loaded.Add(s);
        }

        /// <summary>A plot read from a save (ArchitectePlot.Deserialize; may be off the main thread).</summary>
        internal static void OnPlotDeserialized(int w, int d)
        {
            if (!PlotPrefabFactory.IsValidSize(w, d)) return;
            lock (s_Lock) s_Loaded.Add(new int2(w, d));
        }

        public static string Format(IEnumerable<int2> sizes) => string.Join(",", sizes.Distinct().OrderBy(s => s.x).ThenBy(s => s.y).Select(s => $"{s.x}x{s.y}"));

        public static List<int2> Parse(string text)
        {
            var list = new List<int2>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (var raw in text.Split(','))
            {
                var parts = raw.Trim().Split('x');
                if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var d) || !PlotPrefabFactory.IsValidSize(w, d)) continue;
                if (!list.Contains(new int2(w, d))) list.Add(new int2(w, d));
            }
            return list;
        }

        /// <summary>Serialize phase, before the save: replace the record.</summary>
        protected override void OnUpdate()
        {
            try
            {
                EntityManager.DestroyEntity(m_RecordQuery);
                var sizes = new List<int2>();
                using (var plots = m_PlotQuery.ToComponentDataArray<ArchitectePlot>(Allocator.Temp))
                    foreach (var p in plots)
                        if (PlotPrefabFactory.IsValidSize(p.Width, p.Depth)) sizes.Add(new int2(p.Width, p.Depth));
                SizesForSave = Format(sizes);
                LastSavedSizes = SizesForSave;
                if (sizes.Count == 0) return; // no plots: no record
                var e = EntityManager.CreateEntity();
                EntityManager.AddComponentData(e, new ArchitectePlotSizesRecord { Count = sizes.Count });
                Mod.Log.Info($"[Architecte] Save: plot sizes [{SizesForSave}] ({sizes.Count} plot(s))");
            }
            catch (Exception e) { Mod.Log.Error(e, "[Architecte] Save: writing the plot sizes failed (the save itself is unaffected)"); }
        }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            lock (s_Lock) s_Loaded.Clear();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            List<int2> loaded;
            lock (s_Lock) { loaded = s_Loaded.ToList(); s_Loaded.Clear(); }
            LoadCount++;
            LastLoadedSizes = loaded;
            LastMissingSizes = new List<int2>();
            LastPlaceholderPlots = CountPlaceholders();
            foreach (var s in loaded)
                if (!PlotPrefabFactory.Exists(s.x, s.y))
                {
                    LastMissingSizes.Add(s);
                    PlotPrefabFactory.Request(s.x, s.y); // created in the next PrefabUpdate, remembered in plot-sizes.txt
                }
            if (loaded.Count == 0 && LastPlaceholderPlots == 0) return;
            Mod.Log.Info($"[Architecte] Load: save has plot sizes [{Format(loaded)}]; missing prefabs [{Format(LastMissingSizes)}] (requested now); {LastPlaceholderPlots} placeholder plot(s)");
            if (LastPlaceholderPlots > 0 && mode == GameMode.Game && !AutoTest.AutoTestOptions.Exists())
            {
                try
                {
                    GameManager.instance.userInterface.appBindings.ShowMessageDialog(new MessageDialog(
                        LocalizedString.Value("Architecte"),
                        LocalizedString.Value($"This city has {LastPlaceholderPlots} Architecte plot(s) whose size wasn't known on this computer. The plot types have been created now. Load this save again to see those plots (until then they are invisible)."),
                        LocalizedString.Value("OK")), null);
                }
                catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Could not show the plot reload dialog"); }
            }
        }

        private int CountPlaceholders()
        {
            var n = 0;
            using (var refs = m_PlotQuery.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                foreach (var r in refs)
                    if (!EntityManager.HasComponent<PrefabData>(r.m_Prefab) || EntityManager.GetComponentData<PrefabData>(r.m_Prefab).m_Index < 0 || !EntityManager.HasComponent<ArchitectePlotData>(r.m_Prefab)) n++;
            return n;
        }
    }
}
