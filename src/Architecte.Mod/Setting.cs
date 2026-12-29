using System.Collections.Generic;
using Colossal;
using Colossal.IO.AssetDatabase;
using Game.Modding;
using Game.Settings;

namespace Architecte.Mod
{
    /// <summary>Options > Architecte. Only player-facing settings live here; developer switches are files in
    /// ModsData/Architecte (see <see cref="Mod.DevMode"/>).</summary>
    [FileLocation(nameof(Architecte))]
    [SettingsUIGroupOrder(new[] { kGroupBuildings, kGroupAbout })]
    [SettingsUIShowGroupName(new[] { kGroupBuildings, kGroupAbout })]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kGroupBuildings = "Buildings";
        public const string kGroupAbout = "About";

        public Setting(IMod mod) : base(mod) { SetDefaults(); }

        /// <summary>Read at boot: Road / Parking cells get real drive lanes and parking lanes (Prefabs/SiteLaneBuilder).</summary>
        [SettingsUISection(kSection, kGroupBuildings)]
        public bool SiteLanes { get; set; }

        /// <summary>Read at boot: vanilla props (trees, benches, playgrounds, lamps, rooftop units, awnings) as
        /// sub-objects of our buildings, planned from the lot layout (Props/PropPlanner, Prefabs/PropAttacher).</summary>
        [SettingsUISection(kSection, kGroupBuildings)]
        public bool GenerateProps { get; set; }

        /// <summary>Read-only (get-only string = text field in the options UI).</summary>
        [SettingsUISection(kSection, kGroupAbout)]
        public string Version => typeof(Mod).Assembly.GetName().Version?.ToString(3) ?? "";

        /// <summary>Read-only status line: what was registered at startup.</summary>
        [SettingsUISection(kSection, kGroupAbout)]
        public string Status => Mod.Status;

        public override void SetDefaults() { SiteLanes = true; GenerateProps = true; }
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
                { m_Setting.GetOptionGroupLocaleID(Setting.kGroupBuildings), "Buildings" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGroupAbout), "About" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.SiteLanes)), "Driveways and parking spaces" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.SiteLanes)),
                    "Road cells on a lot become a driveway connected to the street and Parking cells become parking spaces, so cars can drive onto the lot and park there. When off, these cells are only paved. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.GenerateProps)), "Decorate lots with props" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.GenerateProps)),
                    "Gardens, courtyards and plazas get trees, bushes, benches, playgrounds, lamps and fountains, roofs get air conditioning units and vents, and shopfronts get lamps, awnings and signs, all from the game's own props. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Version)), "Version" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Version)), "The installed version of Architecte." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Status)), "Status" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Status)),
                    "What Architecte loaded when the game started. If something goes wrong, include Logs/Architecte.log in your report." },
            };
        }

        public void Unload() { }
    }
}
