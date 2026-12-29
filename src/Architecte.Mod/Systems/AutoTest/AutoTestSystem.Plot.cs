using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.Plots;
using Architecte.Mod.Systems.UI;
using Game.Buildings;
using Game.Common;
using Game.Input;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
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
    /// route spike. In the populated city: create the W x D plot prefab at runtime → ToolSystem.ActivatePrefabTool
    /// (what a toolbar tile does) → the cursor is moved with synthetic Input System events, first over a
    /// non-growable building (expect the red Error preview), then near a free lot (expect road-side snapping,
    /// alignment, no error) → synthetic left click (the vanilla apply) → checks: placed where previewed, size +
    /// draft id, road edge → a second plot is ordered built and bulldozed in the same frame (the order must fail, no
    /// building) → the draft is edited → shots → save → reload → the plot and its draft are back → the plot opens in
    /// the editor (Q4) → Build: the design replaces the plot at the same transform → construction, simulation →
    /// road edge, not condemned, renters → shots.</summary>
    public partial class AutoTestSystem
    {
        private const string PlotSaveName = "ArchitecteAutoTest_Plot";

        private int m_PlotStage, m_PlotStageFrames;
        private BuildingPrefab m_PlotPrefab;
        private Entity m_PlotPrefabEntity, m_PlotBlock, m_PlotObstacle, m_Plot, m_Plot2, m_PlotBuilding;
        private int m_PlotX0;
        private bool m_PlotPrefabExisted;
        private int m_PlotReplaced;
        private List<Entity> m_PlotGrowables = new List<Entity>();
        private Transform m_Plot2Site;
        private Transform m_PlotTarget, m_PlotPreview, m_PlotPlaced;
        private float3 m_PlotCamPivot;
        private float m_PlotCamYaw, m_PlotCamZoom;
        private bool m_PlotCamHold;
        private Vector2 m_PlotCursor;
        private string m_PlotDraftId = "", m_PlotDraftName = "";
        private LotOrder m_PlotOrder, m_Plot2Order;
        private bool m_Plot2Failed, m_Plot2Spawned;
        private float3 m_Plot2Pos;
        private int m_PlotBulldozedBefore;
        private float m_PlotRunStart, m_PlotLastLog;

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
            switch (m_PlotStage)
            {
                case 0: // the prefab, created lazily at runtime (queued, created in the next PrefabUpdate)
                {
                    if (m_PlotStageFrames == 1) m_PlotPrefabExisted = PlotPrefabFactory.Request(w, d) != null;
                    m_PlotPrefab = PlotPrefabFactory.Request(w, d);
                    if (m_PlotPrefab == null && m_PlotStageFrames < 120) return;
                    m_Result.Step("plot.prefab", m_PlotPrefab != null, m_PlotPrefab == null ? "not created after 120 frames" : $"'{m_PlotPrefab.name}' ({(m_PlotPrefabExisted ? "existed (boot list)" : $"created on request after {m_PlotStageFrames} frame(s)")}); {PlotPrefabFactory.Count} plot prefab(s)");
                    if (m_PlotPrefab == null) { PlotFinish(); return; }
                    NextPlotStage(1);
                    return;
                }
                case 1: // wait for PrefabInitializeSystem / BuildingInitializeSystem
                {
                    var got = m_PrefabSystem.TryGetEntity(m_PlotPrefab, out m_PlotPrefabEntity);
                    var hasBd = got && EntityManager.HasComponent<BuildingData>(m_PlotPrefabEntity);
                    var hasGeo = got && EntityManager.HasComponent<ObjectGeometryData>(m_PlotPrefabEntity);
                    var sizeY = hasGeo ? EntityManager.GetComponentData<ObjectGeometryData>(m_PlotPrefabEntity).m_Size.y : -1f;
                    var lotX = hasBd ? EntityManager.GetComponentData<BuildingData>(m_PlotPrefabEntity).m_LotSize.x : -1;
                    if (!hasBd || !hasGeo || sizeY <= 0f || lotX != w)
                    {
                        if (m_PlotStageFrames % 120 == 0) AutoTestResult.Info($"plot: waiting for the prefab entity: got={got} entity={m_PlotPrefabEntity.Index} BuildingData={hasBd} lotX={lotX} geometry={hasGeo} sizeY={sizeY:0.00} " +
                            $"PlaceableObjectData={(got && EntityManager.HasComponent<PlaceableObjectData>(m_PlotPrefabEntity))} PrefabData={(got && EntityManager.HasComponent<PrefabData>(m_PlotPrefabEntity))}");
                        if (m_PlotStageFrames > 600) { m_Result.Step("plot.prefabInit", false, $"prefab entity not initialised after 600 frames: got={got} BuildingData={hasBd} lotX={lotX} geometry={hasGeo} sizeY={sizeY:0.00}"); PlotFinish(); }
                        return;
                    }
                    var bd = EntityManager.GetComponentData<BuildingData>(m_PlotPrefabEntity);
                    var pod = EntityManager.GetComponentData<PlaceableObjectData>(m_PlotPrefabEntity);
                    var geo = EntityManager.GetComponentData<ObjectGeometryData>(m_PlotPrefabEntity);
                    var props = EntityManager.HasComponent<BuildingPropertyData>(m_PlotPrefabEntity);
                    var spawnable = EntityManager.HasComponent<SpawnableBuildingData>(m_PlotPrefabEntity);
                    var tagged = PlotPrefabFactory.TryGetSize(EntityManager, m_PlotPrefabEntity, out var size);
                    var ok = bd.m_LotSize.x == w && bd.m_LotSize.y == d && !props && !spawnable && tagged && size.x == w && size.y == d && (bd.m_Flags & Game.Prefabs.BuildingFlags.CanBeRoadSide) != 0 && (pod.m_Flags & PlacementFlags.RoadSide) != 0;
                    m_Result.Step("plot.prefabInit", ok, $"after {m_PlotStageFrames} frames: lot {bd.m_LotSize.x}x{bd.m_LotSize.y}, BuildingFlags {bd.m_Flags}, PlacementFlags {pod.m_Flags}, cost {pod.m_ConstructionCost}, " +
                        $"geometry {geo.m_Size} flags {geo.m_Flags}; BuildingPropertyData={props} SpawnableBuildingData={spawnable} ArchitectePlotData={(tagged ? $"{size.x}x{size.y}" : "missing")}");
                    NextPlotStage(2);
                    return;
                }
                case 2: // a free lot near the city centre + a non-growable building nearby for the red check
                {
                    if (!FindPlotSite(w, d)) { PlotFinish(); return; }
                    NextPlotStage(3);
                    return;
                }
                case 3: // camera settles, then the tool (what a toolbar tile does)
                {
                    if (m_PlotStageFrames < 120) return;
                    var toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
                    var objectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
                    var activated = toolSystem.ActivatePrefabTool(m_PlotPrefab);
                    var ok = activated && toolSystem.activeTool == objectTool && objectTool.prefab == m_PlotPrefab;
                    m_Result.Step("plot.activateTool", ok, $"ActivatePrefabTool -> {activated}; active tool '{toolSystem.activeTool?.toolID}', object tool prefab '{objectTool.prefab?.name}', mode {objectTool.mode}");
                    if (!ok) { PlotFinish(); return; }
                    NextPlotStage(m_PlotObstacle != Entity.Null ? 4 : 5);
                    return;
                }
                case 4: // cursor over a non-growable building: the preview must carry an Error (red)
                {
                    var t = EntityManager.GetComponentData<Transform>(m_PlotObstacle);
                    if (m_PlotStageFrames == 1) SetPlotCamera(t.m_Position, m_PlotCamYaw, m_PlotCamZoom);
                    if (m_PlotStageFrames < 30) return; // camera there
                    InjectCursor(t.m_Position, false);
                    if (m_PlotStageFrames < 75) return;
                    var temp = FindPlotTemp(out var tt, out var error);
                    m_Result.Step("plot.invalidPreview", temp != Entity.Null && error,
                        temp == Entity.Null ? $"no preview under the cursor ({CursorDiag()})"
                        : $"preview over '{PrefabName(m_PlotObstacle)}' at ({tt.m_Position.x:0.0},{tt.m_Position.z:0.0}): Error={error} ({CursorDiag()})");
                    NextPlotStage(5);
                    return;
                }
                case 5: // cursor near the free lot, off the lot centre: snapping must pull it to the road side
                {
                    if (m_PlotStageFrames == 1) SetPlotCamera(m_PlotTarget.m_Position, m_PlotCamYaw, m_PlotCamZoom);
                    if (m_PlotStageFrames < 30) return;
                    var fwd = math.rotate(m_PlotTarget.m_Rotation, new float3(0, 0, 1));
                    var right = math.rotate(m_PlotTarget.m_Rotation, new float3(1, 0, 0));
                    var aim = m_PlotTarget.m_Position - fwd * 3f + right * 1.5f; // 3 m further from the road, 1.5 m sideways
                    InjectCursor(aim, false);
                    if (m_PlotStageFrames < 90) return;
                    var temp = FindPlotTemp(out var tt, out var error);
                    if (temp == Entity.Null)
                    {
                        if (m_PlotStageFrames < 300) return;
                        m_Result.Step("plot.preview", false, $"no preview after {m_PlotStageFrames} frames ({CursorDiag()})");
                        PlotEndTool();
                        PlotFinish();
                        return;
                    }
                    m_PlotPreview = tt;
                    var delta = tt.m_Position - m_PlotTarget.m_Position;
                    var depthOff = math.dot(delta, fwd);
                    var sideOff = math.dot(delta, right);
                    var facing = math.dot(math.rotate(tt.m_Rotation, new float3(0, 0, 1)), fwd);
                    var objectTool = World.GetOrCreateSystemManaged<ObjectToolSystem>();
                    var cps = objectTool.GetControlPoints(out var dep);
                    dep.Complete();
                    var cp = cps.Length > 0 ? cps[0] : default;
                    m_Result.Step("plot.snap", math.abs(depthOff) < 1.0f && facing > 0.999f && !error,
                        $"cursor 3.0 m deeper / 1.5 m sideways of the zone-lot centre; preview at depth offset {depthOff:0.00} m, side offset {sideOff:0.00} m, facing the road dot={facing:0.0000}, Error={error}; " +
                        $"control point {cps.Length}: hit ({cp.m_HitPosition.x:0.0},{cp.m_HitPosition.z:0.0}) snapped ({cp.m_Position.x:0.0},{cp.m_Position.z:0.0}) original {(cp.m_OriginalEntity == Entity.Null ? "-" : cp.m_OriginalEntity.Index.ToString())}");
                    NextPlotStage(6);
                    return;
                }
                case 6: // synthetic left click = the vanilla apply
                {
                    if (m_PlotStageFrames == 1) { InjectMouse(m_PlotCursor, true); return; }
                    if (m_PlotStageFrames == 2) { InjectMouse(m_PlotCursor, false); return; }
                    m_Plot = FindLivePlot(m_PlotPreview.m_Position, 2f);
                    if (m_Plot == Entity.Null)
                    {
                        if (m_PlotStageFrames == 60 || m_PlotStageFrames == 120) { InjectMouse(m_PlotCursor, true); return; } // a retry or two
                        if (m_PlotStageFrames == 61 || m_PlotStageFrames == 121) { InjectMouse(m_PlotCursor, false); return; }
                        if (m_PlotStageFrames < 200) return;
                        m_Result.Step("plot.click", false, $"no plot after 3 synthetic clicks ({CursorDiag()}); placing it through a creation definition at the previewed transform instead");
                        PlotEndTool();
                        LotSpawner.CreateDefinition(EntityManager, m_PlotPrefabEntity, m_PlotPreview.m_Position, m_PlotPreview.m_Rotation, 4711, construction: false);
                        NextPlotStage(7);
                        return;
                    }
                    m_Result.Step("plot.click", true, $"placed by the object tool {m_PlotStageFrames} frame(s) after the click: {PlotSystem.Describe(EntityManager, m_Plot)}");
                    PlotEndTool();
                    NextPlotStage(7);
                    return;
                }
                case 7: // checks on the placed plot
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
                    m_Result.Step("plot.placed", p.Width == w && p.Depth == d && draft != null && draft.Width == math.min(w, Architecte.Core.Layout.LotLayout.MaxWidth) && dist < 0.05f && !renters,
                        $"{PlotSystem.Describe(EntityManager, m_Plot)}; {dist:0.000} m from the preview; draft {(draft == null ? "MISSING" : $"{draft.Width}x{draft.Depth} '{draft.Name}'")}; Renter buffer={renters}");
                    if (m_PlotGrowables.Count > 0)
                    {
                        var left = m_PlotGrowables.Count(g => EntityManager.Exists(g) && !EntityManager.HasComponent<Deleted>(g));
                        m_Result.Step("plot.replacedGrowables", left == 0, $"{m_PlotGrowables.Count - left}/{m_PlotGrowables.Count} growable(s) under the plot removed by the object tool");
                    }
                    m_Result.Step("plot.roadEdge", roadEdge != Entity.Null, $"Building.m_RoadEdge={(roadEdge == Entity.Null ? "none" : $"{roadEdge.Index}:{roadEdge.Version}")} after {m_PlotStageFrames} frames (RoadConnectionSystem, 8.4 m)");
                    NextPlotStage(8);
                    return;
                }
                case 8: // a second plot, ordered built and bulldozed in the same frame: the order must fail
                {
                    if (m_PlotStageFrames == 1)
                    {
                        m_Plot2Pos = m_Plot2Site.m_Position;
                        LotSpawner.CreateDefinition(EntityManager, m_PlotPrefabEntity, m_Plot2Pos, m_Plot2Site.m_Rotation, 4712, construction: false);
                        return;
                    }
                    if (m_Plot2 == Entity.Null)
                    {
                        m_Plot2 = FindLivePlot(m_Plot2Pos, 2f);
                        if (m_Plot2 == Entity.Null) { if (m_PlotStageFrames > 120) { m_Result.Step("plot.bulldozeGuard", false, "second plot not created"); NextPlotStage(9); } return; }
                        if (string.IsNullOrEmpty(PlotSystem.DraftIdOf(EntityManager, m_Plot2))) { m_Plot2 = Entity.Null; return; } // PlotSystem sees it at ModificationEnd
                        m_PlotBulldozedBefore = PlotSystem.BulldozedCount;
                        var d2 = PlotSystem.DraftOf(EntityManager, m_Plot2);
                        if (d2 == null) { m_Result.Step("plot.bulldozeGuard", false, "second plot has no draft"); NextPlotStage(9); return; }
                        d2.Name = "AutoTest bulldozed plot " + DateTime.Now.ToString("HHmmss");
                        m_Plot2Order = PlotSystem.Build(EntityManager, m_Plot2, d2, "autotest-plot2", construction: false);
                        if (m_Plot2Order != null) { m_Plot2Order.OnFailed = (o, why) => m_Plot2Failed = true; m_Plot2Order.OnSpawned = o => m_Plot2Spawned = true; }
                        EntityManager.AddComponent<Deleted>(m_Plot2); // what the bulldozer does to a building
                        AutoTestResult.Info($"plot: second plot {m_Plot2.Index}:{m_Plot2.Version} ordered built (order {(m_Plot2Order != null ? "queued" : "REFUSED")}) and bulldozed in the same frame");
                        return;
                    }
                    if (!m_Plot2Failed && !m_Plot2Spawned && m_PlotStageFrames < LotSpawnSystem.RegistrationTimeoutFrames + 300) return;
                    var leftover = m_Plot2Order?.Prefab != null && m_Plot2Order.Prefab != Entity.Null ? FindBuilding(m_Plot2Order.Prefab, m_Plot2Pos, 3f) : Entity.Null;
                    m_Result.Step("plot.bulldozeGuard", m_Plot2Order != null && m_Plot2Failed && !m_Plot2Spawned && leftover == Entity.Null && PlotSystem.BulldozedCount == m_PlotBulldozedBefore + 1,
                        $"order failed={m_Plot2Failed} ('{m_Plot2Order?.Problem}'), spawned={m_Plot2Spawned}, building at the spot={(leftover != Entity.Null)}, bulldozed plots counted {m_PlotBulldozedBefore}->{PlotSystem.BulldozedCount}, drafts {PlotDrafts.Count}");
                    NextPlotStage(9);
                    return;
                }
                case 9: // edit the draft (what the editor will do), then shots and the save
                {
                    var draft = PlotSystem.DraftOf(EntityManager, m_Plot);
                    m_PlotDraftId = PlotSystem.DraftIdOf(EntityManager, m_Plot);
                    m_PlotDraftName = "AutoTest plot " + DateTime.Now.ToString("HHmmss");
                    if (draft != null)
                    {
                        draft.Name = m_PlotDraftName;
                        draft.Zone = ZoneKind.Residential;
                        draft.Density = Density.Medium;
                        draft.StyleId = "vanilla";
                        draft.Seed = 4242;
                        PlotSystem.SetDraft(EntityManager, m_Plot, draft);
                    }
                    m_Result.Step("plot.draftEdited", draft != null, $"draft '{m_PlotDraftId}' renamed '{m_PlotDraftName}' (Residential/Medium vanilla)");
                    m_PlotCamHold = false;
                    m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotShots";
                    AddBuildingShots("plot", m_Plot);
                    Enter(Phase.Shots); // then the save + reload (TickShots → StartSave), then PlotAfterReload
                    return;
                }
            }
        }

        private bool FindPlotSite(int w, int d)
        {
            CountBuildings(out var centre);
            var blocks = new List<(Entity e, float dist)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Block>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++) blocks.Add((es[i], math.distance(bs[i].m_Position.xz, centre)));
            blocks.Sort((a, b) => a.dist != b.dist ? a.dist.CompareTo(b.dist) : a.e.Index.CompareTo(b.e.Index));
            // Free lots of road frontage (w cells, depth min(d, 6)) near the centre; lots with growables only when
            // there are too few free ones (the object tool replaces growables, LotAnalyzer counts them).
            var tried = 0;
            var free = new List<(Entity block, int x0, int growables)>();
            var busy = new List<(Entity block, int x0, int growables)>();
            var dd = math.min(d, 6);
            foreach (var (e, _) in blocks)
            {
                if (tried++ > 1500 || free.Count >= 2) break;
                var b = EntityManager.GetComponentData<Block>(e);
                if (b.m_Size.x < w || b.m_Size.y < dd) continue;
                for (var x0 = 0; x0 + w <= b.m_Size.x; x0++)
                {
                    var lot = LotAnalyzer.PickSite(EntityManager, e, x0, w, dd);
                    if (lot == null || !lot.Selection.CanBuild || lot.Others > 0) continue;
                    (lot.Growables.Count == 0 ? free : busy).Add((e, x0, lot.Growables.Count));
                    break; // one lot per block (the second plot goes to another block)
                }
            }
            var sites = free.Concat(busy).Take(2).ToList();
            if (sites.Count < 2) { m_Result.Step("plot.site", false, $"{sites.Count} usable {w}x{dd} lot(s) of road frontage in {tried} block(s) (need 2)"); return false; }
            m_PlotBlock = sites[0].block;
            m_PlotX0 = sites[0].x0;
            m_PlotReplaced = sites[0].growables;
            m_PlotGrowables = LotAnalyzer.PickSite(EntityManager, m_PlotBlock, m_PlotX0, w, dd)?.Growables ?? new List<Entity>();
            var hd2 = m_TerrainSystem.GetHeightData(true);
            m_Plot2Site = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(sites[1].block), sites[1].x0, w, dd, ref hd2);
            var hd = m_TerrainSystem.GetHeightData(true);
            m_PlotTarget = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_PlotBlock), m_PlotX0, w, math.min(d, 6), ref hd);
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
                    if (dist < best && dist > w * 8f + 30f) { best = dist; m_PlotObstacle = es[i]; }
                }
            m_Result.Step("plot.site", true, $"block {m_PlotBlock.Index}:{m_PlotBlock.Version} x{m_PlotX0}, {m_PlotReplaced} growable(s) on it (the object tool replaces them), zone-lot centre ({m_PlotTarget.m_Position.x:0.0},{m_PlotTarget.m_Position.y:0.0},{m_PlotTarget.m_Position.z:0.0}); " +
                $"red-check building: {(m_PlotObstacle == Entity.Null ? "none" : $"'{PrefabName(m_PlotObstacle)}' {best:0} m away")}");
            return true;
        }

        // ------------------------------------------------------------------ after the reload

        private void TickPlotAfterReload()
        {
            m_PlotStageFrames++;
            int w = m_Options.PlotWidth, d = m_Options.PlotDepth;
            switch (m_PlotStage)
            {
                case 0: // the plot and its draft are back
                {
                    if (m_PhaseFrames < 60) return;
                    var plots = LivePlots();
                    if (m_Options.PlotCheckOnly) { PlotCheckSaved(plots); return; }
                    m_Plot = FindLivePlot(m_PlotPlaced.m_Position, 0.5f);
                    if (m_Plot == Entity.Null) { m_Result.Step("plot.reload", false, $"no plot at the placed position after the reload; {plots.Count} plot(s) in the city"); PlotFinish(); return; }
                    var t = EntityManager.GetComponentData<Transform>(m_Plot);
                    var prefab = EntityManager.GetComponentData<PrefabRef>(m_Plot).m_Prefab;
                    var real = EntityManager.HasComponent<PrefabData>(prefab) && EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0;
                    var id = PlotSystem.DraftIdOf(EntityManager, m_Plot);
                    var draft = PlotDrafts.Get(id);
                    var same = math.distance(t.m_Position, m_PlotPlaced.m_Position) < 0.01f && math.abs(math.dot(t.m_Rotation.value, m_PlotPlaced.m_Rotation.value)) > 0.99999f;
                    m_Result.Step("plot.reload", plots.Count == 1 && real && same && id == m_PlotDraftId && draft != null && draft.Name == m_PlotDraftName,
                        $"{plots.Count} plot(s) (want 1: the bulldozed one stays gone); {PlotSystem.Describe(EntityManager, m_Plot)}; prefab '{m_PrefabSystem.GetPrefabName(prefab)}' {(real ? "real" : "PLACEHOLDER")}; same transform={same}; " +
                        $"draft id {(id == m_PlotDraftId ? "kept" : $"CHANGED '{m_PlotDraftId}' -> '{id}'")}, draft {(draft == null ? "MISSING" : $"'{draft.Name}' {draft.Zone}/{draft.Density}")}; drafts in the city {PlotDrafts.Count}");
                    if (draft == null) { PlotFinish(); return; }
                    World.GetOrCreateSystemManaged<ToolSystem>().selected = m_Plot; // what clicking the plot does
                    NextPlotStage(1);
                    return;
                }
                case 1: // Q4: the inspector shows the plot section; its button opens the draft in the editor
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
                    m_Result.Step("plot.openInEditor", ui.IsPanelOpen && cur.Name == draft.Name && cur.Width == draft.Width && cur.Depth == draft.Depth && PlotSystem.EditingPlot == m_Plot,
                        $"via {(shown ? "the section button" : "PlotSystem.OpenInEditor (section not shown)")}: panel open={ui.IsPanelOpen}; editor draft '{cur.Name}' {cur.Width}x{cur.Depth}; editing plot {PlotSystem.EditingPlot.Index}; selection cleared={World.GetOrCreateSystemManaged<ToolSystem>().selected == Entity.Null}");
                    ui.SetPanelOpenForTest(false);
                    // Build (what the editor's Build button will do for a plot).
                    m_PlotOrder = PlotSystem.Build(EntityManager, m_Plot, draft, "autotest-plot", construction: true);
                    m_Result.Step("plot.buildOrdered", m_PlotOrder != null, m_PlotOrder == null ? "Build refused" : $"design {m_PlotOrder.ConfigId} ordered on the plot");
                    if (m_PlotOrder == null) { PlotFinish(); return; }
                    NextPlotStage(2);
                    return;
                }
                case 2: // registration → (test-only) protection tag → spawn on the plot
                {
                    TagPlotDesignForTest(m_PlotOrder.ConfigId);
                    if (m_PlotOrder.Problem != null) { m_Result.Step("plot.built", false, "order failed: " + m_PlotOrder.Problem); PlotFinish(); return; }
                    if (m_PlotBuilding == Entity.Null) m_PlotBuilding = FindDesignBuilding(m_PlotOrder.ConfigId, m_PlotPlaced.m_Position, 0.5f);
                    if (m_PlotBuilding == Entity.Null)
                    {
                        if (m_PlotStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300) { m_Result.Step("plot.built", false, $"no building after {m_PlotStageFrames} frames"); PlotFinish(); }
                        return;
                    }
                    var t = EntityManager.GetComponentData<Transform>(m_PlotBuilding);
                    var dist = math.distance(t.m_Position, m_PlotPlaced.m_Position);
                    var rotDot = math.abs(math.dot(t.m_Rotation.value, m_PlotPlaced.m_Rotation.value));
                    var plotGone = !EntityManager.Exists(m_Plot) || EntityManager.HasComponent<Deleted>(m_Plot);
                    var plotsLeft = LivePlots().Count;
                    var prefab = EntityManager.GetComponentData<PrefabRef>(m_PlotBuilding).m_Prefab;
                    var tag = EntityManager.HasComponent<PlaceableZonedBuildingData>(prefab);
                    m_Result.Step("plot.built", dist < 0.01f && rotDot > 0.99999f && plotGone && plotsLeft == 0,
                        $"'{PrefabName(m_PlotBuilding)}' {m_PlotBuilding.Index}:{m_PlotBuilding.Version} {dist:0.0000} m from the plot, rotation dot {rotDot:0.000000}; plot entity gone={plotGone}; plots left {plotsLeft}; " +
                        $"PlaceableZonedBuildingData={tag}; underConstruction={EntityManager.HasComponent<UnderConstruction>(m_PlotBuilding)} after {m_PlotStageFrames} frames");
                    if (EntityManager.HasComponent<UnderConstruction>(m_PlotBuilding))
                    {
                        var c = EntityManager.GetComponentData<UnderConstruction>(m_PlotBuilding);
                        c.m_Progress = 100;
                        EntityManager.SetComponentData(m_PlotBuilding, c);
                    }
                    m_SimSpeed = math.pow(2f, math.clamp(m_Options.PlotSpeed, 1, 3) - 1);
                    SimWindow(true);
                    m_PlotRunStart = m_PlotLastLog = Now;
                    NextPlotStage(3);
                    return;
                }
                case 3: // simulate
                {
                    if (!EntityManager.Exists(m_PlotBuilding) || EntityManager.HasComponent<Deleted>(m_PlotBuilding))
                    {
                        // Construction swaps nothing (same entity); a vanished building means demolition.
                        SimWindow(false);
                        m_Result.Step("plot.simulation", false, "the building vanished during the simulation");
                        PlotFinish();
                        return;
                    }
                    var elapsed = Now - m_PlotRunStart;
                    if (Now - m_PlotLastLog >= 30f) { m_PlotLastLog = Now; AutoTestResult.Info($"plot: {elapsed / 60f:0.0}/{m_Options.PlotMinutes:0.#} min: {DescribePlotBuilding()}"); }
                    if (elapsed < m_Options.PlotMinutes * 60f) return;
                    SimWindow(false);
                    m_SimSpeed = 1f;
                    var b = EntityManager.GetComponentData<Building>(m_PlotBuilding);
                    var condemned = EntityManager.HasComponent<Condemned>(m_PlotBuilding);
                    var renters = EntityManager.HasBuffer<Renter>(m_PlotBuilding) ? EntityManager.GetBuffer<Renter>(m_PlotBuilding, true).Length : 0;
                    var uc = EntityManager.HasComponent<UnderConstruction>(m_PlotBuilding);
                    m_Result.Step("plot.roadEdgeBuilt", b.m_RoadEdge != Entity.Null, $"Building.m_RoadEdge={(b.m_RoadEdge == Entity.Null ? "none" : "set")}");
                    m_Result.Step("plot.notCondemned", !condemned, $"condemned={condemned} after {elapsed / 60f:0.0} real min at speed {m_Options.PlotSpeed}");
                    m_Result.Step("plot.renters", renters > 0 && !uc, $"{renters} renter(s), underConstruction={uc}: {DescribePlotBuilding()}");
                    m_Result.Fact("plotBuilding", PrefabName(m_PlotBuilding));
                    m_Result.Fact("plotRenters", renters);
                    m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotBuiltShots";
                    AddBuildingShots("plotbuilt", m_PlotBuilding);
                    Enter(Phase.Shots); // m_Reloaded: then Finish
                    return;
                }
            }
        }

        /// <summary>plotCheckOnly: the save written by a plot run, loaded after a restart.</summary>
        private void PlotCheckSaved(List<Entity> plots)
        {
            var lines = new List<string>();
            var ok = plots.Count > 0;
            foreach (var p in plots)
            {
                var prefab = EntityManager.GetComponentData<PrefabRef>(p).m_Prefab;
                var real = EntityManager.HasComponent<PrefabData>(prefab) && EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0 && EntityManager.HasComponent<ArchitectePlotData>(prefab);
                var draft = PlotSystem.DraftOf(EntityManager, p);
                var road = EntityManager.GetComponentData<Building>(p).m_RoadEdge != Entity.Null;
                ok &= real && draft != null && road;
                lines.Add($"{PlotSystem.Describe(EntityManager, p)} prefab '{m_PrefabSystem.GetPrefabName(prefab)}' {(real ? "real" : "PLACEHOLDER")} draft {(draft == null ? "MISSING" : $"'{draft.Name}' {draft.Width}x{draft.Depth}")}");
            }
            m_Result.Step("plot.afterRestart", ok, $"{plots.Count} plot(s), {PlotPrefabFactory.Count} plot prefab(s) created at boot, {PlotDrafts.Count} draft(s): {string.Join("; ", lines)}");
            m_Plot = plots.FirstOrDefault();
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "plotRestartShots";
            m_Reloaded = true; // shots, then Finish (no save)
            if (m_Plot != Entity.Null) AddBuildingShots("plotrestart", m_Plot);
            Enter(Phase.Shots);
        }

        private string DescribePlotBuilding()
        {
            if (!EntityManager.Exists(m_PlotBuilding)) return "gone";
            var b = EntityManager.GetComponentData<Building>(m_PlotBuilding);
            var renters = EntityManager.HasBuffer<Renter>(m_PlotBuilding) ? EntityManager.GetBuffer<Renter>(m_PlotBuilding, true).Length : 0;
            return $"'{PrefabName(m_PlotBuilding)}' renters={renters} roadEdge={(b.m_RoadEdge != Entity.Null)} condemned={EntityManager.HasComponent<Condemned>(m_PlotBuilding)} " +
                   $"underConstruction={EntityManager.HasComponent<UnderConstruction>(m_PlotBuilding)} abandoned={EntityManager.HasComponent<Abandoned>(m_PlotBuilding)}";
        }

        /// <summary>TEST ONLY, until the "protected design" branch (P0: ArchitecteProtectedGrowable on every level
        /// prefab) is merged: give the design's registered prefabs the vanilla plopped-growable tag at runtime, so
        /// ZoneCheckSystem doesn't condemn a building that doesn't stand on zone cells of its zone.</summary>
        private void TagPlotDesignForTest(string configId)
        {
            foreach (var v in PrefabRegistry.ForConfig(configId))
                for (var level = 1; level <= 5; level++)
                {
                    var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                    if (e == Entity.Null || !EntityManager.HasComponent<BuildingData>(e) || EntityManager.HasComponent<PlaceableZonedBuildingData>(e)) continue;
                    EntityManager.AddComponent<PlaceableZonedBuildingData>(e);
                    AutoTestResult.Info($"plot: TEST-ONLY PlaceableZonedBuildingData added to '{m_PrefabSystem.GetPrefabName(e)}' (P0 not merged here)");
                }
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
        private Entity FindPlotTemp(out Transform t, out bool error)
        {
            t = default; error = false;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    if (EntityManager.GetComponentData<PrefabRef>(e).m_Prefab != m_PlotPrefabEntity) continue;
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
            try
            {
                var toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
                toolSystem.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            }
            catch (Exception e) { AutoTestResult.Warn("plot: ending the tool failed: " + e.Message); }
        }

        private void PlotFinish()
        {
            m_PlotCamHold = false;
            PlotEndTool();
            SimWindow(false);
            m_SimSpeed = 1f;
            Enter(Phase.Finish);
        }
    }
}
