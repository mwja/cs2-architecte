using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.UI.InGame;
using Game.Zones;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "uiTour": the panel walked through the whole user flow on a new map, one UI state per
    /// step, for an EXTERNAL screen capture (the UI stays visible; nothing is captured here). Flow: Settle → Site
    /// (one unzoned road only) → Roads → … → UiTour. Each step: apply the state (tool, draft, the TS-only state via
    /// the "UiTour" binding) → hold the camera every frame → once the state is older than uiTourHoldSeconds, the
    /// camera has been still ≥ 1 s, the step is ready (preview / building / thumbnails) and meshes have streamed:
    /// write autotest/uitour_ready.txt "&lt;index&gt; &lt;name&gt;" → wait for autotest/uitour_ack.txt with the same index
    /// (or uiTourAckTimeout) → next step. At the end uitour_ready.txt says "done".</summary>
    public partial class AutoTestSystem
    {
        private const string TourLog = "[uiTour] ";

        private struct TourPose
        {
            public float3 Pivot;
            public float Yaw, Pitch, Zoom;
            public override string ToString() => $"pivot ({Pivot.x:0.0},{Pivot.y:0.0},{Pivot.z:0.0}) yaw {Yaw:0.0} pitch {Pitch:0.0} zoom {Zoom:0}";
        }

        private sealed class TourStep
        {
            public string Name;
            /// <summary>Value of the "UiTour" binding (tab / open collapsibles).</summary>
            public string Ui;
            /// <summary>Called every frame (with the frame count since the step began) until it returns true.</summary>
            public Func<int, bool> Apply;
            /// <summary>Camera for the step, evaluated once Apply is done.</summary>
            public Func<TourPose> Pose;
            public Func<bool> Ready;
            public Action Exit;
            /// <summary>What the capture should show (logged).</summary>
            public string Shows;
        }

        private readonly List<TourStep> m_Tour = new List<TourStep>();
        private int m_TourIndex = -1, m_TourStage, m_TourFrames;
        private bool m_TourStarted, m_TourCleaned = true;
        private float m_TourChangeTime, m_TourStillSince, m_TourReadySince = -1f, m_TourAckStart;
        private Vector3 m_TourLastPos;
        private Quaternion m_TourLastRot;
        private bool m_TourHasLast, m_TourMovedWhileWaiting;
        private TourPose m_TourPose;
        private bool m_TourHavePose;
        private bool m_TourEdgeScrolling;
        private RoadPlan m_TourRoad;
        private Entity m_TourBlock, m_TourBlock2, m_TourBuilding;
        private int m_TourX0, m_TourX02, m_TourW, m_TourD, m_TourPW, m_TourPD;
        private Transform m_TourLot;
        private string m_TourConfigId = "", m_TourPlaceId = "";
        private ArchitecteUISystem m_TourUi;
        private BuildInCityUISystem m_TourToolUi;
        private LotSpawnSystem m_TourSpawn;

        private static string TourReadyPath => Path.Combine(AutoTestOptions.OutputFolder, "uitour_ready.txt");
        private static string TourAckPath => Path.Combine(AutoTestOptions.OutputFolder, "uitour_ack.txt");

        // ------------------------------------------------------------------ site: one unzoned road

        private void TickSiteUiTour()
        {
            m_Roads.Clear();
            int w = m_Options.BuildNewWidth, d = m_Options.BuildNewDepth;
            m_Roads.Add(new RoadPlan { Index = 0, ZoneName = null, Unzoned = true, Cells = math.max(24, 2 * w + 12) + (m_Options.UiTourServices ? m_Options.ServicesWidth + 4 : 0) });
            var size = AutoTestRoads.AreaSize(m_Roads);
            var centre = AutoTestWorld.ChooseSite(EntityManager, m_TerrainSystem, m_WaterSystem, size, out var sdet);
            var hd = m_TerrainSystem.GetHeightData(true);
            AutoTestRoads.Layout(m_Roads, centre, ref hd);
            var cleared = AutoTestWorld.ClearTrees(EntityManager, centre, size + new float2(80f, 80f)); // also what the camera sees around the lot
            m_Result.Fact("site", $"{centre.x:0},{centre.y:0}");
            m_Result.Step("site", true, $"{sdet}; uiTour: one unzoned road {m_Roads[0]}; trees cleared={cleared}");
            AutoTestResult.Info(TourLog + $"road planned for a {w}x{d} lot: {m_Roads[0]}");
            Enter(Phase.Roads);
        }

        // ------------------------------------------------------------------ driver

        private void TickUiTour()
        {
            if (!m_TourStarted) { StartUiTour(); return; }
            HoldTourCamera();
            if (m_TourIndex >= m_Tour.Count) return;
            var step = m_Tour[m_TourIndex];
            m_TourFrames++;
            switch (m_TourStage)
            {
                case 0: // apply (may take frames)
                {
                    bool done;
                    try { done = step.Apply == null || step.Apply(m_TourFrames); }
                    catch (Exception e)
                    {
                        Mod.Log.Error(e, AutoTestResult.Prefix + TourLog + $"step {m_TourIndex} {step.Name}: apply failed");
                        m_Result.Step($"uiTour.{step.Name}", false, "apply failed: " + e.Message);
                        done = true;
                    }
                    if (!done) return;
                    if (step.Pose != null) { m_TourPose = step.Pose(); m_TourHavePose = true; }
                    m_TourChangeTime = Now;
                    m_TourStillSince = Now;
                    m_TourReadySince = -1f;
                    m_TourStage = 1;
                    m_TourFrames = 0;
                    AutoTestResult.Info(TourLog + $"step {m_TourIndex} {step.Name}: state applied (ui '{step.Ui}', camera {m_TourPose}); settling");
                    return;
                }
                case 1: // settle: state age, still camera, step ready, meshes streamed
                {
                    var age = Now - m_TourChangeTime;
                    var ready = step.Ready == null || SafeReady(step);
                    if (!ready) m_TourReadySince = -1f;
                    else if (m_TourReadySince < 0f) m_TourReadySince = Now;
                    var streaming = m_BatchMeshSystem.loadingRemaining;
                    var maxWait = m_Options.UiTourHoldSeconds + 60f;
                    var timedOut = age > maxWait;
                    if (!timedOut)
                    {
                        if (age < m_Options.UiTourHoldSeconds) return;
                        if (Now - m_TourStillSince < 1f) return;
                        if (!ready || Now - m_TourReadySince < 1f) return;
                        if (streaming > 0 && age < m_Options.UiTourHoldSeconds + 20f) return;
                    }
                    else
                    {
                        AutoTestResult.Warn(TourLog + $"step {m_TourIndex} {step.Name}: not settled after {age:0}s (ready={ready}, still for {Now - m_TourStillSince:0.0}s, meshes loading {streaming}); signalling anyway");
                        if (!ready) m_Result.Step($"uiTour.{step.Name}", false, "state not reached: " + DescribeTourState());
                    }
                    var line = $"{m_TourIndex} {step.Name}";
                    WriteTourFile(TourReadyPath, line);
                    var cam = GetCamera();
                    AutoTestResult.Info(TourLog + $"step {m_TourIndex} {step.Name}: READY (state age {age:0.0}s, camera still {Now - m_TourStillSince:0.0}s, meshes loading {streaming}, " +
                                        $"camera at {cam?.transform.position} rot {cam?.transform.rotation.eulerAngles}; {DescribeTourState()}). Should show: {step.Shows}. Waiting for '{TourAckPath}' = {m_TourIndex}");
                    if (ready && !timedOut) m_Result.Step($"uiTour.{step.Name}", true, DescribeTourState());
                    m_TourAckStart = Now;
                    m_TourMovedWhileWaiting = false;
                    m_TourStage = 2;
                    m_TourFrames = 0;
                    return;
                }
                case 2: // wait for the external capture's ack
                {
                    var waited = Now - m_TourAckStart;
                    var acked = m_TourFrames % 10 == 0 && ReadTourAck() == m_TourIndex;
                    if (!acked && waited < m_Options.UiTourAckTimeout) return;
                    if (acked) AutoTestResult.Info(TourLog + $"step {m_TourIndex} {step.Name}: ack after {waited:0.0}s{(m_TourMovedWhileWaiting ? " (WARNING: the camera moved while waiting; that capture may be blurred)" : "")}");
                    else AutoTestResult.Warn(TourLog + $"step {m_TourIndex} {step.Name}: no ack within {m_Options.UiTourAckTimeout:0}s; going on");
                    try { step.Exit?.Invoke(); }
                    catch (Exception e) { AutoTestResult.Warn(TourLog + $"step {step.Name}: exit failed: {e.Message}"); }
                    NextTourStep();
                    return;
                }
            }
        }

        private bool SafeReady(TourStep step)
        {
            try { return step.Ready(); }
            catch (Exception e) { AutoTestResult.Warn(TourLog + $"step {step.Name}: ready check threw {e.Message}"); return true; }
        }

        private void NextTourStep()
        {
            m_TourIndex++;
            m_TourStage = 0;
            m_TourFrames = 0;
            if (m_TourIndex >= m_Tour.Count)
            {
                FinishUiTour(true, "all steps done");
                return;
            }
            var step = m_Tour[m_TourIndex];
            m_TourUi.SetUiTourForTest(step.Ui ?? "");
            AutoTestResult.Info(TourLog + $"step {m_TourIndex} {step.Name}: begin");
        }

        private void StartUiTour()
        {
            m_TourStarted = true;
            m_TourCleaned = false;
            m_TourW = m_Options.BuildNewWidth;
            m_TourD = m_Options.BuildNewDepth;
            m_TourRoad = m_Roads.FirstOrDefault(r => r.Unzoned);
            m_Tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
            m_TourUi = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            m_TourToolUi = World.GetOrCreateSystemManaged<BuildInCityUISystem>();
            m_TourSpawn = World.GetOrCreateSystemManaged<LotSpawnSystem>();
            try
            {
                Directory.CreateDirectory(AutoTestOptions.OutputFolder);
                if (File.Exists(TourAckPath)) File.Delete(TourAckPath);
                if (File.Exists(TourReadyPath)) File.Delete(TourReadyPath);
            }
            catch (Exception e) { AutoTestResult.Warn(TourLog + "could not clear the ready/ack files: " + e.Message); }

            if (m_TourRoad == null) { UiTourFailed("the test road was not built"); return; }
            AutoTestRoads.ReadBlocks(EntityManager, m_TourRoad);
            if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_TourRoad, m_TourW, m_TourD, out m_TourBlock, out m_TourX0))
            {
                UiTourFailed($"no free unzoned {m_TourW}x{m_TourD} lot on the test road ({m_TourRoad.SouthBlocks.Count} south block(s))");
                return;
            }
            var hd = m_TerrainSystem.GetHeightData(true);
            m_TourLot = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_TourBlock), m_TourX0, m_TourW, m_TourD, ref hd);
            m_NewExpected = m_TourLot.m_Position; // FindBuildingAny looks here
            AutoTestResult.Info(TourLog + $"lot {AutoTestRoads.DescribeBlock(EntityManager, m_TourBlock)} x{m_TourX0}+{m_TourW} depth {m_TourD} at ({m_TourLot.m_Position.x:0.0},{m_TourLot.m_Position.y:0.0},{m_TourLot.m_Position.z:0.0}); " +
                                $"hold {m_Options.UiTourHoldSeconds}s, ack timeout {m_Options.UiTourAckTimeout}s; ready file {TourReadyPath}, ack file {TourAckPath}");

            var cam = GetCamera();
            if (cam != null) { m_TourEdgeScrolling = cam.edgeScrolling; cam.edgeScrolling = false; }
            BuildTourSteps();
            m_Result.Fact("uiTourSteps", string.Join(", ", m_Tour.Select((s, i) => $"{i} {s.Name}")));
            m_TourPose = m_Tour[0].Pose();
            m_TourHavePose = true;
            m_TourIndex = -1;
            NextTourStep();
        }

        private void BuildTourSteps()
        {
            m_Tour.Clear();
            var lotPose = (Func<TourPose>)(() => FrameLot(m_TourLot, m_TourW, m_TourD, 0f, 1f));
            var builtPose = (Func<TourPose>)(() => FrameLot(m_TourLot, m_TourW, m_TourD, BuildingHeight(m_TourBuilding), 1f));

            m_Tour.Add(new TourStep
            {
                Name = "new_start",
                Shows = "panel on 'New building', step 1 active, no lot yet (\"no lot under the cursor\"), lot depth stepper + how-to; tool options box with the lot depth; the empty unzoned road with the zone grid",
                Ui = "tab=new",
                Apply = f =>
                {
                    m_TourUi.SetPanelOpenForTest(true); // the tool ends while the panel is closed
                    m_Tool.SetScriptedHover(Entity.Null, 0, 0);
                    m_Tool.ActivateNew();
                    return true;
                },
                Pose = lotPose,
                Ready = () => ToolActive() && m_Tool.Phase == BuildToolPhase.Picking && m_Tool.Mode == BuildToolMode.New && m_Tool.Lot == null,
            });
            m_Tour.Add(new TourStep
            {
                Name = "new_lot_drag",
                Shows = $"a green {m_TourW}x{m_TourD} lot on the road (as while dragging), the panel's lot line (size, unzoned, buildable), tool options with the depth",
                Ui = "tab=new",
                Apply = f =>
                {
                    m_Tool.SetLotDepth(m_TourD);
                    m_Tool.SetScriptedHover(m_TourBlock, m_TourX0, m_TourW);
                    return true;
                },
                Pose = lotPose,
                Ready = () => ToolActive() && m_Tool.Phase == BuildToolPhase.Picking && m_Tool.Lot != null && m_Tool.Lot.Selection.CanBuild && m_Tool.Lot.Selection.Width == m_TourW,
            });
            m_Tour.Add(new TourStep
            {
                Name = "designer",
                Shows = "lot locked (blue) on the map; the designer: steps 2, lot line + Change lot, name, painted grid (buildings, courtyard, garden, parking), preview image + L1/L3/L5 stats, zone/density/style pickers, Parking Surface/Underground toggle, More options closed, Build button; tool options 'Lot WxD'",
                Ui = "tab=new",
                Apply = f =>
                {
                    if (f == 1)
                    {
                        if (!m_Tool.ChooseLot(m_TourBlock, m_TourX0, m_TourX0, m_TourW, m_TourD))
                            throw new InvalidOperationException($"ChooseLot refused: {m_Tool.MessageKey} {m_Tool.MessageDetail}");
                        return false;
                    }
                    if (f < 4) return false; // the UI system presets the draft to the lot (UIUpdate)
                    m_TourToolUi.SyncDraftWithLot();
                    var draft = m_TourUi.CurrentDraft;
                    if (Enum.TryParse<ZoneKind>(m_Options.BuildNewZone, true, out var zone)) draft.Zone = zone;
                    if (Enum.TryParse<Density>(m_Options.BuildNewDensity, true, out var density)) draft.Density = density;
                    if (!string.IsNullOrEmpty(m_Options.BuildNewStyle)) draft.StyleId = m_Options.BuildNewStyle;
                    draft.Seed = 4242;
                    draft.Cells = TourCells(draft.Width, draft.Depth);
                    draft.LayoutMode = LayoutMode.Manual;
                    m_TourUi.ReplaceDraftForTest(draft);
                    AutoTestResult.Info(TourLog + $"draft '{draft.Name}' {draft.Width}x{draft.Depth} {draft.Zone}/{draft.Density} {draft.StyleId} cells [{string.Join(",", draft.Cells.Select(c => (int)c))}]");
                    return true;
                },
                Pose = lotPose,
                Ready = () => m_Tool.Phase == BuildToolPhase.Editing && !m_TourUi.PreviewPendingForTest && m_TourUi.CurrentDraft.Width == m_TourW && m_TourUi.CurrentDraft.Depth == m_TourD,
            });
            m_Tour.Add(new TourStep
            {
                Name = "designer_more_options",
                Shows = "the designer with 'More options' open (seed, growth, levels strip), scrolled to it if Gameface allows",
                Ui = "tab=new;open=more",
                Pose = lotPose,
                Ready = () => m_Tool.Phase == BuildToolPhase.Editing && !m_TourUi.PreviewPendingForTest,
            });
            m_Tour.Add(new TourStep
            {
                Name = "build_pending",
                Shows = "right after Build: step 3 active, 'Building…' (disabled) button and \"Generating '<name>' and placing it…\" (the spawn is held back until the ack)",
                Ui = "tab=new",
                Apply = f =>
                {
                    m_TourSpawn.Enabled = false; // hold the order so the pending state can be photographed
                    var ok = m_TourToolUi.BuildDraft();
                    m_TourConfigId = m_TourToolUi.LastBuiltConfigId ?? "";
                    AutoTestResult.Info(TourLog + $"Build pressed -> {ok}; saved as '{m_TourConfigId}'; tool phase {m_Tool.Phase} message '{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                    if (!ok) { m_TourSpawn.Enabled = true; m_Result.Step("uiTour.build", false, $"BuildDraft refused: {m_Tool.MessageKey} {m_Tool.MessageDetail}"); }
                    return true;
                },
                Pose = lotPose,
                Ready = () => m_Tool.Phase == BuildToolPhase.Building,
                Exit = () => m_TourSpawn.Enabled = true,
            });
            m_Tour.Add(new TourStep
            {
                Name = "built",
                Shows = "the finished building on the lot; the panel back on step 1 (picking the next lot; the 'Built' toast may have faded)",
                Ui = "tab=new",
                Apply = TourWaitBuilt,
                Pose = builtPose,
                Ready = () => m_TourBuilding == Entity.Null || (EntityManager.Exists(m_TourBuilding) && !EntityManager.HasComponent<UnderConstruction>(m_TourBuilding)),
            });
            m_Tour.Add(new TourStep
            {
                Name = "info_panel",
                Shows = "the built building selected, Architecte panel closed: the game's inspector with the 'Architecte' section (design name, size · zone · density, 'Edit design' button)",
                Ui = "",
                Apply = f =>
                {
                    m_Tool.Deactivate();
                    m_TourUi.SetPanelOpenForTest(false);
                    if (m_TourBuilding == Entity.Null || !EntityManager.Exists(m_TourBuilding))
                    {
                        m_Result.Step("uiTour.infoSection", false, "no building to select");
                        return true;
                    }
                    World.GetOrCreateSystemManaged<ToolSystem>().selected = m_TourBuilding;
                    return true;
                },
                Pose = builtPose,
                Ready = () => m_TourBuilding == Entity.Null || TourInfoSectionShown(),
                Exit = () =>
                {
                    if (m_TourBuilding == Entity.Null) return;
                    var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
                    var ok = TourInfoSectionShown();
                    m_Result.Step("uiTour.infoSection", ok, $"selected {World.GetOrCreateSystemManaged<SelectedInfoUISystem>().selectedEntity}; section visible={info.visible} design '{info.ConfigId}' (expected '{m_TourConfigId}') name '{info.DesignName}' L{info.Level} inLibrary={info.InLibrary}");
                },
            });
            m_Tour.Add(new TourStep
            {
                Name = "info_edit",
                Shows = "after 'Edit design' in the inspector: inspector closed, the Architecte panel on Library → Edit with the built design (name, grid, preview, 'Saving updates every placed copy.')",
                Ui = "tab=library",
                Apply = f =>
                {
                    if (string.IsNullOrEmpty(m_TourConfigId)) { m_TourUi.SetPanelOpenForTest(true); return true; }
                    var ok = m_TourUi.OpenDesignEditor(m_TourConfigId);
                    AutoTestResult.Info(TourLog + $"Edit design from the inspector ('{m_TourConfigId}') -> {ok}");
                    if (!ok) m_Result.Step("uiTour.infoEdit", false, $"OpenDesignEditor('{m_TourConfigId}') refused");
                    return true;
                },
                Pose = builtPose,
                Ready = () => m_TourUi.IsPanelOpen && !m_TourUi.PreviewPendingForTest &&
                              (string.IsNullOrEmpty(m_TourConfigId) || (m_TourUi.CurrentDraft.Id == m_TourConfigId && World.GetOrCreateSystemManaged<ToolSystem>().selected == Entity.Null)),
            });
            m_Tour.Add(new TourStep
            {
                Name = "place_list",
                Shows = "'Place existing' tab: intro + design cards (thumbnail, name, size · zone · density); the built building on the map",
                Ui = "tab=place",
                Apply = f => { m_Tool.Deactivate(); return true; },
                Pose = builtPose,
                Ready = () => !ToolActive() && (string.IsNullOrEmpty(m_TourConfigId) || Assets.DesignThumbnails.CardUrl(m_TourConfigId) != "" || Now - m_TourChangeTime > 15f),
            });
            m_Tour.Add(new TourStep
            {
                Name = "place_preview",
                Shows = "placing a copy: the placing card (thumbnail, name, size, 'Other design'), lot line, how-to; a green lot next to the built one; tool options 'Placing <name> · WxD'",
                Ui = "tab=place",
                Apply = TourStartPlace,
                Pose = () =>
                {
                    if (m_TourBlock2 == Entity.Null) return builtPose();
                    var hd = m_TerrainSystem.GetHeightData(true);
                    var t2 = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_TourBlock2), m_TourX02, m_TourPW, m_TourPD, ref hd);
                    var mid = new Transform { m_Position = (m_TourLot.m_Position + t2.m_Position) * 0.5f, m_Rotation = m_TourLot.m_Rotation };
                    return FrameLot(mid, m_TourW + m_TourPW + 1, math.max(m_TourD, m_TourPD), BuildingHeight(m_TourBuilding), 1f);
                },
                Ready = () => m_TourBlock2 == Entity.Null || (ToolActive() && m_Tool.Mode == BuildToolMode.Place && m_Tool.Lot != null),
            });
            m_Tour.Add(new TourStep
            {
                Name = "library",
                Shows = "'Library' tab: design list (thumbnails, Edit / Duplicate / Delete), the built design selected, 'Share' open with its exported code",
                Ui = "tab=library;open=share",
                Apply = f =>
                {
                    m_Tool.Deactivate();
                    m_Tool.ClearScriptedHover();
                    var id = !string.IsNullOrEmpty(m_TourConfigId) ? m_TourConfigId : m_TourPlaceId;
                    if (!string.IsNullOrEmpty(id)) m_TourUi.ShowShareCodeForTest(id);
                    return true;
                },
                Pose = builtPose,
                Ready = () => !ToolActive(),
            });
            if (m_Options.UiTourServices) AddServiceTourSteps();
        }

        /// <summary>"built" step: wait for the spawn, then finish construction in a short simulation window.</summary>
        private bool TourWaitBuilt(int f)
        {
            if (f == 1) m_Tool.SetScriptedHover(Entity.Null, 0, 0); // back to picking: no lot under the (ignored) mouse
            if (string.IsNullOrEmpty(m_TourConfigId)) return true;
            if (m_TourBuilding == Entity.Null)
            {
                var variant = PrefabRegistry.ForConfig(m_TourConfigId).FirstOrDefault(v => v.LotWidth == m_TourW && v.LotDepth == m_TourD && FindBuildingAny(v) != Entity.Null);
                if (variant != null) m_TourBuilding = FindBuildingAny(variant);
                if (m_TourBuilding == Entity.Null)
                {
                    if (m_Tool.MessageKey == "Build.Msg.Failed" || f > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                    {
                        m_Result.Step("uiTour.built", false, $"no building after {f} frames: tool message '{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                        return true;
                    }
                    return false;
                }
                AutoTestResult.Info(TourLog + $"building {m_TourBuilding.Index}:{m_TourBuilding.Version} '{PrefabName(m_TourBuilding)}' spawned after {f} frames; height {BuildingHeight(m_TourBuilding):0.0} m");
            }
            if (!EntityManager.Exists(m_TourBuilding)) { m_Result.Step("uiTour.built", false, "building vanished"); m_TourBuilding = Entity.Null; SimWindow(false); return true; }
            if (EntityManager.HasComponent<UnderConstruction>(m_TourBuilding))
            {
                var c = EntityManager.GetComponentData<UnderConstruction>(m_TourBuilding);
                if (c.m_Progress < 100) { c.m_Progress = 100; EntityManager.SetComponentData(m_TourBuilding, c); }
                if (!m_SimWindow) SimWindow(true);
                if (f > 6000) { SimWindow(false); m_Result.Step("uiTour.built", false, "still under construction"); return true; }
                return false;
            }
            if (m_SimWindow) { SimWindow(false); AutoTestResult.Info(TourLog + $"construction finished ({f} frames); paused again"); }
            return true;
        }

        /// <summary>"info_panel" step: the inspector shows our section for the tour building's design.</summary>
        private bool TourInfoSectionShown()
        {
            var selectedInfo = World.GetOrCreateSystemManaged<SelectedInfoUISystem>();
            var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
            return selectedInfo.selectedEntity == m_TourBuilding && info.visible && info.ConfigId == m_TourConfigId;
        }

        /// <summary>"place_preview" step: the Place tool with the built design (or any), hovering the next free lot.</summary>
        private bool TourStartPlace(int f)
        {
            var lib = DesignLibrary.Instance;
            var cfg = (!string.IsNullOrEmpty(m_TourConfigId) ? lib?.Get(m_TourConfigId) : null) ?? lib?.Designs.FirstOrDefault(d => d.Width <= 6 && !d.IsService);
            if (cfg == null) { m_Result.Step("uiTour.place", false, "library empty"); return true; }
            m_TourPlaceId = cfg.Id;
            m_TourPW = cfg.Width;
            m_TourPD = cfg.Depth;
            if (!m_Tool.ActivatePlace(cfg.Id)) { m_Result.Step("uiTour.place", false, $"ActivatePlace('{cfg.Id}') refused: {m_Tool.MessageKey} {m_Tool.MessageDetail}"); return true; }
            AutoTestRoads.ReadBlocks(EntityManager, m_TourRoad);
            if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_TourRoad, m_TourPW, m_TourPD, out m_TourBlock2, out m_TourX02))
            {
                m_TourBlock2 = Entity.Null;
                m_Tool.SetScriptedHover(Entity.Null, 0, 0);
                m_Result.Step("uiTour.place", false, $"no free {m_TourPW}x{m_TourPD} lot left on the road for the placement preview");
                return true;
            }
            m_Tool.SetScriptedHover(m_TourBlock2, m_TourX02, m_TourPW);
            AutoTestResult.Info(TourLog + $"placing '{cfg.Name}' ({cfg.Id}, {cfg.Width}x{cfg.Depth}); hover {AutoTestRoads.DescribeBlock(EntityManager, m_TourBlock2)} x{m_TourX02}+{m_TourPW}");
            return true;
        }

        /// <summary>Front row built; the back row plaza/garden (no surface parking: res medium defaults to Underground); courtyard in the middle.</summary>
        private static CellFunction[] TourCells(int w, int d)
        {
            var cells = new CellFunction[w * d];
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    CellFunction fn;
                    if (z == 0) fn = CellFunction.Building;
                    else if (z == d - 1 && d >= 3) fn = x % 2 == 0 ? CellFunction.Plaza : CellFunction.Garden;
                    else fn = (x == 0 || x == w - 1 || w < 3) ? CellFunction.Building : CellFunction.Courtyard;
                    cells[z * w + x] = fn;
                }
            return cells;
        }

        // ------------------------------------------------------------------ camera

        /// <summary>3/4 front view of a lot, offset so the lot sits in the part of the screen the panel (left,
        /// ~650 rem wide) leaves free.</summary>
        private TourPose FrameLot(Transform lot, int w, int d, float height, float mul)
        {
            var fwd = math.rotate(lot.m_Rotation, new float3(0, 0, 1)); // the building faces the road
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)) - 28f;
            const float pitch = 30f;
            var size = math.max(math.max(w, d) * 8f, height * 1.4f);
            var zoom = math.clamp(size * 2.3f + 40f, 90f, 450f) * mul;
            // Screen fraction covered by the panel (left 10 rem + 640 rem; 1 rem ≈ 1 px at 1080p).
            var panel = math.clamp(650f * (Screen.height / 1080f) / math.max(1f, Screen.width), 0.15f, 0.5f);
            var cam = Camera.main;
            var vfov = cam != null ? cam.fieldOfView : 35f;
            var aspect = cam != null && cam.aspect > 0f ? cam.aspect : 16f / 9f;
            var halfTan = math.tan(math.radians(vfov) * 0.5f) * aspect;
            var r = math.radians(yaw);
            var back = new float3(-math.sin(r), 0f, -math.cos(r));
            var right = math.cross(back, new float3(0, 1, 0)); // as CameraController.UpdateCamera
            // Lot centre at screen x = panel + (1 - panel) / 2 → offset 'panel' half-widths right of the centre.
            var pivot = lot.m_Position - right * (panel * zoom * halfTan);
            pivot.y = lot.m_Position.y + math.min(height, 30f) * 0.3f;
            return new TourPose { Pivot = pivot, Yaw = yaw, Pitch = pitch, Zoom = zoom };
        }

        private void HoldTourCamera()
        {
            var cam = GetCamera();
            if (cam == null) return;
            if (m_TourHavePose)
            {
                cam.edgeScrolling = false;
                cam.pivot = new Vector3(m_TourPose.Pivot.x, m_TourPose.Pivot.y, m_TourPose.Pivot.z);
                cam.zoom = m_TourPose.Zoom;
                cam.rotation = new Vector3(m_TourPose.Pitch, m_TourPose.Yaw, 0f);
            }
            // Stillness of the rendered camera (last frame's CameraController.UpdateCamera result).
            var t = cam.transform;
            var pos = t.position;
            var rot = t.rotation;
            if (!m_TourHasLast || (pos - m_TourLastPos).sqrMagnitude > 1e-6f || Quaternion.Angle(rot, m_TourLastRot) > 0.005f)
            {
                m_TourStillSince = Now;
                if (m_TourStage == 2) m_TourMovedWhileWaiting = true;
            }
            m_TourLastPos = pos;
            m_TourLastRot = rot;
            m_TourHasLast = true;
        }

        // ------------------------------------------------------------------ helpers

        private bool ToolActive() => World.GetOrCreateSystemManaged<ToolSystem>().activeTool == m_Tool;

        private float BuildingHeight(Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasComponent<PrefabRef>(building)) return 0f;
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            return EntityManager.HasComponent<ObjectGeometryData>(prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size.y : 0f;
        }

        private string DescribeTourState()
        {
            var lot = m_Tool?.Lot;
            return $"tool active={ToolActive()} phase={m_Tool?.Phase} mode={m_Tool?.Mode} lot={(lot == null ? "none" : $"{lot.Selection.Width}x{lot.Selection.Depth} {lot.Selection.Status}")} " +
                   $"message='{m_Tool?.MessageKey}'; panel open={m_TourUi?.IsPanelOpen}; preview pending={m_TourUi?.PreviewPendingForTest}; building={(m_TourBuilding == Entity.Null ? "-" : $"{m_TourBuilding.Index}:{m_TourBuilding.Version}")}";
        }

        private static void WriteTourFile(string path, string text)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, text + "\n");
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path); // the watcher never reads a half-written file
            }
            catch (Exception e) { AutoTestResult.Warn(TourLog + $"writing {path} failed: {e.Message}"); }
        }

        /// <summary>First token of uitour_ack.txt as a step index; -1 when missing / not a number.</summary>
        private static int ReadTourAck()
        {
            try
            {
                if (!File.Exists(TourAckPath)) return -1;
                var s = File.ReadAllText(TourAckPath).Trim();
                var token = s.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                return token != null && int.TryParse(token, out var i) ? i : -1;
            }
            catch { return -1; }
        }

        private void UiTourFailed(string why)
        {
            m_Result.Step("uiTour", false, why);
            AutoTestResult.Warn(TourLog + "aborted: " + why);
            FinishUiTour(false, why);
        }

        private void FinishUiTour(bool ok, string detail)
        {
            if (ok) m_Result.Step("uiTour", true, $"{m_Tour.Count} step(s): {detail}");
            CleanUpUiTour();
            WriteTourFile(TourReadyPath, "done");
            AutoTestResult.Info(TourLog + $"done ({detail}); wrote '{TourReadyPath}' = done");
            m_TourIndex = int.MaxValue;
            Enter(Phase.Finish);
        }

        /// <summary>Normal state again: spawn system on, binding cleared, mouse hover back, edge scrolling restored.</summary>
        private void CleanUpUiTour()
        {
            if (m_TourCleaned) return;
            m_TourCleaned = true;
            try
            {
                if (m_TourSpawn != null) m_TourSpawn.Enabled = true;
                m_TourUi?.SetUiTourForTest("");
                m_Tool?.ClearScriptedHover();
                var cam = GetCamera();
                if (cam != null) cam.edgeScrolling = m_TourEdgeScrolling;
                SimWindow(false);
            }
            catch (Exception e) { AutoTestResult.Warn(TourLog + "clean-up failed: " + e.Message); }
        }
    }
}
