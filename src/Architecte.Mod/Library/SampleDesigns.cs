using System;
using System.Collections.Generic;
using Architecte.Core.Config;

namespace Architecte.Mod.Library
{
    /// <summary>Sample designs for testing without the UI (Options > Architecte > "Add sample designs"):
    /// one per style plus a 6x4 podium office (after tools/Architecte.Preview/Samples.cs). Stable ids, so
    /// pressing the button again overwrites them instead of adding copies.</summary>
    public static class SampleDesigns
    {
        public static IEnumerable<BuildingConfig> All()
        {
            yield return C("sample_vanilla_res_med_3x3", "Sample: brick apartments (3x3)", "vanilla", ZoneKind.Residential, Density.Medium, 3, 3, 11);
            yield return C("sample_podium_mixed_med_5x3", "Sample: podium mixed use (5x3)", "metro-podium", ZoneKind.MixedUse, Density.Medium, 5, 3, 23);
            yield return C("sample_terrace_res_high_6x4", "Sample: terrace tower (6x4)", "metro-terrace", ZoneKind.Residential, Density.High, 6, 4, 31);
            yield return C("sample_podium_office_high_6x4", "Sample: podium office (6x4)", "metro-podium", ZoneKind.Office, Density.High, 6, 4, 42);
        }

        private static BuildingConfig C(string id, string name, string style, ZoneKind zone, Density density, int w, int d, ulong seed) => new BuildingConfig
        {
            Id = id, Name = name, StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
        };

        /// <summary>Main thread (settings button). Returns how many were saved.</summary>
        public static int AddAll()
        {
            var lib = DesignLibrary.Instance;
            if (lib == null) { Mod.SetStatus("Library not ready."); return 0; }
            var n = 0;
            foreach (var cfg in All())
            {
                try { lib.Save(cfg); n++; }
                catch (Exception e) { Mod.Log.Error(e, $"[Architecte] Could not add sample '{cfg.Id}'"); }
            }
            Mod.Log.Info($"[Architecte] Added {n} sample design(s)");
            if (!Systems.ArchitectePrefabSystem.Done) Mod.SetStatus($"{n} sample designs added; they are registered when the game finishes loading.");
            return n;
        }
    }
}
