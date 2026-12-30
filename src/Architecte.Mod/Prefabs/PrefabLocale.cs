using System;
using System.Collections.Generic;
using System.Reflection;
using Architecte.Core.Generation;
using Colossal;
using Colossal.Localization;
using Game.SceneFlow;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Names and descriptions of the prefabs Architecte shows in vanilla menus ("Assets.NAME[prefab]" /
    /// "Assets.DESCRIPTION[prefab]"): service designs in their service menu, the shortcut tiles, and the zoned level
    /// prefabs (named after the design in the asset menus and Find It). A localization
    /// source (en-US, the game's fallback locale) whose entries can change at runtime; <see cref="Refresh"/> writes the
    /// changed entries straight into the game's loaded dictionaries.
    ///
    /// Not LocalizationManager.ReloadActiveLocale: that re-reads every locale source of the game and all mods (~150 ms
    /// per call in the logs: 16 plot sizes at boot took 2.6 s) and fires onActiveDictionaryChanged, which re-renders the
    /// whole UI and rebuilds every road-name label and district name mesh of the city. It ran each time a plot size was
    /// first created or a design was registered: the lag spike when picking a new plot size. The UI translates through
    /// UILocalizationManager.Translate, a synchronous activeDictionary lookup, so new keys show without any event.</summary>
    public sealed class PrefabLocale : IDictionarySource
    {
        private static readonly Dictionary<string, string> s_Entries = new Dictionary<string, string>(StringComparer.Ordinal);
        private static readonly HashSet<string> s_Pending = new HashSet<string>(StringComparer.Ordinal);
        private static FieldInfo s_FallbackField;

        public static string NameKey(string prefab) => $"Assets.NAME[{prefab}]";
        public static string DescriptionKey(string prefab) => $"Assets.DESCRIPTION[{prefab}]";

        public static void Set(string key, string value)
        {
            if (s_Entries.TryGetValue(key, out var old) && old == value) return;
            s_Entries[key] = value;
            s_Pending.Add(key);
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
                case "school-elementary": return "elementary school";
                case "school-high": return "high school";
                case "school-college": return "college";
                case "school-university": return "university";
                default: return "service building";
            }
        }

        /// <summary>Copies the entries changed since the last call into the game's fallback (en-US) dictionary and, when
        /// another language is active, into the active one as fallback entries (a real translation there wins). Main
        /// thread; a no-op when nothing changed. A later language switch reads them from this source as usual.</summary>
        public static void Refresh()
        {
            if (s_Pending.Count == 0) return;
            try
            {
                var lm = GameManager.instance?.localizationManager;
                if (lm == null) return; // the source is read when the locales load
                var active = lm.activeDictionary;
                if (s_FallbackField == null)
                    s_FallbackField = typeof(LocalizationManager).GetField("m_FallbackDictionary", BindingFlags.NonPublic | BindingFlags.Instance);
                var fallback = s_FallbackField?.GetValue(lm) as LocalizationDictionary;
                if (fallback == null && active?.localeID != lm.fallbackLocaleId)
                {
                    // Can't reach the en-US dictionary: the slow full reload (still correct).
                    Mod.Log.Warn("[Architecte] LocalizationManager fallback dictionary not found; reloading the locale for new prefab names");
                    s_Pending.Clear();
                    lm.ReloadActiveLocale();
                    return;
                }
                foreach (var key in s_Pending)
                {
                    if (!s_Entries.TryGetValue(key, out var value) || value == null) continue;
                    fallback?.Add(key, value);
                    if (active != null && active != fallback && !active.ContainsID(key, ignoreFallbackEntries: true))
                        active.Add(key, value, fallback: active.localeID != lm.fallbackLocaleId);
                }
                s_Pending.Clear();
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Refreshing prefab names failed"); }
        }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
            => new Dictionary<string, string>(s_Entries, StringComparer.Ordinal);

        public void Unload() { }
    }
}
