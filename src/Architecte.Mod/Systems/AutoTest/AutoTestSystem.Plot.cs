using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.Plots;
using Architecte.Mod.Systems.UI;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Input;
using Edge = Game.Net.Edge;
using Curve = Game.Net.Curve;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.UI.InGame;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "plot" (with "loadSave", e.g. "Benchmark", and "saveLoadTest"): the lot-first Platter
    /// route end to end, through the code paths the UI uses.
    /// Before the save: the Zones menu's Architecte tab is selected with ToolbarUISystem.SelectUIObject (what clicking
    /// the tab does) → the size picker opens (PlotPickerToolSystem) → [UI state "zones_tab_picker"] → PlotUISystem.Pick
    /// (the picker's click) with the big size (plotWidth x plotDepth, e.g. 12x10) → the vanilla object tool places it:
    /// red preview over a non-growable, road-side snapping (cursor moved with synthetic Input System events) →
    /// [UI state "placing_overlay"] → synthetic click → checks (transform, size, default draft from the last choices,
    /// road edge); placing ends by itself and the new plot opens in the editor → the editor is closed, the picker
    /// reopened → Pick the small size → placing → Escape (object tool → default tool) must return to the picker →
    /// Close → the small plot is placed at a second site → a third plot is ordered built and bulldozed in the same
    /// frame (the order fails, no building, its just-saved design is deleted again) → the big plot's draft is edited
    /// through the editor path (OpenInEditor, ArchitecteUISystem's SetDraft as the panel sends it → debounced write-back)
    /// [UI state "plot_editor"], size locked, close + reopen keeps it → shots → save (plot sizes in the save) → reload.
    /// After the reload: both plots and their drafts are back (real prefabs) → the inspector section's "Design this plot"
    /// → the editor's Build (PlotUISystem.BuildEditing) → the design replaces the big plot at the same transform → the
    /// small plot is built the same way → a new small plot is built with Place existing (PlotUISystem.BuildDesign) →
    /// simulation → road edge, not condemned, renters → shots.
    /// "plotCheckOnly" (after a restart, optionally with plot-sizes.txt moved away): the saved plots come back; plots
    /// that loaded as placeholders must have had their sizes recreated from the save, and after one reload they are real.</summary>
    public partial class AutoTestSystem
    {
        private const string PlotSaveName = "ArchitecteAutoTest_Plot";

        private int m_PlotStage, m_PlotStageFrames;
        private BuildingPrefab m_PlotPrefab;
        private Entity m_PlotPrefabEntity, m_PlotObstacle, m_Plot, m_Plot2, m_PlotSmall, m_PlotBuilding, m_PlotSmallBuilding, m_PlotExistingBuilding, m_PlotExisting;
        private List<Entity> m_PlotGrowables = new List<Entity>();
        private Transform m_PlotSmallSite, m_Plot2Site, m_Plot3Site;
        private bool m_HavePlot3Site;
        private Entity m_PanelPlaceBuilding;
        private int m_PanelPlacedBefore, m_PanelDefFrame;
        private Transform m_PlotTarget, m_PlotPreview, m_PlotPlaced, m_PlotSmallPlaced;
        private float3 m_PlotCamPivot;
        private float m_PlotCamYaw, m_PlotCamZoom;
        private bool m_PlotCamHold;
        private Vector2 m_PlotCursor;
        private float3 m_PlotAim;
        private string m_PlotDraftId = "", m_PlotDraftName = "", m_PlotSmallDraftName = "";
        private LotOrder m_PlotOrder, m_Plot2Order, m_PlotSmallOrder, m_PlotExistingOrder;
        private bool m_Plot2Failed, m_Plot2Spawned;
        private int m_PlotBulldozedBefore;
        private float m_PlotRunStart, m_PlotLastLog;
        private bool m_PlotRecheck;
        // External UI capture (plot_ui_ready / plot_ui_ack).
        private int m_PlotUiIndex, m_PlotUiFrames;
        private bool m_PlotUiWaiting;
        private float m_PlotUiStart;
        private AutoTestCapture.Request m_PlotUiCapture;
        private int m_PlotEditorSettingsShot;

        private PlotUISystem PlotUi => World.GetOrCreateSystemManaged<PlotUISystem>();
        private PlotPickerToolSystem PlotPicker => World.GetOrCreateSystemManaged<PlotPickerToolSystem>();
        private ToolSystem Tools => World.GetOrCreateSystemManaged<ToolSystem>();

        private void NextPlotStage(int s) { m_PlotStage = s; m_PlotStageFrames = 0; }

        private void StartPlot()
        {
            ApplyEnvironment(m_Options.TimeOfDay); // UI hidden (no panel under the synthetic cursor), clear weather
            NextPlotStage(0);
            Enter(Phase.PlotRun);
        }

        // ------------------------------------------------------------------ before the save

        private void TickPlotRun()
        {
            m_PlotStageFrames++;
            HoldPlotCamera();
            int w = m_Options.PlotWidth, d = m_Options.PlotDepth;
            int sw = m_Options.PlotSmallWidth, sd = m_Options.PlotSmallDepth;
            switch (m_PlotStage)
            {
                case 0: // the Zones-menu tab and its tile are registered and unlocked
                {
                    var ok = CheckZonesTab(out var detail);
                    m_Result.Step("plot.zonesTab", ok, detail);
                    if (!ok) { PlotFinish(); return; }
                    // The player's last choices (what the panel records): a new plot's draft must start from them.
                    DraftChoices.Record(new BuildingConfig { Width = 2, Depth = 2, Zone = ZoneKind.Residential, Density = Density.High, StyleId = "vanilla" });
                    NextPlotStage(1);
                    return;
                }
                case 1: // sites: the big plot (clear of roads / non-growables over its full depth), the small one, the bulldoze one
                {
                    if (!FindPlotSites(w, d, sw, sd)) { PlotFinish(); return; }
                    NextPlotStage(2);
                    return;
                }
                case 2: // camera settles, then click the Architecte tab (ToolbarUISystem.SelectUIObject, what the tab button does)
                {
                    if (m_PlotStageFrames < 120) return;
                    PlotUISystem.SetLastSizeForTest(new int2(w, d)); // the picker shows the big size as the last one used (screenshots)
                    m_PrefabSystem.TryGetEntity(PlotTiles.Category, out var cat);
                    World.GetOrCreateSystemManaged<ToolbarUISystem>().SelectUIObject(cat);
                    NextPlotStage(3);
                    return;
                }
                case 3: // the tab's first tile = the plot tile → the picker, no other tool
                {
                    if (m_PlotStageFrames < 10) return;
                    var ok = Tools.activeTool == PlotPicker && PlotUi.Flow == PlotFlow.Picking && PlotPicker.Tile == PlotTiles.Tile && PlotPicker.ServiceType == "";
                    m_Result.Step("plot.tileOpensPicker", ok, $"active tool '{Tools.activeTool?.toolID}', picker flow {PlotUi.Flow}, active prefab '{Tools.activePrefab?.name}', service type '{PlotPicker.ServiceType}', last size {PlotUISystem.LastSize.x}x{PlotUISystem.LastSize.y}");
                    if (!ok) { PlotFinish(); return; }
                    NextPlotStage(4);
                    return;
                }
                case 4: // UI state: Zones menu with the Architecte tab + the size picker
                {
                    if (!PlotUiState("zones_tab_picker")) return;
                    m_PlotPrefabExistedBefore = PlotPrefabFactory.Exists(w, d);
                    if (!PlotUi.Pick(w, d)) { m_Result.Step("plot.pick", false, $"Pick({w},{d}) refused"); PlotFinish(); return; }
                    NextPlotStage(5);
                    return;
                }
                case 5: // the picked size → prefab created → the vanilla object tool places it
                {
                    var placing = PlotUi.IsPlacingPlots(out var size);
                    if (!placing || size.x != w || size.y != d)
                    {
                        if (m_PlotStageFrames % 120 == 0) AutoTestResult.Info($"plot: waiting for the object tool: flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}'");
                        if (m_PlotStageFrames > PlotUISystem.PrepareTimeoutFrames + 60) { m_Result.Step("plot.activateTool", false, $"no object tool with the {w}x{d} plot after {m_PlotStageFrames} frames (flow {PlotUi.Flow}, message '{PlotUi.MessageKey}')"); PlotFinish(); }
                        return;
                    }
                    var objectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
                    m_PlotPrefab = objectTool.prefab as BuildingPrefab;
                    m_PrefabSystem.TryGetEntity(m_PlotPrefab, out m_PlotPrefabEntity);
                    m_Result.Step("plot.prefab", m_PlotPrefab != null && m_PlotPrefab.name == PlotPrefabFactory.PrefabName(w, d),
                        $"'{m_PlotPrefab?.name}' ({(m_PlotPrefabExistedBefore ? "existed (boot list)" : "created on request")}); {PlotPrefabFactory.Count} plot prefab(s)");
                    CheckPlotPrefabInit(w, d);
                    m_Result.Step("plot.activateTool", PlotUi.Flow == PlotFlow.Placing && Tools.activeTool == objectTool,
                        $"via the picker after {m_PlotStageFrames} frame(s): active tool '{Tools.activeTool?.toolID}', object tool prefab '{objectTool.prefab?.name}', mode {objectTool.mode}, flow {PlotUi.Flow}");
                    NextPlotStage(m_PlotObstacle != Entity.Null ? 6 : 7);
                    return;
                }
                case 6: // cursor over a non-growable building: the preview must carry an Error (red)
                {
                    var t = EntityManager.GetComponentData<Transform>(m_PlotObstacle);
                    if (m_PlotStageFrames == 1) SetPlotCamera(t.m_Position, m_PlotCamYaw, m_PlotCamZoom);
                    if (m_PlotStageFrames < 30) return;
                    InjectCursor(t.m_Position, false);
                    if (m_PlotStageFrames < 75) return;
                    var temp = FindPlotTemp(m_PlotPrefabEntity, out var tt, out var error);
                    m_Result.Step("plot.invalidPreview", temp != Entity.Null && error,
                        temp == Entity.Null ? $"no preview under the cursor ({CursorDiag()})"
                        : $"preview over '{PrefabName(m_PlotObstacle)}' at ({tt.m_Position.x:0.0},{tt.m_Position.z:0.0}): Error={error} ({CursorDiag()})");
                    NextPlotStage(7);
                    return;
                }
                case 7: // cursor near the free lot, off the lot centre: snapping must pull it to the road side
                {
                    if (m_PlotStageFrames == 1) SetPlotCamera(m_PlotTarget.m_Position, m_PlotCamYaw, m_PlotCamZoom);
                    if (m_PlotStageFrames < 30) return;
                    var fwd = math.rotate(m_PlotTarget.m_Rotation, new float3(0, 0, 1));
                    var right = math.rotate(m_PlotTarget.m_Rotation, new float3(1, 0, 0));
                    m_PlotAim = m_PlotTarget.m_Position - fwd * 3f + right * 1.5f; // 3 m further from the road, 1.5 m sideways
                    InjectCursor(m_PlotAim, false);
                    if (m_PlotStageFrames < 90) return;
                    var temp = FindPlotTemp(m_PlotPrefabEntity, out var tt, out var error);
                    if (temp == Entity.Null)
                    {
                        if (m_PlotStageFrames < 300) return;
                        m_Result.Step("plot.preview", false, $"no preview after {m_PlotStageFrames} frames ({CursorDiag()})");
                        PlotFinish();
                        return;
                    }
                    m_PlotPreview = tt;
                    var delta = tt.m_Position - m_PlotTarget.m_Position;
                    var depthOff = math.dot(delta, fwd);
                    var sideOff = math.dot(delta, right);
                    var facing = math.dot(math.rotate(tt.m_Rotation, new float3(0, 0, 1)), fwd);
                    // Snapped to the road side: the preview's front edge runs along the nearest road (parallel to its
                    // tangent, within the road's half width + a margin), whatever the zone block under the cursor did. On a curved
                    // road the tangent at the nearest point differs a few degrees from where the tool snapped (seen: 0.989 on Orchard Street).
                    var pf = math.rotate(tt.m_Rotation, new float3(0, 0, 1));
                    var pr = math.rotate(tt.m_Rotation, new float3(1, 0, 0));
                    var front = tt.m_Position + pf * (d * 4f);
                    var bestI = -1; var bestD = float.MaxValue;
                    for (var i = 0; i < m_RoadPoints.Count; i++) { var dd = math.distance(m_RoadPoints[i].xz, front.xz); if (dd < bestD) { bestD = dd; bestI = i; } }
                    var along = bestI >= 0 ? math.abs(math.dot(pr.xz, math.normalizesafe(m_RoadTangents[bestI].xz))) : 0f;
                    var cursorMove = math.distance(tt.m_Position.xz, m_PlotAim.xz);
                    m_Result.Step("plot.snap", bestD < 14f && along > 0.98f && !error && cursorMove > 0.5f,
                        $"{w}x{d} plot; cursor 3.0 m deeper / 1.5 m sideways of the zone-lot centre; preview front centre {bestD:0.00} m from the nearest road centreline, parallel to it dot={along:0.0000}, moved {cursorMove:0.00} m from the cursor point by snapping; " +
                        $"vs the zone lot: depth offset {depthOff:0.00} m, side offset {sideOff:0.00} m, facing dot={facing:0.0000}; Error={error}");
                    NextPlotStage(8);
                    return;
                }
                case 8: // UI state: the object tool's plot preview with the placing card
                {
                    InjectCursor(m_PlotAim, false);
                    if (!PlotUiState("placing_overlay")) return;
                    NextPlotStage(9);
                    return;
                }
                case 9: // synthetic left click = the vanilla apply
                {
                    if (m_PlotStageFrames == 1) { InjectCursor(m_PlotAim, false); return; }
                    if (m_PlotStageFrames == 20) { InjectMouse(m_PlotCursor, true); return; }
                    if (m_PlotStageFrames == 21) { InjectMouse(m_PlotCursor, false); return; }
                    if (m_PlotStageFrames < 21) return;
                    m_Plot = FindLivePlot(m_PlotPreview.m_Position, 2f);
                    if (m_Plot == Entity.Null)
                    {
                        if (m_PlotStageFrames == 80 || m_PlotStageFrames == 140) { InjectMouse(m_PlotCursor, true); return; }
                        if (m_PlotStageFrames == 81 || m_PlotStageFrames == 141) { InjectMouse(m_PlotCursor, false); return; }
                        if (m_PlotStageFrames < 220) return;
                        m_Result.Step("plot.click", false, $"no plot after 3 synthetic clicks ({CursorDiag()}); placing it through a creation definition at the previewed transform instead");
                        LotSpawner.CreateDefinition(EntityManager, m_PlotPrefabEntity, m_PlotPreview.m_Position, m_PlotPreview.m_Rotation, 4711, construction: false);
                        NextPlotStage(10);
                        return;
                    }
                    m_Result.Step("plot.click", true, $"placed by the object tool {m_PlotStageFrames} frame(s) into the click stage: {PlotSystem.Describe(EntityManager, m_Plot)} (flow {PlotUi.Flow}, placed {PlotSystem.PlacedCount})");
                    NextPlotStage(10);
                    return;
                }
                case 10: // checks on the placed plot; placing ended and the plot opened in the editor
                {
                    if (m_Plot == Entity.Null) m_Plot = FindLivePlot(m_PlotPreview.m_Position, 2f);
                    if (m_Plot == Entity.Null) { if (m_PlotStageFrames > 120) { m_Result.Step("plot.placed", false, "no plot entity"); PlotFinish(); } return; }
                    var roadEdge = EntityManager.GetComponentData<Building>(m_Plot).m_RoadEdge;
                    var id = PlotSystem.DraftIdOf(EntityManager, m_Plot);
                    if ((roadEdge == Entity.Null || string.IsNullOrEmpty(id)) && m_PlotStageFrames < 180) return;
                    m_PlotPlaced = EntityManager.GetComponentData<Transform>(m_Plot);
                    var p = EntityManager.GetComponentData<ArchitectePlot>(m_Plot);
                    var draft = PlotDrafts.Get(id);
                    var dist = math.distance(m_PlotPlaced.m_Position, m_PlotPreview.m_Position);
                    var renters = EntityManager.HasBuffer<Renter>(m_Plot);
                    m_Result.Step("plot.placed", p.Width == w && p.Depth == d && draft != null && draft.Width == w && draft.Depth == d && dist < 0.05f && !renters,
                        $"{PlotSystem.Describe(EntityManager, m_Plot)}; {dist:0.000} m from the preview; draft {(draft == null ? "MISSING" : $"{draft.Width}x{draft.Depth} '{draft.Name}'")}; Renter buffer={renters}");
                    m_Result.Step("plot.defaultDraft", draft != null && draft.Zone == ZoneKind.Residential && draft.Density == Density.High && draft.StyleId == "vanilla"
                                                       && draft.LayoutMode == LayoutMode.Auto && draft.GeneratorVersion == BuildingConfig.CurrentGeneratorVersion,
                        draft == null ? "no draft" : $"{draft.Zone}/{draft.Density} style '{draft.StyleId}' layout {draft.LayoutMode} generator v{draft.GeneratorVersion} seed {draft.Seed} (last choices: Residential/High vanilla)");
                    if (m_PlotGrowables.Count > 0)
                    {
                        var left = m_PlotGrowables.Count(g => EntityManager.Exists(g) && !EntityManager.HasComponent<Deleted>(g));
                        m_Result.Step("plot.replacedGrowables", left == 0, $"{m_PlotGrowables.Count - left}/{m_PlotGrowables.Count} growable(s) under the plot removed by the object tool");
                    }
                    m_Result.Step("plot.roadEdge", roadEdge != Entity.Null, $"Building.m_RoadEdge={(roadEdge == Entity.Null ? "none" : $"{roadEdge.Index}:{roadEdge.Version}")} after {m_PlotStageFrames} frames (RoadConnectionSystem, 8.4 m)");
                    var mainUi = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                    var editorDraft = mainUi.CurrentDraft;
                    m_Result.Step("plot.autoOpenEditor", PlotUi.AutoOpened == m_Plot && PlotSystem.EditingPlot == m_Plot && mainUi.IsPanelOpen && PlotUi.Flow == PlotFlow.Closed
                                                         && Tools.activeTool is DefaultToolSystem && editorDraft.Width == w && editorDraft.Depth == d,
                        $"after placing: auto-opened plot {PlotUi.AutoOpened.Index}:{PlotUi.AutoOpened.Version} (placed {m_Plot.Index}:{m_Plot.Version}), editing {PlotSystem.EditingPlot.Index}, panel open={mainUi.IsPanelOpen}, " +
                        $"flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}', editor draft {editorDraft.Width}x{editorDraft.Depth} '{editorDraft.Name}'");
                    NextPlotStage(30);
                    return;
                }
                case 30: // UI state: the editor opened by itself on the new plot
                {
                    if (!PlotUiState("editor_auto_opened")) return;
                    NextPlotStage(11);
                    return;
                }
                case 11: // close the auto-opened editor, reopen the picker, pick the small size, Escape in the object tool (= the default tool) → back to the picker; Close
                {
                    if (m_PlotStageFrames == 1)
                    {
                        World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
                        if (!PlotPicker.Open()) AutoTestResult.Info("plot: the picker did not reopen (tile not registered?)");
                        m_PlotEscFrame = 0;
                        return;
                    }
                    if (m_PlotStageFrames == 10)
                    {
                        if (!PlotUi.Pick(sw, sd)) m_Result.Step("plot.smallPicked", false, $"Pick({sw},{sd}) refused (flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}')");
                        return;
                    }
                    if (m_PlotStageFrames < 10) return;
                    if (m_PlotEscFrame == 0)
                    {
                        if (!(PlotUi.IsPlacingPlots(out var s2) && s2.x == sw && s2.y == sd))
                        {
                            if (m_PlotStageFrames < PlotUISystem.PrepareTimeoutFrames + 80) return;
                            m_Result.Step("plot.smallPicked", false, $"no object tool with the {sw}x{sd} plot (flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}')");
                            PlotFinish();
                            return;
                        }
                        var objectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
                        var smallPrefab = objectTool.prefab as BuildingPrefab;
                        m_Result.Step("plot.smallPicked", smallPrefab != null && smallPrefab.name == PlotPrefabFactory.PrefabName(sw, sd) && PlotUISystem.LastSize.x == sw && PlotUISystem.LastSize.y == sd,
                            $"placing '{smallPrefab?.name}' (flow {PlotUi.Flow}); remembered size {PlotUISystem.LastSize.x}x{PlotUISystem.LastSize.y}");
                        Tools.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>(); // Escape
                        m_PlotEscFrame = m_PlotStageFrames;
                        return;
                    }
                    if (m_PlotStageFrames < m_PlotEscFrame + 10) return;
                    var back = Tools.activeTool == PlotPicker && PlotUi.Flow == PlotFlow.Picking;
                    m_Result.Step("plot.escapeBackToPicker", back, $"after leaving the object tool: active '{Tools.activeTool?.toolID}', flow {PlotUi.Flow}, last size {PlotUISystem.LastSize.x}x{PlotUISystem.LastSize.y}");
                    PlotUi.Close(); // the picker's close
                    NextPlotStage(12);
                    return;
                }
                case 12: // Close shuts the picker for good; the small plot goes on its site
                {
                    if (m_PlotStageFrames < 30) return;
                    if (m_PlotStageFrames == 30)
                    {
                        var closed = PlotUi.Flow == PlotFlow.Closed && Tools.activeTool is DefaultToolSystem;
                        m_Result.Step("plot.closePicker", closed, $"after Close: flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}'");
                        m_PrefabSystem.TryGetEntity(PlotPrefabFactory.Request(sw, sd), out var smallEntity);
                        LotSpawner.CreateDefinition(EntityManager, smallEntity, m_PlotSmallSite.m_Position, m_PlotSmallSite.m_Rotation, 4713, construction: false);
                        return;
                    }
                    m_PlotSmall = FindLivePlot(m_PlotSmallSite.m_Position, 2f);
                    if (m_PlotSmall == Entity.Null || string.IsNullOrEmpty(PlotSystem.DraftIdOf(EntityManager, m_PlotSmall)))
                    {
                        if (m_PlotStageFrames > 200) { m_Result.Step("plot.smallPlaced", false, "small plot not created"); PlotFinish(); }
                        return;
                    }
                    var ds = PlotSystem.DraftOf(EntityManager, m_PlotSmall);
                    var ps = EntityManager.GetComponentData<ArchitectePlot>(m_PlotSmall);
                    m_PlotSmallPlaced = EntityManager.GetComponentData<Transform>(m_PlotSmall);
                    m_Result.Step("plot.smallPlaced", ps.Width == sw && ps.Depth == sd && ds != null && ds.Width == sw && ds.Depth == sd, $"{PlotSystem.Describe(EntityManager, m_PlotSmall)}; draft {(ds == null ? "MISSING" : $"{ds.Width}x{ds.Depth} {ds.Zone}/{ds.Density}")}");
                    if (ds != null)
                    {
                        m_PlotSmallDraftName = "AutoTest small plot " + DateTime.Now.ToString("HHmmss");
                        ds.Name = m_PlotSmallDraftName;
                        ds.Density = Density.Medium;
                        PlotSystem.SetDraft(EntityManager, m_PlotSmall, ds);
                    }
                    NextPlotStage(13);
                    return;
                }
                case 13: // a third plot, ordered built and bulldozed in the same frame: the order must fail, its design go away
                {
                    if (m_PlotStageFrames == 1)
                    {
                        m_PrefabSystem.TryGetEntity(PlotPrefabFactory.Request(sw, sd), out var smallEntity);
                        LotSpawner.CreateDefinition(EntityManager, smallEntity, m_Plot2Site.m_Position, m_Plot2Site.m_Rotation, 4712, construction: false);
                        return;
                    }
                    if (m_Plot2 == Entity.Null)
                    {
                        m_Plot2 = FindLivePlot(m_Plot2Site.m_Position, 2f);
                        if (m_Plot2 == Entity.Null) { if (m_PlotStageFrames > 120) { m_Result.Step("plot.bulldozeGuard", false, "third plot not created"); NextPlotStage(14); } return; }
                        if (string.IsNullOrEmpty(PlotSystem.DraftIdOf(EntityManager, m_Plot2))) { m_Plot2 = Entity.Null; return; } // PlotSystem sees it at ModificationEnd
                        m_PlotBulldozedBefore = PlotSystem.BulldozedCount;
                        var d2 = PlotSystem.DraftOf(EntityManager, m_Plot2);
                        if (d2 == null) { m_Result.Step("plot.bulldozeGuard", false, "third plot has no draft"); NextPlotStage(14); return; }
                        d2.Name = "AutoTest bulldozed plot " + DateTime.Now.ToString("HHmmss");
                        m_Plot2Order = PlotSystem.Build(EntityManager, m_Plot2, d2, "autotest-plot2", construction: false);
                        if (m_Plot2Order != null) { m_Plot2Order.OnFailed = (o, why) => m_Plot2Failed = true; m_Plot2Order.OnSpawned = o => m_Plot2Spawned = true; }
                        EntityManager.AddComponent<Deleted>(m_Plot2); // what the bulldozer does to a building
                        AutoTestResult.Info($"plot: third plot {m_Plot2.Index}:{m_Plot2.Version} ordered built (order {(m_Plot2Order != null ? "queued" : "REFUSED")}) and bulldozed in the same frame");
                        return;
                    }
                    if (!m_Plot2Failed && !m_Plot2Spawned && m_PlotStageFrames < LotSpawnSystem.RegistrationTimeoutFrames + 300) return;
                    var leftover = m_Plot2Order?.Prefab != null && m_Plot2Order.Prefab != Entity.Null ? FindBuilding(m_Plot2Order.Prefab, m_Plot2Site.m_Position, 3f) : Entity.Null;
                    var inLibrary = m_Plot2Order != null && DesignLibrary.Instance != null && DesignLibrary.Instance.Contains(m_Plot2Order.ConfigId);
                    m_Result.Step("plot.bulldozeGuard", m_Plot2Order != null && m_Plot2Failed && !m_Plot2Spawned && leftover == Entity.Null && PlotSystem.BulldozedCount == m_PlotBulldozedBefore + 1,
                        $"order failed={m_Plot2Failed} ('{m_Plot2Order?.Problem}'), spawned={m_Plot2Spawned}, building at the spot={(leftover != Entity.Null)}, bulldozed plots counted {m_PlotBulldozedBefore}->{PlotSystem.BulldozedCount}, drafts {PlotDrafts.Count}");
                    m_Result.Step("plot.failedBuildNoClutter", m_Plot2Order != null && m_Plot2Order.DesignDeleted && !inLibrary,
                        $"design {m_Plot2Order?.ConfigId} saved for the failed order: deleted again={m_Plot2Order?.DesignDeleted}, still in the library={inLibrary}");
                    NextPlotStage(14);
                    return;
                }
                case 14: // the editor path on the big plot: open, edit as the panel does, debounced write-back
                {
                    var ui = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                    if (m_PlotStageFrames == 1)
                    {
                        var opened = PlotSystem.OpenInEditor(World, m_Plot);
                        var cur = ui.CurrentDraft;
                        m_PlotDraftId = PlotSystem.DraftIdOf(EntityManager, m_Plot);
                        m_PlotDraftName = "AutoTest plot " + DateTime.Now.ToString("HHmmss");
                        cur.Name = m_PlotDraftName;
                        cur.Density = Density.Medium; // the build: residential medium (renters move in quickly)
                        // Optional screenshot edits (autotest.json plotEdit*): style, zone, floor range.
                        if (!string.IsNullOrEmpty(m_Options.PlotEditStyle)) cur.StyleId = m_Options.PlotEditStyle;
                        if (!string.IsNullOrEmpty(m_Options.PlotEditZone) && Enum.TryParse<ZoneKind>(m_Options.PlotEditZone, true, out var editZone)) cur.Zone = editZone;
                        if (m_Options.PlotEditMinFloors > 0 && m_Options.PlotEditMaxFloors >= m_Options.PlotEditMinFloors) { cur.MinFloors = m_Options.PlotEditMinFloors; cur.MaxFloors = m_Options.PlotEditMaxFloors; }
                        ui.ApplyUiEditForTest(cur); // the panel's SetDraft trigger
                        AutoTestResult.Info($"plot: opened in the editor={opened}, panel open={ui.IsPanelOpen}; edited name/density through SetDraft");
                        return;
                    }
                    if (m_PlotStageFrames == 3)
                    {
                        var early = PlotDrafts.Get(m_PlotDraftId);
                        AutoTestResult.Info($"plot: 2 frames after the edit the plot's draft is '{early?.Name}' (write-back is debounced: {PlotUISystem.WriteBackFrames} frames)");
                        return;
                    }
                    if (m_PlotStageFrames < PlotUISystem.WriteBackFrames + 10) return;
                    var stored = PlotDrafts.Get(m_PlotDraftId);
                    var s = PlotUi;
                    m_Result.Step("plot.editorWriteBack", stored != null && stored.Name == m_PlotDraftName && stored.Density == Density.Medium && PlotSystem.EditingPlot == m_Plot && s.WriteBacks > 0,
                        $"plot draft after {m_PlotStageFrames} frames: '{stored?.Name}' {stored?.Zone}/{stored?.Density}; editing plot {PlotSystem.EditingPlot.Index}; write-backs {s.WriteBacks}");
                    NextPlotStage(15);
                    return;
                }
                case 15: // UI state: the panel in plot mode
                {
                    if (m_PlotEditorSettingsShot == 0) { if (!PlotUiState("plot_editor")) return; m_PlotEditorSettingsShot = 1; return; }
                    if (m_PlotEditorSettingsShot == 1) { if (!PlotUiState("plot_editor_settings")) return; m_PlotEditorSettingsShot = 2; }
                    var ui = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                    // Size lock: an edit with another size is not written to the plot.
                    var wrong = ui.CurrentDraft;
                    wrong.Width = Math.Max(1, w - 1);
                    ui.ApplyUiEditForTest(wrong);
                    NextPlotStage(16);
                    return;
                }
                case 16:
                {
                    if (m_PlotStageFrames < PlotUISystem.WriteBackFrames + 10) return;
                    var ui = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                    var stored = PlotDrafts.Get(m_PlotDraftId);
                    m_Result.Step("plot.sizeLocked", stored != null && stored.Width == w && stored.Depth == d && stored.Name == m_PlotDraftName, $"after an edit to {Math.Max(1, w - 1)}x{d}: plot draft {stored?.Width}x{stored?.Depth} '{stored?.Name}'");
                    ui.SetPanelOpenForTest(false); // closing ends plot editing, edits stay
                    var ended = PlotSystem.EditingPlot == Entity.Null;
                    var reopened = PlotSystem.OpenInEditor(World, m_Plot);
                    var cur = ui.CurrentDraft;
                    m_Result.Step("plot.reopenKeepsEdits", ended && reopened && cur.Name == m_PlotDraftName && cur.Density == Density.Medium && cur.Width == w && cur.Depth == d,
                        $"close ended editing={ended}; reopened={reopened}: editor draft '{cur.Name}' {cur.Width}x{cur.Depth} {cur.Zone}/{cur.Density}");
                    ui.SetPanelOpenForTest(false);
                    m_PlotCamHold = false;
                    m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotShots";
                    AddBuildingShots("plot", m_Plot);
                    AddBuildingShots("plotsmall", m_PlotSmall);
                    Enter(Phase.Shots); // then the save + reload (TickShots → StartSave), then PlotAfterReload
                    return;
                }
            }
        }

        private bool m_PlotPrefabExistedBefore;
        private int m_PlotEscFrame;

        private bool CheckZonesTab(out string detail)
        {
            if (PlotTiles.Tile == null || PlotTiles.Category == null || PlotTiles.ZonesMenu == null) { detail = $"not registered: tile={PlotTiles.Tile != null} category={PlotTiles.Category != null} zones menu={PlotTiles.ZonesMenu?.name ?? "null"}"; return false; }
            var gotCat = m_PrefabSystem.TryGetEntity(PlotTiles.Category, out var cat);
            var gotTile = m_PrefabSystem.TryGetEntity(PlotTiles.Tile, out var tile);
            var gotMenu = m_PrefabSystem.TryGetEntity(PlotTiles.ZonesMenu, out var menu);
            var catData = gotCat && EntityManager.HasComponent<UIAssetCategoryData>(cat) ? EntityManager.GetComponentData<UIAssetCategoryData>(cat).m_Menu : Entity.Null;
            var tileGroup = gotTile && EntityManager.HasComponent<UIObjectData>(tile) ? EntityManager.GetComponentData<UIObjectData>(tile).m_Group : Entity.Null;
            var inMenu = false;
            if (gotMenu && EntityManager.HasBuffer<UIGroupElement>(menu))
                foreach (var el in EntityManager.GetBuffer<UIGroupElement>(menu, true)) if (el.m_Prefab == cat) inMenu = true;
            var catLocked = gotCat && EntityManager.HasComponent<Locked>(cat) && EntityManager.IsComponentEnabled<Locked>(cat);
            var tileLocked = gotTile && EntityManager.HasComponent<Locked>(tile) && EntityManager.IsComponentEnabled<Locked>(tile);
            detail = $"category '{PlotTiles.CategoryName}' in menu '{PlotTiles.ZonesMenu.name}': data menu ok={catData == menu && menu != Entity.Null}, listed in the menu={inMenu}, locked={catLocked}; tile '{PlotTiles.TileName}' group ok={tileGroup == cat && cat != Entity.Null}, locked={tileLocked}; icon {PlotTiles.IconUrl}";
            return gotCat && gotTile && gotMenu && catData == menu && inMenu && tileGroup == cat && !catLocked && !tileLocked;
        }

        private void CheckPlotPrefabInit(int w, int d)
        {
            var e = m_PlotPrefabEntity;
            var ok0 = e != Entity.Null && EntityManager.HasComponent<BuildingData>(e) && EntityManager.HasComponent<PlaceableObjectData>(e) && EntityManager.HasComponent<ObjectGeometryData>(e);
            if (!ok0) { m_Result.Step("plot.prefabInit", false, "prefab entity not initialised"); return; }
            var bd = EntityManager.GetComponentData<BuildingData>(e);
            var pod = EntityManager.GetComponentData<PlaceableObjectData>(e);
            var geo = EntityManager.GetComponentData<ObjectGeometryData>(e);
            var props = EntityManager.HasComponent<BuildingPropertyData>(e);
            var spawnable = EntityManager.HasComponent<SpawnableBuildingData>(e);
            var tagged = PlotPrefabFactory.TryGetSize(EntityManager, e, out var size);
            var ok = bd.m_LotSize.x == w && bd.m_LotSize.y == d && !props && !spawnable && tagged && size.x == w && size.y == d && (bd.m_Flags & Game.Prefabs.BuildingFlags.CanBeRoadSide) != 0 && (pod.m_Flags & PlacementFlags.RoadSide) != 0;
            m_Result.Step("plot.prefabInit", ok, $"lot {bd.m_LotSize.x}x{bd.m_LotSize.y}, BuildingFlags {bd.m_Flags}, PlacementFlags {pod.m_Flags}, cost {pod.m_ConstructionCost}, " +
                $"geometry {geo.m_Size} flags {geo.m_Flags}; BuildingPropertyData={props} SpawnableBuildingData={spawnable} ArchitectePlotData={(tagged ? $"{size.x}x{size.y}" : "missing")}");
        }

        /// <summary>Holds the UI visible for an external capture (plot_ui_ready.txt / plot_ui_ack.txt). True when done.</summary>
        private bool PlotUiState(string name)
        {
            if (m_Options.PlotUiHoldSeconds <= 0f) return true;
            var ready = Path.Combine(AutoTestOptions.OutputFolder, "plot_ui_ready.txt");
            var ack = Path.Combine(AutoTestOptions.OutputFolder, "plot_ui_ack.txt");
            if (!m_PlotUiWaiting)
            {
                m_PlotUiWaiting = true;
                m_PlotUiIndex++;
                m_PlotUiFrames = 0;
                m_PlotUiStart = Now;
                AutoTestCapture.SetUIVisible(true);
                m_RenderingSystem.hideOverlay = false;
                return false;
            }
            m_PlotUiFrames++;
            if (name.StartsWith("editor") || name.StartsWith("plot_editor"))
                ParkMouse(0.1f, 0.88f); // on the panel header: no world hover tooltip
            if (name.EndsWith("_settings") && m_PlotUiFrames < 85) AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs);
            if (m_PlotUiFrames < 90) return false; // the UI renders, meshes settle
            if (m_PlotUiFrames == 90)
            {
                m_PlotUiCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_ui{m_PlotUiIndex}_{name}.png"), keepUI: true);
                try { File.WriteAllText(ready, $"{m_PlotUiIndex} {name}"); } catch (Exception e) { AutoTestResult.Warn("plot: writing the UI ready file failed: " + e.Message); }
                return false;
            }
            if (m_PlotUiCapture != null)
            {
                if (!m_PlotUiCapture.Done) return false;
                if (m_PlotUiCapture.Ok) m_Result.File(Path.GetFileName(m_PlotUiCapture.Path));
                AutoTestResult.Info($"plot: UI state {m_PlotUiIndex} '{name}' captured in game: {(m_PlotUiCapture.Ok ? Path.GetFileName(m_PlotUiCapture.Path) : m_PlotUiCapture.Error)}");
                m_PlotUiCapture = null;
            }
            var acked = false;
            try { acked = File.Exists(ack) && File.ReadAllText(ack).Trim() == m_PlotUiIndex.ToString(); } catch { }
            if (!acked && Now - m_PlotUiStart < m_Options.PlotUiHoldSeconds) return false;
            m_PlotUiWaiting = false;
            AutoTestCapture.SetUIVisible(false);
            m_RenderingSystem.hideOverlay = true;
            AutoTestResult.Info($"plot: UI state {m_PlotUiIndex} '{name}' {(acked ? "captured externally" : "held without an external capture")} (flow {PlotUi.Flow}, active '{Tools.activeTool?.toolID}', panel open {World.GetOrCreateSystemManaged<ArchitecteUISystem>().IsPanelOpen})");
            m_Result.Fact("plotUi_" + name, acked ? "captured" : "not captured");
            return true;
        }

        private void PlotUiDone()
        {
            if (m_Options.PlotUiHoldSeconds <= 0f) return;
            try { File.WriteAllText(Path.Combine(AutoTestOptions.OutputFolder, "plot_ui_ready.txt"), "done"); } catch { }
        }

        // ------------------------------------------------------------------ sites

        private bool FindPlotSites(int w, int d, int sw, int sd)
        {
            CountBuildings(out var centre);
            var blocks = new List<(Entity e, float dist)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Block>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++) blocks.Add((es[i], math.distance(bs[i].m_Position.xz, centre)));
            blocks.Sort((a, b) => a.dist != b.dist ? a.dist.CompareTo(b.dist) : a.e.Index.CompareTo(b.e.Index));

            // The big plot: along a zone block's road front (the object tool snaps there), any width (it may span
            // neighbouring blocks), nothing but growables over its full depth (no roads, no other buildings, gentle
            // slope): the object tool replaces growables, nothing else.
            BuildObstacles();
            Transform big = default;
            Entity bigBlock = Entity.Null;
            var tried = 0;
            var hd = m_TerrainSystem.GetHeightData(true);
            string why = "";
            var reasons = new Dictionary<string, int>();
            foreach (var (e, _) in blocks)
            {
                if (++tried > 3000) break;
                var b = EntityManager.GetComponentData<Block>(e);
                if (b.m_Size.y < 2) continue;
                for (var x0 = 0; x0 + w <= math.max(b.m_Size.x, w); x0 += 2)
                {
                    var t = LotSpawner.LotTransform(b, x0, w, d, ref hd);
                    if (AreaBlocked(t, w, d, out why) || TooSteep(t, w, d, ref hd, out why))
                    {
                        var k = why.StartsWith("non-growable") ? "non-growable" : why;
                        reasons[k] = reasons.TryGetValue(k, out var n) ? n + 1 : 1;
                        continue;
                    }
                    big = t;
                    bigBlock = e;
                    m_PlotGrowables = GrowablesIn(t, w, d);
                    break;
                }
                if (bigBlock != Entity.Null) break;
            }
            if (bigBlock == Entity.Null) { m_Result.Step("plot.site", false, $"no {w}x{d} site clear of roads and non-growables in {tried} block(s): {string.Join(", ", reasons.Select(kv => $"{kv.Key} x{kv.Value}"))}"); return false; }
            m_PlotTarget = big;

            // Small sites on other blocks, away from the big plot.
            var small = new List<Transform>();
            var bigR = math.length(new float2(w, d) * 4f);
            foreach (var (e, _) in blocks)
            {
                if (small.Count >= 3) break;
                if (e == bigBlock) continue;
                var b = EntityManager.GetComponentData<Block>(e);
                if (b.m_Size.x < sw || b.m_Size.y < sd) continue;
                for (var x0 = 0; x0 + sw <= b.m_Size.x; x0++)
                {
                    var lot = LotAnalyzer.PickSite(EntityManager, e, x0, sw, sd);
                    if (lot == null || !lot.Selection.CanBuild || lot.Others > 0 || lot.Growables.Count > 0) continue;
                    var t = LotSpawner.LotTransform(b, x0, sw, sd, ref hd);
                    if (math.distance(t.m_Position.xz, big.m_Position.xz) < bigR + 40f) continue;
                    if (small.Any(o => math.distance(o.m_Position.xz, t.m_Position.xz) < 60f)) continue;
                    if (AreaBlocked(t, sw, sd, out _)) continue;
                    small.Add(t);
                    break;
                }
            }
            if (small.Count < 2) { m_Result.Step("plot.site", false, $"{small.Count} free {sw}x{sd} site(s) for the small plots (need 2)"); return false; }
            m_PlotSmallSite = small[0];
            m_Plot2Site = small[1];
            m_Plot3Site = small.Count > 2 ? small[2] : default;
            m_HavePlot3Site = small.Count > 2;

            var fwd = math.rotate(m_PlotTarget.m_Rotation, new float3(0, 0, 1));
            m_PlotCamYaw = math.degrees(math.atan2(-fwd.x, -fwd.z)) - 25f;
            m_PlotCamZoom = math.clamp(math.max(w, d) * 8f * 2.2f + 40f, 90f, 320f);
            SetPlotCamera(m_PlotTarget.m_Position, m_PlotCamYaw, m_PlotCamZoom);

            // Nearest finished non-growable, non-plot building with a lot (service building, signature, ...).
            var best = float.MaxValue;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>(), ComponentType.ReadOnly<ArchitectePlot>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++)
                {
                    var p = refs[i].m_Prefab;
                    if (EntityManager.HasComponent<SpawnableBuildingData>(p) || !EntityManager.HasComponent<BuildingData>(p)) continue;
                    var lot = EntityManager.GetComponentData<BuildingData>(p).m_LotSize;
                    if (lot.x < 2 || lot.y < 2) continue;
                    var dist = math.distance(ts[i].m_Position.xz, m_PlotTarget.m_Position.xz);
                    if (dist < best && dist > bigR + 30f) { best = dist; m_PlotObstacle = es[i]; }
                }
            m_Result.Step("plot.site", true, $"big {w}x{d} at ({big.m_Position.x:0.0},{big.m_Position.y:0.0},{big.m_Position.z:0.0}) on block {bigBlock.Index}, {m_PlotGrowables.Count} growable(s) to replace; small {sw}x{sd} at ({m_PlotSmallSite.m_Position.x:0},{m_PlotSmallSite.m_Position.z:0}), bulldoze test at ({m_Plot2Site.m_Position.x:0},{m_Plot2Site.m_Position.z:0}); " +
                $"red-check building: {(m_PlotObstacle == Entity.Null ? "none" : $"'{PrefabName(m_PlotObstacle)}' {best:0} m away")}");
            return true;
        }

        /// <summary>Is a point within the W x D lot at t (shrunk by margin metres)?</summary>
        private static bool InLot(Transform t, int w, int d, float3 p, float margin)
        {
            var local = math.mul(math.inverse(t.m_Rotation), p - t.m_Position);
            return math.abs(local.x) < w * 4f - margin && math.abs(local.z) < d * 4f - margin;
        }

        private List<float3> m_RoadPoints;
        private List<float3> m_RoadTangents;
        private List<(float3 pos, int2 lot, string name)> m_Solid;

        /// <summary>Sample points of every road (not building sub-nets) and every non-growable top-level building.</summary>
        private void BuildObstacles()
        {
            m_RoadPoints = new List<float3>();
            m_RoadTangents = new List<float3>();
            m_Solid = new List<(float3, int2, string)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } }))
            using (var curves = q.ToComponentDataArray<Curve>(Allocator.Temp))
                foreach (var c in curves)
                {
                    var n = math.clamp((int)(c.m_Length / 4f), 2, 64);
                    for (var i = 0; i <= n; i++)
                    {
                        m_RoadPoints.Add(MathUtils.Position(c.m_Bezier, i / (float)n));
                        m_RoadTangents.Add(math.normalizesafe(MathUtils.Tangent(c.m_Bezier, i / (float)n)));
                    }
                }
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } }))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < ts.Length; i++)
                {
                    if (EntityManager.HasComponent<SpawnableBuildingData>(refs[i].m_Prefab)) continue;
                    var lot = EntityManager.HasComponent<BuildingData>(refs[i].m_Prefab) ? EntityManager.GetComponentData<BuildingData>(refs[i].m_Prefab).m_LotSize : new int2(1, 1);
                    m_Solid.Add((ts[i].m_Position, lot, m_PrefabSystem.GetPrefabName(refs[i].m_Prefab)));
                }
        }

        /// <summary>Roads (not building sub-nets) or non-growable buildings inside the lot.</summary>
        private bool AreaBlocked(Transform t, int w, int d, out string why)
        {
            why = "";
            if (m_RoadPoints == null) BuildObstacles();
            var r = math.length(new float2(w, d) * 4f) + 2f;
            foreach (var p in m_RoadPoints)
                if (math.distancesq(p.xz, t.m_Position.xz) < r * r && InLot(t, w, d, p, 1f)) { why = "a road crosses it"; return true; }
            foreach (var (pos, lot, name) in m_Solid)
                if (math.distance(pos.xz, t.m_Position.xz) < r + math.length(new float2(lot) * 4f) && InLot(t, w + lot.x + 1, d + lot.y + 1, pos, 0f)) { why = $"non-growable '{name}'"; return true; }
            return false;
        }

        /// <summary>More than 4 m of height difference over the lot.</summary>
        private static bool TooSteep(Transform t, int w, int d, ref Game.Simulation.TerrainHeightData hd, out string why)
        {
            why = "";
            if (!hd.isCreated) return false;
            float lo = float.MaxValue, hi = float.MinValue;
            for (var i = 0; i <= 2; i++)
                for (var j = 0; j <= 2; j++)
                {
                    var local = new float3((i - 1) * w * 4f, 0, (j - 1) * d * 4f);
                    var h = Game.Simulation.TerrainUtils.SampleHeight(ref hd, t.m_Position + math.rotate(t.m_Rotation, local));
                    lo = math.min(lo, h); hi = math.max(hi, h);
                }
            if (hi - lo <= 4f) return false;
            why = "too steep";
            return true;
        }

        private List<Entity> GrowablesIn(Transform t, int w, int d)
        {
            var list = new List<Entity>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++)
                    if (EntityManager.HasComponent<SpawnableBuildingData>(refs[i].m_Prefab) && InLot(t, w, d, ts[i].m_Position, 2f)) list.Add(es[i]);
            return list;
        }

        // ------------------------------------------------------------------ after the reload

        private void TickPlotAfterReload()
        {
            m_PlotStageFrames++;
            int w = m_Options.PlotWidth, d = m_Options.PlotDepth;
            int sw = m_Options.PlotSmallWidth, sd = m_Options.PlotSmallDepth;
            switch (m_PlotStage)
            {
                case 0: // both plots and their drafts are back; the save carried their sizes
                {
                    if (m_PhaseFrames < 60) return;
                    var plots = LivePlots();
                    if (m_Options.PlotCheckOnly) { PlotCheckSaved(plots); return; }
                    m_Plot = FindLivePlot(m_PlotPlaced.m_Position, 0.5f);
                    m_PlotSmall = FindLivePlot(m_PlotSmallPlaced.m_Position, 0.5f);
                    if (m_Plot == Entity.Null) { m_Result.Step("plot.reload", false, $"no plot at the placed position after the reload; {plots.Count} plot(s) in the city"); PlotFinish(); return; }
                    var t = EntityManager.GetComponentData<Transform>(m_Plot);
                    var prefab = EntityManager.GetComponentData<PrefabRef>(m_Plot).m_Prefab;
                    var real = EntityManager.HasComponent<PrefabData>(prefab) && EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0;
                    var id = PlotSystem.DraftIdOf(EntityManager, m_Plot);
                    var draft = PlotDrafts.Get(id);
                    var smallDraft = m_PlotSmall != Entity.Null ? PlotSystem.DraftOf(EntityManager, m_PlotSmall) : null;
                    var same = math.distance(t.m_Position, m_PlotPlaced.m_Position) < 0.01f && math.abs(math.dot(t.m_Rotation.value, m_PlotPlaced.m_Rotation.value)) > 0.99999f;
                    m_Result.Step("plot.reload", plots.Count == 2 && real && same && id == m_PlotDraftId && draft != null && draft.Name == m_PlotDraftName && draft.Density == Density.Medium && smallDraft != null && smallDraft.Name == m_PlotSmallDraftName,
                        $"{plots.Count} plot(s) (want 2: the bulldozed one stays gone); {PlotSystem.Describe(EntityManager, m_Plot)}; prefab '{m_PrefabSystem.GetPrefabName(prefab)}' {(real ? "real" : "PLACEHOLDER")}; same transform={same}; " +
                        $"draft id {(id == m_PlotDraftId ? "kept" : $"CHANGED '{m_PlotDraftId}' -> '{id}'")}, draft {(draft == null ? "MISSING" : $"'{draft.Name}' {draft.Zone}/{draft.Density}")}; small plot {(m_PlotSmall == Entity.Null ? "MISSING" : $"draft '{smallDraft?.Name}'")}; drafts in the city {PlotDrafts.Count}");
                    var saved = PlotSaveSystem.Parse(PlotSaveSystem.LastSavedSizes);
                    var loaded = PlotSaveSystem.LastLoadedSizes;
                    var bothSaved = saved.Contains(new int2(w, d)) && saved.Contains(new int2(sw, sd));
                    var bothLoaded = loaded.Contains(new int2(w, d)) && loaded.Contains(new int2(sw, sd));
                    m_Result.Step("plot.sizesInSave", bothSaved && bothLoaded && PlotSaveSystem.LastPlaceholderPlots == 0,
                        $"saved record [{PlotSaveSystem.LastSavedSizes}], read back [{PlotSaveSystem.Format(loaded)}], missing prefabs [{PlotSaveSystem.Format(PlotSaveSystem.LastMissingSizes)}], placeholder plots {PlotSaveSystem.LastPlaceholderPlots}");
                    if (draft == null) { PlotFinish(); return; }
                    Tools.selected = m_Plot; // what clicking the plot does
                    NextPlotStage(1);
                    return;
                }
                case 1: // the inspector section's "Design this plot" → the editor; its Build button
                {
                    var section = World.GetOrCreateSystemManaged<ArchitectePlotInfoSection>();
                    if (!section.IsVisible && m_PlotStageFrames < 120) return;
                    if (m_PlotStageFrames < 15) return;
                    var draft = PlotSystem.DraftOf(EntityManager, m_Plot);
                    var shown = section.IsVisible && section.Plot == m_Plot;
                    m_Result.Step("plot.infoSection", shown && section.Width == w && section.DraftName == draft.Name,
                        $"selected-info section visible={section.IsVisible} plot={section.Plot.Index} {section.Width}x{section.Depth} '{section.DraftName}' after {m_PlotStageFrames} frames");
                    var ui = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                    if (shown) section.EditSelected(); // the "Design this plot" button
                    else PlotSystem.OpenInEditor(World, m_Plot);
                    var cur = ui.CurrentDraft;
                    m_Result.Step("plot.openInEditor", ui.IsPanelOpen && cur.Name == draft.Name && cur.Width == w && cur.Depth == d && PlotSystem.EditingPlot == m_Plot,
                        $"via {(shown ? "the section button" : "PlotSystem.OpenInEditor (section not shown)")}: panel open={ui.IsPanelOpen}; editor draft '{cur.Name}' {cur.Width}x{cur.Depth}; editing plot {PlotSystem.EditingPlot.Index}; selection cleared={Tools.selected == Entity.Null}");
                    var ok = PlotUi.BuildEditing(); // the editor's Build button
                    m_PlotOrder = PlotUi.LastOrder;
                    m_Result.Step("plot.buildOrdered", ok && m_PlotOrder != null, m_PlotOrder == null ? $"Build refused (message '{PlotUi.MessageKey}')" : $"design {m_PlotOrder.ConfigId} '{m_PlotOrder.Name}' ordered on the plot by the editor's Build");
                    if (!ok || m_PlotOrder == null) { PlotFinish(); return; }
                    NextPlotStage(2);
                    return;
                }
                case 2: // registration → spawn on the plot
                {
                    if (m_PlotOrder.Problem != null) { m_Result.Step("plot.built", false, "order failed: " + m_PlotOrder.Problem); PlotFinish(); return; }
                    if (m_PlotBuilding == Entity.Null) m_PlotBuilding = FindDesignBuilding(m_PlotOrder.ConfigId, m_PlotPlaced.m_Position, 0.5f);
                    if (m_PlotBuilding == Entity.Null)
                    {
                        if (m_PlotStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300) { m_Result.Step("plot.built", false, $"no building after {m_PlotStageFrames} frames"); PlotFinish(); }
                        return;
                    }
                    var plotGone = !EntityManager.Exists(m_Plot) || EntityManager.HasComponent<Deleted>(m_Plot);
                    m_Result.Step("plot.built", CheckBuiltOnPlot(m_PlotBuilding, m_PlotPlaced, plotGone, out var detail), detail + $" after {m_PlotStageFrames} frames; panel open after the build={World.GetOrCreateSystemManaged<ArchitecteUISystem>().IsPanelOpen}");
                    FinishConstruction(m_PlotBuilding);
                    NextPlotStage(3);
                    return;
                }
                case 3: // the small plot through the editor too
                {
                    if (m_PlotStageFrames == 1)
                    {
                        if (m_PlotSmall == Entity.Null) { m_Result.Step("plot.smallBuilt", false, "no small plot after the reload"); NextPlotStage(5); return; }
                        var opened = PlotSystem.OpenInEditor(World, m_PlotSmall);
                        var ok = opened && PlotUi.BuildEditing();
                        m_PlotSmallOrder = PlotUi.LastOrder;
                        if (!ok) { m_Result.Step("plot.smallBuilt", false, $"opened={opened}, Build refused (message '{PlotUi.MessageKey}')"); NextPlotStage(5); }
                        return;
                    }
                    if (m_PlotSmallOrder.Problem != null) { m_Result.Step("plot.smallBuilt", false, "order failed: " + m_PlotSmallOrder.Problem); NextPlotStage(5); return; }
                    if (m_PlotSmallBuilding == Entity.Null) m_PlotSmallBuilding = FindDesignBuilding(m_PlotSmallOrder.ConfigId, m_PlotSmallPlaced.m_Position, 0.5f);
                    if (m_PlotSmallBuilding == Entity.Null)
                    {
                        if (m_PlotStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300) { m_Result.Step("plot.smallBuilt", false, $"no building after {m_PlotStageFrames} frames"); NextPlotStage(5); }
                        return;
                    }
                    var plotGone = !EntityManager.Exists(m_PlotSmall) || EntityManager.HasComponent<Deleted>(m_PlotSmall);
                    var cfg = DesignLibrary.Instance?.Get(m_PlotSmallOrder.ConfigId);
                    m_Result.Step("plot.smallBuilt", CheckBuiltOnPlot(m_PlotSmallBuilding, m_PlotSmallPlaced, plotGone, out var detail) && cfg != null && cfg.Name == m_PlotSmallDraftName && cfg.Width == sw && cfg.Depth == sd,
                        detail + $"; design '{cfg?.Name}' {cfg?.Width}x{cfg?.Depth}");
                    FinishConstruction(m_PlotSmallBuilding);
                    NextPlotStage(4);
                    return;
                }
                case 4: // Place existing on a new small plot: the small design (same size) is built on it, no new design
                {
                    if (m_PlotStageFrames == 1)
                    {
                        m_PrefabSystem.TryGetEntity(PlotPrefabFactory.Request(sw, sd), out var smallEntity);
                        LotSpawner.CreateDefinition(EntityManager, smallEntity, m_Plot2Site.m_Position, m_Plot2Site.m_Rotation, 4714, construction: false);
                        return;
                    }
                    if (m_PlotExisting == Entity.Null)
                    {
                        m_PlotExisting = FindLivePlot(m_Plot2Site.m_Position, 2f);
                        if (m_PlotExisting == Entity.Null || string.IsNullOrEmpty(PlotSystem.DraftIdOf(EntityManager, m_PlotExisting)))
                        {
                            m_PlotExisting = Entity.Null;
                            if (m_PlotStageFrames > 200) { m_Result.Step("plot.placeExisting", false, "plot not created"); NextPlotStage(5); }
                            return;
                        }
                        var designsBefore = DesignLibrary.Instance?.Designs.Count ?? 0;
                        var opened = PlotSystem.OpenInEditor(World, m_PlotExisting);
                        var ok = opened && PlotUi.BuildDesign(m_PlotSmallOrder.ConfigId); // a card of the plot's Place existing tab
                        m_PlotExistingOrder = PlotUi.LastOrder;
                        var designsAfter = DesignLibrary.Instance?.Designs.Count ?? 0;
                        AutoTestResult.Info($"plot: place existing ordered={ok}; library {designsBefore} -> {designsAfter} design(s)");
                        if (!ok || m_PlotExistingOrder == m_PlotSmallOrder) { m_Result.Step("plot.placeExisting", false, $"BuildDesign refused (message '{PlotUi.MessageKey}')"); NextPlotStage(5); }
                        return;
                    }
                    if (m_PlotExistingOrder.Problem != null) { m_Result.Step("plot.placeExisting", false, "order failed: " + m_PlotExistingOrder.Problem); NextPlotStage(5); return; }
                    if (m_PlotExistingBuilding == Entity.Null) m_PlotExistingBuilding = FindDesignBuilding(m_PlotSmallOrder.ConfigId, m_Plot2Site.m_Position, 1f);
                    if (m_PlotExistingBuilding == Entity.Null)
                    {
                        if (m_PlotStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300) { m_Result.Step("plot.placeExisting", false, $"no building after {m_PlotStageFrames} frames"); NextPlotStage(5); }
                        return;
                    }
                    var gone = !EntityManager.Exists(m_PlotExisting) || EntityManager.HasComponent<Deleted>(m_PlotExisting);
                    m_Result.Step("plot.placeExisting", gone && m_PlotExistingOrder.ConfigId == m_PlotSmallOrder.ConfigId && !m_PlotExistingOrder.DeleteDesignOnFail,
                        $"'{PrefabName(m_PlotExistingBuilding)}' built from the existing design {m_PlotExistingOrder.ConfigId} (no new design); plot gone={gone}");
                    NextPlotStage(m_HavePlot3Site ? 7 : 5);
                    return;
                }
                case 7: // the main panel's buttons: New building (PlotOpenPicker) and Place existing (PlotPlaceDesign)
                {
                    if (m_PlotStageFrames == 1)
                    {
                        var main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                        main.SetPanelOpen(true);
                        var ok = PlotUi.OpenPicker(); // what the panel's New building triggers
                        var tool = World.GetOrCreateSystemManaged<ToolSystem>().activeTool;
                        m_Result.Step("plot.panelNewBuilding", ok && tool == PlotPicker && !main.IsPanelOpen,
                            $"OpenPicker={ok}; active tool '{tool?.toolID}' (picker={tool == PlotPicker}); panel open={main.IsPanelOpen}");
                        PlotUi.Close();
                        return;
                    }
                    if (m_PlotStageFrames == 10)
                    {
                        var main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
                        main.SetPanelOpen(true);
                        m_PanelPlacedBefore = PlotSystem.PlacedCount;
                        m_PanelDefFrame = 0;
                        var ok = PlotUi.PlaceDesign(m_PlotSmallOrder.ConfigId); // the panel's Place existing on a library card
                        AutoTestResult.Info($"plot: panel Place existing '{m_PlotSmallOrder.ConfigId}' -> {ok}; panel open={main.IsPanelOpen}");
                        if (!ok) { m_Result.Step("plot.panelPlaceExisting", false, $"PlaceDesign refused (message '{PlotUi.MessageKey}')"); NextPlotStage(5); }
                        return;
                    }
                    if (m_PlotStageFrames < 10) return;
                    if (PlotSystem.PlacedCount == m_PanelPlacedBefore)
                    {
                        // Wait for the object tool with a plot of the design's size, then "click" one at the third site.
                        if (m_PanelDefFrame == 0)
                        {
                            if (!PlotUi.IsPlacingPlots(out var size))
                            {
                                if (m_PlotStageFrames > 600) { m_Result.Step("plot.panelPlaceExisting", false, $"no plot placing after {m_PlotStageFrames} frames (flow {PlotUi.Flow})"); PlotUi.Close(); NextPlotStage(5); }
                                return;
                            }
                            if (size.x != sw || size.y != sd) { m_Result.Step("plot.panelPlaceExisting", false, $"placing {size.x}x{size.y} plots, design is {sw}x{sd}"); PlotUi.Close(); NextPlotStage(5); return; }
                            m_PrefabSystem.TryGetEntity(PlotPrefabFactory.Request(sw, sd), out var pe);
                            LotSpawner.CreateDefinition(EntityManager, pe, m_Plot3Site.m_Position, m_Plot3Site.m_Rotation, 4715, construction: false);
                            m_PanelDefFrame = m_PlotStageFrames;
                            AutoTestResult.Info($"plot: panel Place existing: placing {size.x}x{size.y} plots; one created at ({m_Plot3Site.m_Position.x:0.0},{m_Plot3Site.m_Position.z:0.0})");
                            return;
                        }
                        if (m_PlotStageFrames - m_PanelDefFrame > 300) { m_Result.Step("plot.panelPlaceExisting", false, "the plot wasn't placed"); PlotUi.Close(); NextPlotStage(5); }
                        return;
                    }
                    if (m_PanelPlaceBuilding == Entity.Null) m_PanelPlaceBuilding = FindDesignBuilding(m_PlotSmallOrder.ConfigId, m_Plot3Site.m_Position, 1f);
                    if (m_PanelPlaceBuilding == Entity.Null)
                    {
                        if (m_PlotStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 900) { m_Result.Step("plot.panelPlaceExisting", false, $"no building after {m_PlotStageFrames} frames"); PlotUi.Close(); NextPlotStage(5); }
                        return;
                    }
                    var placing = PlotUi.IsPlacingPlots(out _);
                    var plotLeft = FindLivePlot(m_Plot3Site.m_Position, 2f);
                    m_Result.Step("plot.panelPlaceExisting", plotLeft == Entity.Null && EntityManager.HasComponent<UnderConstruction>(m_PanelPlaceBuilding),
                        $"'{PrefabName(m_PanelPlaceBuilding)}' built on the placed {sw}x{sd} plot (plot left={plotLeft != Entity.Null}, underConstruction={EntityManager.HasComponent<UnderConstruction>(m_PanelPlaceBuilding)}); still placing more copies={placing}");
                    PlotUi.Close();
                    FinishConstruction(m_PanelPlaceBuilding);
                    NextPlotStage(5);
                    return;
                }
                case 5: // simulate
                {
                    if (m_PlotStageFrames == 1)
                    {
                        m_SimSpeed = math.pow(2f, math.clamp(m_Options.PlotSpeed, 1, 3) - 1);
                        SimWindow(true);
                        m_PlotRunStart = m_PlotLastLog = Now;
                    }
                    if (!EntityManager.Exists(m_PlotBuilding) || EntityManager.HasComponent<Deleted>(m_PlotBuilding))
                    {
                        SimWindow(false);
                        m_Result.Step("plot.simulation", false, "the building vanished during the simulation");
                        PlotFinish();
                        return;
                    }
                    var elapsed = Now - m_PlotRunStart;
                    if (Now - m_PlotLastLog >= 30f) { m_PlotLastLog = Now; AutoTestResult.Info($"plot: {elapsed / 60f:0.0}/{m_Options.PlotMinutes:0.#} min: {DescribePlotBuilding(m_PlotBuilding)}"); }
                    if (elapsed < m_Options.PlotMinutes * 60f) return;
                    SimWindow(false);
                    m_SimSpeed = 1f;
                    var b = EntityManager.GetComponentData<Building>(m_PlotBuilding);
                    var condemned = EntityManager.HasComponent<Condemned>(m_PlotBuilding);
                    var renters = EntityManager.HasBuffer<Renter>(m_PlotBuilding) ? EntityManager.GetBuffer<Renter>(m_PlotBuilding, true).Length : 0;
                    var uc = EntityManager.HasComponent<UnderConstruction>(m_PlotBuilding);
                    m_Result.Step("plot.roadEdgeBuilt", b.m_RoadEdge != Entity.Null, $"Building.m_RoadEdge={(b.m_RoadEdge == Entity.Null ? "none" : "set")}");
                    m_Result.Step("plot.notCondemned", !condemned, $"condemned={condemned} after {elapsed / 60f:0.0} real min at speed {m_Options.PlotSpeed}");
                    m_Result.Step("plot.renters", renters > 0 && !uc, $"{renters} renter(s), underConstruction={uc}: {DescribePlotBuilding(m_PlotBuilding)}");
                    if (m_PlotSmallBuilding != Entity.Null && EntityManager.Exists(m_PlotSmallBuilding))
                    {
                        var sb = EntityManager.GetComponentData<Building>(m_PlotSmallBuilding);
                        m_Result.Step("plot.smallAfterSim", sb.m_RoadEdge != Entity.Null && !EntityManager.HasComponent<Condemned>(m_PlotSmallBuilding), DescribePlotBuilding(m_PlotSmallBuilding));
                    }
                    m_Result.Fact("plotBuilding", PrefabName(m_PlotBuilding));
                    m_Result.Fact("plotRenters", renters);
                    m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotBuiltShots";
                    AddBuildingShots("plotbuilt", m_PlotBuilding);
                    if (m_PlotSmallBuilding != Entity.Null) AddBuildingShots("plotsmallbuilt", m_PlotSmallBuilding);
                    PlotUiDone();
                    Enter(Phase.Shots); // m_Reloaded: then Finish
                    return;
                }
            }
        }

        private bool CheckBuiltOnPlot(Entity building, Transform placed, bool plotGone, out string detail)
        {
            var t = EntityManager.GetComponentData<Transform>(building);
            var dist = math.distance(t.m_Position, placed.m_Position);
            var rotDot = math.abs(math.dot(t.m_Rotation.value, placed.m_Rotation.value));
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var tag = EntityManager.HasComponent<PlaceableZonedBuildingData>(prefab);
            var road = EntityManager.GetComponentData<Building>(building).m_RoadEdge != Entity.Null;
            detail = $"'{PrefabName(building)}' {building.Index}:{building.Version} {dist:0.0000} m from the plot, rotation dot {rotDot:0.000000}; plot entity gone={plotGone}; " +
                     $"PlaceableZonedBuildingData={tag}; roadEdge={road}; underConstruction={EntityManager.HasComponent<UnderConstruction>(building)}";
            return dist < 0.01f && rotDot > 0.99999f && plotGone && tag;
        }

        /// <summary>plotCheckOnly: the save written by a plot run, loaded after a restart. Plots whose prefab didn't
        /// exist at load (plot-sizes.txt moved away) are placeholders: their sizes must come from the save, and after
        /// one reload they must be real.</summary>
        private void PlotCheckSaved(List<Entity> plots)
        {
            var lines = new List<string>();
            var ok = plots.Count > 0;
            var placeholders = 0;
            foreach (var p in plots)
            {
                var prefab = EntityManager.GetComponentData<PrefabRef>(p).m_Prefab;
                var real = EntityManager.HasComponent<PrefabData>(prefab) && EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0 && EntityManager.HasComponent<ArchitectePlotData>(prefab);
                if (!real) placeholders++;
                var draft = PlotSystem.DraftOf(EntityManager, p);
                var road = EntityManager.GetComponentData<Building>(p).m_RoadEdge != Entity.Null;
                ok &= real && draft != null && road;
                lines.Add($"{PlotSystem.Describe(EntityManager, p)} prefab '{m_PrefabSystem.GetPrefabName(prefab)}' {(real ? "real" : "PLACEHOLDER")} draft {(draft == null ? "MISSING" : $"'{draft.Name}' {draft.Width}x{draft.Depth}")}");
            }
            var sizes = $"save sizes [{PlotSaveSystem.Format(PlotSaveSystem.LastLoadedSizes)}], missing at load [{PlotSaveSystem.Format(PlotSaveSystem.LastMissingSizes)}], placeholders {PlotSaveSystem.LastPlaceholderPlots}, plot prefabs now {PlotPrefabFactory.Count}";
            if (placeholders > 0 && !m_PlotRecheck)
            {
                // Sizes recreated from the save: wait for the prefabs, then load the save once more.
                var missing = PlotSaveSystem.LastMissingSizes;
                var created = missing.Count > 0 && missing.All(s => PlotPrefabFactory.Exists(s.x, s.y));
                if (!created && m_PlotStageFrames < 600) return;
                m_Result.Step("plot.sizesFromSave", created && missing.Count > 0, $"{placeholders} placeholder plot(s) after the restart; {sizes}; plot-sizes.txt now: [{SafeRead(PlotPrefabFactory.SizesFile)}]");
                m_PlotRecheck = true;
                SaveName = m_Options.LoadSave;
                m_SaveDoneFrame = 0; // TickSaving's reload half: find the save by name and load it
                Enter(Phase.Saving);
                return;
            }
            m_Result.Step(m_PlotRecheck ? "plot.afterReloadOnce" : "plot.afterRestart", ok, $"{plots.Count} plot(s), {PlotDrafts.Count} draft(s); {sizes}: {string.Join("; ", lines)}");
            m_Plot = plots.FirstOrDefault();
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotRestartShots";
            m_Reloaded = true; // shots, then Finish (no save)
            if (m_Plot != Entity.Null) AddBuildingShots("plotrestart", m_Plot);
            Enter(Phase.Shots);
        }

        private static string SafeRead(string path)
        {
            try { return File.Exists(path) ? string.Join(",", File.ReadAllLines(path)) : "missing"; }
            catch (Exception e) { return "unreadable: " + e.Message; }
        }

        private string DescribePlotBuilding(Entity building)
        {
            if (!EntityManager.Exists(building)) return "gone";
            var b = EntityManager.GetComponentData<Building>(building);
            var renters = EntityManager.HasBuffer<Renter>(building) ? EntityManager.GetBuffer<Renter>(building, true).Length : 0;
            return $"'{PrefabName(building)}' renters={renters} roadEdge={(b.m_RoadEdge != Entity.Null)} condemned={EntityManager.HasComponent<Condemned>(building)} " +
                   $"underConstruction={EntityManager.HasComponent<UnderConstruction>(building)} abandoned={EntityManager.HasComponent<Abandoned>(building)}";
        }

        private Entity FindDesignBuilding(string configId, float3 pos, float radius)
        {
            foreach (var v in PrefabRegistry.ForConfig(configId))
                for (var level = 1; level <= 5; level++)
                {
                    var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                    if (p == Entity.Null) continue;
                    var b = FindBuilding(p, pos, radius);
                    if (b != Entity.Null) return b;
                }
            return Entity.Null;
        }

        // ------------------------------------------------------------------ helpers

        private List<Entity> LivePlots()
        {
            var list = new List<Entity>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<ArchitectePlot>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
                list.AddRange(es);
            return list;
        }

        private Entity FindLivePlot(float3 pos, float radius)
        {
            foreach (var e in LivePlots())
                if (math.distance(EntityManager.GetComponentData<Transform>(e).m_Position.xz, pos.xz) < radius) return e;
            return Entity.Null;
        }

        /// <summary>The object tool's preview of the plot (Temp), its transform and whether it has an Error.</summary>
        private Entity FindPlotTemp(Entity prefab, out Transform t, out bool error)
        {
            t = default; error = false;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab != prefab) continue;
                    t = EntityManager.GetComponentData<Transform>(e);
                    error = EntityManager.HasComponent<Error>(e);
                    return e;
                }
            return Entity.Null;
        }

        private void SetPlotCamera(float3 pivot, float yaw, float zoom)
        {
            m_PlotCamPivot = pivot;
            m_PlotCamYaw = yaw;
            m_PlotCamZoom = zoom;
            m_PlotCamHold = true;
        }

        private void HoldPlotCamera()
        {
            if (!m_PlotCamHold) return;
            var cam = GetCamera();
            if (cam == null) return;
            cam.pivot = new Vector3(m_PlotCamPivot.x, m_PlotCamPivot.y, m_PlotCamPivot.z);
            cam.zoom = m_PlotCamZoom;
            cam.rotation = new Vector3(55f, m_PlotCamYaw, 0f);
        }

        /// <summary>Moves the (Input System) mouse over a world point, with the left button up or down.</summary>
        private void InjectCursor(float3 world, bool leftDown)
        {
            var camera = Camera.main;
            if (camera == null) return;
            var s = camera.WorldToScreenPoint(new Vector3(world.x, world.y, world.z));
            m_PlotCursor = new Vector2(s.x, s.y);
            InjectMouse(m_PlotCursor, leftDown);
        }

        private static void InjectMouse(Vector2 screen, bool leftDown)
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            var state = new MouseState { position = screen };
            if (leftDown) state = state.WithButton(MouseButton.Left, true);
            InputSystem.QueueStateEvent(mouse, state);
            // The hidden UI view can keep a stale "pointer over UI" (it is set by the view's hit test).
            if (InputManager.instance != null) InputManager.instance.mouseOverUI = false;
        }

        private string CursorDiag()
        {
            var im = InputManager.instance;
            var raycast = World.GetOrCreateSystemManaged<ToolRaycastSystem>();
            return $"cursor ({m_PlotCursor.x:0},{m_PlotCursor.y:0}) of {Screen.width}x{Screen.height}, mouse reads {Mouse.current?.position.ReadValue()}, onScreen={im?.mouseOnScreen} overUI={im?.mouseOverUI} controlOverWorld={im?.controlOverWorld} " +
                   $"scheme={im?.activeControlScheme} focus={Application.isFocused} raycastFlags={raycast.raycastFlags}";
        }

        private void PlotEndTool()
        {
            try { Tools.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>(); }
            catch (Exception e) { AutoTestResult.Warn("plot: ending the tool failed: " + e.Message); }
        }

        private void PlotFinish()
        {
            m_PlotCamHold = false;
            if (m_PlotUiWaiting) { m_PlotUiWaiting = false; AutoTestCapture.SetUIVisible(false); }
            try { PlotUi.Close(); } catch { }
            PlotEndTool();
            PlotUiDone();
            SimWindow(false);
            m_SimSpeed = 1f;
            Enter(Phase.Finish);
        }
    }
}
