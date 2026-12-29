using System;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Game.Zones;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "buildNew": the "New building" flow on an UNZONED road, through the same calls the
    /// panel makes. Tool → ChooseLot (= drag release) → the UI system presets the draft to the lot → the harness
    /// edits it (zone / density / style, like the pickers) → BuildDraft (= the Build button: save as a new design,
    /// runtime registration, wait for the prefab, zone the lot cells, spawn) → checks: registered, spawned on the
    /// lot, lot cells zoned (only them), construction finishes, not condemned after the zone check.</summary>
    public partial class AutoTestSystem
    {
        private RoadPlan m_NewRoad;
        private int m_NewStage, m_NewStageFrames;
        private Entity m_NewBlock, m_NewL1, m_NewBuilding;
        private int m_NewX0;
        private string m_NewConfigId = "";
        private RegisteredDesign m_NewVariant;
        private float3 m_NewExpected;
        private quaternion m_NewRotation;
        private bool m_NewRezoned;
        private int m_NewRezoneIssued;
        private RegisteredDesign m_NewOldVariant;
        private Entity m_NewOldBuilding;

        private void NextNewStage(int s) { m_NewStage = s; m_NewStageFrames = 0; }

        private void TickBuildNew()
        {
            m_NewStage = 1;
            int w = m_Options.BuildNewWidth, d = m_Options.BuildNewDepth;
            m_NewRoad = m_Roads.FirstOrDefault(r => r.Unzoned);
            if (m_NewRoad == null) { m_Result.Step("buildNew.lot", false, "no unzoned test road was built"); FinishBuildNew(); return; }
            AutoTestRoads.ReadBlocks(EntityManager, m_NewRoad);
            if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_NewRoad, w, d, out m_NewBlock, out m_NewX0))
            {
                m_Result.Step("buildNew.lot", false, $"no free unzoned {w}x{d} lot on road#{m_NewRoad.Index} ({m_NewRoad.SouthBlocks.Count} south block(s))");
                FinishBuildNew();
                return;
            }
            m_Result.Step("buildNew.lot", true, $"road#{m_NewRoad.Index} {AutoTestRoads.DescribeBlock(EntityManager, m_NewBlock)} x{m_NewX0}+{w} depth {d}, all lot cells unzoned");
            m_Tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
            World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(true); // the tool ends while the panel is closed
            m_Tool.ActivateNew();
            Enter(Phase.BuildNewChoose);
        }

        private void TickBuildNewChoose()
        {
            if (m_Tool.Phase != BuildToolPhase.Picking && m_PhaseFrames < 120) return;
            if (m_PhaseFrames < 10) return;
            int w = m_Options.BuildNewWidth, d = m_Options.BuildNewDepth;
            var active = World.GetOrCreateSystemManaged<ToolSystem>().activeTool == m_Tool;
            m_Result.Step("buildNew.activate", active && m_Tool.Phase == BuildToolPhase.Picking && m_Tool.Mode == BuildToolMode.New, $"active={active} phase={m_Tool.Phase} mode={m_Tool.Mode}");
            CheckDragProjection(w, d);
            var chosen = m_Tool.ChooseLot(m_NewBlock, m_NewX0, m_NewX0, w, d);
            var lot = m_Tool.Lot;
            m_Result.Step("buildNew.chooseLot", chosen && m_Tool.Phase == BuildToolPhase.Editing && lot != null && lot.Selection.Zone == 0,
                $"{BuildInCityToolSystem.Describe(lot)}; phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
            if (!chosen) { m_Tool.Deactivate(); FinishBuildNew(); return; }
            Enter(Phase.BuildNewBuild);
        }

        /// <summary>The in-world drag (width along the road, depth away from it) on the real test block: cursor
        /// positions at cell centres and past the block go through the tool's own projection (DragLot), and the
        /// block's row axis must point away from the road (Block.m_Direction faces the road).</summary>
        private void CheckDragProjection(int w, int d)
        {
            var block = EntityManager.GetComponentData<Block>(m_NewBlock);
            int bw = block.m_Size.x, bd = block.m_Size.y;
            float3 Cell(int x, int y) => ZoneUtils.GetCellPosition(block, new int2(x, y));
            var awayFromRoad = math.dot((Cell(0, 1) - Cell(0, 0)).xz, block.m_Direction) < 0f;
            var engaged = false;
            var along = BuildInCityToolSystem.DragLot(block, m_NewX0, 0, Cell(m_NewX0 + w - 1, 0), w, 2, ref engaged);
            var behind = BuildInCityToolSystem.DragLot(block, m_NewX0, 0, Cell(m_NewX0 + w - 1, bd + 3), w, 2, ref engaged);
            var diag = BuildInCityToolSystem.DragLot(block, m_NewX0, 0, Cell(m_NewX0 + w - 1, d - 1) + new float3(1.5f, 0, 1.5f), w, 2, ref engaged);
            var road = BuildInCityToolSystem.DragLot(block, m_NewX0, 0, Cell(m_NewX0 + w - 1, -2), w, 2, ref engaged);
            var maxD = math.min(bd, Architecte.Core.Placement.LotPicker.MaxLotDepth);
            var ok = awayFromRoad
                && along == (m_NewX0, w, 2)
                && diag == (m_NewX0, w, d)
                && behind == (m_NewX0, w, maxD)
                && road == (m_NewX0, w, 1);
            m_Result.Step("buildNew.dragProjection", ok,
                $"block {bw}x{bd}, anchor x{m_NewX0} row 0: along road {along}, to ({m_NewX0 + w - 1},{d - 1}) {diag}, behind the block {behind} (max {maxD}), over the road {road}; rows away from road={awayFromRoad}");
        }

        private void TickBuildNewBuild()
        {
            if (m_PhaseFrames < 3) return; // let the UI system see the lock (it presets the draft in UIUpdate)
            int w = m_Options.BuildNewWidth, d = m_Options.BuildNewDepth;
            var ui = World.GetOrCreateSystemManaged<BuildInCityUISystem>();
            var main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            ui.SyncDraftWithLot();
            var draft = main.CurrentDraft;
            m_Result.Step("buildNew.draftPreset", draft.Width == w && draft.Depth == d && string.IsNullOrEmpty(draft.Id),
                $"draft {draft.Width}x{draft.Depth} id='{draft.Id}' name='{draft.Name}' (want {w}x{d}, no id)");
            // What the panel's pickers would do.
            if (Enum.TryParse<ZoneKind>(m_Options.BuildNewZone, true, out var zone)) draft.Zone = zone;
            if (Enum.TryParse<Density>(m_Options.BuildNewDensity, true, out var density)) draft.Density = density;
            if (!string.IsNullOrEmpty(m_Options.BuildNewStyle)) draft.StyleId = m_Options.BuildNewStyle;
            draft.Name = "AutoTest unique " + DateTime.Now.ToString("HHmmss");
            draft.Seed = 4242;
            draft.LayoutMode = LayoutMode.Auto;
            draft.Cells = null;
            // Parking mode explicitly (buildNewParking), else the zone default, like the panel's Parking toggle.
            var parking = string.Equals(m_Options.BuildNewParking, "underground", StringComparison.OrdinalIgnoreCase) ? Architecte.Core.Layout.ParkingMode.Underground
                : string.Equals(m_Options.BuildNewParking, "surface", StringComparison.OrdinalIgnoreCase) ? Architecte.Core.Layout.ParkingMode.Surface
                : Architecte.Core.Layout.ParkingModes.DefaultFor(draft.Zone, draft.Density);
            Architecte.Core.Layout.ParkingModes.Set(draft, parking);
            m_Result.Fact("buildNew.parking", parking.ToString());
            main.SetDraftConfig(draft);
            var built = ui.BuildDraft();
            m_NewConfigId = ui.LastBuiltConfigId;
            m_Result.Step("buildNew.build", built && m_Tool.Phase == BuildToolPhase.Building,
                $"BuildDraft -> {built}; saved as '{m_NewConfigId}' ({draft.Zone}/{draft.Density} {draft.StyleId}); phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
            if (!built) { m_Tool.Deactivate(); FinishBuildNew(); return; }
            var block = EntityManager.GetComponentData<Block>(m_NewBlock);
            var hd = m_TerrainSystem.GetHeightData(true);
            var t = LotSpawner.LotTransform(block, m_NewX0, w, d, ref hd);
            m_NewExpected = t.m_Position;
            m_NewRotation = t.m_Rotation;
            NextNewStage(1);
            Enter(Phase.BuildNewRun);
        }

        private void TickBuildNewRun()
        {
            m_NewStageFrames++;
            int w = m_Options.BuildNewWidth, d = m_Options.BuildNewDepth;
            switch (m_NewStage)
            {
                case 1: // registration → prefab ready → zoning → spawn (LotSpawnSystem), game paused
                {
                    if (m_NewVariant == null)
                    {
                        m_NewVariant = PrefabRegistry.ForConfig(m_NewConfigId).FirstOrDefault(v => v.LotWidth == w && v.LotDepth == d && FindBuildingAny(v) != Entity.Null);
                        if (m_NewVariant == null)
                        {
                            var failed = m_Tool.MessageKey == "Build.Msg.Failed";
                            if (failed || m_NewStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                            {
                                var regs = PrefabRegistry.ForConfig(m_NewConfigId);
                                m_Result.Step("buildNew.spawned", false, $"no building after {m_NewStageFrames} frames; {regs.Count} variant(s) registered ({string.Join(", ", regs.Select(r => r.ZoneName))}); tool phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                                m_Tool.Deactivate();
                                FinishBuildNew();
                            }
                            return;
                        }
                        m_NewL1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_NewVariant, 1);
                        m_NewBuilding = FindBuildingAny(m_NewVariant);
                    }
                    var t = EntityManager.GetComponentData<Transform>(m_NewBuilding);
                    var dist = math.distance(t.m_Position.xz, m_NewExpected.xz);
                    var facing = math.dot(math.rotate(t.m_Rotation, new float3(0, 0, 1)), math.rotate(m_NewRotation, new float3(0, 0, 1)));
                    var uc = EntityManager.HasComponent<UnderConstruction>(m_NewBuilding);
                    m_Result.Step("buildNew.registered", true, $"'{m_NewConfigId}' registered: variant {m_NewVariant.DesignId} zone '{m_NewVariant.ZoneName}' ({PrefabRegistry.ForConfig(m_NewConfigId).Count} variant(s))");
                    m_Result.Step("buildNew.spawned", true, $"building {m_NewBuilding.Index}:{m_NewBuilding.Version} '{PrefabName(m_NewBuilding)}' after {m_NewStageFrames} frames (save → register → zone → spawn), underConstruction={uc}; tool phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                    m_Result.Step("buildNew.onLot", dist < 1f && facing > 0.99f, $"{dist:0.00} m from the lot centre of block {m_NewBlock.Index} x{m_NewX0}+{w}x{d}; facing the road dot={facing:0.000}");
                    var zoneType = ZoneTypeOf(m_NewVariant.ZoneName);
                    AutoTestRoads.CountLotZone(EntityManager, m_NewBlock, m_NewX0, w, d, zoneType, out var visible, out var zoned, out var behind);
                    m_Result.Step("buildNew.zoned", visible > 0 && zoned == visible && behind == 0, $"{zoned}/{visible} visible lot cell(s) zoned '{m_NewVariant.ZoneName}' (ZoneType {zoneType.m_Index}); {behind} cell(s) behind the lot got a zone (want 0)");
                    m_Result.Step("buildNew.toolBackToPicking", m_Tool.Phase == BuildToolPhase.Picking && m_Tool.MessageKey == "Build.Msg.Built", $"phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                    m_Tool.Deactivate();
                    World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
                    if (!m_NewRezoned && !string.IsNullOrEmpty(m_Options.BuildNewRezone)) { StartRezone(uc); return; }
                    if (uc)
                    {
                        var c = EntityManager.GetComponentData<UnderConstruction>(m_NewBuilding);
                        c.m_Progress = 100;
                        EntityManager.SetComponentData(m_NewBuilding, c);
                    }
                    SimWindow(true);
                    NextNewStage(2);
                    return;
                }
                case 10: // rezone: the copy on the retired variant is deleted and rebuilt on the new zone (game paused)
                {
                    var current = PrefabRegistry.ForConfig(m_NewConfigId).FirstOrDefault(v => FindBuildingAny(v) != Entity.Null);
                    var failed = DesignMigrationSystem.Failed > 0;
                    if (current == null && !failed)
                    {
                        if (m_NewStageFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                        {
                            m_Result.Step("buildNew.rezone", false, $"no rebuilt building after {m_NewStageFrames} frames; migration issued {DesignMigrationSystem.Issued - m_NewRezoneIssued}, spawned {DesignMigrationSystem.Spawned}, failed {DesignMigrationSystem.Failed}; old building exists={EntityManager.Exists(m_NewOldBuilding)}");
                            FinishBuildNew();
                        }
                        return;
                    }
                    var oldGone = !EntityManager.Exists(m_NewOldBuilding) || EntityManager.HasComponent<Deleted>(m_NewOldBuilding);
                    var oldLeft = FindBuildingAny(m_NewOldVariant);
                    if (current == null || failed)
                    {
                        m_Result.Step("buildNew.rezone", false, $"rebuild failed (failed={DesignMigrationSystem.Failed}); old building gone={oldGone}");
                        FinishBuildNew();
                        return;
                    }
                    m_NewVariant = current;
                    m_NewBuilding = FindBuildingAny(current);
                    m_NewL1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, current, 1);
                    var uc2 = EntityManager.HasComponent<UnderConstruction>(m_NewBuilding);
                    var retired = m_NewOldVariant.Retired;
                    var t2 = EntityManager.GetComponentData<Transform>(m_NewBuilding);
                    var dist2 = math.distance(t2.m_Position.xz, m_NewExpected.xz);
                    var ok = oldGone && oldLeft == Entity.Null && uc2 && retired && current.DesignId != m_NewOldVariant.DesignId && dist2 < 1f;
                    m_Result.Step("buildNew.rezone", ok,
                        $"'{m_NewOldVariant.DesignId}' (retired={retired}) -> building {m_NewBuilding.Index}:{m_NewBuilding.Version} '{PrefabName(m_NewBuilding)}' zone '{current.ZoneName}' after {m_NewStageFrames} frames; underConstruction={uc2}; old building gone={oldGone}, copies left on the old variant={(oldLeft == Entity.Null ? 0 : 1)}; {dist2:0.00} m from the lot centre");
                    m_Result.Fact("buildNewRezonedPrefab", PrefabName(m_NewBuilding));
                    if (uc2)
                    {
                        var c = EntityManager.GetComponentData<UnderConstruction>(m_NewBuilding);
                        c.m_Progress = 100;
                        EntityManager.SetComponentData(m_NewBuilding, c);
                    }
                    SimWindow(true);
                    NextNewStage(2);
                    return;
                }
                case 2:
                    if (!EntityManager.Exists(m_NewBuilding)) { m_Result.Step("buildNew.construction", false, "building vanished"); FinishBuildNew(); return; }
                    if (EntityManager.HasComponent<UnderConstruction>(m_NewBuilding))
                    {
                        if (m_NewStageFrames > 3000) { m_Result.Step("buildNew.construction", false, "still UnderConstruction after 3000 frames"); FinishBuildNew(); }
                        return;
                    }
                    m_Result.Step("buildNew.construction", true, $"finished after {m_NewStageFrames} frames, prefab '{PrefabName(m_NewBuilding)}'");
                    NextNewStage(3);
                    return;
                case 3: // ZoneCheckSystem has had time to look at it
                {
                    if (m_NewStageFrames < 300) return;
                    var exists = EntityManager.Exists(m_NewBuilding);
                    var condemned = exists && EntityManager.HasComponent<Condemned>(m_NewBuilding);
                    m_Result.Step("buildNew.notCondemned", exists && !condemned, $"exists={exists} condemned={condemned} after {m_NewStageFrames} simulated frames");
                    var zoneType = ZoneTypeOf(m_NewVariant.ZoneName);
                    AutoTestRoads.CountLotZone(EntityManager, m_NewBlock, m_NewX0, w, d, zoneType, out var visible, out var zoned, out _);
                    var ok = exists && !condemned && zoned == visible && visible > 0;
                    m_Result.Step("buildNew", ok, $"'{(exists ? PrefabName(m_NewBuilding) : "-")}' on an unzoned road: zoned {zoned}/{visible}, condemned={condemned}");
                    m_Result.Fact("buildNewConfig", m_NewConfigId);
                    m_Result.Fact("buildNewBuilding", exists ? $"{m_NewBuilding.Index}:{m_NewBuilding.Version}" : "-");
                    m_Result.Fact("buildNewCondemned", condemned);
                    FinishBuildNew();
                    return;
                }
            }
        }

        /// <summary>buildNewRezone: what the library editor's Save does with a changed zone, while the building is
        /// still a construction site (the in-game report: "changed its zone during construction, it still got built
        /// as commercial, and loaded greyed out").</summary>
        private void StartRezone(bool underConstruction)
        {
            m_NewRezoned = true;
            var parts = m_Options.BuildNewRezone.Split('/');
            var lib = Architecte.Mod.Library.DesignLibrary.Instance;
            var cfg = lib?.Get(m_NewConfigId);
            if (cfg == null || !Enum.TryParse<ZoneKind>(parts[0], true, out var zone)) { m_Result.Step("buildNew.rezone", false, $"bad buildNewRezone '{m_Options.BuildNewRezone}' or design '{m_NewConfigId}' missing"); FinishBuildNew(); return; }
            var density = parts.Length > 1 && Enum.TryParse<Density>(parts[1], true, out var dd) ? dd : cfg.Density;
            var from = $"{cfg.Zone}/{cfg.Density}";
            cfg.Zone = zone;
            cfg.Density = density;
            m_NewOldVariant = m_NewVariant;
            m_NewOldBuilding = m_NewBuilding;
            m_NewRezoneIssued = DesignMigrationSystem.Issued;
            lib.Save(cfg);
            AutoTestResult.Info($"buildNew.rezone: design '{m_NewConfigId}' saved {from} -> {zone}/{density} while building {m_NewBuilding.Index}:{m_NewBuilding.Version} on '{m_NewVariant.DesignId}' is underConstruction={underConstruction}");
            NextNewStage(10);
        }

        /// <summary>A building of any level of this variant near the expected lot centre.</summary>
        private Entity FindBuildingAny(RegisteredDesign v)
        {
            for (var level = 1; level <= 5; level++)
            {
                var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                if (p == Entity.Null) continue;
                var b = FindBuilding(p, m_NewExpected, 2f);
                if (b != Entity.Null) return b;
            }
            return Entity.Null;
        }

        private ZoneType ZoneTypeOf(string zoneName)
            => AutoTestRoads.TryZone(EntityManager, zoneName, out _, out var type) ? type : ZoneType.None;

        private void FinishBuildNew()
        {
            m_NewStage = 99;
            SimWindow(false);
            AfterVerify();
        }
    }
}
