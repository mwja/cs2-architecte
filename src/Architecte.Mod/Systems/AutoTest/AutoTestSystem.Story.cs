using System;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.Plots;
using Architecte.Mod.Systems.UI;
using Game.Common;
using Game.Input;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "showcase" + "showcaseStory": "configId" (with "showcaseItems" empty): the UI flow as
    /// one story on one plot, for the docs: size picker (the design's size) → placing the plot on its site → the plot
    /// editor opened by itself, the draft set to the design's settings (zone, density, style, seed, layout) plus
    /// "storyMinFloors"–"storyMaxFloors" → the editor's settings → Build → under construction → finished (same camera
    /// as the editor shots) → info panel → Library editor on the design it saved, next to the building → a dropdown
    /// open. Every UI shot keeps the camera, so the grid and the building can be compared. Nothing is saved.</summary>
    public partial class AutoTestSystem
    {
        private ShowItem m_Story;
        private BuildingConfig m_StorySrc;
        private Entity m_StoryPlotPrefab, m_StoryPlot, m_StoryBuilding;
        private Transform m_StoryPreview;
        private LotOrder m_StoryOrder;
        private int m_StoryShot, m_StoryWait;
        private bool m_StoryEdited;
        private float m_StoryAlong = 0.98f;

        /// <summary>Where the cursor aims: 3 m deeper than the site centre (the plot tool snaps the front to the road).</summary>
        private float3 StoryAim => m_Story.Site.m_Position - math.rotate(m_Story.Site.m_Rotation, new float3(0, 0, 1)) * 3f;

        private const int StoryStart = 100;

        private void StoryCapture(string name, bool keepUI = true)
        {
            m_ShowCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_story{++m_StoryShot:00}_{name}.png"), keepUI);
        }

        /// <summary>Camera for the UI shots: the plot right of the panel (which covers the left third), seen from the road.</summary>
        private void StoryCamera()
        {
            var cam = GetCamera();
            if (cam == null || m_Story == null) return;
            var t = m_StoryPlot != Entity.Null && EntityManager.Exists(m_StoryPlot) ? EntityManager.GetComponentData<Transform>(m_StoryPlot) : m_Story.Site;
            if (m_StoryBuilding != Entity.Null && EntityManager.Exists(m_StoryBuilding)) t = EntityManager.GetComponentData<Transform>(m_StoryBuilding);
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var right = math.rotate(t.m_Rotation, new float3(1, 0, 0));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)) - 15f;
            var yawRad = math.radians(yaw);
            // Screen-left in the world for this yaw: shift the pivot that way so the lot sits right of the centre.
            var camRight = new float3(math.cos(yawRad), 0f, -math.sin(yawRad));
            var size = math.max(m_Story.W, m_Story.D) * 8f;
            var p = t.m_Position - camRight * (size * 0.40f) + fwd * (size * m_Options.StoryLift);
            cam.pivot = new UnityEngine.Vector3(p.x, p.y, p.z);
            cam.zoom = math.clamp(size * 1.75f + 30f, 80f, 420f);
            cam.rotation = new UnityEngine.Vector3(m_Options.StoryPitch, yaw, 0f);
            _ = right;
        }

        /// <summary>Chirper popups (top right) would sit in the UI shots.</summary>
        private const string HideChirpsJs = "document.querySelectorAll('[class*=\"chirper-popup\"]').forEach(function(e){e.style.display='none';});";

        private static void UiMouse(float fx, float fy)
        {
            ParkMouse(fx, fy);
            if (InputManager.instance != null) InputManager.instance.mouseOverUI = true; // no world hover tooltip
            if (UnityEngine.Time.frameCount % 10 == 0) AutoTestCapture.RunScript(HideChirpsJs);
        }

        private const string OpenZoneDropdownJs =
            "(function(){var e=document.querySelector('[class*=\"arch_dropdownToggle_\"]');if(!e)return 'no toggle';" +
            "var r=e.getBoundingClientRect();var o={bubbles:true,cancelable:true,clientX:r.left+r.width/2,clientY:r.top+r.height/2,button:0};" +
            "['mouseover','mouseenter','mousedown','mouseup','click'].forEach(function(n){e.dispatchEvent(new MouseEvent(n,o));});return 'ok';})();";

        /// <summary>Closes an open dropdown with a click outside it (on the first field label of the panel).</summary>
        private const string CloseDropdownJs =
            "(function(){var e=document.querySelector('[class*=\"arch_fieldLabel_\"]');if(!e)return 'no label';" +
            "var r=e.getBoundingClientRect();var o={bubbles:true,cancelable:true,clientX:r.left+2,clientY:r.top+2,button:0};" +
            "['mousedown','mouseup','click'].forEach(function(n){e.dispatchEvent(new MouseEvent(n,o));});return 'ok';})();";

        private void StoryFinish()
        {
            try { World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false); } catch { }
            try { PlotUi.Close(); } catch { }
            PlotEndTool();
            ShowFinish();
        }

        /// <summary>The story's site: a straight road front, no non-growable within a margin around the lot, the
        /// fewest growables on it (each one is an "Overlapping items" mark in the placing shot), nearest the centre.</summary>
        private bool FindStorySite()
        {
            BuildObstacles();
            CountBuildings(out var centre);
            var grow = new System.Collections.Generic.List<float3>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Game.Buildings.Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Owner>() } }))
            using (var es = q.ToEntityArray(Unity.Collections.Allocator.Temp))
                foreach (var e in es)
                    if (EntityManager.HasComponent<SpawnableBuildingData>(EntityManager.GetComponentData<PrefabRef>(e).m_Prefab))
                        grow.Add(EntityManager.GetComponentData<Transform>(e).m_Position);
            var blocks = new System.Collections.Generic.List<(Entity e, float dist)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Game.Zones.Block>(), ComponentType.ReadOnly<Game.Zones.Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Unity.Collections.Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Game.Zones.Block>(Unity.Collections.Allocator.Temp))
                for (var i = 0; i < es.Length; i++) blocks.Add((es[i], math.distance(bs[i].m_Position.xz, centre)));
            blocks.Sort((x, y) => x.dist.CompareTo(y.dist));
            var hd = m_TerrainSystem.GetHeightData(true);
            int w = m_Story.W, d = m_Story.D, bestN = int.MaxValue, tried = 0, ok = 0;
            Transform best = default;
            m_StoryAlong = 0.998f;
            var empty = new System.Collections.Generic.List<(Transform, int, int)>();
            foreach (var (e, _) in blocks)
            {
                if (++tried > 4000 || bestN == 0) break;
                var b = EntityManager.GetComponentData<Game.Zones.Block>(e);
                if (b.m_Size.y < 2) continue;
                for (var x0 = 0; x0 + w <= math.max(b.m_Size.x, w) && bestN > 0; x0 += 2)
                {
                    var t = LotSpawner.LotTransform(b, x0, w, d, ref hd);
                    if (!ShowSiteOk(t, w, d, empty, out _)) continue;
                    var solid = false;
                    foreach (var (pos, lot, _) in m_Solid)
                        if (InLot(t, w + lot.x + 6, d + lot.y + 6, pos, 0f)) { solid = true; break; }
                    if (solid) continue;
                    ok++;
                    var n = grow.Count(g => InLot(t, w + 2, d + 2, g, 0f));
                    if (n < bestN) { bestN = n; best = t; }
                }
            }
            if (bestN == int.MaxValue) { m_Result.Step("story.site", false, $"no site in {tried} block(s)"); return false; }
            m_Story.Site = best; m_Story.Chained = true;
            m_Result.Step("story.site", true, $"({best.m_Position.x:0},{best.m_Position.z:0}), {bestN} growable(s) on or by it; {ok} candidate(s) in {tried} block(s)");
            return true;
        }

        private void TickStory()
        {
            var ui = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            if (m_ShowStage > StoryStart + 1) StoryCamera();
            if (m_ShowStage >= GuideStart) { TickGuide(ui); return; }
            switch (m_ShowStage)
            {
                case StoryStart: // the design
                {
                    m_StorySrc = DesignLibrary.Instance?.Get(m_Options.ShowcaseStory)?.Clone();
                    if (m_StorySrc == null) { if (m_ShowFrames < 1200) return; m_Result.Step("story.design", false, $"'{m_Options.ShowcaseStory}' not in the library"); ShowFinish(); return; }
                    m_Story = new ShowItem { Spec = m_Options.ShowcaseStory, ConfigId = m_Options.ShowcaseStory, W = m_StorySrc.Width, D = m_StorySrc.Depth };
                    m_Show.Clear(); m_Show.Add(m_Story);
                    PlotPrefabFactory.Request(m_Story.W, m_Story.D);
                    m_Result.Step("story.design", true, $"'{m_StorySrc.Name}' {m_StorySrc.Width}x{m_StorySrc.Depth} {m_StorySrc.Zone}/{m_StorySrc.Density} style {m_StorySrc.StyleId} seed {m_StorySrc.Seed} layout {m_StorySrc.LayoutMode}; floors {m_Options.StoryMinFloors}-{m_Options.StoryMaxFloors}");
                    NextShow(StoryStart + 1);
                    return;
                }
                case StoryStart + 1: // the site (a free road front), cleared of growables and trees
                {
                    var pn = PlotPrefabFactory.Request(m_Story.W, m_Story.D);
                    if (pn == null || !m_PrefabSystem.TryGetEntity(pn, out m_StoryPlotPrefab) || !EntityManager.HasComponent<BuildingData>(m_StoryPlotPrefab)) { if (m_ShowFrames > 600) { m_Result.Step("story.plotPrefab", false, "no plot prefab"); ShowFinish(); } return; }
                    if (!FindStorySite()) { ShowFinish(); return; }
                    var trees = DeleteTreesIn(m_Story.Site, m_Story.W + 4, m_Story.D + 2);
                    AutoTestResult.Info($"story: site at ({m_Story.Site.m_Position.x:0},{m_Story.Site.m_Position.z:0}), growables left to the plot tool (it replaces them); removed {trees} tree(s)");
                    NextShow(StoryStart + 2);
                    return;
                }
                case StoryStart + 2: // the Zones menu's Architecte tab → the picker (last size = the design's)
                {
                    if (m_ShowFrames < 120) return;
                    PlotUISystem.SetLastSizeForTest(new int2(m_Story.W, m_Story.D));
                    m_PrefabSystem.TryGetEntity(PlotTiles.Category, out var cat);
                    World.GetOrCreateSystemManaged<Game.UI.InGame.ToolbarUISystem>().SelectUIObject(cat);
                    AutoTestCapture.SetUIVisible(true);
                    m_RenderingSystem.hideOverlay = false;
                    NextShow(StoryStart + 3);
                    return;
                }
                case StoryStart + 3: // shot: the picker
                {
                    DismissUnlockPopups();
                    UiMouse(0.12f, 0.885f); // the picker's title
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("picker"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.pickerShot");
                    if (!PlotUi.Pick(m_Story.W, m_Story.D)) { m_Result.Step("story.pick", false, "Pick refused"); StoryFinish(); return; }
                    NextShow(StoryStart + 4);
                    return;
                }
                case StoryStart + 4: // the object tool's preview on the site; shot
                {
                    if (!PlotUi.IsPlacingPlots(out var size) || size.x != m_Story.W || size.y != m_Story.D)
                    {
                        if (++m_StoryWait > PlotUISystem.PrepareTimeoutFrames + 60) { m_Result.Step("story.place", false, "no object tool"); StoryFinish(); }
                        m_ShowFrames = 0;
                        return;
                    }
                    InjectCursor(StoryAim, false);
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null)
                    {
                        var temp = FindPlotTemp(m_StoryPlotPrefab, out m_StoryPreview, out var error);
                        AutoTestResult.Info($"story: preview {(temp == Entity.Null ? "MISSING" : $"at ({m_StoryPreview.m_Position.x:0.0},{m_StoryPreview.m_Position.z:0.0}) Error={error}")}");
                        if (temp == Entity.Null) { if (m_ShowFrames < 400) return; m_Result.Step("story.preview", false, "no preview"); StoryFinish(); return; }
                        StoryCapture("placing");
                        return;
                    }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.placingShot");
                    NextShow(StoryStart + 5);
                    return;
                }
                case StoryStart + 5: // the click
                {
                    if (m_ShowFrames < 5) { InjectCursor(StoryAim, false); return; }
                    if (m_ShowFrames == 20 || m_ShowFrames == 90) { InjectMouse(m_PlotCursor, true); return; }
                    if (m_ShowFrames == 21 || m_ShowFrames == 91) { InjectMouse(m_PlotCursor, false); return; }
                    if (m_ShowFrames < 22) return;
                    m_StoryPlot = FindLivePlot(m_StoryPreview.m_Position, 2f);
                    if (m_StoryPlot == Entity.Null) { if (m_ShowFrames < 200) return; m_Result.Step("story.click", false, "no plot after the clicks"); StoryFinish(); return; }
                    m_Result.Step("story.click", true, PlotSystem.Describe(EntityManager, m_StoryPlot));
                    NextShow(StoryStart + 6);
                    return;
                }
                case StoryStart + 6: // the editor opened by itself: the draft gets the design's settings (what the player picks / paints)
                {
                    if (!m_StoryEdited && (PlotUi.AutoOpened != m_StoryPlot || !ui.IsPanelOpen) && m_ShowFrames < 300) return;
                    if (m_ShowFrames < 30) return;
                    if (!m_StoryEdited)
                    {
                        m_StoryEdited = true;
                        m_ShowFrames = 30;
                        var cur = ui.CurrentDraft;
                        cur.Name = m_StorySrc.Name;
                        cur.Zone = m_StorySrc.Zone; cur.Density = m_StorySrc.Density; cur.StyleId = m_StorySrc.StyleId;
                        cur.Seed = m_StorySrc.Seed; cur.LayoutMode = m_StorySrc.LayoutMode;
                        cur.Cells = m_StorySrc.Cells == null ? null : (CellFunction[])m_StorySrc.Cells.Clone();
                        cur.StyleOptions = new System.Collections.Generic.Dictionary<string, string>(m_StorySrc.StyleOptions);
                        if (m_Options.StoryMinFloors > 0 && m_Options.StoryMaxFloors >= m_Options.StoryMinFloors) { cur.MinFloors = m_Options.StoryMinFloors; cur.MaxFloors = m_Options.StoryMaxFloors; }
                        if (!string.IsNullOrEmpty(m_Options.StoryStyle)) cur.StyleId = m_Options.StoryStyle;
                        if (!string.IsNullOrEmpty(m_Options.StoryName)) cur.Name = m_Options.StoryName;
                        if (!string.IsNullOrEmpty(m_Options.StoryCells))
                        {
                            var cells = BuildingConfigSerializer.CellsFromString(m_Options.StoryCells);
                            if (cells.Length == cur.Width * cur.Depth) cur.Cells = cells;
                            else AutoTestResult.Warn($"story: storyCells has {cells.Length} cells, the plot {cur.Width * cur.Depth}; ignored");
                        }
                        foreach (var kv in (m_Options.StoryOptions ?? "").Split(';'))
                        {
                            var i = kv.IndexOf('=');
                            if (i > 0) cur.StyleOptions[kv.Substring(0, i).Trim()] = kv.Substring(i + 1).Trim();
                        }
                        ui.ApplyUiEditForTest(cur);
                        m_Result.Step("story.editorOpened", PlotUi.AutoOpened == m_StoryPlot && ui.IsPanelOpen, $"auto-opened={PlotUi.AutoOpened == m_StoryPlot}, panel {ui.IsPanelOpen}; draft set to '{cur.Name}' {cur.Zone}/{cur.Density} {cur.StyleId} floors {cur.MinFloors}-{cur.MaxFloors}");
                        return;
                    }
                    // The auto-opened panel keeps showing the fields it opened with: close and reopen it on the plot
                    // (what "Design this plot" does) once the edit is written back to the plot.
                    if (m_ShowFrames == 30 + PlotUISystem.WriteBackFrames + 30) { ui.SetPanelOpenForTest(false); return; }
                    if (m_ShowFrames == 30 + PlotUISystem.WriteBackFrames + 40) { AutoTestResult.Info($"story: editor reopened on the plot: {PlotSystem.OpenInEditor(World, m_StoryPlot)}; draft '{ui.CurrentDraft.Name}' {ui.CurrentDraft.Zone} {ui.CurrentDraft.StyleId}"); return; }
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames < 30 + PlotUISystem.WriteBackFrames + 280) return;
                    if (m_ShowCapture == null) { StoryCapture("editor_grid"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.editorGridShot");
                    NextShow(StoryStart + 7);
                    return;
                }
                case StoryStart + 7: // the editor's settings
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames < 85) { AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs); return; }
                    if (m_ShowFrames < 130) return;
                    if (m_ShowCapture == null) { StoryCapture("editor_settings"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.editorSettingsShot");
                    NextShow(m_Options.StoryGuide ? GuideStart : StoryStart + 8);
                    return;
                }
                case StoryStart + 8: // Build
                {
                    if (m_ShowFrames == 1)
                    {
                        var ok = PlotUi.BuildEditing();
                        m_StoryOrder = PlotUi.LastOrder;
                        m_Result.Step("story.build", ok && m_StoryOrder != null, m_StoryOrder == null ? $"Build refused ('{PlotUi.MessageKey}')" : $"design {m_StoryOrder.ConfigId} '{m_StoryOrder.Name}' ordered");
                        if (!ok || m_StoryOrder == null) StoryFinish();
                        return;
                    }
                    if (m_StoryOrder.Problem != null) { m_Result.Step("story.built", false, m_StoryOrder.Problem); StoryFinish(); return; }
                    var at = m_StoryPlot != Entity.Null && EntityManager.Exists(m_StoryPlot) ? EntityManager.GetComponentData<Transform>(m_StoryPlot).m_Position : m_StoryPreview.m_Position;
                    if (m_StoryBuilding == Entity.Null) m_StoryBuilding = FindDesignBuilding(m_StoryOrder.ConfigId, at, 1f);
                    if (m_StoryBuilding == Entity.Null) { if (m_ShowFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300) { m_Result.Step("story.built", false, "no building"); StoryFinish(); } return; }
                    m_Story.Building = m_StoryBuilding;
                    m_Story.Site = EntityManager.GetComponentData<Transform>(m_StoryBuilding);
                    m_Result.Step("story.built", true, $"{PrefabName(m_StoryBuilding)} L{Level(m_StoryBuilding)} under construction={EntityManager.HasComponent<UnderConstruction>(m_StoryBuilding)}");
                    World.GetOrCreateSystemManaged<ToolSystem>().selected = Entity.Null;
                    NextShow(StoryStart + 9);
                    return;
                }
                case StoryStart + 9: // shot: under construction (a few seconds of simulation for the cranes)
                {
                    if (m_ShowFrames == 1) { ui.SetPanelOpenForTest(false); m_SimSpeed = 1f; SimWindow(true); }
                    DismissUnlockPopups();
                    UiMouse(0.5f, 0.97f);
                    if (m_ShowFrames < 200) return;
                    if (m_ShowFrames == 200) SimWindow(false);
                    if (m_ShowFrames < 260) return;
                    if (!EntityManager.HasComponent<UnderConstruction>(m_StoryBuilding)) { AutoTestResult.Info("story: no construction stage"); NextShow(StoryStart + 10); return; }
                    if (m_ShowCapture == null) { StoryCapture("under_construction"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.constructionShot");
                    NextShow(StoryStart + 10);
                    return;
                }
                case StoryStart + 10: // finished; the simulation runs (residents, traffic)
                {
                    if (m_ShowFrames == 1)
                    {
                        FinishConstruction(m_StoryBuilding);
                        m_SimSpeed = math.pow(2f, math.clamp(m_Options.PlotSpeed, 1, 3) - 1);
                        SimWindow(true);
                        m_ShowRunStart = Now;
                        return;
                    }
                    UiMouse(0.5f, 0.97f);
                    if (Now - m_ShowRunStart < math.max(0.3f, m_Options.ShowcaseMinutes) * 60f) return;
                    SimWindow(false);
                    m_SimSpeed = 1f;
                    ApplyEnvironment(m_Options.TimeOfDay);
                    AutoTestCapture.SetUIVisible(true);
                    m_RenderingSystem.hideOverlay = false;
                    m_Result.Step("story.finished", !EntityManager.HasComponent<UnderConstruction>(m_StoryBuilding), Describe(m_StoryBuilding));
                    ReportHighlights();
                    NextShow(StoryStart + 11);
                    return;
                }
                case StoryStart + 11: // shot: the building, same camera as the editor shots (UI on, then hidden)
                {
                    DismissUnlockPopups();
                    UiMouse(0.5f, 0.97f);
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("built", keepUI: m_ShowFrames < 1000); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.builtShot");
                    if (m_StoryShot < 20) { m_StoryShot = 20; m_ShowFrames = 1000; return; } // second capture: UI hidden
                    NextShow(StoryStart + 12);
                    return;
                }
                case StoryStart + 12: // shot: the info panel
                {
                    DismissUnlockPopups();
                    if (m_ShowFrames == 1) { ProtectedUiOn(m_StoryBuilding); return; }
                    if (m_Options.StoryGuide) { var ts = World.GetOrCreateSystemManaged<ToolSystem>(); if (ts.selected != m_StoryBuilding) ts.selected = m_StoryBuilding; }
                    else HoldCamera(m_StoryBuilding);
                    UiMouse(0.17f, 0.93f);
                    if (m_ShowFrames < 240) return;
                    if (m_ShowCapture == null) { StoryCapture("infopanel"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.infoPanelShot");
                    NextShow(m_Options.StoryGuide ? GuideStart + 10 : StoryStart + 13);
                    return;
                }
                case StoryStart + 13: // the Library editor on the saved design (the info panel's Edit design), the building next to it
                {
                    DismissUnlockPopups();
                    if (m_ShowFrames == 1)
                    {
                        World.GetOrCreateSystemManaged<ToolSystem>().selected = Entity.Null;
                        AutoTestResult.Info($"story: editor on {m_StoryOrder.ConfigId}: {ui.OpenDesignEditor(m_StoryOrder.ConfigId)}");
                        return;
                    }
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames < 300) return;
                    if (m_ShowCapture == null) { StoryCapture("library_editor"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.libraryEditorShot");
                    NextShow(m_Options.StoryGuide ? GuideStart + 20 : StoryStart + 14);
                    return;
                }
                case StoryStart + 14: // scrolled to the settings, the Style dropdown open
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames < 85) { AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs); return; }
                    if (m_ShowFrames == 90) AutoTestResult.Info("story: open the Style dropdown: " + AutoTestCapture.RunScript(OpenDropdownJs));
                    if (m_ShowFrames < 160) return;
                    if (m_ShowCapture == null) { StoryCapture("library_dropdown"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.dropdownShot");
                    NextShow(StoryStart + 15);
                    return;
                }
                case StoryStart + 15: // the zone changed to Mixed use (not saved): the mixed-use hint and the "New zone" rebuild hint
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 1)
                    {
                        AutoTestCapture.RunScript(CloseDropdownJs);
                        var edited = ui.CurrentDraft;
                        edited.Zone = ZoneKind.MixedUse;
                        ui.ReplaceDraftForTest(edited); // what picking "Mixed use" in the Zone dropdown leaves on screen; nothing is saved
                        AutoTestResult.Info($"story: library draft '{edited.Name}' ({edited.Id}) zone -> {edited.Zone}/{edited.Density}, unsaved");
                        return;
                    }
                    if (m_ShowFrames < 85) { AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs); return; }
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("library_zone_hints"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.zoneHintsShot");
                    NextShow(StoryStart + 16);
                    return;
                }
                case StoryStart + 16: // the Zone dropdown open (Mixed use right after Residential)
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 10) AutoTestResult.Info("story: open the Zone dropdown: " + AutoTestCapture.RunScript(OpenZoneDropdownJs));
                    if (m_ShowFrames < 80) return;
                    if (m_ShowCapture == null) { StoryCapture("library_zone_dropdown"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.zoneDropdownShot");
                    NextShow(StoryStart + 17);
                    return;
                }
                case StoryStart + 17: // a small design in the same editor: the schematic drawing keeps its size
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 1)
                    {
                        AutoTestCapture.RunScript(CloseDropdownJs);
                        var small = DesignLibrary.Instance?.StoredConfigs.Where(c => !c.IsService).OrderBy(c => c.Width * c.Depth).FirstOrDefault();
                        AutoTestResult.Info($"story: editor on the smallest design {small?.Id} {small?.Width}x{small?.Depth}: {(small != null && ui.OpenDesignEditor(small.Id))}");
                        return;
                    }
                    if (m_ShowFrames < 300) return;
                    if (m_ShowCapture == null) { StoryCapture("library_editor_small"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("story.smallEditorShot");
                    StoryFinish();
                    return;
                }
            }
        }
            private const int GuideStart = 150;

        /// <summary>Opens the dropdown of the field with this label (Select.tsx: fieldLabel + dropdownToggle in one field).</summary>
        private static string OpenDropdownByLabelJs(string label) =>
            "(function(){var ls=document.querySelectorAll('[class*=\"arch_fieldLabel_\"]');for(var i=0;i<ls.length;i++){if(ls[i].textContent.trim()!=='" + label + "')continue;" +
            "var e=ls[i].parentElement.querySelector('[class*=\"arch_dropdownToggle_\"]');if(!e)continue;var r=e.getBoundingClientRect();" +
            "var o={bubbles:true,cancelable:true,clientX:r.left+r.width/2,clientY:r.top+r.height/2,button:0};" +
            "['mouseover','mouseenter','mousedown','mouseup','click'].forEach(function(n){e.dispatchEvent(new MouseEvent(n,o));});return 'ok';}return 'no field';})();";

        /// <summary>storyGuide: the extra shots of the player guide (see <see cref="AutoTestOptions.StoryGuide"/>).</summary>
        private void TickGuide(ArchitecteUISystem ui)
        {
            switch (m_ShowStage)
            {
                case GuideStart: // plot editor: the Style dropdown open
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames < 60) { AutoTestCapture.RunScript(AutoTestCapture.ScrollToEndJs); return; }
                    if (m_ShowFrames == 70) AutoTestResult.Info("guide: open the Style dropdown: " + AutoTestCapture.RunScript(OpenDropdownByLabelJs("Style")));
                    if (m_ShowFrames < 140) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_style_dropdown"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.styleDropdownShot");
                    NextShow(GuideStart + 1);
                    return;
                }
                case GuideStart + 1: // More options open (growth, colours)
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 1) { AutoTestCapture.RunScript(CloseDropdownJs); return; }
                    if (m_ShowFrames == 20) { ui.SetUiTourForTest("open=more"); return; }
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_more_options"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.moreOptionsShot");
                    NextShow(GuideStart + 2);
                    return;
                }
                case GuideStart + 2: // the Colour variety dropdown open
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 10) AutoTestResult.Info("guide: open the Colour variety dropdown: " + AutoTestCapture.RunScript(OpenDropdownByLabelJs("Colour variety")));
                    if (m_ShowFrames < 80) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_color_variety"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.colorVarietyShot");
                    NextShow(GuideStart + 3);
                    return;
                }
                case GuideStart + 3: // back to the story: Build
                {
                    if (m_ShowFrames == 1) { AutoTestCapture.RunScript(CloseDropdownJs); return; }
                    if (m_ShowFrames == 10) { ui.SetUiTourForTest(""); return; }
                    if (m_ShowFrames < 40) return;
                    NextShow(StoryStart + 8);
                    return;
                }
                case GuideStart + 10: // info panel: the colour tab (vanilla "customize colours" / Recolor)
                {
                    DismissUnlockPopups();
                    var ts = World.GetOrCreateSystemManaged<ToolSystem>();
                    if (ts.selected != m_StoryBuilding) ts.selected = m_StoryBuilding;
                    UiMouse(0.5f, 0.97f);
                    if (m_ShowFrames == 10) { AutoTestCapture.RunScript(ClickVisualTabJs); return; }
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_color_tab"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.colorTabShot");
                    NextShow(StoryStart + 13);
                    return;
                }
                case GuideStart + 20: // Place existing tab (no plot being edited)
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 10) { ui.SetUiTourForTest("tab=place"); return; }
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_place_existing"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.placeExistingShot");
                    NextShow(GuideStart + 21);
                    return;
                }
                case GuideStart + 21: // Library tab
                {
                    UiMouse(0.1f, 0.885f);
                    if (m_ShowFrames == 10) { ui.SetUiTourForTest("tab=library"); return; }
                    if (m_ShowFrames < 150) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_library"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.libraryShot");
                    NextShow(GuideStart + 22);
                    return;
                }
                case GuideStart + 22: // a saved design being placed (Place existing card + the object tool's preview)
                {
                    if (m_ShowFrames == 1)
                    {
                        ui.SetUiTourForTest("");
                        AutoTestResult.Info($"guide: place existing {m_StoryOrder.ConfigId}: {PlotUi.PlaceDesign(m_StoryOrder.ConfigId)}");
                        return;
                    }
                    var site = m_Story.Site;
                    var right = math.rotate(site.m_Rotation, new float3(1, 0, 0));
                    var aim = site.m_Position + right * (m_Story.W * 8f + 12f) - math.rotate(site.m_Rotation, new float3(0, 0, 1)) * 3f;
                    var cam = GetCamera();
                    if (cam != null)
                    {
                        // Building and preview side by side: the pivot halfway, a bit wider than the story camera.
                        var mid = (site.m_Position + aim) * 0.5f;
                        var shift = new UnityEngine.Vector3(mid.x - site.m_Position.x, 0f, mid.z - site.m_Position.z);
                        cam.pivot = cam.pivot + shift;
                        cam.zoom *= 1.25f;
                    }
                    if (!PlotUi.IsPlacingPlots(out _)) { if (m_ShowFrames > 600) { m_Result.Step("guide.placeDesign", false, "no object tool"); StoryFinish(); } return; }
                    InjectCursor(aim, false);
                    if (m_ShowFrames < 200) return;
                    if (m_ShowCapture == null) { StoryCapture("guide_place_design"); return; }
                    if (!m_ShowCapture.Done) return;
                    ShowCaptured("guide.placeDesignShot");
                    StoryFinish();
                    return;
                }
            }
        }
    }
}
