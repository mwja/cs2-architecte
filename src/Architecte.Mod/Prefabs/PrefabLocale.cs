using System;
using System.Collections.Generic;
using System.Reflection;
using Architecte.Core.Generation;
using Colossal;
using Game.SceneFlow;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Names and descriptions of the prefabs Architecte shows in vanilla menus ("Assets.NAME[prefab]" /
    /// "Assets.DESCRIPTION[prefab]"): service designs in their service menu, the shortcut tiles, and the zoned level
    /// prefabs (named after the design in the asset menus and Find It). A localization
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

        /// <summary>The game's current text for a key (ours first), or <paramref name="fallback"/>.</summary>
        public static string Localized(string key, string fallback)
        {
            if (s_Entries.TryGetValue(key, out var own) && !string.IsNullOrEmpty(own)) return own;
            try
            {
                var dict = GameManager.instance?.localizationManager?.activeDictionary;
                if (dict != null && dict.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
            }
            catch { /* locale not ready: fallback */ }
            return fallback;
        }

        public static void SetDesign(string prefab, string designName, ServiceType type, string template)
        {
            Set(NameKey(prefab), string.IsNullOrWhiteSpace(designName) ? prefab : designName);
            Set(DescriptionKey(prefab), $"Custom {TypeName(type)} designed with Architecte.");
        }

        /// <summary>Zoned level prefabs: the title built by DesignRegistrar.DisplayName from the design name (menus, Find It,
        /// the prefab-name fallbacks).
        /// The buildings themselves are named by their street address like any growable (Patches/AddressNamePatch).
        /// They carry the plopped-growable tag, so the inspector's description section shows the prefab description:
        /// one short line (the protection is explained in the docs, not in the panel). Without these entries the raw
        /// prefab id would show.</summary>
        public static void SetZonedDesign(string prefab, string title)
        {
            Set(NameKey(prefab), string.IsNullOrWhiteSpace(title) ? prefab : title);
            Set(DescriptionKey(prefab), "Custom building designed with Architecte.");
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
