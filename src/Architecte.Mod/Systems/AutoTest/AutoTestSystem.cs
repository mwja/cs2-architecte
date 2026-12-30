using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Architecte.Mod.Prefabs;
using Colossal;
using Colossal.IO.AssetDatabase;
using Colossal.Serialization.Entities;
using Game;
using Game.Assets;
using Game.City;
using Game.Prefabs;
using Game.Rendering;
using Game.SceneFlow;
using Game.Simulation;
using Game.UI;
using Game.UI.Menu;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>In-game visual test driver. Inert (disabled in OnCreate) unless ModsData/Architecte/autotest.json exists.
    /// Main menu → new game on a vanilla map → place each design's L1/L3/L5 (+ a vanilla growable) on a flat dry
    /// site → frame each row with the gameplay camera → screenshots → optional save + reload + re-check → result.json
    /// → optional quit. Every step has a timeout; failures are recorded and the run continues or aborts gracefully.</summary>
    public partial class AutoTestSystem : GameSystemBase
    {
        private enum Phase
        {
            Off, WaitMenu, LoadingNewGame, ParkLoading, Settle, Site,
            Roads, WaitRoads, Zone, WaitZone,
            Place, VerifyPlace,
            Protected, ProtectedReload, LotTest, LotTestWait,
            Services, Dump,
            Shots,
            ParkSettle, ParkPlace, ParkSpawn, ParkRun,
            PlotRun, PlotAfterReload, Showcase, Migration, RearRoad,
            Saving, LoadingSave, SettleReload, VerifyReload, Finish, Quit, Done,
        }

        private sealed class Shot
        {
            public string Name;
            public float3 Pivot;
            public float Yaw, Pitch, Zoom;
            public float? Hour;
            /// <summary>Runs when the camera is set (stage 0), e.g. select a building.</summary>
            public System.Action Before;
            /// <summary>Runs right before the grab, e.g. log what the UI shows.</summary>
            public System.Action AtCapture;
            /// <summary>Runs after the grab, e.g. close the panel again.</summary>
            public System.Action After;
            /// <summary>Grab with the Gameface UI (selected-building panel).</summary>
            public bool KeepUI;
        }

        private AutoTestOptions m_Options;
        private AutoTestResult m_Result;
        private Phase m_Phase = Phase.Off;
        private float m_PhaseStart;
        private int m_PhaseFrames;
        private bool m_GameLoaded;
        private Purpose m_LoadedPurpose;
        private Task m_Task;
        private bool m_TaskResult;
        private List<Row> m_Rows = new List<Row>();
        private readonly Queue<Shot> m_Shots = new Queue<Shot>();
        private Shot m_Shot;
        private int m_ShotStage;
        private int m_ShotFrames;
        private bool m_FirstShot = true;
        private AutoTestCapture.Request m_Capture;
        private readonly List<string> m_ShotFiles = new List<string>();
        private int m_ShotFailures;
        private string m_ShotSetName = "shots";
        private bool m_Reloaded;
        private bool m_EnvApplied;
        private int m_MenuReadyFrames;
        private float m_LastLoadingLog;
        private int m_SaveDoneFrame = -1;

        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_SimulationSystem;
        private CameraUpdateSystem m_CameraUpdateSystem;
        private BatchMeshSystem m_BatchMeshSystem;
        private PlanetarySystem m_PlanetarySystem;
        private ClimateSystem m_ClimateSystem;
        private RenderingSystem m_RenderingSystem;
        private TerrainSystem m_TerrainSystem;
        private WaterSystem m_WaterSystem;

        private static float Now => UnityEngine.Time.realtimeSinceStartup;

        protected override void OnCreate()
        {
            base.OnCreate();
            if (!AutoTestOptions.Exists()) { Enabled = false; return; } // normal play: nothing else runs
            m_Options = AutoTestOptions.Load(out var err);
            if (!m_Options.Enabled)
            {
                AutoTestResult.Info($"{AutoTestOptions.FilePath} has \"enabled\": false; harness inert");
                Enabled = false;
                return;
            }
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_SimulationSystem = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_CameraUpdateSystem = World.GetOrCreateSystemManaged<CameraUpdateSystem>();
            m_BatchMeshSystem = World.GetOrCreateSystemManaged<BatchMeshSystem>();
            m_PlanetarySystem = World.GetOrCreateSystemManaged<PlanetarySystem>();
            m_ClimateSystem = World.GetOrCreateSystemManaged<ClimateSystem>();
            m_RenderingSystem = World.GetOrCreateSystemManaged<RenderingSystem>();
            m_TerrainSystem = World.GetOrCreateSystemManaged<TerrainSystem>();
            m_WaterSystem = World.GetOrCreateSystemManaged<WaterSystem>();

            var runId = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            m_Result = new AutoTestResult(runId, m_Options);
            AutoTestResult.Info($"ARMED by {AutoTestOptions.FilePath}: {m_Options}. Output: {AutoTestOptions.OutputFolder}. " +
                                "To disable: delete the file or set \"enabled\": false.");
            if (err != null) m_Result.Step("options", false, err);
            if (m_Options.RunOnce)
            {
                try
                {
                    var done = AutoTestOptions.FilePath + ".done";
                    if (File.Exists(done)) File.Delete(done);
                    File.Move(AutoTestOptions.FilePath, done);
                    AutoTestResult.Info("runOnce: renamed autotest.json to autotest.json.done");
                }
                catch (Exception e) { AutoTestResult.Warn("runOnce rename failed: " + e.Message); }
            }
            SuspendAutoSave(true);
            Enter(Phase.WaitMenu);
        }

        // The game's autosave would write the test city (e.g. the Benchmark city with our test buildings and test
        // fires) into the user's Saves folder every few minutes. Switch the AutoSaveSystem itself off for the run
        // (not the user's autosave setting, so nothing persists) and back on when the run ends.
        private bool m_AutoSaveSuspended;
        private void SuspendAutoSave(bool suspend)
        {
            try
            {
                var autoSave = World.GetExistingSystemManaged<Game.AutoSaveSystem>();
                if (autoSave == null) { if (suspend) AutoTestResult.Warn("AutoSaveSystem not found; autosave stays on"); return; }
                if (suspend == m_AutoSaveSuspended) return;
                autoSave.Enabled = !suspend;
                m_AutoSaveSuspended = suspend;
                AutoTestResult.Info(suspend ? "autosave suspended for the run" : "autosave restored");
            }
            catch (Exception e) { AutoTestResult.Warn("autosave suspend/restore failed: " + e.Message); }
        }

        protected override void OnDestroy()
        {
            SuspendAutoSave(false);
            base.OnDestroy();
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            if (m_Phase == Phase.Off) return;
            AutoTestResult.Info($"OnGameLoadingComplete purpose={purpose} mode={mode} (phase {m_Phase})");
            if (mode == GameMode.Game) { m_GameLoaded = true; m_LoadedPurpose = purpose; }
        }

        private void Enter(Phase p)
        {
            m_Phase = p;
            m_PhaseStart = Now;
            m_PhaseFrames = 0;
            AutoTestResult.Info("phase -> " + p);
        }

        private bool TimedOut(float seconds) => Now - m_PhaseStart > seconds;

        protected override void OnUpdate()
        {
            if (m_Phase == Phase.Off || m_Phase == Phase.Done) return;
            m_PhaseFrames++;
            try
            {
                // Keep the simulation paused while we're in the city (the game sets speed 1 after loading), except in
                // simulation windows (construction / level-ups; the embedded lot test sets its own speed).
                if (m_Phase >= Phase.Settle && m_Phase < Phase.Quit && GameManager.instance.gameMode == GameMode.Game && m_Phase != Phase.LoadingSave)
                {
                    if (!m_SimWindow) m_SimulationSystem.selectedSpeed = 0f;
                    else if (m_SimForce)
                    {
                        m_SimulationSystem.selectedSpeed = m_SimSpeed;
                        // A "New signature building available" dialog holds TimeUISystem's pause barrier (it sets speed 0
                        // after us every frame): dismiss it during simulation windows.
                        if (m_PhaseFrames % 30 == 0) { DismissSignatureDialogs(); KeepTimeUIRunning(); }
                    }
                }
                if (m_Phase >= Phase.Settle && m_Phase <= Phase.VerifyReload && m_Phase != Phase.Saving && m_Phase != Phase.LoadingSave
                    && !GameManager.instance.isGameLoading && GameManager.instance.gameMode != GameMode.Game)
                {
                    Abort($"left the city unexpectedly (gameMode={GameManager.instance.gameMode}); user took over?");
                    return;
                }
                Tick();
            }
            catch (Exception e)
            {
                Mod.Log.Error(e, AutoTestResult.Prefix + $"exception in phase {m_Phase}");
                m_Result.Step("phase " + m_Phase, false, "exception: " + e.Message);
                // Skip ahead: a broken placement/shot shouldn't hang the run.
                switch (m_Phase)
                {
                    case Phase.WaitMenu:
                    case Phase.LoadingNewGame:
                    case Phase.ParkLoading:
                    case Phase.Settle:
                        Abort("cannot get into a city");
                        break;
                    case Phase.ParkSettle:
                    case Phase.ParkPlace:
                    case Phase.ParkSpawn:
                    case Phase.ParkRun:
                        SimWindow(false);
                        m_SimSpeed = 1f;
                        Enter(Phase.Finish);
                        break;
                    case Phase.Shots:
                        m_ShotStage = 0; m_Shot = null; m_Capture = null; m_ShotFailures++;
                        break;
                    case Phase.Roads:
                    case Phase.WaitRoads:
                    case Phase.Zone:
                    case Phase.WaitZone:
                        Enter(Phase.Place);
                        break;
                    case Phase.LotTest:
                    case Phase.LotTestWait:
                        ToShots();
                        break;
                    case Phase.Protected:
                        ProtectedFailed("exception: " + e.Message);
                        break;
                    case Phase.ProtectedReload:
                        m_ProtReloadDone = true;
                        ProtectedUiOff();
                        QueueShots(true);
                        Enter(Phase.Shots);
                        break;
                    case Phase.Services:
                        m_Result.Step("services", false, "exception: " + e.Message);
                        if (!m_ServicesDone) FinishServices(); else ToShots();
                        break;
                    case Phase.Dump:
                        Enter(Phase.Finish);
                        break;
                    case Phase.Showcase:
                    case Phase.PlotRun:
                    case Phase.PlotAfterReload:
                        PlotFinish();
                        break;
                    case Phase.RearRoad:
                        m_RearDone = true;
                        AfterVerify();
                        break;
                    case Phase.Migration:
                    case Phase.Saving:
                    case Phase.LoadingSave:
                        Enter(Phase.Finish);
                        break;
                    case Phase.Finish:
                    case Phase.Quit:
                        Enter(Phase.Done);
                        break;
                    default:
                        Enter(m_Reloaded ? Phase.Finish : Phase.Shots);
                        break;
                }
            }
        }

        private void Tick()
        {
            switch (m_Phase)
            {
                case Phase.WaitMenu: TickWaitMenu(); break;
                case Phase.LoadingNewGame: TickLoading(600f, "new game", Phase.Settle); break;
                case Phase.ParkLoading: TickLoading(900f, "user save", Phase.ParkSettle); break;
                case Phase.ParkSettle: TickParkSettle(); break;
                case Phase.ParkPlace: TickParkPlace(); break;
                case Phase.ParkSpawn: TickParkSpawn(); break;
                case Phase.ParkRun: TickParkRun(); break;
                case Phase.PlotRun: TickPlotRun(); break;
                case Phase.PlotAfterReload: TickPlotAfterReload(); break;
                case Phase.Showcase: TickShowcase(); break;
                case Phase.Migration: TickMigration(); break;
                case Phase.RearRoad: TickRearRoad(); break;
                case Phase.Settle: TickSettle(); break;
                case Phase.Site: TickSite(); break;
                case Phase.Roads: TickRoads(); break;
                case Phase.WaitRoads: TickWaitRoads(); break;
                case Phase.Zone: TickZone(); break;
                case Phase.WaitZone: TickWaitZone(); break;
                case Phase.Protected: TickProtected(); break;
                case Phase.ProtectedReload: TickProtectedReload(); break;
                case Phase.LotTest: TickLotTest(); break;
                case Phase.LotTestWait: TickLotTestWait(); break;
                case Phase.Services: TickServices(); break;
                case Phase.Dump: TickDump(); break;
                case Phase.Place: TickPlace(); break;
                case Phase.VerifyPlace: TickVerify(false); break;
                case Phase.Shots: TickShots(); break;
                case Phase.Saving: TickSaving(); break;
                case Phase.LoadingSave: TickLoading(600f, "reload save", Phase.SettleReload); break;
                case Phase.SettleReload: TickSettle(); break;
                case Phase.VerifyReload: TickVerify(true); break;
                case Phase.Finish: TickFinish(); break;
                case Phase.Quit: TickQuit(); break;
            }
        }

        // ------------------------------------------------------------------ main menu → new game

        private void TickWaitMenu()
        {
            var gm = GameManager.instance;
            var ready = gm != null && gm.gameMode == GameMode.MainMenu && !gm.isGameLoading && ArchitectePrefabSystem.Done;
            if (!ready)
            {
                m_MenuReadyFrames = 0;
                if (m_PhaseFrames % 600 == 1) AutoTestResult.Info($"waiting for main menu + registration (gameMode={gm?.gameMode} loading={gm?.isGameLoading} registered={ArchitectePrefabSystem.Done} status='{Mod.Status}')");
                if (TimedOut(1800f)) Abort("timed out waiting for the main menu / Architecte registration");
                return;
            }
            // Let the deferred UpdatePrefab calls of ArchitectePrefabSystem and the menu settle.
            if (++m_MenuReadyFrames < 240) return;
            m_Result.Step("mainMenu", true, $"registered designs={PrefabRegistry.Count}; status='{Mod.Status}'");
            if (m_Options.AnyDump && m_Options.DumpAtMenu)
            {
                RunPrefabDump("at the main menu");
                if (!m_Options.DumpThenContinue) { Enter(Phase.Finish); return; }
            }
            if (PrefabRegistry.Count == 0 && !m_Options.AnyDump) m_Result.Step("designs", false, "no Architecte prefabs registered; continuing so the vanilla path is still exercised");
            if (ParkingMode) StartLoadUserSave(); // populated city: parking occupancy (AutoTestSystem.Parking.cs)
            else StartNewGame();
        }

        private void StartNewGame()
        {
            var maps = new List<MapMetadata>();
            foreach (var m in AssetDatabase.global.GetAssets(default(SearchFilter<MapMetadata>)))
            {
                try { if (m?.target != null) maps.Add(m); }
                catch (Exception e) { AutoTestResult.Warn("bad map metadata: " + e.Message); }
            }
            AutoTestResult.Info($"maps found: {maps.Count}: " + string.Join(", ", maps.Select(m => $"{SafeName(m)}{(IsVanilla(m) ? "" : " (custom)")}")));
            MapMetadata pick = null;
            if (m_Options.Map != null)
                pick = maps.FirstOrDefault(m => Eq(m.target.displayName, m_Options.Map) || Eq(m.name, m_Options.Map) || Eq(m.target.id, m_Options.Map));
            if (pick == null)
            {
                if (m_Options.Map != null) m_Result.Step("map", false, $"map '{m_Options.Map}' not found; using the first vanilla map");
                pick = maps.Where(m => IsVanilla(m) && m.target.isPlayable && !m.target.locked && SafePrereq(m))
                           .OrderBy(m => m.target.displayName, StringComparer.Ordinal).FirstOrDefault()
                       ?? maps.FirstOrDefault(m => m.target.isPlayable);
            }
            if (pick == null) { Abort("no playable map found"); return; }

            var info = pick.target;
            var mapMeta = World.GetOrCreateSystemManaged<MapMetadataSystem>();
            mapMeta.mapName = info.displayName;
            mapMeta.prefabReferences = info.prefabReferences;
            var city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            // Same as MenuUISystem.NewGame/ApplyOptions, without writing the user's saved UserState.
            city.overrideLoadedOptions = true;
            city.overrideThemeName = info.theme;
            city.overrideCityName = "Architecte AutoTest";
            city.overrideLeftHandTraffic = false;
            city.overrideNaturalDisasters = false;
            city.overrideUnlockAll = true;
            city.overrideUnlimitedMoney = true;
            city.overrideUnlockMapTiles = true;
            World.GetOrCreateSystemManaged<TimeSystem>().startingYear = info.startingYear != -1 ? info.startingYear : DateTime.Now.Year;

            m_Result.Fact("map", info.displayName ?? SafeName(pick));
            m_Result.Step("newGame", true, $"loading map '{info.displayName}' (theme {info.theme}) via GameManager.Load(Game, NewGame, MapMetadata)");
            m_GameLoaded = false;
            StartTask(() => GameManager.instance.Load(GameMode.Game, Purpose.NewGame, pick));
            Enter(Phase.LoadingNewGame);
        }

        private void StartTask(Func<Task<bool>> f)
        {
            m_TaskResult = false;
            m_Task = TaskManager.instance.EnqueueTask("SaveLoadGame", async () => { m_TaskResult = await f(); }, 1);
        }

        private void TickLoading(float timeout, string what, Phase next)
        {
            if (m_Task != null && m_Task.IsCompleted)
            {
                if (m_Task.IsFaulted || !m_TaskResult)
                {
                    if (!m_GameLoaded)
                    {
                        var why = m_Task.IsFaulted ? m_Task.Exception?.GetBaseException().Message : "Load returned false";
                        m_Task = null;
                        if (m_Reloaded) { m_Result.Step(what, false, why); Enter(Phase.Finish); }
                        else Abort($"{what} failed: {why}");
                        return;
                    }
                }
                m_Task = null;
            }
            if (Now - m_LastLoadingLog > 15f) { m_LastLoadingLog = Now; AutoTestResult.Info($"loading {what}... state={GameManager.instance.state} sim loading={m_SimulationSystem.loadingProgress:0.00}"); }
            if (m_GameLoaded && !GameManager.instance.isGameLoading && GameManager.instance.gameMode == GameMode.Game)
            {
                m_Result.Step(what + "Loaded", true, $"purpose={m_LoadedPurpose} after {Now - m_PhaseStart:0}s");
                Enter(next);
                return;
            }
            if (TimedOut(timeout))
            {
                if (m_Reloaded) { m_Result.Step(what, false, "timeout"); Enter(Phase.Finish); }
                else Abort($"{what}: timed out after {timeout}s");
            }
        }

        // ------------------------------------------------------------------ in the city

        private void TickSettle()
        {
            // The simulation runs its warm-up steps for a new game; give rendering/streaming time too.
            if (m_PhaseFrames < 180 && !TimedOut(60f)) return;
            ApplyEnvironment(m_Options.TimeOfDay);
            m_Result.Step(m_Reloaded ? "settleReload" : "settle", true,
                $"paused (selectedSpeed={m_SimulationSystem.selectedSpeed}), UI hidden, timeOfDay={(m_Options.TimeOfDay?.ToString() ?? "game clock")}, camera={(GetCamera() != null ? "gameplay" : "NOT FOUND")}");
            if (!m_Reloaded && m_Options.AnyDump && !m_Dumped) { Enter(Phase.Dump); return; }
            if (m_Reloaded && m_Options.Plot) { NextPlotStage(0); Enter(Phase.PlotAfterReload); return; } // AutoTestSystem.Plot.cs
            if (m_Reloaded && m_MigReloading) { Enter(Phase.Migration); return; } // AutoTestSystem.Migration.cs (reload check)
            Enter(m_Reloaded ? Phase.VerifyReload : Phase.Site);
        }

        private void ApplyEnvironment(float? hour)
        {
            AutoTestCapture.SetUIVisible(false);
            m_RenderingSystem.hideOverlay = true;
            if (hour.HasValue)
            {
                m_PlanetarySystem.overrideTime = true;
                m_PlanetarySystem.time = math.clamp(hour.Value, 0f, 23.99f);
            }
            m_ClimateSystem.precipitation.overrideValue = 0f;
            m_ClimateSystem.cloudiness.overrideValue = 0f;
            m_ClimateSystem.fog.overrideValue = 0f;
            m_EnvApplied = true;
        }

        private void RestoreEnvironment()
        {
            if (!m_EnvApplied) return;
            m_EnvApplied = false;
            try
            {
                m_PlanetarySystem.overrideTime = false;
                m_ClimateSystem.precipitation.overrideState = false;
                m_ClimateSystem.cloudiness.overrideState = false;
                m_ClimateSystem.fog.overrideState = false;
                m_RenderingSystem.hideOverlay = false;
            }
            catch (Exception e) { AutoTestResult.Warn("restore environment failed: " + e.Message); }
            AutoTestCapture.SetUIVisible(true);
        }

        private void TickSite()
        {
            var designs = AutoTestWorld.SelectDesigns(m_Options, out var dsel);
            m_Result.Step("selectDesigns", designs.Count > 0, dsel);
            m_Rows = AutoTestWorld.BuildRows(EntityManager, m_PrefabSystem, designs, m_Options, out var notes);
            foreach (var n in notes) AutoTestResult.Info(n);
            if (m_Rows.Count == 0) { m_Result.Step("rows", false, "nothing to place"); Enter(Phase.Finish); return; }
            if (RoadsWanted) PlanRoads(designs);
            var onRoad = RoadsWanted && m_Options.PlaceOnRoad && m_Roads.Count > 0;
            // Bare-land rows in the north part of the site, roads in the south part.
            var rowsSize = onRoad ? float2.zero : AutoTestWorld.LayoutSize(m_Rows, out _, out _, out _);
            var roadsSize = AutoTestRoads.AreaSize(m_Roads);
            var size = new float2(math.max(rowsSize.x, roadsSize.x), rowsSize.y + roadsSize.y);
            var centre = AutoTestWorld.ChooseSite(EntityManager, m_TerrainSystem, m_WaterSystem, size, out var sdet);
            var hd = m_TerrainSystem.GetHeightData(true);
            if (!onRoad) AutoTestWorld.Layout(m_Rows, centre + new float2(0f, roadsSize.y * 0.5f), ref hd);
            if (m_Roads.Count > 0) AutoTestRoads.Layout(m_Roads, centre - new float2(0f, rowsSize.y * 0.5f), ref hd);
            var cleared = AutoTestWorld.ClearTrees(EntityManager, centre, size);
            m_Result.Fact("site", $"{centre.x:0},{centre.y:0}");
            m_Result.Step("site", true, $"{sdet}; rows={m_Rows.Count}{(onRoad ? " (on the road)" : "")}; roads={m_Roads.Count}; trees cleared={cleared}");
            Enter(m_Roads.Count > 0 ? Phase.Roads : Phase.Place);
        }

        private void TickPlace()
        {
            if (RoadsWanted && m_Options.PlaceOnRoad && m_Roads.Count > 0)
            {
                LayoutRowsOnRoad();
                if (m_Rows.Count == 0) { m_Result.Step("place", false, "no row item got a lot on the road"); AfterVerify(); return; }
            }
            var n = 0;
            var seed = 12345;
            foreach (var row in m_Rows)
                foreach (var p in row.Items)
                {
                    try { AutoTestWorld.CreateDefinition(EntityManager, p, seed++); n++; }
                    catch (Exception e) { m_Result.Step("place " + p.PrefabName, false, e.Message); }
                }
            m_Result.Step("place", n > 0, $"created {n} CreationDefinition(Permanent)+ObjectDefinition entities for GenerateObjectsSystem");
            Enter(Phase.VerifyPlace);
        }

        private void TickVerify(bool reload)
        {
            if (m_PhaseFrames < 30) return; // GenerateObjectsSystem + barriers + sub-object generation
            var summary = AutoTestWorld.Match(EntityManager, m_PrefabSystem, m_Rows, reload);
            var oursPlaced = m_Rows.Sum(r => r.Items.Count(p => p.Ours));
            var oursFound = m_Rows.Sum(r => r.Items.Count(p => p.Ours && p.Building != Entity.Null));
            var ok = oursPlaced > 0 && oursFound == oursPlaced;
            if (!ok && m_PhaseFrames < 300) return; // retry for a few seconds before failing
            m_Result.Step(reload ? "verifyAfterReload" : "verifyPlaced", ok, summary);
            m_Result.Fact(reload ? "oursFoundAfterReload" : "oursFoundAfterPlace", oursFound);
            m_Result.Fact("oursPlaced", oursPlaced);
            foreach (var row in m_Rows)
                foreach (var p in row.Items)
                    AutoTestResult.Info((p.Building != Entity.Null ? "  found   " : "  MISSING ") + AutoTestWorld.DescribePrefab(EntityManager, p)
                        + (p.Building != Entity.Null ? " | " + AutoTestLanes.Describe(EntityManager, p.Building) + " | " + AutoTestProps.Describe(EntityManager, m_PrefabSystem, p.Building)
                           + " | " + AutoTestParking.Describe(EntityManager, m_PrefabSystem, p.Building)
                           + " | " + AutoTestColors.Describe(EntityManager, m_PrefabSystem, p.Building) : ""));
            int parkingLanes = 0, linked = 0, slots = 0, garageLanes = 0, garageCap = 0, garageExpected = 0, basementMismatch = 0;
            foreach (var row in m_Rows)
                foreach (var p in row.Items)
                {
                    if (!p.Ours || p.Building == Entity.Null) continue;
                    var c = AutoTestLanes.Count(EntityManager, p.Building);
                    parkingLanes += c.Parking; linked += c.ParkingLinkedOwnCar; slots += c.Slots;
                    var g = AutoTestParking.Count(EntityManager, m_PrefabSystem, p.Building);
                    garageLanes += g.GarageLanes; garageCap += g.Capacity; garageExpected += g.ExpectedCapacity;
                    // Only on a road: bare-land rows have no car lane within the game's 32 m marker search.
                    var onRoad = EntityManager.HasComponent<Game.Buildings.Building>(p.Building) && EntityManager.GetComponentData<Game.Buildings.Building>(p.Building).m_RoadEdge != Entity.Null;
                    if (onRoad && !g.StructureOk && !EntityManager.HasComponent<Game.Objects.UnderConstruction>(p.Building)) basementMismatch++;
                }
            m_Result.Fact(reload ? "oursGarageLanesAfterReload" : "oursGarageLanes", garageLanes);
            m_Result.Fact(reload ? "oursGarageCapacityAfterReload" : "oursGarageCapacity", $"{garageCap}/{garageExpected}");
            m_Result.Step(reload ? "basementAfterReload" : "basement", basementMismatch == 0,
                $"garage lanes {garageLanes}, capacity {garageCap} of expected {garageExpected}; {basementMismatch} building(s) on a road with a marker/lane/capacity mismatch (see the 'basement:' part of the found lines)");
            m_Result.Fact(reload ? "oursParkingLanesAfterReload" : "oursParkingLanes", parkingLanes);
            m_Result.Fact(reload ? "oursParkingLinkedAfterReload" : "oursParkingLinked", linked);
            m_Result.Fact(reload ? "oursParkingSlotsAfterReload" : "oursParkingSlots", slots);
            AutoTestResult.Info($"meshes: loaded={m_BatchMeshSystem.loadedMeshCount} loadingRemaining={m_BatchMeshSystem.loadingRemaining} memory={m_BatchMeshSystem.totalSizeInMemory / (1024 * 1024)} MiB");
            if (!reload && RoadsWanted) { AfterVerify(); return; } // build tool / lot test first, then the shots
            if (reload && m_Options.Protected && m_ProtFinalPrefabName != null && !m_ProtReloadDone) { Enter(Phase.ProtectedReload); return; }
            QueueShots(reload);
            if (m_Options.ColorPanel)
            {
                var first = m_Rows.SelectMany(r => r.Items).FirstOrDefault(i => i.Ours && i.Building != Entity.Null);
                if (first != null) { if (reload) QueueColorReloadShot(first.Building); else QueueColorPanelShots(first.Building); }
            }
            Enter(Phase.Shots);
        }

        // ------------------------------------------------------------------ camera + screenshots

        private void QueueShots(bool reload)
        {
            m_Shots.Clear();
            m_ShotFiles.Clear();
            m_ShotFailures = 0;
            m_ShotSetName = reload ? "shotsAfterReload" : "shots";
            var prefix = reload ? "reload_" : "";
            if (m_Options.Stills)
            {
                // Presentation stills: each building alone, two 3/4 views, no overview / night / road shots.
                foreach (var row in m_Rows)
                    foreach (var p in row.Items.Where(i => i.Ours))
                        AddStillShots(prefix + "still", p.Building);
                if (!reload && RoadsWanted) QueueServiceShots();
                AutoTestResult.Info($"queued {m_Shots.Count} still shot(s)");
                return;
            }
            foreach (var row in m_Rows)
                m_Shots.Enqueue(new Shot { Name = prefix + row.DesignId, Pivot = row.Center, Yaw = 180f, Pitch = 22f, Zoom = AutoTestWorld.OverviewZoom(row.Width, row.MaxHeight) });
            if (!reload && m_Options.CloseUps && m_Rows.Count > 0)
            {
                foreach (var p in m_Rows[0].Items.Where(i => i.Ours))
                {
                    var zoom = math.clamp(math.max(p.LotWidth * 8f, p.Height) * 1.7f + 15f, 40f, 400f);
                    var pivot = p.Position + new float3(0f, 0f, 0f);
                    m_Shots.Enqueue(new Shot { Name = $"{p.PrefabName}_front", Pivot = pivot, Yaw = 180f, Pitch = 12f, Zoom = zoom });
                    m_Shots.Enqueue(new Shot { Name = $"{p.PrefabName}_back", Pivot = pivot, Yaw = 0f, Pitch = 12f, Zoom = zoom });
                    m_Shots.Enqueue(new Shot { Name = $"{p.PrefabName}_aerial", Pivot = pivot, Yaw = 145f, Pitch = 45f, Zoom = zoom * 1.2f });
                }
            }
            if (RoadsWanted) QueueRoadShots(prefix);
            if (!reload && m_Options.TimeOfDay.HasValue && m_Options.NightHour.HasValue)
                foreach (var row in m_Rows)
                    m_Shots.Enqueue(new Shot { Name = row.DesignId + "_night", Pivot = row.Center, Yaw = 180f, Pitch = 22f, Zoom = AutoTestWorld.OverviewZoom(row.Width, row.MaxHeight), Hour = m_Options.NightHour });
            AutoTestResult.Info($"queued {m_Shots.Count} shot(s)");
        }

        private CameraController GetCamera()
        {
            var c = m_CameraUpdateSystem.gamePlayController;
            if (c != null) return c;
            return CameraController.TryGet(out var cc) ? cc : null;
        }

        private int m_SignatureDismissed;

        private void DismissSignatureDialogs()
        {
            var sig = World.GetExistingSystemManaged<Game.UI.InGame.SignatureBuildingUISystem>();
            if (sig == null) return;
            try
            {
                var f = typeof(Game.UI.InGame.SignatureBuildingUISystem).GetField("m_UnlockSignaturesBinding", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                var n = (f?.GetValue(sig) as Colossal.UI.Binding.ValueBinding<List<Entity>>)?.value?.Count ?? 0;
                if (n == 0) return;
                sig.ClearUnlockedSignature();
                m_SignatureDismissed += n;
                AutoTestResult.Info($"dismissed {n} 'new signature building' dialog(s) (they pause the simulation); {m_SignatureDismissed} so far");
            }
            catch (Exception e) { AutoTestResult.Warn("signature dialog dismiss failed: " + e.Message); }
        }

        private string m_TimeUiState = "";
        private bool m_TimeUiDisabled;

        private void RestoreTimeUI()
        {
            if (!m_TimeUiDisabled) return;
            m_TimeUiDisabled = false;
            var time = World.GetExistingSystemManaged<Game.UI.InGame.TimeUISystem>();
            if (time != null) time.Enabled = true;
            AutoTestResult.Info("TimeUISystem back on");
        }

        /// <summary>TimeUISystem pauses the simulation every frame (after us) while the game window has no focus or a
        /// UI element holds the "simulationPausedBarrier". An unattended run often has no focus (another window, screen
        /// off): treat the window as focused during simulation windows, and log a held barrier.</summary>
        private void KeepTimeUIRunning()
        {
            var time = World.GetExistingSystemManaged<Game.UI.InGame.TimeUISystem>();
            if (time == null) return;
            try
            {
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                var focus = typeof(Game.UI.InGame.TimeUISystem).GetField("m_HasFocus", F);
                var barrier = typeof(Game.UI.InGame.TimeUISystem).GetField("m_SimulationPausedBarrierBinding", F)?.GetValue(time) as Colossal.UI.Binding.EventBinding<bool>;
                var had = focus != null && (bool)focus.GetValue(time);
                if (focus != null && !had) focus.SetValue(time, true);
                var state = $"focus {had}, pause barrier observers {barrier?.observerCount.ToString() ?? "?"}";
                // A UI popup holding the pause barrier (signature building, milestone...) would pause the window too:
                // TimeUISystem is switched off while the window runs (SimWindow switches it back on).
                var held = barrier != null && barrier.observerCount > 0;
                if (held && time.Enabled) { time.Enabled = false; m_TimeUiDisabled = true; }
                if (state != m_TimeUiState) { m_TimeUiState = state; AutoTestResult.Info($"TimeUISystem: {state}{(!had ? " (window unfocused: treated as focused for the simulation window)" : "")}{(held ? " (a popup holds the pause barrier: TimeUISystem off during the simulation window)" : "")}"); }
            }
            catch (Exception e) { AutoTestResult.Warn("TimeUISystem focus override failed: " + e.Message); }
        }

        private void TickShots()
        {
            if (m_Shot == null)
            {
                if (m_Shots.Count == 0)
                {
                    m_Result.Step(m_ShotSetName, m_ShotFailures == 0 && m_ShotFiles.Count > 0, $"{m_ShotFiles.Count} file(s), {m_ShotFailures} failure(s)", m_ShotFiles);
                    if (m_Options.TimeOfDay.HasValue) ApplyEnvironment(m_Options.TimeOfDay);
                    if (m_AfterShots != null) { var after = m_AfterShots; m_AfterShots = null; after(); return; }
                    if (!m_Reloaded && m_Options.SaveLoadTest) StartSave(m_Options.Plot ? PlotSaveName : DefaultSaveName);
                    else Enter(Phase.Finish);
                    return;
                }
                m_Shot = m_Shots.Dequeue();
                m_ShotStage = 0;
                m_ShotFrames = 0;
            }
            m_ShotFrames++;
            var timeout = (m_FirstShot ? m_Options.FirstShotMinFrames : 0) + m_Options.ShotMaxFrames + 600;
            if (m_ShotFrames > timeout) { ShotFailed("timeout"); return; }

            switch (m_ShotStage)
            {
                case 0:
                {
                    var cam = GetCamera();
                    if (cam == null) { ShotFailed("gameplay camera not found"); return; }
                    if (m_Shot.Hour.HasValue) ApplyEnvironment(m_Shot.Hour);
                    try { m_Shot.Before?.Invoke(); }
                    catch (Exception e) { AutoTestResult.Warn($"shot {m_Shot.Name}: before-action failed: {e.Message}"); }
                    cam.pivot = new Vector3(m_Shot.Pivot.x, m_Shot.Pivot.y, m_Shot.Pivot.z);
                    cam.zoom = m_Shot.Zoom;
                    cam.rotation = new Vector3(m_Shot.Pitch, m_Shot.Yaw, 0f); // CameraController: rotation = (tilt, yaw, 0)
                    m_ShotStage = 1;
                    m_ShotFrames = 0;
                    break;
                }
                case 1:
                {
                    var min = m_FirstShot ? m_Options.FirstShotMinFrames : m_Options.ShotMinFrames;
                    // Hold the camera every frame: edge scrolling (mouse parked at a screen edge) or input
                    // otherwise drifts it far from the subject while meshes stream in.
                    var hold = GetCamera();
                    if (hold != null)
                    {
                        hold.pivot = new Vector3(m_Shot.Pivot.x, m_Shot.Pivot.y, m_Shot.Pivot.z);
                        hold.zoom = m_Shot.Zoom;
                        hold.rotation = new Vector3(m_Shot.Pitch, m_Shot.Yaw, 0f);
                    }
                    var streaming = m_BatchMeshSystem.loadingRemaining;
                    if (m_ShotFrames < min) return;
                    if (streaming > 0 && m_ShotFrames < min + m_Options.ShotMaxFrames) return;
                    var cam = GetCamera();
                    AutoTestResult.Info($"shot {m_Shot.Name}: waited {m_ShotFrames} frames, meshes loadingRemaining={streaming} loaded={m_BatchMeshSystem.loadedMeshCount}; " +
                                        $"camera pivot={cam?.pivot} zoom={cam?.zoom:0} rotation={cam?.rotation} hour={m_PlanetarySystem.time:0.0}");
                    try { m_Shot.AtCapture?.Invoke(); }
                    catch (Exception e) { AutoTestResult.Warn($"shot {m_Shot.Name}: capture-action failed: {e.Message}"); }
                    AutoTestCapture.SetUIVisible(m_Shot.KeepUI); // one frame before the grab
                    m_ShotStage = 2;
                    break;
                }
                case 2:
                {
                    var file = $"{m_Result.RunId}_{Sanitize(m_Shot.Name)}.png";
                    m_Capture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, file), m_Shot.KeepUI);
                    m_ShotStage = 3;
                    break;
                }
                case 3:
                {
                    if (m_Capture == null || !m_Capture.Done) return;
                    var file = Path.GetFileName(m_Capture.Path);
                    if (m_Capture.Ok)
                    {
                        m_ShotFiles.Add(file);
                        m_Result.File(file);
                        AutoTestResult.Info($"captured {file} ({m_Capture.Width}x{m_Capture.Height}){(m_Capture.Error != null ? " note: " + m_Capture.Error : "")}");
                    }
                    else ShotFailedNoReset($"capture failed: {m_Capture.Error}");
                    try { m_Shot.After?.Invoke(); }
                    catch (Exception e) { AutoTestResult.Warn($"shot {m_Shot.Name}: after-action failed: {e.Message}"); }
                    m_FirstShot = false;
                    m_Capture = null;
                    m_Shot = null;
                    break;
                }
            }
        }

        private void ShotFailed(string why)
        {
            ShotFailedNoReset(why);
            m_Shot = null;
            m_Capture = null;
        }

        private void ShotFailedNoReset(string why)
        {
            m_ShotFailures++;
            m_Result.Step("shot " + (m_Shot?.Name ?? "?"), false, why);
        }

        // ------------------------------------------------------------------ save / reload

        private const string DefaultSaveName = "ArchitecteAutoTest";
        private string SaveName = DefaultSaveName;

        /// <summary>Always a harness-owned name (never the save loaded by "loadSave").</summary>
        private void StartSave(string name = DefaultSaveName)
        {
            SaveName = name;
            try
            {
                var menu = World.GetOrCreateSystemManaged<MenuUISystem>();
                var meta = menu.GetSaveInfo(false);
                var db = MenuHelpers.GetSanitizedCloudTarget("Local").db;
                if (db == null) { m_Result.Step("save", false, "no Local save database"); Enter(Phase.Finish); return; }
                var preview = ScreenCaptureHelper.CreateRenderTarget("SaveGamePanel", 680, 383);
                ScreenCaptureHelper.CaptureScreenshot(Camera.main, preview, new MenuHelpers.SaveGamePreviewSettings());
                AutoTestResult.Info($"saving '{SaveName}' to database '{db.name}'");
                StartTask(async () =>
                {
                    try { return await GameManager.instance.Save(SaveName, meta, db, preview); }
                    finally { UnityEngine.Object.Destroy(preview); }
                });
                m_SaveDoneFrame = -1;
                Enter(Phase.Saving);
            }
            catch (Exception e)
            {
                m_Result.Step("save", false, "exception: " + e.Message);
                Enter(Phase.Finish);
            }
        }

        private void TickSaving()
        {
            if (m_SaveDoneFrame < 0)
            {
                if (m_SaveOnly && m_Options.QuitWhenDone && m_Options.QuitDuringSaveFrames >= 0 && m_PhaseFrames == m_Options.QuitDuringSaveFrames)
                {
                    m_Result.Finish("quit during save");
                    AutoTestResult.Info($"quitDuringSaveFrames: Application.Quit() {m_PhaseFrames} frame(s) into the save (task done: {m_Task?.IsCompleted})");
                    Application.Quit();
                }
                if (m_Task == null || !m_Task.IsCompleted)
                {
                    if (TimedOut(300f)) { m_Result.Step("save", false, "timeout"); Enter(Phase.Finish); }
                    return;
                }
                var ok = !m_Task.IsFaulted && m_TaskResult;
                var err = m_Task.IsFaulted ? m_Task.Exception?.GetBaseException().Message : null;
                m_Task = null;
                m_Result.Step("save", ok, ok ? $"saved '{SaveName}' in {Now - m_PhaseStart:0.0}s" : "Save failed " + err);
                if (!ok) { Enter(Phase.Finish); return; }
                m_SaveDoneFrame = m_PhaseFrames;
                if (m_SaveOnly) Enter(Phase.Finish); // loadSave: keep the result as a new save, no reload check
                return;
            }
            if (m_PhaseFrames - m_SaveDoneFrame < 60) return; // let the asset database index the new package

            SaveGameMetadata pick = null;
            foreach (var s in AssetDatabase.global.GetAssets(default(SearchFilter<SaveGameMetadata>)))
            {
                try
                {
                    if (s?.target == null) continue;
                    if (!Eq(s.target.displayName, SaveName) && !Eq(s.name, SaveName)) continue;
                    if (pick == null || s.target.lastModified > pick.target.lastModified) pick = s;
                }
                catch { /* skip broken metadata */ }
            }
            if (pick == null) { m_Result.Step("findSave", false, $"saved game '{SaveName}' not found in AssetDatabase.global"); Enter(Phase.Finish); return; }
            var info = pick.target;
            m_Result.Step("findSave", true, $"{SafeName(pick)} lastModified={info.lastModified:s}");
            var mapMeta = World.GetOrCreateSystemManaged<MapMetadataSystem>();
            mapMeta.mapName = info.mapName;
            mapMeta.prefabReferences = info.prefabReferences;
            var city = World.GetOrCreateSystemManaged<CityConfigurationSystem>();
            city.overrideLoadedOptions = false;
            city.overrideThemeName = null;
            m_Reloaded = true;
            m_GameLoaded = false;
            RestoreEnvironment();
            StartTask(() => GameManager.instance.Load(GameMode.Game, Purpose.LoadGame, pick));
            Enter(Phase.LoadingSave);
        }

        // ------------------------------------------------------------------ finish

        private void Abort(string why)
        {
            m_Result.Step("abort", false, why);
            Enter(Phase.Finish);
        }

        private bool m_SaveAsDone;

        private int m_RemoveAllFrame = -1, m_RemoveAllRun;

        /// <summary>"removeAll": true while the removal is still running (call again next frame).</summary>
        private bool TickRemoveAll()
        {
            if (!m_Options.RemoveAll || !ParkingMode || m_Reloaded || m_RemoveAllFrame == int.MaxValue || GameManager.instance.gameMode != GameMode.Game) return false;
            if (m_RemoveAllFrame < 0)
            {
                var before = CountOurs(out var plotsBefore);
                AutoTestResult.Info($"removeAll: {before} Architecte building(s) and {plotsBefore} plot(s) before");
                m_RemoveAllRun = RemoveAllSystem.RunCount;
                RemoveAllSystem.Request();
                m_RemoveAllFrame = 0;
                SimWindow(true);
                return true;
            }
            if (++m_RemoveAllFrame < 120) return true;
            var left = CountOurs(out var plotsLeft);
            var ran = RemoveAllSystem.RunCount > m_RemoveAllRun;
            m_Result.Step("removeAll", ran && left == 0 && plotsLeft == 0 && RemoveAllSystem.LastBuildings > 0,
                $"ran={ran}; removed {RemoveAllSystem.LastBuildings} building(s), {RemoveAllSystem.LastPlots} plot(s); left {left} building(s), {plotsLeft} plot(s); natural growth paused={Architecte.Mod.Systems.Placement.SpawnPolicy.GrowthPaused}; status '{RemoveAllSystem.LastResult}'");
            SimWindow(false);
            m_RemoveAllFrame = int.MaxValue;
            return false;
        }

        /// <summary>Architecte buildings (registered prefabs) and plots in the city, not deleted.</summary>
        private int CountOurs(out int plots)
        {
            Prefabs.PrefabRegistry.EnsureEntityMap(World.GetOrCreateSystemManaged<PrefabSystem>());
            var n = 0;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>() }, None = new[] { ComponentType.ReadOnly<Game.Common.Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() } }))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Unity.Collections.Allocator.Temp))
                foreach (var r in refs) if (Prefabs.PrefabRegistry.TryGetByEntity(r.m_Prefab, out _, out _)) n++;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Plots.ArchitectePlot>() }, None = new[] { ComponentType.ReadOnly<Game.Common.Deleted>(), ComponentType.ReadOnly<Game.Tools.Temp>() } }))
                plots = q.CalculateEntityCount();
            return n;
        }

        private void TickFinish()
        {
            RestoreTimeUI();
            if (TickRemoveAll()) return;
            // "saveAs": one more save of the loaded city under a harness-owned name (e.g. for the mod removal test).
            if (!m_SaveAsDone && !string.IsNullOrEmpty(m_Options.SaveAs) && ParkingMode && !m_Reloaded && GameManager.instance.gameMode == GameMode.Game)
            {
                m_SaveAsDone = true;
                if (!m_Options.SaveAs.StartsWith("Architecte", StringComparison.OrdinalIgnoreCase) || Eq(m_Options.SaveAs, m_Options.LoadSave))
                    m_Result.Step("saveAs", false, $"refused: '{m_Options.SaveAs}' must start with 'Architecte' and differ from loadSave");
                else
                {
                    RestoreEnvironment();
                    SimWindow(false);
                    m_SaveOnly = true;
                    StartSave(m_Options.SaveAs);
                    return;
                }
            }
            CleanUpRoadRun();
            RestoreEnvironment();
            SuspendAutoSave(false);
            var status = m_Result.Failures == 0 ? "passed" : "completed with failures";
            m_Result.Finish(status);
            AutoTestResult.Info($"DONE ({status}, {m_Result.Failures} failure(s)); result: {Path.Combine(AutoTestOptions.OutputFolder, "result.json")}");
            if (m_Options.QuitWhenDone) { AutoTestResult.Info($"quitWhenDone: quitting in ~{m_Options.QuitDelay:0.#} s"); Enter(Phase.Quit); }
            else Enter(Phase.Done);
        }

        private void TickQuit()
        {
            if (!TimedOut(m_Options.QuitDelay)) return;
            Enter(Phase.Done);
            AutoTestResult.Info("Application.Quit()");
            Application.Quit();
        }

        // ------------------------------------------------------------------ helpers

        private static bool IsVanilla(IAssetData a)
        {
            try { return a.database is AssetDatabase<Colossal.IO.AssetDatabase.Game>; }
            catch { return false; }
        }

        private static bool SafePrereq(MapMetadata m)
        {
            try { return GameManager.instance.ArePrerequisitesMet(m); }
            catch { return true; }
        }

        private static string SafeName(IAssetData a)
        {
            try { return a.name; }
            catch { return "?"; }
        }

        private static bool Eq(string a, string b) => a != null && b != null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

        private static string Sanitize(string s)
        {
            var chars = s.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
                if (!(char.IsLetterOrDigit(chars[i]) || chars[i] == '_' || chars[i] == '-')) chars[i] = '_';
            return new string(chars);
        }
    }
}
