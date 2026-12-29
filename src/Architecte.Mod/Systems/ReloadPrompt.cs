using System;
using System.Collections.Generic;
using Architecte.Mod.Prefabs;
using Game.SceneFlow;
using Game.UI;
using Game.UI.Localization;

namespace Architecte.Mod.Systems
{
    /// <summary>One "load this save again" dialog per city load. Three things can make a save's Architecte buildings or
    /// plots load as placeholders on this computer, and each is set up during the load:
    /// - designs embedded in the save that weren't in the library (ArchitecteSerializeSystem adds them),
    /// - zone variants of library designs that aren't registered (one variant per design: DesignMigrationSystem registers
    ///   and records them, no rebuild),
    /// - plot sizes without a prefab (PlotSaveSystem creates them).
    /// The systems report here; <see cref="DesignMigrationSystem"/> shows a single dialog once its post-load scan has run
    /// and the registrations / plot prefabs it waits for exist, so a reload right away binds everything. Main thread.</summary>
    public static class ReloadPrompt
    {
        private static int s_Designs, s_Variants, s_Plots;
        private static readonly HashSet<string> s_NewDesigns = new HashSet<string>(StringComparer.Ordinal);

        public static bool Pending => s_Designs + s_Variants + s_Plots > 0;
        /// <summary>Dialogs shown this session (AutoTest).</summary>
        public static int ShownCount { get; private set; }

        /// <summary>Designs from the save that were added to the library.</summary>
        public static void AddDesigns(IReadOnlyCollection<string> configIds)
        {
            if (configIds == null) return;
            foreach (var id in configIds) if (id != null && s_NewDesigns.Add(id)) s_Designs++;
        }

        /// <summary>The design was added from the save during this load (its missing variants are part of that).</summary>
        public static bool IsNewDesign(string configId) => configId != null && s_NewDesigns.Contains(configId);

        /// <summary>Zone variants of library designs this city uses that weren't registered.</summary>
        public static void AddVariants(int n) => s_Variants += Math.Max(0, n);

        /// <summary>Placed plots whose size had no prefab.</summary>
        public static void AddPlots(int n) => s_Plots += Math.Max(0, n);

        public static void Clear()
        {
            s_Designs = s_Variants = s_Plots = 0;
            s_NewDesigns.Clear();
        }

        /// <summary>Dialog text (also the status line).</summary>
        public static string Text(int designs, int variants, int plots)
        {
            var parts = new List<string>();
            if (designs > 0) parts.Add(designs == 1 ? "1 building design that wasn't in your library (now added)" : $"{designs} building designs that weren't in your library (now added)");
            if (variants > 0) parts.Add(variants == 1 ? "1 zone version of your designs that wasn't loaded" : $"{variants} zone versions of your designs that weren't loaded");
            if (plots > 0) parts.Add(plots == 1 ? "1 plot of a size this computer didn't have yet" : $"{plots} plots of sizes this computer didn't have yet");
            string list;
            if (parts.Count == 1) list = parts[0];
            else list = string.Join(", ", parts.GetRange(0, parts.Count - 1)) + " and " + parts[parts.Count - 1];
            return $"This city uses {list}. Architecte has set them up now. Load this save again to see them: until then those buildings and plots are missing. Nothing is lost; after the reload they are back as they were, with their level and residents.";
        }

        /// <summary>Shows the dialog when something was reported and nothing it depends on is still queued.</summary>
        public static void TryShow()
        {
            if (!Pending || ArchitectePrefabSystem.AnyQueued || PlotPrefabFactory.AnyRequested) return;
            var text = Text(s_Designs, s_Variants, s_Plots);
            Mod.Log.Info($"[Architecte] Reload needed: {s_Designs} design(s) added, {s_Variants} zone variant(s) registered, {s_Plots} placeholder plot(s); asking the player to load the save again");
            Clear();
            ShownCount++;
            Mod.SetStatus(text);
            try
            {
                GameManager.instance?.userInterface?.appBindings?.ShowMessageDialog(new MessageDialog(
                    LocalizedString.Value("Architecte: load this save again"),
                    LocalizedString.Value(text),
                    LocalizedString.Value("OK")), null);
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Could not show the reload dialog"); }
        }
    }
}
