using System;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Prefabs;
using Game.Tools;
using Game.UI.InGame;
using Game.Zones;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>uiTour steps for city service designs (autotest.json "uiTourServices", default on): the Police &amp;
    /// Administration menu with the Architecte shortcut tile, the panel the tile opens (City service · Police
    /// station preselected), the designer with service stats, the built police station with its inspector.</summary>
    public partial class AutoTestSystem
    {
        private Entity m_TourSvcBlock, m_TourSvcBuilding;
        private int m_TourSvcX0;
        private Transform m_TourSvcLot;
        private string m_TourSvcConfigId = "";

        private void AddServiceTourSteps()
        {
            var type = ServiceTypes.Police;
            var template = ServicePrefabBuilder.Template(type.DefaultTemplate, type);
            var tile = ShortcutTiles.For(type.Id);
            int w = m_Options.ServicesWidth, d = m_Options.ServicesDepth;
            if (template == null || tile == null)
            {
                m_Result.Step("uiTour.services", false, $"skipped: template {(template == null ? "missing" : "ok")}, tile {(tile == null ? "missing" : "ok")}");
                return;
            }
            AutoTestRoads.ReadBlocks(EntityManager, m_TourRoad);
            if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_TourRoad, w, d, out m_TourSvcBlock, out m_TourSvcX0))
            {
                m_Result.Step("uiTour.services", false, $"skipped: no free unzoned {w}x{d} lot left on the tour road");
                return;
            }
            var hd = m_TerrainSystem.GetHeightData(true);
            m_TourSvcLot = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_TourSvcBlock), m_TourSvcX0, w, d, ref hd);
            var lotPose = (Func<TourPose>)(() => FrameLot(m_TourSvcLot, w, d, 0f, 1f));
            var builtPose = (Func<TourPose>)(() => FrameLot(m_TourSvcLot, w, d, BuildingHeight(m_TourSvcBuilding), 1f));
            var toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();

            m_Tour.Add(new TourStep
            {
                Name = "service_menu",
                Shows = "the game's Police & Administration menu open (vanilla police station selected, placing it under the cursor) with the 'Architecte police station' tile (blueprint icon) at the end of the Police list; Architecte panel closed",
                Ui = "",
                Apply = f =>
                {
                    if (f == 1)
                    {
                        m_Tool.Deactivate();
                        m_Tool.ClearScriptedHover();
                        m_TourUi.SetPanelOpenForTest(false);
                        return false;
                    }
                    if (f < 3) return false;
                    var ok = toolSystem.ActivatePrefabTool(template.Prefab);
                    AutoTestResult.Info(TourLog + $"ActivatePrefabTool('{template.Name}') -> {ok}; menu shows tile '{tile.name}'");
                    return true;
                },
                Pose = lotPose,
                Ready = () => toolSystem.activePrefab == template.Prefab,
                Exit = () =>
                {
                    var line = DescribeToolbarEntry(tile, out var inMenu);
                    m_Result.Step("uiTour.serviceMenu", inMenu, line);
                },
            });
            m_Tour.Add(new TourStep
            {
                Name = "service_shortcut",
                Shows = "after clicking the 'Architecte police station' tile: the game menu closed, the Architecte panel on New building (picking a lot) with Zone = City service and Service = Police station",
                Ui = "tab=new",
                Apply = f =>
                {
                    var ok = toolSystem.ActivatePrefabTool(tile);
                    AutoTestResult.Info(TourLog + $"ActivatePrefabTool('{tile.name}') -> {ok}");
                    return true;
                },
                Pose = lotPose,
                Ready = () => ToolActive() && m_TourUi.IsPanelOpen && m_Tool.Phase == BuildToolPhase.Picking && BuildingProfile.ServiceTypeOf(m_TourUi.CurrentDraft) == type,
                Exit = () => m_Result.Step("uiTour.serviceShortcut", ToolActive() && m_TourUi.IsPanelOpen && BuildingProfile.ServiceTypeOf(m_TourUi.CurrentDraft) == type,
                    $"tool active={ToolActive()} panel={m_TourUi.IsPanelOpen} draft type={BuildingProfile.ServiceTypeOf(m_TourUi.CurrentDraft)?.Id ?? "-"}"),
            });
            m_Tour.Add(new TourStep
            {
                Name = "service_designer",
                Shows = $"the {w}x{d} lot locked; the designer for a police station: grid, preview, service stats (patrol cars, jail capacity, workplaces, upkeep, construction cost), Zone = City service, Service = Police station, parking hint instead of the Surface/Underground toggle",
                Ui = "tab=new",
                Apply = f =>
                {
                    if (f == 1)
                    {
                        if (!m_Tool.ChooseLot(m_TourSvcBlock, m_TourSvcX0, m_TourSvcX0, w, d))
                            throw new InvalidOperationException($"ChooseLot refused: {m_Tool.MessageKey} {m_Tool.MessageDetail}");
                        return false;
                    }
                    if (f < 4) return false;
                    m_TourToolUi.SyncDraftWithLot();
                    var draft = m_TourUi.CurrentDraft;
                    if (BuildingProfile.ServiceTypeOf(draft) != type) BuildingProfile.SetServiceType(draft, type);
                    draft.Name = "Police HQ";
                    draft.Seed = 4242;
                    draft.LayoutMode = LayoutMode.Auto;
                    draft.Cells = null;
                    if (!string.IsNullOrEmpty(m_Options.BuildNewStyle)) draft.StyleId = m_Options.BuildNewStyle;
                    m_TourUi.ReplaceDraftForTest(draft);
                    return true;
                },
                Pose = lotPose,
                Ready = () => m_Tool.Phase == BuildToolPhase.Editing && !m_TourUi.PreviewPendingForTest,
            });
            m_Tour.Add(new TourStep
            {
                Name = "service_built",
                Shows = "the built police station on its lot (no zoning), selected: the game's inspector with the police station's own sections (vehicles, jail) and the 'Architecte' section (name, size · City service: Police station)",
                Ui = "",
                Apply = f =>
                {
                    if (f == 1)
                    {
                        var ok = m_TourToolUi.BuildDraft();
                        m_TourSvcConfigId = m_TourToolUi.LastBuiltConfigId ?? "";
                        AutoTestResult.Info(TourLog + $"service Build -> {ok}; saved as '{m_TourSvcConfigId}'");
                        if (!ok) { m_Result.Step("uiTour.serviceBuilt", false, $"BuildDraft refused: {m_Tool.MessageKey} {m_Tool.MessageDetail}"); return true; }
                        return false;
                    }
                    var design = PrefabRegistry.ServiceFor(m_TourSvcConfigId);
                    var prefab = design != null ? PrefabRegistry.GetLevelEntity(m_PrefabSystem, design, 1) : Entity.Null;
                    if (prefab != Entity.Null) m_TourSvcBuilding = FindBuilding(prefab, m_TourSvcLot.m_Position, 2f);
                    if (m_TourSvcBuilding == Entity.Null)
                    {
                        if (m_Tool.MessageKey == "Build.Msg.Failed" || f > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                        {
                            m_Result.Step("uiTour.serviceBuilt", false, $"no building after {f} frames: '{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                            return true;
                        }
                        return false;
                    }
                    m_Tool.Deactivate();
                    m_TourUi.SetPanelOpenForTest(false);
                    toolSystem.selected = m_TourSvcBuilding;
                    m_TourBuilding = m_TourSvcBuilding; // TourInfoSectionShown compares these
                    m_TourConfigId = m_TourSvcConfigId;
                    return true;
                },
                Pose = builtPose,
                Ready = () => m_TourSvcBuilding == Entity.Null || TourInfoSectionShown(),
                Exit = () =>
                {
                    var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
                    m_Result.Step("uiTour.serviceBuilt", m_TourSvcBuilding != Entity.Null && TourInfoSectionShown(),
                        $"building {(m_TourSvcBuilding == Entity.Null ? "-" : $"{m_TourSvcBuilding.Index}:{m_TourSvcBuilding.Version} '{PrefabName(m_TourSvcBuilding)}'")}; section visible={info.visible} design '{info.ConfigId}'");
                    toolSystem.selected = Entity.Null;
                },
            });
        }
    }
}
