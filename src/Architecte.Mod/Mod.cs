using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Styles;
using Architecte.Mod.Library;
using Architecte.Mod.Services;
using Architecte.Mod.Systems;
using Colossal.IO.AssetDatabase;
using Colossal.Logging;
using Game;
using Game.Modding;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;

namespace Architecte.Mod
{
    /// <summary>Entry point. Keep this thin: all generation logic lives in Architecte.Core.</summary>
    public class Mod : IMod
    {
        public const string Id = "Architecte";
        public static readonly ILog Log = LogManager.GetLogger(Id).SetShowsErrorsInUI(false);

        public static Setting Settings { get; private set; }

        /// <summary>Set by GameManager.onWorldReady: vanilla prefabs are loaded, no save is loaded yet.</summary>
        public static bool WorldReady { get; private set; }

        public static string Status { get; private set; } = "Starting (waiting for the game to finish loading prefabs)";

        public static void SetStatus(string status)
        {
            Status = status;
            Log.Info("[Architecte] Status: " + status);
        }

        /// <summary>Developer mode: true only when ModsData/Architecte/autotest.json (the in-game test harness) or
        /// the hidden flag file ModsData/Architecte/dev.flag exists at startup. It registers the test and diagnostic
        /// systems and turns on verbose logging (<see cref="LogVerbose"/>). Players never have either file.</summary>
        public static bool DevMode { get; private set; }

        /// <summary>Detailed diagnostic log line, written only in <see cref="DevMode"/>.</summary>
        public static void LogVerbose(string message)
        {
            if (DevMode) Log.Info(message);
        }

        private static bool DetectDevMode()
        {
            try
            {
                var dir = Assets.ArchitecteDatabase.ModsDataPath;
                return File.Exists(Path.Combine(dir, "autotest.json")) || File.Exists(Path.Combine(dir, "dev.flag"));
            }
            catch { return false; }
        }

