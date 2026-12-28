using System;
using System.Collections.Generic;
using System.Reflection;
using Architecte.Core.Generation;
using Colossal;
using Game.SceneFlow;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Names and descriptions of the prefabs Architecte shows in vanilla menus ("Assets.NAME[prefab]" /
    /// "Assets.DESCRIPTION[prefab]"): service designs in their service menu and the shortcut tiles. A localization
    /// source (en-US, the game's fallback locale) whose entries can change at runtime; <see cref="Refresh"/> asks the
    /// localization manager to re-read its sources.</summary>
    public sealed class PrefabLocale : IDictionarySource
    {
        private static readonly Dictionary<string, string> s_Entries = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool s_Dirty;

        public static string NameKey(string prefab) => $"Assets.NAME[{prefab}]";
        public static string DescriptionKey(string prefab) => $"Assets.DESCRIPTION[{prefab}]";

        public static void Set(string key, string value)
        {
            if (s_Entries.TryGetValue(key, out var old) && old == value) return;
            s_Entries[key] = value;
            s_Dirty = true;
        }

        public static string Get(string key) => s_Entries.TryGetValue(key, out var v) ? v : null;

        public static void SetDesign(string prefab, string designName, ServiceType type, string template)
        {
            Set(NameKey(prefab), string.IsNullOrWhiteSpace(designName) ? prefab : designName);
            Set(DescriptionKey(prefab), $"Architecte design: {TypeName(type)} with the function of the vanilla '{template}', scaled to its size.");
        }

        public static string TypeName(ServiceType type)
        {
            switch (type?.Id)
            {
                case "police": return "police station";
                case "fire": return "fire station";
                case "clinic": return "medical clinic";
                case "power-solar": return "solar power plant";
                case "power-gas": return "gas power plant";
                default: return "service building";
            }
        }

        /// <summary>Re-reads the sources when entries changed (main thread; cheap no-op otherwise).</summary>
        public static void Refresh()
        {
            if (!s_Dirty) return;
            s_Dirty = false;
            try
            {
                var lm = GameManager.instance?.localizationManager;
                if (lm == null) return;
                var m = lm.GetType().GetMethod("ReloadActiveLocale", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null);
                if (m != null) m.Invoke(lm, null);
                else Mod.Log.Warn("[Architecte] LocalizationManager.ReloadActiveLocale not found; new prefab names show after a language change");
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Refreshing prefab names failed"); }
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
            => new Dictionary<string, string>(s_Entries, StringComparer.Ordinal);

        public void Unload() { }
    }
}
