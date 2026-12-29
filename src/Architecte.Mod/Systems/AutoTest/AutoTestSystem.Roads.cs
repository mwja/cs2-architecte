using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Roads + zoning, the Build-in-city tool check and the embedded lot test (autotest.json "roads",
    /// "placeOnRoad", "buildTool", "lotTest"). Flow: Site → Roads → WaitRoads → Zone → WaitZone → Place →
    /// VerifyPlace → BuildTool… → LotTest… → Shots. The city stays paused (ZoneSpawnSystem is a GameSimulation
    /// system and doesn't run paused, so nothing fills the lots) except in "simulation windows" for construction
    /// and level-ups, during which ZoneSpawnSystem is disabled unless "zoneSpawns": true.</summary>
    public partial class AutoTestSystem
    {
        private readonly List<RoadPlan> m_Roads = new List<RoadPlan>();
        private Entity m_RoadPrefab;
        private RegisteredDesign m_LotDesign, m_BuildVariant;
        private bool m_SimWindow, m_SimForce;
        private ZoneSpawnSystem m_ZoneSpawnSystem;

        // build tool run
        private BuildInCityToolSystem m_Tool;
        private int m_BuildStage, m_BuildStageFrames, m_BuildLevel;
        private Entity m_BuildBlock, m_BuildL1, m_BuildBuilding;
        private int m_BuildX0, m_BuildW, m_BuildD;
        private float3 m_BuildExpected;
        private quaternion m_BuildRotation;
        private bool m_BuildOk;

        // lot test run
        private LotTestSystem m_LotTest;
        private Entity m_LotBuilding;

        private bool RoadsWanted => m_Options.AnyRoads;

        // ------------------------------------------------------------------ simulation windows

        private void SimWindow(bool on, bool force = true)
        {
            if (m_ZoneSpawnSystem == null) m_ZoneSpawnSystem = World.GetOrCreateSystemManaged<ZoneSpawnSystem>();
            if (on && !m_SimWindow)
            {
                m_ZoneSpawnSystem.Enabled = m_Options.ZoneSpawns;
                AutoTestResult.Info($"simulation window open (ZoneSpawnSystem {(m_Options.ZoneSpawns ? "running" : "disabled")})");
            }
            if (!on && m_SimWindow)
            {
                m_SimulationSystem.selectedSpeed = 0f;
                m_ZoneSpawnSystem.Enabled = true;
                AutoTestResult.Info("simulation window closed (paused)");
            }
            m_SimWindow = on;
            m_SimForce = on && force;
            if (m_SimForce) m_SimulationSystem.selectedSpeed = m_SimSpeed;
        }

        // ------------------------------------------------------------------ design choice + road plan (Site phase)

        private RegisteredDesign ResolveDesign(string id, List<RegisteredDesign> selected)
        {
            if (id != null)
                return selected.FirstOrDefault(d => d.DesignId == id || d.ConfigId == id)
                       ?? PrefabRegistry.Designs.OrderBy(d => d.DesignId, StringComparer.Ordinal).FirstOrDefault(d => d.DesignId == id || d.ConfigId == id);
            return selected.FirstOrDefault(d => !SpawnPolicy.IsNatural(d)) ?? selected.FirstOrDefault();
        }

        private int2 LotOf(RegisteredDesign d)
        {
            var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, 1);
            return l1 != Entity.Null && EntityManager.HasComponent<BuildingData>(l1) ? EntityManager.GetComponentData<BuildingData>(l1).m_LotSize : new int2(d.LotWidth, d.LotDepth);
        }

        private RegisteredDesign VariantOf(Row row) => PrefabRegistry.Designs.FirstOrDefault(d => d.DesignId == row.DesignId);

        /// <summary>Columns needed per zone → road plans. Called from TickSite before the site is chosen.</summary>
        private void PlanRoads(List<RegisteredDesign> selected)
        {
            m_Roads.Clear();
            var cols = new Dictionary<string, int>(StringComparer.Ordinal);
            void Need(string zone, int n) { if (zone != null) cols[zone] = (cols.TryGetValue(zone, out var c) ? c : 0) + n; }
            if (m_Options.PlaceOnRoad)
                foreach (var row in m_Rows)
                    Need(VariantOf(row)?.ZoneName, row.Items.Sum(i => i.LotWidth + 1) + 1);
            if (m_Options.LotTest)
            {
                m_LotDesign = ResolveDesign(m_Options.LotTestDesign, selected);
                if (m_LotDesign != null) Need(m_LotDesign.ZoneName, (LotOf(m_LotDesign).x + 1) * 2 + 2); // our lot + the guard's vanilla lot
                m_Result.Step("lotTest.design", m_LotDesign != null, m_LotDesign != null
                    ? $"{m_LotDesign.DesignId} ({(SpawnPolicy.IsNatural(m_LotDesign) ? "natural" : "place-only")}) zone '{m_LotDesign.ZoneName}' lot {LotOf(m_LotDesign).x}x{LotOf(m_LotDesign).y}"
                    : $"no design for '{m_Options.LotTestDesign ?? "<auto>"}'");
            }
            if (m_Options.BuildTool)
            {
                m_BuildVariant = ResolveDesign(m_Options.BuildDesign, selected);
                if (m_BuildVariant != null) Need(m_BuildVariant.ZoneName, LotOf(m_BuildVariant).x + 2);
                m_Result.Step("buildTool.design", m_BuildVariant != null, m_BuildVariant != null
                    ? $"{m_BuildVariant.DesignId} (config {m_BuildVariant.ConfigId}, {(SpawnPolicy.IsNatural(m_BuildVariant) ? "natural" : "place-only")}) zone '{m_BuildVariant.ZoneName}' lot {LotOf(m_BuildVariant).x}x{LotOf(m_BuildVariant).y}"
                    : $"no design for '{m_Options.BuildDesign ?? "<auto>"}'");
            }
            if (m_Options.Protected)
            {
                m_ProtVariant = ResolveDesign(m_Options.ProtectedDesign ?? m_Options.BuildDesign, selected);
                if (m_ProtVariant != null) Need(m_ProtVariant.ZoneName, LotOf(m_ProtVariant).x + 1 + 6 + 2); // ours + a vanilla control (≤ 5 wide) + gaps
                m_Result.Step("protected.design", m_ProtVariant != null, m_ProtVariant != null
                    ? $"{m_ProtVariant.DesignId} (config {m_ProtVariant.ConfigId}, {(SpawnPolicy.IsNatural(m_ProtVariant) ? "natural" : "place-only")}) zone '{m_ProtVariant.ZoneName}' lot {LotOf(m_ProtVariant).x}x{LotOf(m_ProtVariant).y}"
                    : $"no design for '{m_Options.ProtectedDesign ?? m_Options.BuildDesign ?? "<auto>"}'");
            }
            if (cols.Count == 0 && selected.Count > 0) Need(selected[0].ZoneName, 8);
            foreach (var k in cols.Keys.ToList()) cols[k] += 4; // spare
            var notes = new List<string>();
            m_Roads.AddRange(AutoTestRoads.Plan(EntityManager, cols, notes));
            if (m_Options.BuildNew)
                m_Roads.Add(new RoadPlan { Index = m_Roads.Count, ZoneName = null, Unzoned = true, Cells = math.max(16, m_Options.BuildNewWidth + 12) });
            if (m_Options.Services) // last unzoned road (TickServices)
                m_Roads.Add(new RoadPlan { Index = m_Roads.Count, ZoneName = null, Unzoned = true, Cells = math.max(16, ServiceRoadCells()) });
            foreach (var n in notes) m_Result.Step("roads.plan", false, n);
            AutoTestResult.Info($"road plan: {m_Roads.Count} road(s): " + string.Join("; ", m_Roads.Select(r => r.ToString())));
        }

        // ------------------------------------------------------------------ roads

        private void TickRoads()
        {
            m_RoadPrefab = AutoTestRoads.FindRoadPrefab(EntityManager, m_PrefabSystem, m_Options.RoadPrefab, out var pdet);
            if (m_RoadPrefab == Entity.Null || m_Roads.Count == 0)
            {
                m_Result.Step("roads.create", false, m_Roads.Count == 0 ? "no road planned" : pdet);
                Enter(Phase.Place);
                return;
            }
            var seed = 777;
            foreach (var r in m_Roads) AutoTestRoads.CreateCourse(EntityManager, m_RoadPrefab, r.Start, r.End, seed++);
            if (m_Options.RearRoad && m_Options.RearRoadFirst) CreateRearRoadFirst();
            m_Result.Step("roads.create", true, $"prefab {pdet}; {m_Roads.Count} CreationDefinition(Permanent)+NetCourse definition(s): " + string.Join("; ", m_Roads.Select(r => r.ToString())));
            Enter(Phase.WaitRoads);
        }

        private void TickWaitRoads()
        {
            if (m_PhaseFrames < 10 || m_PhaseFrames % 10 != 0) return;
            var ready = true;
            foreach (var r in m_Roads)
            {
                if (r.Edge == Entity.Null || !EntityManager.Exists(r.Edge)) r.Edge = AutoTestRoads.FindEdge(EntityManager, m_RoadPrefab, r.Start, r.End);
                AutoTestRoads.ReadBlocks(EntityManager, r);
                var info = AutoTestRoads.Inspect(EntityManager, r.Edge);
                var visible = r.SouthBlocks.Any(b => AutoTestRoads.VisibleCells(EntityManager, b) > 0);
                if (r.Edge == Entity.Null || info.SubLanes == 0 || r.Blocks.Count == 0 || !visible || m_PhaseFrames < 60) ready = false;
            }
            if (!ready && m_PhaseFrames < 900) return;
            var ok = true;
            int edges = 0, lanes = 0, blocks = 0;
            foreach (var r in m_Roads)
            {
                var info = AutoTestRoads.Inspect(EntityManager, r.Edge);
                var near = AutoTestRoads.CountEdgesNear(EntityManager, m_RoadPrefab, r);
                var good = r.Edge != Entity.Null && info.SubLanes > 0 && r.Blocks.Count > 0;
                ok &= good;
                if (r.Edge != Entity.Null) edges++;
                lanes += info.SubLanes;
                blocks += r.Blocks.Count;
                m_Result.Step($"road#{r.Index}", good, r.Edge == Entity.Null
                    ? $"no edge found at the planned ends ({near} edge(s) of the prefab along the road line)"
                    : $"edge {r.Edge.Index}:{r.Edge.Version} nodes {info.Nodes} length {info.Length:0.0} m; subLanes={info.SubLanes} (car {info.CarLanes}, pedestrian {info.PedestrianLanes}); " +
                      $"zoning composition={info.ZoningComposition}; blocks={r.Blocks.Count} (south {r.SouthBlocks.Count}); visible cells={r.Blocks.Sum(b => AutoTestRoads.VisibleCells(EntityManager, b))}");
                foreach (var b in r.Blocks) AutoTestResult.Info($"  road#{r.Index} " + AutoTestRoads.DescribeBlock(EntityManager, b));
            }
            m_Result.Fact("roadEdges", edges);
            m_Result.Fact("roadSubLanes", lanes);
            m_Result.Fact("roadBlocks", blocks);
            m_Result.Step("roads", ok, $"{edges}/{m_Roads.Count} edge(s), {lanes} sub-lane(s), {blocks} zone block(s) after {m_PhaseFrames} frames");
            Enter(blocks > 0 ? Phase.Zone : Phase.Place);
        }

        // ------------------------------------------------------------------ zoning

        private void TickZone()
        {
            var total = 0;
            foreach (var r in m_Roads)
            {
                AutoTestRoads.ReadBlocks(EntityManager, r);
                if (r.Unzoned) { AutoTestResult.Info($"zoning road#{r.Index}: left unzoned (build-without-zoning test road)"); continue; }
                var n = AutoTestRoads.Zone(EntityManager, r);
                total += n;
                AutoTestResult.Info($"zoning road#{r.Index}: {n} visible cell(s) of {r.Blocks.Count} block(s) set to '{r.ZoneName}' (ZoneType {r.ZoneType.m_Index}) + Updated");
            }
            m_Result.Step("zoning.apply", total > 0, $"{total} cell(s) zoned the ApplyZonesSystem way (Cell.m_Zone + Updated on the block)");
            Enter(Phase.WaitZone);
        }

        private void TickWaitZone()
        {
            if (m_PhaseFrames < 30) return; // CellCheckSystem re-checks the updated blocks
            var ok = true;
            var zoned = 0;
            foreach (var r in m_Roads)
            {
                AutoTestRoads.ReadBlocks(EntityManager, r);
                AutoTestRoads.CountZoned(EntityManager, r);
                var southCols = r.SouthBlocks.Sum(b => EntityManager.GetComponentData<Block>(b).m_Size.x);
                if (r.Unzoned)
                {
                    m_Result.Step($"zoning road#{r.Index}", r.ZonedCells == 0 && r.VisibleCells > 0, $"unzoned test road: {r.ZonedCells}/{r.VisibleCells} visible cell(s) have a zone (want 0); south side {r.SouthBlocks.Count} block(s), {southCols} column(s)");
                    continue;
                }
                zoned += r.ZonedCells;
                var good = r.ZonedCells > 0;
                ok &= good;
                m_Result.Step($"zoning road#{r.Index}", good, $"'{r.ZoneName}': {r.ZonedCells}/{r.VisibleCells} visible cell(s) zoned; south side {r.SouthBlocks.Count} block(s), {southCols} column(s)");
            }
            m_Result.Fact("zonedCells", zoned);
            m_Result.Fact("simulationSpeedWhileZoning", (int)m_SimulationSystem.selectedSpeed);
            Enter(Phase.Place);
        }

        /// <summary>placeOnRoad: lots for every row item on its zone's road, transform from the block (the
        /// ZoneSpawnSystem way). Items with no lot are dropped (reported).</summary>
        private void LayoutRowsOnRoad()
        {
            var hd = m_TerrainSystem.GetHeightData(true);
            foreach (var row in m_Rows)
            {
                var zone = VariantOf(row)?.ZoneName;
                var roads = m_Roads.Where(r => r.ZoneName == zone).ToList();
                var dropped = new List<Placement>();
                foreach (var it in row.Items)
                {
                    if (!AutoTestRoads.TryAllocate(EntityManager, roads, it.LotWidth, it.LotDepth, out var road, out var block, out var x0))
                    {
                        dropped.Add(it);
                        m_Result.Step("placeOnRoad " + it.PrefabName, false, $"no free {it.LotWidth}x{it.LotDepth} lot zoned '{zone}' on {roads.Count} road(s)");
                        continue;
                    }
                    var offset = 0f;
                    if (EntityManager.HasComponent<PlaceableObjectData>(it.Prefab))
                    {
                        var pod = EntityManager.GetComponentData<PlaceableObjectData>(it.Prefab);
                        if ((pod.m_Flags & (Game.Objects.PlacementFlags.Shoreline | Game.Objects.PlacementFlags.Floating)) == 0) offset = pod.m_PlacementOffset.y;
                    }
                    var t = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(block), x0, it.LotWidth, it.LotDepth, ref hd, offset);
                    it.Position = t.m_Position;
                    it.Rotation = t.m_Rotation;
                    it.Block = block;
                    it.BlockX0 = x0;
                    AutoTestResult.Info($"placeOnRoad {it.PrefabName}: road#{road.Index} block {block.Index}:{block.Version} cells x{x0}+{it.LotWidth} depth {it.LotDepth} at ({t.m_Position.x:0.0},{t.m_Position.y:0.0},{t.m_Position.z:0.0})");
                }
                foreach (var d in dropped) row.Items.Remove(d);
                if (row.Items.Count == 0) continue;
                float minX = row.Items.Min(i => i.Position.x - i.LotWidth * 4f), maxX = row.Items.Max(i => i.Position.x + i.LotWidth * 4f);
                row.Width = maxX - minX;
                var mid = new float3((minX + maxX) * 0.5f, 0f, row.Items.Average(i => i.Position.z));
                mid.y = hd.isCreated ? TerrainUtils.SampleHeight(ref hd, mid) : row.Items[0].Position.y;
                row.Center = mid;
            }
            m_Rows.RemoveAll(r => r.Items.Count == 0);
        }

        /// <summary>After VerifyPlace: build tool, then lot test, then the screenshots.</summary>
        private void AfterVerify()
        {
            if (m_Options.RearRoad && !m_RearDone) { Enter(Phase.RearRoad); return; }
            if (m_Options.BuildTool && m_BuildVariant != null && m_BuildStage == 0) { Enter(Phase.BuildTool); return; }
            if (m_Options.BuildNew && m_NewStage == 0) { Enter(Phase.BuildNew); return; }
            if (m_Options.Protected && m_ProtVariant != null && m_ProtStage == 0) { Enter(Phase.Protected); return; }
            if (m_Options.LotTest && m_LotDesign != null && m_LotTest == null) { Enter(Phase.LotTest); return; }
            if (m_Options.Services && !m_ServicesDone && m_ServiceIndex < 0) { Enter(Phase.Services); return; }
            ToShots();
        }

        private void ToShots()
        {
            SimWindow(false);
            QueueShots(false);
            Enter(Phase.Shots);
        }

        // ------------------------------------------------------------------ build tool

        private void TickBuildTool()
        {
            m_BuildStage = 1;
            var lot = LotOf(m_BuildVariant);
            m_BuildW = lot.x;
            m_BuildD = lot.y;
            m_BuildL1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_BuildVariant, 1);
            var roads = m_Roads.Where(r => r.ZoneName == m_BuildVariant.ZoneName).ToList();
            if (!AutoTestRoads.TryAllocate(EntityManager, roads, m_BuildW, m_BuildD, out var road, out m_BuildBlock, out m_BuildX0))
            {
                m_Result.Step("buildTool.lot", false, $"no free {m_BuildW}x{m_BuildD} lot zoned '{m_BuildVariant.ZoneName}' on {roads.Count} road(s)");
                AfterVerify();
                return;
            }
            AutoTestResult.Info($"buildTool: lot for {m_BuildVariant.DesignId} on road#{road.Index} {AutoTestRoads.DescribeBlock(EntityManager, m_BuildBlock)} x{m_BuildX0}+{m_BuildW}");
            m_Tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
            World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(true); // the tool ends while the panel is closed
            m_Tool.Activate();
            Enter(Phase.BuildToolChoose);
        }

        private void TickBuildToolChoose()
        {
            // Activation takes effect on the tool system's next update (OnStartRunning resets the lot → Picking).
            if (m_Tool.Phase != BuildToolPhase.Picking && m_PhaseFrames < 120) return;
            if (m_PhaseFrames < 10) return;
            var active = World.GetOrCreateSystemManaged<ToolSystem>().activeTool == m_Tool;
            m_Result.Step("buildTool.activate", active && m_Tool.Phase == BuildToolPhase.Picking, $"active={active} phase={m_Tool.Phase} after {m_PhaseFrames} frames");
            var chosen = m_Tool.ChooseLot(m_BuildBlock, m_BuildX0, m_BuildX0, m_BuildW);
            var lot = m_Tool.Lot;
            m_Result.Step("buildTool.chooseLot", chosen && m_Tool.Phase == BuildToolPhase.Editing, $"{BuildInCityToolSystem.Describe(lot)}; phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
            var cfg = DesignLibrary.Instance?.Get(m_BuildVariant.ConfigId);
            if (chosen && lot != null && cfg != null)
            {
                var lib = DesignLibrary.Instance.StoredConfigs;
                var cands = LotAnalyzer.Candidates(EntityManager, m_PrefabSystem, lot, lib);
                var mine = cands.FirstOrDefault(c => c.Config.Id == cfg.Id);
                m_Result.Step("buildTool.candidates", mine != null && mine.Fit == LotFit.Fits,
                    $"{cands.Count} candidate(s) for zone '{lot.Zone?.Name}', {cands.Count(c => c.Fit == LotFit.Fits)} fit; '{cfg.Name}' fit={(mine != null ? mine.Fit.ToString() : "not listed")}");
            }
            var built = chosen && cfg != null && m_Tool.BuildDesign(cfg.Id);
            m_Result.Step("buildTool.buildDesign", built, $"BuildDesign('{m_BuildVariant.ConfigId}') -> {built}; message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}; phase={m_Tool.Phase}");
            m_Tool.Deactivate();
            if (!built) { AfterVerify(); return; }
            var block = EntityManager.GetComponentData<Block>(m_BuildBlock);
            var hd = m_TerrainSystem.GetHeightData(true);
            var t = LotSpawner.LotTransform(block, m_BuildX0, m_BuildW, m_BuildD, ref hd);
            m_BuildExpected = t.m_Position;
            m_BuildRotation = t.m_Rotation;
            m_BuildStage = 1;
            Enter(Phase.BuildToolRun);
        }

        private void NextBuildStage(int s) { m_BuildStage = s; m_BuildStageFrames = 0; }

        private void TickBuildToolRun()
        {
            m_BuildStageFrames++;
            switch (m_BuildStage)
            {
                case 1: // wait for the building (LotSpawnSystem → GenerateObjectsSystem, paused)
                {
                    if (m_BuildStageFrames < 5) return;
                    m_BuildBuilding = FindBuilding(m_BuildL1, m_BuildExpected, 2f);
                    if (m_BuildBuilding == Entity.Null)
                    {
                        if (m_BuildStageFrames > 600) { m_Result.Step("buildTool.spawned", false, $"no '{m_PrefabSystem.GetPrefabName(m_BuildL1)}' at ({m_BuildExpected.x:0.0},{m_BuildExpected.z:0.0}) within 600 frames"); FinishBuildTool(); }
                        return;
                    }
                    var t = EntityManager.GetComponentData<Transform>(m_BuildBuilding);
                    var dist = math.distance(t.m_Position.xz, m_BuildExpected.xz);
                    var facing = math.dot(math.rotate(t.m_Rotation, new float3(0, 0, 1)), math.rotate(m_BuildRotation, new float3(0, 0, 1)));
                    var uc = EntityManager.HasComponent<UnderConstruction>(m_BuildBuilding);
                    m_Result.Step("buildTool.spawned", true, $"building {m_BuildBuilding.Index}:{m_BuildBuilding.Version} '{m_PrefabSystem.GetPrefabName(m_BuildL1)}' after {m_BuildStageFrames} frames, underConstruction={uc}");
                    m_Result.Step("buildTool.onLot", dist < 1f && facing > 0.99f, $"{dist:0.00} m from the lot centre of block {m_BuildBlock.Index} x{m_BuildX0}+{m_BuildW}x{m_BuildD}; facing the road dot={facing:0.000}");
                    if (uc)
                    {
                        // Skip the crane phase: progress ≥ 100 finishes on BuildingConstructionSystem's next pass.
                        var c = EntityManager.GetComponentData<UnderConstruction>(m_BuildBuilding);
                        c.m_Progress = 100;
                        EntityManager.SetComponentData(m_BuildBuilding, c);
                    }
                    SimWindow(true);
                    NextBuildStage(2);
                    return;
                }
                case 2: // construction done
                    if (!EntityManager.Exists(m_BuildBuilding)) { m_Result.Step("buildTool.construction", false, "building vanished"); FinishBuildTool(); return; }
                    if (EntityManager.HasComponent<UnderConstruction>(m_BuildBuilding))
                    {
                        if (m_BuildStageFrames > 3000) { m_Result.Step("buildTool.construction", false, "still UnderConstruction after 3000 frames"); FinishBuildTool(); }
                        return;
                    }
                    m_Result.Step("buildTool.construction", true, $"finished after {m_BuildStageFrames} frames, prefab '{PrefabName(m_BuildBuilding)}'");
                    NextBuildStage(3);
                    return;
                case 3: // zone check settled
                    if (m_BuildStageFrames < 240) return;
                    m_Result.Step("buildTool.notCondemned", EntityManager.Exists(m_BuildBuilding) && !EntityManager.HasComponent<Condemned>(m_BuildBuilding), "ZoneCheckSystem accepted the tool's building");
                    m_BuildLevel = Level(m_BuildBuilding);
                    NextBuildStage(m_BuildLevel < m_Options.BuildToolLevel ? 4 : 6);
                    return;
                case 4: // force the next level the way BuildingUpkeepSystem.LevelupJob does
                {
                    var cands = LotTestSystem.LevelUpCandidates(EntityManager, m_PrefabSystem, m_BuildBuilding, out var ourNext, out var detail);
                    AutoTestResult.Info("buildTool level-up candidates: " + detail);
                    if (cands.Count == 0) { m_Result.Step($"buildTool.levelUp L{m_BuildLevel}", false, "no candidate: " + detail); NextBuildStage(6); return; }
                    var vanilla = cands.Where(c => !PrefabRegistry.TryGetByEntity(c, out _, out _)).ToList();
                    var pick = vanilla.Count > 0 ? vanilla[0] : cands[0];
                    EntityManager.AddComponentData(m_BuildBuilding, new UnderConstruction { m_NewPrefab = pick, m_Progress = byte.MaxValue });
                    AutoTestResult.Info($"buildTool: forced level-up L{m_BuildLevel}: UnderConstruction(m_NewPrefab='{m_PrefabSystem.GetPrefabName(pick)}', progress 255); our next included={ourNext}");
                    NextBuildStage(5);
                    return;
                }
                case 5:
                {
                    if (!EntityManager.Exists(m_BuildBuilding)) { m_Result.Step($"buildTool.levelUp L{m_BuildLevel}", false, "building vanished"); FinishBuildTool(); return; }
                    if (EntityManager.HasComponent<UnderConstruction>(m_BuildBuilding))
                    {
                        if (m_BuildStageFrames > 3000) { m_Result.Step($"buildTool.levelUp L{m_BuildLevel}", false, "UnderConstruction never completed"); NextBuildStage(6); }
                        return;
                    }
                    var prefab = EntityManager.GetComponentData<PrefabRef>(m_BuildBuilding).m_Prefab;
                    PrefabRegistry.TryGetByEntity(prefab, out var d, out var level);
                    var ok = d == m_BuildVariant && level == m_BuildLevel + 1;
                    m_Result.Step($"buildTool.levelUp L{m_BuildLevel}->L{m_BuildLevel + 1}", ok, $"building now '{m_PrefabSystem.GetPrefabName(prefab)}' (expected {m_BuildVariant.DesignId} L{m_BuildLevel + 1}) after {m_BuildStageFrames} frames");
                    if (!ok) { NextBuildStage(6); return; }
                    m_BuildLevel = level;
                    NextBuildStage(level < m_Options.BuildToolLevel ? 4 : 6);
                    return;
                }
                case 6: // final state after the zone check
                {
                    if (m_BuildStageFrames < 240) return;
                    var exists = EntityManager.Exists(m_BuildBuilding);
                    var condemned = exists && EntityManager.HasComponent<Condemned>(m_BuildBuilding);
                    var level = exists ? Level(m_BuildBuilding) : 0;
                    var ours = exists && PrefabRegistry.TryGetByEntity(EntityManager.GetComponentData<PrefabRef>(m_BuildBuilding).m_Prefab, out var d, out _) && d == m_BuildVariant;
                    m_BuildOk = exists && !condemned && ours && level >= math.min(m_Options.BuildToolLevel, 5);
                    m_Result.Step("buildTool", m_BuildOk, $"'{(exists ? PrefabName(m_BuildBuilding) : "-")}' level {level} (target {m_Options.BuildToolLevel}), ours={ours}, condemned={condemned}");
                    m_Result.Fact("buildToolBuilding", exists ? $"{m_BuildBuilding.Index}:{m_BuildBuilding.Version}" : "-");
                    m_Result.Fact("buildToolLevel", level);
                    m_Result.Fact("buildToolCondemned", condemned);
                    FinishBuildTool();
                    return;
                }
            }
        }

        private void FinishBuildTool()
        {
            m_BuildStage = 99;
            SimWindow(false);
            AfterVerify();
        }

        // ------------------------------------------------------------------ embedded lot test

        private void TickLotTest()
        {
            m_LotTest = World.GetOrCreateSystemManaged<LotTestSystem>();
            if (m_LotTest.IsRunning) { m_Result.Step("lotTest", false, "a lottest.json run is already active"); m_LotTest = null; ToShots(); return; }
            SimWindow(true, force: false); // LotTestSystem sets speed 1 itself once its building stands
            m_SimulationSystem.selectedSpeed = 0f;
            m_LotTest.StartEmbedded(m_LotDesign.DesignId);
            m_Result.Step("lotTest.start", true, $"LotTestSystem.StartEmbedded('{m_LotDesign.DesignId}')");
            Enter(Phase.LotTestWait);
        }

        private void TickLotTestWait()
        {
            if (!m_LotTest.IsDone)
            {
                if (TimedOut(1500f)) { m_Result.Step("lotTest", false, "timed out after 1500 s"); ToShots(); }
                return;
            }
            foreach (var c in m_LotTest.Results) m_Result.Step("lotTest " + c.Name, c.Ok, c.Detail);
            m_LotBuilding = m_LotTest.Building;
            m_Result.Fact("lotTestPassed", m_LotTest.Passed);
            m_Result.Fact("lotTestFailed", m_LotTest.Failed);
            m_Result.Fact("lotTestBuilding", m_LotBuilding != Entity.Null ? $"{m_LotBuilding.Index}:{m_LotBuilding.Version} {(EntityManager.Exists(m_LotBuilding) ? PrefabName(m_LotBuilding) : "gone")}" : "-");
            m_Result.Step("lotTest", m_LotTest.Failed == 0 && m_LotTest.Passed > 0,
                $"{m_LotTest.Passed} passed, {m_LotTest.Failed} failed ({m_LotTest.DesignId ?? "-"}); ZoneSpawnSystem {(m_Options.ZoneSpawns ? "ran" : "was disabled")} during the run, so 'no spontaneous spawns' {(m_Options.ZoneSpawns ? "is meaningful" : "only proves the gate wasn't needed")}");
            ToShots();
        }

        // ------------------------------------------------------------------ shots on the road

        private void QueueRoadShots(string prefix)
        {
            var hd = m_TerrainSystem.GetHeightData(true);
            foreach (var r in m_Roads)
            {
                if (r.Edge == Entity.Null) continue;
                var pivot = r.Mid + new float3(0f, 0f, -30f);
                pivot.y = hd.isCreated ? TerrainUtils.SampleHeight(ref hd, pivot) : r.Mid.y;
                m_Shots.Enqueue(new Shot { Name = $"{prefix}road{r.Index}_overview", Pivot = pivot, Yaw = 180f, Pitch = 35f, Zoom = math.clamp(r.Length * 0.8f, 150f, 700f) });
            }
            if (prefix.Length > 0) return;
            AddBuildingShots("buildtool", m_BuildBuilding);
            AddBuildingShots("buildnew", m_NewBuilding);
            AddBuildingShots("lottest", m_LotBuilding);
            QueueServiceShots();
        }

        private void AddBuildingShots(string name, Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasComponent<Transform>(building)) return;
            var t = EntityManager.GetComponentData<Transform>(building);
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var h = EntityManager.HasComponent<ObjectGeometryData>(prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size.y : 20f;
            var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(2, 2);
            var zoom = math.clamp(math.max(lot.x * 8f, h) * 1.7f + 25f, 50f, 400f);
            // Camera looks along -forward for a front view (yaw 180 = looking -Z at a building facing +Z).
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
            var label = $"{name}_{PrefabName(building)}";
            m_Shots.Enqueue(new Shot { Name = label + "_front", Pivot = t.m_Position, Yaw = yaw, Pitch = 14f, Zoom = zoom });
            m_Shots.Enqueue(new Shot { Name = label + "_aerial", Pivot = t.m_Position, Yaw = yaw - 35f, Pitch = 45f, Zoom = zoom * 1.3f });
            // The building among its neighbours on the street.
            m_Shots.Enqueue(new Shot { Name = label + "_street", Pivot = t.m_Position + fwd * 10f, Yaw = yaw - 60f, Pitch = 25f, Zoom = math.max(zoom * 2.2f, 160f) });
        }

        /// <summary>Stills: two 3/4 views of one building (front-left low, front-right higher), the building's mid-height
        /// centred in the frame from ~1.5x its size. The controller pulls the pivot down to the terrain, so instead of
        /// raising it the pivot goes on the ground behind the building, where the view ray through mid-height lands.</summary>
        private void AddStillShots(string name, Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasComponent<Transform>(building)) return;
            var t = EntityManager.GetComponentData<Transform>(building);
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var h = EntityManager.HasComponent<ObjectGeometryData>(prefab) ? math.max(4f, EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size.y) : 20f;
            var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(2, 2);
            var size = math.max(h * 1.1f, math.length(new float2(lot.x, lot.y) * 8f) * 0.6f);
            var dist = math.clamp(size * 1.5f + 8f, 25f, 600f) * m_Options.StillsZoom;
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)); // looking at the front
            var label = $"{name}_{PrefabName(building)}";
            StillShot(label + "_34l", t.m_Position, h * 0.45f, yaw - 35f, 16f, dist);
            StillShot(label + "_34r", t.m_Position, h * 0.45f, yaw + 40f, 28f, dist * 1.1f);
        }

        private void StillShot(string name, float3 ground, float aimHeight, float yaw, float pitch, float dist)
        {
            // CameraController looks along (sin yaw cos pitch, -sin pitch, cos yaw cos pitch) from pivot - look * zoom,
            // then lifts the camera near the ground without re-aiming it: lift = (sqrt(r^2 + 0.2) - r) * zoom / 2 with
            // r = (camera height above terrain - (zoomMin/2 + (zoom - zoomMin) * 0.1)) / zoom (zoomMin 10). The lift
            // moves the frame centre forward by lift / tan(pitch) on the ground; aim the pivot short by that much.
            var y = math.radians(yaw);
            var p = math.radians(pitch);
            var look = new float3(math.sin(y), 0f, math.cos(y));
            var zoom = dist + aimHeight / math.sin(p);
            var r = (zoom * math.sin(p) - (5f + (zoom - 10f) * 0.1f)) / zoom;
            var lift = (math.sqrt(r * r + 0.2f) - r) * 0.5f * zoom;
            var pivot = ground + look * ((aimHeight - lift) / math.tan(p));
            m_Shots.Enqueue(new Shot { Name = name, Pivot = pivot, Yaw = yaw, Pitch = pitch, Zoom = zoom });
        }

        // ------------------------------------------------------------------ helpers

        private Entity FindBuilding(Entity prefab, float3 pos, float radius)
        {
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < ents.Length; i++)
                    if (refs[i].m_Prefab == prefab && math.distance(ts[i].m_Position.xz, pos.xz) < radius) return ents[i];
            return Entity.Null;
        }

        private int Level(Entity building)
        {
            var p = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            return EntityManager.HasComponent<SpawnableBuildingData>(p) ? EntityManager.GetComponentData<SpawnableBuildingData>(p).m_Level : 0;
        }

        private string PrefabName(Entity building) => m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(building).m_Prefab);

        /// <summary>Leave the city in a normal state (Finish / Abort).</summary>
        private void CleanUpRoadRun()
        {
            try
            {
                SimWindow(false);
                if (m_ZoneSpawnSystem != null) m_ZoneSpawnSystem.Enabled = true;
                if (m_Tool != null) m_Tool.Deactivate();
            }
            catch (Exception e) { AutoTestResult.Warn("road run clean-up failed: " + e.Message); }
        }
    }
}