        public void OnLoad(UpdateSystem updateSystem)
        {
            DevMode = DetectDevMode();
            Log.Info($"[Architecte] Loading {typeof(Mod).Assembly.GetName().Version} (core {typeof(Architecte.Core.Config.BuildingConfig).Assembly.GetName().Version}){(DevMode ? " in developer mode" : "")}");
            try
            {
                Settings = new Setting(this);
                Settings.RegisterInOptionsUI();
                GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
                GameManager.instance.localizationManager.AddSource("en-US", new Architecte.Mod.Prefabs.PrefabLocale());
                AssetDatabase.global.LoadSettings(Id, Settings, new Setting(this));
                Log.Info($"[Architecte] Settings: SiteLanes={Settings.SiteLanes} GenerateProps={Settings.GenerateProps}");
            }
            catch (Exception e)
            {
                Log.Error(e, "[Architecte] Settings setup failed (continuing with defaults)");
            }

            Assets.ColorMasks.Init(); // colour variation switch (before any theme or design is registered)
            Systems.Plots.PlotSizeInput.Register(); // Ctrl / Alt + wheel resize the plot being placed

            GameManager.instance.onWorldReady += OnWorldReady;
            Assets.DesignThumbnails.RegisterHost();

            try
            {
                ArchitecteServices.Library = DesignLibrary.Create();
                ArchitecteServices.Previewer = new DesignPreviewer();
                ArchitecteServices.StyleProvider = () => StyleRegistry.Default.Styles.Select(s => new KeyValuePair<string, string>(s.Id, s.DisplayName)).ToList();
            }
            catch (Exception e)
            {
                Log.Error(e, "[Architecte] Design library setup failed; the UI will show 'not ready'");
            }

            updateSystem.UpdateBefore<ArchitectePrefabSystem, PrefabInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateBefore<ArchitecteLevelupRemapSystem, BuildingConstructionSystem>(SystemUpdatePhase.GameSimulation);
            // Placement (plot builds, spawn gate, lot orders): see Systems/Placement.
            updateSystem.UpdateAfter<Architecte.Mod.Systems.Placement.ArchitecteSpawnGateSystem, BuildingInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateBefore<Architecte.Mod.Systems.Placement.LotSpawnSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateBefore<DesignMigrationSystem, Architecte.Mod.Systems.Placement.LotSpawnSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateBefore<ColorMeshUpgradeSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop); // colour buffers for buildings from older saves // rebuilds copies orphaned by a zone change
            updateSystem.UpdateBefore<RemoveAllSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop); // Options > Remove all Architecte buildings
            updateSystem.UpdateBefore<ArchitecteSerializeSystem>(SystemUpdatePhase.Serialize);
            // Architecte plots (lot-first Platter route): size + draft on placement, draft dropped on bulldoze.
            updateSystem.UpdateAt<Architecte.Mod.Systems.Plots.PlotSystem>(SystemUpdatePhase.ModificationEnd);
            // Zones menu → Architecte → plot size picker (a no-op tool), its panel state, the plot editor's write-back.
            updateSystem.UpdateAt<Architecte.Mod.Systems.Plots.PlotPickerToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<Architecte.Mod.Systems.Plots.PlotUISystem>(SystemUpdatePhase.UIUpdate);
            // Plot sizes written into the save (missing plot prefabs are recreated on load).
            updateSystem.UpdateBefore<Architecte.Mod.Systems.Plots.PlotSaveSystem>(SystemUpdatePhase.Serialize);
            updateSystem.UpdateAt<Architecte.Mod.Systems.UI.ArchitecteUISystem>(SystemUpdatePhase.UIUpdate);
            // "Architecte" section of the selected-info panel; SelectedInfoUISystem updates it (not in the loop).
            updateSystem.World.GetOrCreateSystemManaged<Architecte.Mod.Systems.UI.ArchitecteInfoSection>();
            updateSystem.World.GetOrCreateSystemManaged<Architecte.Mod.Systems.Plots.ArchitectePlotInfoSection>();
            if (DevMode)
            {
                // Developer-only systems; never registered in normal play.
                // In-game visual test harness (still inert unless ModsData/Architecte/autotest.json exists). Before
                // ModificationSystem so the object definitions it creates are generated in the same frame.
                updateSystem.UpdateBefore<Architecte.Mod.Systems.AutoTest.AutoTestSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
                updateSystem.UpdateAt<Architecte.Mod.Systems.AutoTest.AutoTestUiPhaseSystem>(SystemUpdatePhase.UIUpdate);
                // Lot test harness: inert unless ModsData/Architecte/lottest.json exists.
                updateSystem.UpdateAt<Architecte.Mod.Systems.Placement.LotTestSystem>(SystemUpdatePhase.MainLoop);
                // Detailed state dump after each city load plus a building count every few minutes.
                updateSystem.UpdateAt<ArchitecteDiagnosticsSystem>(SystemUpdatePhase.MainLoop);
            }
            // Site sub-nets (Road cells) for placed Architecte buildings; inert unless site lanes are on.
            updateSystem.UpdateBefore<SiteNetSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            // Street addresses for our zoned buildings (the plopped-growable tag would name them after the prefab).
            Architecte.Mod.Patches.AddressNamePatch.Apply(updateSystem.World);
        }

        private static void OnWorldReady()
        {
            WorldReady = true;
            Log.Info("[Architecte] onWorldReady: vanilla prefabs loaded, registering on the next PrefabSystem update");
        }

        public void OnDispose()
        {
            Log.Info("[Architecte] Disposing");
            if (GameManager.instance != null) GameManager.instance.onWorldReady -= OnWorldReady;
            Architecte.Mod.Patches.AddressNamePatch.Remove();
            if (Settings != null)
            {
                Settings.UnregisterInOptionsUI();
                Settings = null;
            }
        }
    }
}
