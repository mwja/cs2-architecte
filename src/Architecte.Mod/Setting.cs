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
    [SettingsUIGroupOrder(new[] { kGroupBuildings, kGroupPlacing, kGroupUninstall, kGroupAbout })]
    [SettingsUIShowGroupName(new[] { kGroupBuildings, kGroupPlacing, kGroupUninstall, kGroupAbout })]
    public class Setting : ModSetting
    {
        public const string kSection = "Main";
        public const string kGroupBuildings = "Buildings";
        public const string kGroupAbout = "About";
        public const string kGroupUninstall = "Uninstall";
        public const string kGroupPlacing = "Placing";

        public Setting(IMod mod) : base(mod) { SetDefaults(); }

        /// <summary>Read at boot: Road / Parking cells get real drive lanes and parking lanes (Prefabs/SiteLaneBuilder).</summary>
        [SettingsUISection(kSection, kGroupBuildings)]
        public bool SiteLanes { get; set; }

        /// <summary>Read at boot: vanilla props (trees, benches, playgrounds, lamps, rooftop units, awnings) as
        /// sub-objects of our buildings, planned from the lot layout (Props/PropPlanner, Prefabs/PropAttacher).</summary>
        [SettingsUISection(kSection, kGroupBuildings)]
        public bool GenerateProps { get; set; }

        /// <summary>Read-only: the wheel shortcuts while placing a plot (Systems/Plots/PlotSizeInput). The wheel can't be
        /// bound through mod key bindings, so they are fixed (as Platter's) and listed here.</summary>
        [SettingsUISection(kSection, kGroupPlacing)]
        public string PlotDepthWheel => "Ctrl + mouse wheel";

        [SettingsUISection(kSection, kGroupPlacing)]
        public string PlotWidthWheel => "Alt + mouse wheel";

        /// <summary>Button (write-only bool) with the game's own confirmation dialog: deletes every Architecte building
        /// and plot in the loaded city (<see cref="Systems.RemoveAllSystem"/>). Disabled outside a city.</summary>
        [SettingsUISection(kSection, kGroupUninstall)]
        [SettingsUIButton]
        [SettingsUIConfirmation]
        [SettingsUIDisableByCondition(typeof(Setting), nameof(NoCityLoaded))]
        public bool RemoveAllBuildings { set { Systems.RemoveAllSystem.Request(); } }

        /// <summary>Read-only: what the last removal did, or why the button is disabled.</summary>
        [SettingsUISection(kSection, kGroupUninstall)]
        public string RemovalStatus => !string.IsNullOrEmpty(Systems.RemoveAllSystem.LastResult) ? Systems.RemoveAllSystem.LastResult
            : Systems.RemoveAllSystem.CityLoaded ? "Ready." : "Load a city to use this.";

        public bool NoCityLoaded() => !Systems.RemoveAllSystem.CityLoaded;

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
                { m_Setting.GetOptionGroupLocaleID(Setting.kGroupUninstall), "Uninstall" },
                { m_Setting.GetOptionGroupLocaleID(Setting.kGroupPlacing), "Placing plots" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PlotDepthWheel)), "Plot depth" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PlotDepthWheel)),
                    "While placing an Architecte plot, hold Ctrl and turn the mouse wheel to make the plot deeper (wheel up) or shallower (wheel down), one cell per notch. The plot keeps following the cursor. The size grid in the placing card does the same with a click." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.PlotWidthWheel)), "Plot width" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.PlotWidthWheel)),
                    "While placing an Architecte plot, hold Alt and turn the mouse wheel to make the plot wider (wheel up) or narrower (wheel down), one cell per notch. Shift + wheel stays the game's precise rotation." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RemoveAllBuildings)), "Remove all Architecte buildings from this city" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RemoveAllBuildings)),
                    "Before removing the mod: bulldozes every Architecte building in the loaded city (growables, city services and buildings still under construction) and every plot, like the bulldozer does, so residents and companies move out normally. Then save the city. A city saved without this keeps grey placeholder buildings where Architecte buildings stood until the mod is added again. Only available while a city is loaded." },
                { m_Setting.GetOptionWarningLocaleID(nameof(Setting.RemoveAllBuildings)),
                    "Remove all Architecte buildings and plots from this city?\n\nEvery growable, city service and plot made with Architecte is bulldozed; residents and companies move out. Your designs in the library are kept. This can't be undone, so save the city first if you might want them back." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.RemovalStatus)), "Removal" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.RemovalStatus)), "What the last removal did in this city." },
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
