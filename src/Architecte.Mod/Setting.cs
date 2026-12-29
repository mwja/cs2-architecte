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

        /// <summary>EXPERIMENTAL, read at boot: give Road / Parking cells real car lanes and parking lanes in game.
        /// Off by default until the in-game connection to the street is verified (see LaneCatalog / SiteLaneBuilder).</summary>
        [SettingsUISection(kSection, kGroupDev)]
        public bool SiteLanes { get; set; }

        /// <summary>Read at boot: vanilla props (trees, benches, playgrounds, lamps, rooftop units, awnings) as
        /// sub-objects of our buildings, planned from the lot layout (Props/PropPlanner, Prefabs/PropAttacher).</summary>
        [SettingsUISection(kSection, kGroupDev)]
        public bool GenerateProps { get; set; }

        /// <summary>Writes the sample designs to the library (and registers them right away once the game has loaded).</summary>
        [SettingsUISection(kSection, kGroupDev)]
        [SettingsUIButton]
        public bool AddSampleDesigns { set { Library.SampleDesigns.AddAll(); } }

        /// <summary>TEMPORARY dev trigger (plot spike): the vanilla object tool with a 4x4 Architecte plot.</summary>
        [SettingsUISection(kSection, kGroupDev)]
        [SettingsUIButton]
        public bool DevPlacePlot { set { Systems.Plots.PlotSystem.RequestPlotTool(4, 4); } }

        /// <summary>Read-only status line (get-only string = text field in the options UI).</summary>
        [SettingsUISection(kSection, kGroupDev)]
        public string Status => Mod.Status;

        public override void SetDefaults() { RegisterTestBuilding = false; SiteLanes = true; GenerateProps = true; }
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
                    "Development check: adds a plain brick test box (2x2 lot, levels 1 to 5, red door facing the road) to the residential medium zones. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.SiteLanes)), "Lanes for road and parking cells" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.SiteLanes)),
                    "Road cells become an invisible two-way drive path that connects to the street (the way vanilla buildings do it), and Parking cells become two parking spaces each, so citizens' cars can park on the lot. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.GenerateProps)), "Generate props" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.GenerateProps)),
                    "Gardens, courtyards and plazas get real trees, bushes, benches, playgrounds, lamps and fountains, roofs get air conditioning units and vents, and shop fronts get lamps, awnings and signs, all from the game's own props. Takes effect after restarting the game." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.AddSampleDesigns)), "Add sample designs" },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.DevPlacePlot)), "Dev: place a 4×4 plot" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.DevPlacePlot)), "Temporary test trigger: close the options and place an empty 4×4 Architecte plot along a road with the vanilla placement tool. Building on it isn't wired to the panel yet." },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.AddSampleDesigns)),
                    "Adds four sample buildings to your design library: brick apartments (residential medium), a podium mixed-use block (mixed use), a terrace tower (residential high) and a podium office (office high). They can grow in those zones straight away. Pressing it again just refreshes them." },
                { m_Setting.GetOptionLabelLocaleID(nameof(Setting.Status)), "Status" },
                { m_Setting.GetOptionDescLocaleID(nameof(Setting.Status)), "What Architecte registered when the game started. Details are in Logs/Architecte.log." },
            };
        }

        public void Unload() { }
    }
}
