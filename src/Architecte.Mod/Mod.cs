using System;
using System.Collections.Generic;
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

        /// <summary>False when the active playset isn't an allowed one: the mod then registers nothing at all.</summary>
        public static bool Active { get; private set; }

        public void OnLoad(UpdateSystem updateSystem)
        {
            Log.Info($"[Architecte] Loading {typeof(Mod).Assembly.GetName().Version} (core {typeof(Architecte.Core.Config.BuildingConfig).Assembly.GetName().Version})");
            Active = PlaysetGate.IsAllowed(out var gateReason);
            if (!Active)
            {
                // Dormant: no systems, no prefabs, no settings page, no UI button (the UI hides itself without the C# bindings).
                Log.Info("[Architecte] Dormant in this playset: " + gateReason);
                return;
            }
            Log.Info("[Architecte] Active: " + gateReason);
            try
            {
                Settings = new Setting(this);
                Settings.RegisterInOptionsUI();
                GameManager.instance.localizationManager.AddSource("en-US", new LocaleEN(Settings));
                GameManager.instance.localizationManager.AddSource("en-US", new Architecte.Mod.Prefabs.PrefabLocale());
                AssetDatabase.global.LoadSettings(Id, Settings, new Setting(this));
                Log.Info($"[Architecte] Settings: RegisterTestBuilding={Settings.RegisterTestBuilding}");
            }
            catch (Exception e)
            {
                Log.Error(e, "[Architecte] Settings setup failed (continuing with defaults)");
            }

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
            // Build in city (place-only designs + lot tool): see Systems/Placement.
            updateSystem.UpdateAfter<Architecte.Mod.Systems.Placement.ArchitecteSpawnGateSystem, BuildingInitializeSystem>(SystemUpdatePhase.PrefabUpdate);
            updateSystem.UpdateAt<Architecte.Mod.Systems.Placement.BuildInCityToolSystem>(SystemUpdatePhase.ToolUpdate);
            updateSystem.UpdateAt<Architecte.Mod.Systems.Placement.BuildInCityUISystem>(SystemUpdatePhase.UIUpdate);
            updateSystem.UpdateBefore<Architecte.Mod.Systems.Placement.LotSpawnSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            // Lot test harness: inert unless ModsData/Architecte/lottest.json exists.
            updateSystem.UpdateAt<Architecte.Mod.Systems.Placement.LotTestSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateAt<ArchitecteDiagnosticsSystem>(SystemUpdatePhase.MainLoop);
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
            // In-game visual test harness: inert (disables itself) unless ModsData/Architecte/autotest.json exists.
            // Before ModificationSystem so the object definitions it creates are generated in the same frame.
            updateSystem.UpdateBefore<Architecte.Mod.Systems.AutoTest.AutoTestSystem, Game.Common.ModificationSystem>(SystemUpdatePhase.MainLoop);
            updateSystem.UpdateAt<Architecte.Mod.Systems.AutoTest.AutoTestUiPhaseSystem>(SystemUpdatePhase.UIUpdate);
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
