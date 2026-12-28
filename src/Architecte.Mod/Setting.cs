using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace Architecte.Mod
{
    [FileLocation(nameof(Architecte))]
    [SettingsUIGroupOrder(new[] { kGroupDev })]
    [SettingsUIShowGroupName(new[] { kGroupDev })]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kGroupDev = "Development";

        public Setting(IMod mod) : base(mod) { SetDefaults(); }

        /// <summary>Read at boot (prefabs are registered before any city loads), so a change needs a restart.</summary>
        [SettingsUISection(kSection, kGroupDev)]
        public bool RegisterTestBuilding { get; set; }

        /// <summary>Read-only status line (get-only string = text field in the options UI).</summary>
        [SettingsUISection(kSection, kGroupDev)]
        public string Status => Mod.Status;

        public override void SetDefaults() { RegisterTestBuilding = true; }
    }

    public class LocaleEN : IDictionarySource
    {
        private readonly Setting m_Setting;
        public LocaleEN(Setting setting) { m_Setting = setting; }

        public IEnumerable<KeyValuePair<string, string>> ReadEntries(IList<IDictionaryEntryError> errors, Dictionary<string, int> indexCounts)
        {
            return new Dictionary<string, string>
            {
                { m_Setting.GetSettingsLocaleID(), "Architecte" },
                { m_Setting.GetOptionTabLocaleID(Setting.kSection), "Main" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGroupDev), "Development" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RegisterTestBuilding)), "Register the test building" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RegisterTestBuilding)),
                    "Adds a simple brick test building (2x2 lot, levels 1 to 5) to the residential medium zones, to check that Architecte's generated buildings grow in game. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Status)), "Status" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Status)), "What Architecte registered when the game started. Details are in Logs/Architecte.log." },
            };
        }

        public void Unload() { }
    }
}
