using System;
using System.Collections.Generic;
using System.IO;
using Architecte.Core.Placement;
using Architecte.Mod.Assets;

namespace Architecte.Mod.Prefabs
{
    /// <summary>The game side of Core <see cref="VariantIndex"/>: ModsData/Architecte/variants.txt, loaded once at boot
    /// registration (before any city), written whenever something new is recorded. Main thread only.
    ///
    /// Recorded: the variant of every building our LotSpawnSystem spawns, every variant used by a building when a city
    /// is saved (ArchitecteSerializeSystem) and loaded (DesignMigrationSystem), and the city theme of every loaded city.
    /// First run (no file): every design already in the library becomes legacy (keeps all base variants for this
    /// legacy generation), so cities saved before the one-variant rule keep loading while the index learns them.</summary>
    public static class VariantStore
    {
        private static VariantIndex s_Index;

        public static string FilePath => Path.Combine(ArchitecteDatabase.ModsDataPath, "variants.txt");

        /// <summary>True when this boot created the index (first run of the one-variant rule).</summary>
        public static bool Seeded { get; private set; }

        public static VariantIndex Index => s_Index ?? (s_Index = new VariantIndex());

        /// <summary>Boot: read the file, or seed it from the library's current designs.</summary>
        public static void Load(IEnumerable<string> libraryIds)
        {
            if (s_Index != null) return;
            try
            {
                if (File.Exists(FilePath))
                {
                    s_Index = VariantIndex.Parse(File.ReadAllText(FilePath));
                    Mod.Log.Info($"[Architecte] Variant index: {s_Index.Variants.Count} variant(s) used by placed buildings, themes [{string.Join(", ", s_Index.Themes)}], {s_Index.Legacy.Count} legacy design(s) (generation {s_Index.LegacyGeneration}, current {VariantIndex.CurrentLegacyGeneration})");
                    return;
                }
                s_Index = VariantIndex.Seed(libraryIds);
                Seeded = true;
                Mod.Log.Info($"[Architecte] Variant index: first run, {s_Index.Legacy.Count} existing design(s) keep all base-game zone variants for now (legacy)");
                Save();
            }
            catch (Exception e)
            {
                // Unreadable index: behave as on the first run (keeps more variants, never fewer).
                Mod.Log.Error(e, $"[Architecte] Variant index {FilePath} unreadable; every design is treated as legacy this session");
                s_Index = VariantIndex.Seed(libraryIds);
                Seeded = true;
            }
        }

        /// <summary>Adds variants (and the city theme); writes the file when anything is new. Returns the number of new variants.</summary>
        public static int Record(IEnumerable<string> variantIds, string theme = null)
        {
            var n = Index.AddRange(variantIds);
            Index.AddTheme(theme);
            if (Index.Dirty) Save();
            return n;
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Index.ToText());
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
                Index.MarkSaved();
            }
            catch (Exception e) { Mod.Log.Warn(e, $"[Architecte] Could not write the variant index {FilePath}"); }
        }
    }
}
