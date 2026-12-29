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
    /// No file yet = empty index: designs get only the variants of the rule; a save that uses another one is caught on
    /// load (DesignMigrationSystem registers and records it and asks for one reload).</summary>
    public static class VariantStore
    {
        private static VariantIndex s_Index;

        public static string FilePath => Path.Combine(ArchitecteDatabase.ModsDataPath, "variants.txt");

        public static VariantIndex Index => s_Index ?? (s_Index = new VariantIndex());

        /// <summary>Boot: read the file (missing or unreadable = empty index).</summary>
        public static void Load()
        {
            if (s_Index != null) return;
            try
            {
                if (File.Exists(FilePath))
                {
                    s_Index = VariantIndex.Parse(File.ReadAllText(FilePath));
                    Mod.Log.Info($"[Architecte] Variant index: {s_Index.Variants.Count} variant(s) used by placed buildings, city themes [{string.Join(", ", s_Index.Themes)}]");
                    if (s_Index.Dirty) Save(); // drops lines of older builds (legacy=…)
                    return;
                }
                Mod.Log.Info("[Architecte] Variant index: no file yet; designs get the variants of the rule only");
            }
            catch (Exception e)
            {
                // Unreadable index: start empty. Saves that use other variants get them on load (reload dialog).
                Mod.Log.Error(e, $"[Architecte] Variant index {FilePath} unreadable; starting empty");
            }
            s_Index = new VariantIndex();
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
