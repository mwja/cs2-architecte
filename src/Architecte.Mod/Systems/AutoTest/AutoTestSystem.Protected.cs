using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Architecte.Mod.Systems.UI;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.UI;
using Game.UI.InGame;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "protected": Architecte's protected designs (docs/PLATTER_PLAN.md P0/P1). On the zoned
    /// road: our design's L1 and a vanilla control L1 side by side; tag + spawn groups + upkeep per level; zone changed,
    /// then removed under both (ours must stay, the control must be condemned); level-ups through the game's own
    /// level-up job (BuildingUpkeepSystem.DebugLevelUp → LevelupJob.SelectSpawnableBuilding, which needs the spawn
    /// group the gate writes; ArchitecteLevelupRemapSystem keeps the design) to protectedLevel; the inspector JSON
    /// (ArchitecteInfoSection "levelling"; vanilla LevelSection hidden) and a screenshot with the inspector open.
    /// After saveLoadTest: Phase.ProtectedReload re-checks building, level, tag, condemnation and the JSON.</summary>
    public partial class AutoTestSystem
    {
        private RegisteredDesign m_ProtVariant;
        private int m_ProtStage, m_ProtFrames, m_ProtLevel, m_ProtLevelUps;
        private Entity m_ProtBuilding, m_ProtControl, m_ProtControlPrefab, m_ProtBlock, m_ProtControlBlock;
        private int m_ProtX0, m_ProtW, m_ProtD, m_ProtCX0, m_ProtCW, m_ProtCD;
        private float3 m_ProtPos, m_ProtControlPos;
        private ZoneType m_ProtZone, m_ProtOtherZone;
        private string m_ProtFinalPrefabName;
        private bool m_ProtReloadDone, m_ProtControlCondemned;
        private float m_ProtHoldStart;
        private AutoTestCapture.Request m_ProtCapture;

        private static string ProtReadyPath => Path.Combine(AutoTestOptions.OutputFolder, "protected_ready.txt");
        private static string ProtAckPath => Path.Combine(AutoTestOptions.OutputFolder, "protected_ack.txt");

        private void NextProt(int s) { m_ProtStage = s; m_ProtFrames = 0; }

        private void ProtectedFailed(string why)
        {
            m_Result.Step("protected", false, why);
            FinishProtected();
        }

        private void FinishProtected()
        {
            m_ProtStage = 99;
            m_SimSpeed = 1f;
            ProtectedUiOff();
            SimWindow(false);
            AfterVerify();
        }

        private void TickProtected()
        {
            m_ProtFrames++;
            switch (m_ProtStage)
            {
                case 0: ProtSetup(); return;
                case 1: // both spawned (no construction phase)
                {
                    if (m_ProtFrames < 5) return;
                    var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_ProtVariant, 1);
                    if (m_ProtBuilding == Entity.Null) m_ProtBuilding = FindBuilding(l1, m_ProtPos, 2f);
                    if (m_ProtControl == Entity.Null && m_ProtControlPrefab != Entity.Null) m_ProtControl = FindBuilding(m_ProtControlPrefab, m_ProtControlPos, 2f);
                    var controlReady = m_ProtControlPrefab == Entity.Null || m_ProtControl != Entity.Null;
                    if (m_ProtBuilding == Entity.Null || !controlReady)
                    {
                        if (m_ProtFrames > 600) ProtectedFailed($"spawn: ours={(m_ProtBuilding != Entity.Null)} control={(m_ProtControl != Entity.Null)} within 600 frames");
                        return;
                    }
                    FinishConstruction(m_ProtBuilding);
                    if (m_ProtControl != Entity.Null) FinishConstruction(m_ProtControl);
                    m_Result.Step("protected.spawned", true, $"ours {m_ProtBuilding.Index}:{m_ProtBuilding.Version} '{PrefabName(m_ProtBuilding)}'" +
                        (m_ProtControl != Entity.Null ? $", control {m_ProtControl.Index}:{m_ProtControl.Version} '{PrefabName(m_ProtControl)}'" : ", no vanilla control"));
                    SimWindow(true);
                    NextProt(2);
                    return;
                }
                case 2: // built and zone-checked once on correctly zoned cells
                {
                    if (Busy(m_ProtBuilding) || (m_ProtControl != Entity.Null && Busy(m_ProtControl)))
                    {
                        if (m_ProtFrames > 3000) ProtectedFailed("still under construction after 3000 frames");
                        return;
                    }
                    if (m_ProtFrames < 240) return;
                    m_Result.Step("protected.builtNotCondemned", Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding),
                        $"ours on its zoned lot: {Describe(m_ProtBuilding)}; control: {Describe(m_ProtControl)}");
                    // Zone changed under both lots.
                    var a = LotSpawnSystem.ZoneCells(EntityManager, m_ProtBlock, m_ProtX0, m_ProtW, m_ProtD, m_ProtOtherZone);
                    var b = m_ProtControl != Entity.Null ? LotSpawnSystem.ZoneCells(EntityManager, m_ProtControlBlock, m_ProtCX0, m_ProtCW, m_ProtCD, m_ProtOtherZone) : 0;
                    AutoTestResult.Info($"protected: zone {m_ProtZone.m_Index} -> {m_ProtOtherZone.m_Index} under ours ({a} cell(s)) and the control ({b} cell(s))");
                    NextProt(3);
                    return;
                }
                case 3: // after the zone change
                {
                    if (m_ProtFrames < 300) return;
                    m_ProtControlCondemned = ControlGone();
                    m_Result.Step("protected.zoneChanged", Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding),
                        $"ours after the zone under it became {m_ProtOtherZone.m_Index}: {Describe(m_ProtBuilding)}; cells: {CellSummary(m_ProtBlock, m_ProtX0, m_ProtW, m_ProtD)}");
                    if (m_ProtControl != Entity.Null)
                        m_Result.Step("protected.control.condemned", m_ProtControlCondemned,
                            $"vanilla control after the same change (must be condemned or demolished, else the zone change didn't reach ZoneCheckSystem): {Describe(m_ProtControl)}");
                    var a = LotSpawnSystem.ZoneCells(EntityManager, m_ProtBlock, m_ProtX0, m_ProtW, m_ProtD, ZoneType.None);
                    AutoTestResult.Info($"protected: zone removed under ours ({a} cell(s))");
                    NextProt(4);
                    return;
                }
                case 4: // after the zone was removed
                {
                    if (m_ProtFrames < 300) return;
                    m_Result.Step("protected.zoneRemoved", Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding),
                        $"ours after unzoning its cells: {Describe(m_ProtBuilding)}; cells: {CellSummary(m_ProtBlock, m_ProtX0, m_ProtW, m_ProtD)}");
                    m_ProtLevel = Level(m_ProtBuilding);
                    NextProt(m_ProtLevel < m_Options.ProtectedLevel ? 5 : 8);
                    return;
                }
                case 5: // pause, then queue the game's own level-up
                {
                    if (m_ProtFrames == 1) { SimWindow(false); return; }
                    if (m_ProtFrames < 4) return;
                    var cands = LotTestSystem.LevelUpCandidates(EntityManager, m_PrefabSystem, m_ProtBuilding, out var ourNext, out var detail);
                    var vanilla = cands.Count(c => !PrefabRegistry.TryGetByEntity(c, out _, out _));
                    AutoTestResult.Info($"protected: level-up candidates for L{m_ProtLevel}: {cands.Count} ({vanilla} vanilla), our next included={ourNext}; {detail}");
                    var upkeep = World.GetOrCreateSystemManaged<BuildingUpkeepSystem>();
                    upkeep.DebugLevelUp(m_ProtBuilding, GetComponentLookup<BuildingCondition>(), GetComponentLookup<SpawnableBuildingData>(true), GetComponentLookup<PrefabRef>(true),
                        GetComponentLookup<ZoneData>(true), GetComponentLookup<BuildingPropertyData>(true));
                    AutoTestResult.Info($"protected: BuildingUpkeepSystem.DebugLevelUp({m_ProtBuilding.Index}:{m_ProtBuilding.Version}) queued; waiting for LevelupJob (every 1024 simulation frames)");
                    m_SimSpeed = 4f;
                    SimWindow(true);
                    NextProt(6);
                    return;
                }
                case 6: // LevelupJob picked a prefab (UnderConstruction with a new prefab) → construction done
                {
                    if (!Alive(m_ProtBuilding)) { ProtectedFailed("building vanished during the level-up"); return; }
                    var level = Level(m_ProtBuilding);
                    if (level == m_ProtLevel)
                    {
                        if (m_ProtFrames > 9000)
                        {
                            m_Result.Step($"protected.levelUp L{m_ProtLevel}", false, $"no level-up within 9000 frames (UnderConstruction={EntityManager.HasComponent<UnderConstruction>(m_ProtBuilding)}): the game found no candidate (spawn group?)");
                            NextProt(8);
                        }
                        return;
                    }
                    if (EntityManager.HasComponent<UnderConstruction>(m_ProtBuilding)) return;
                    var prefab = EntityManager.GetComponentData<PrefabRef>(m_ProtBuilding).m_Prefab;
                    PrefabRegistry.TryGetByEntity(prefab, out var d, out var lv);
                    var ok = d == m_ProtVariant && lv == m_ProtLevel + 1;
                    m_ProtLevelUps++;
                    m_Result.Step($"protected.levelUp L{m_ProtLevel}->L{m_ProtLevel + 1}", ok,
                        $"through LevelupJob + remap: building now '{m_PrefabSystem.GetPrefabName(prefab)}' (expected {m_ProtVariant.DesignId} L{m_ProtLevel + 1}) after {m_ProtFrames} frames; tagged={EntityManager.HasComponent<PlaceableZonedBuildingData>(prefab)}");
                    if (!ok) { NextProt(8); return; }
                    m_ProtLevel = lv;
                    NextProt(7);
                    return;
                }
                case 7: // settle, next level or done
                    if (m_ProtFrames < 120) return;
                    NextProt(m_ProtLevel < m_Options.ProtectedLevel ? 5 : 8);
                    return;
                case 8: // final state, then the inspector
                {
                    m_SimSpeed = 1f;
                    SimWindow(false);
                    var ok = Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding) && Level(m_ProtBuilding) >= m_Options.ProtectedLevel;
                    m_Result.Step("protected.final", ok, $"{Describe(m_ProtBuilding)} (target L{m_Options.ProtectedLevel}, {m_ProtLevelUps} level-up(s) through the game's job)");
                    if (!Alive(m_ProtBuilding)) { FinishProtected(); return; }
                    m_ProtFinalPrefabName = PrefabName(m_ProtBuilding);
                    m_ProtPos = EntityManager.GetComponentData<Transform>(m_ProtBuilding).m_Position;
                    m_Result.Fact("protectedBuilding", $"{m_ProtFinalPrefabName} at {m_ProtPos.x:0.0},{m_ProtPos.z:0.0}");
                    ProtectedUiOn(m_ProtBuilding);
                    NextProt(9);
                    return;
                }
                case 9: // inspector JSON
                {
                    HoldCamera(m_ProtBuilding);
                    if (!ProtInspectorReady() && m_ProtFrames < 240) return;
                    CheckInspector("protected.infoSection", m_ProtBuilding, Level(m_ProtBuilding));
                    CheckNames(m_ProtBuilding);
                    m_ProtHoldStart = Now;
                    WriteProtReady("inspector " + m_ProtFinalPrefabName);
                    NextProt(10);
                    return;
                }
                case 10: // hold for the external capture, then the in-game one (UI kept)
                {
                    HoldCamera(m_ProtBuilding);
                    if (m_ProtFrames < 120) return; // inspector rendered, meshes in
                    if (m_Options.ProtectedHoldSeconds > 0f && Now - m_ProtHoldStart < m_Options.ProtectedHoldSeconds && !ProtAcked()) return;
                    if (m_ProtCapture == null)
                    {
                        m_ProtCapture = AutoTestCapture.Capture(Path.Combine(AutoTestOptions.OutputFolder, $"{m_Result.RunId}_protected_inspector.png"), keepUI: true);
                        return;
                    }
                    if (!m_ProtCapture.Done) return;
                    var file = Path.GetFileName(m_ProtCapture.Path);
                    if (m_ProtCapture.Ok) m_Result.File(file);
                    m_Result.Step("protected.inspectorShot", m_ProtCapture.Ok, m_ProtCapture.Ok ? $"{file} ({m_ProtCapture.Width}x{m_ProtCapture.Height}, UI on)" : m_ProtCapture.Error);
                    m_ProtCapture = null;
                    WriteProtReady("done");
                    m_Result.Step("protected", true, "sequence finished (see the protected.* steps)");
                    FinishProtected();
                    return;
                }
            }
        }

        private void ProtSetup()
        {
            NextProt(1);
            // Tag, spawn groups and upkeep per level.
            var natural = SpawnPolicy.IsNatural(m_ProtVariant);
            var tags = new List<string>();
            int untagged = 0, badGroups = 0;
            var l1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_ProtVariant, 1);
            if (l1 == Entity.Null) { ProtectedFailed("design has no L1 prefab entity"); return; }
            var zonePrefab = EntityManager.GetComponentData<SpawnableBuildingData>(l1).m_ZonePrefab;
            m_ProtZone = EntityManager.GetComponentData<ZoneData>(zonePrefab).m_ZoneType;
            for (var level = 1; level <= 5; level++)
            {
                var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_ProtVariant, level);
                if (e == Entity.Null) { tags.Add($"L{level}:missing"); untagged++; continue; }
                var tagged = EntityManager.HasComponent<PlaceableZonedBuildingData>(e);
                if (!tagged) untagged++;
                var group = ArchitecteSpawnGateSystem.SpawnGroupIndex(EntityManager, e);
                var want = ProtectedLevelling.SpawnGroupUsesRealZone(level, natural) ? m_ProtZone.m_Index : 0;
                if (group != want) badGroups++;
                var upkeep = EntityManager.HasComponent<ConsumptionData>(e) ? EntityManager.GetComponentData<ConsumptionData>(e).m_Upkeep : -1;
                tags.Add($"L{level}: tag={tagged} spawnGroup={group} (want {want}) upkeep={upkeep}");
            }
            m_Result.Step("protected.tagged", untagged == 0, $"PlaceableZonedBuildingData on every level prefab: {string.Join("; ", tags)}");
            m_Result.Step("protected.spawnGroups", badGroups == 0, $"{(natural ? "natural" : "place-only")}: L1={(natural ? "zone" : "None")}, L2..L5 = zone {m_ProtZone.m_Index}; {badGroups} wrong");
            // Another zone type for the zone-change step (a different area type if possible).
            m_ProtOtherZone = OtherZone(zonePrefab);
            // Lots: ours, then a vanilla control of the same zone.
            var lot = LotOf(m_ProtVariant);
            m_ProtW = lot.x; m_ProtD = lot.y;
            var roads = m_Roads.Where(r => r.ZoneName == m_ProtVariant.ZoneName).ToList();
            if (!AutoTestRoads.TryAllocate(EntityManager, roads, m_ProtW, m_ProtD, out _, out m_ProtBlock, out m_ProtX0))
            { ProtectedFailed($"no free {m_ProtW}x{m_ProtD} lot zoned '{m_ProtVariant.ZoneName}'"); return; }
            var hd = m_TerrainSystem.GetHeightData(true);
            var t = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_ProtBlock), m_ProtX0, m_ProtW, m_ProtD, ref hd);
            m_ProtPos = t.m_Position;
            LotSpawnSystem.Enqueue(new LotOrder { Prefab = l1, PrefabName = m_PrefabSystem.GetPrefabName(l1), Block = m_ProtBlock, X0 = m_ProtX0, Width = m_ProtW, Depth = m_ProtD, Construction = false, Seed = 777, Source = "autotest-protected" });
            m_ProtControlPrefab = VanillaControl(zonePrefab, out var clot);
            if (m_ProtControlPrefab != Entity.Null && AutoTestRoads.TryAllocate(EntityManager, roads, clot.x, clot.y, out _, out m_ProtControlBlock, out m_ProtCX0))
            {
                m_ProtCW = clot.x; m_ProtCD = clot.y;
                var ct = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(m_ProtControlBlock), m_ProtCX0, m_ProtCW, m_ProtCD, ref hd);
                m_ProtControlPos = ct.m_Position;
                LotSpawnSystem.Enqueue(new LotOrder { Prefab = m_ProtControlPrefab, PrefabName = m_PrefabSystem.GetPrefabName(m_ProtControlPrefab), Block = m_ProtControlBlock, X0 = m_ProtCX0, Width = m_ProtCW, Depth = m_ProtCD, Construction = false, Seed = 778, Source = "autotest-protected-control" });
            }
            else m_ProtControlPrefab = Entity.Null;
            AutoTestResult.Info($"protected: ours '{m_PrefabSystem.GetPrefabName(l1)}' on block {m_ProtBlock.Index} x{m_ProtX0}+{m_ProtW}x{m_ProtD}; control '{(m_ProtControlPrefab != Entity.Null ? m_PrefabSystem.GetPrefabName(m_ProtControlPrefab) : "-")}'; other zone {m_ProtOtherZone.m_Index}");
        }

        private ZoneType OtherZone(Entity zonePrefab)
        {
            var mine = EntityManager.GetComponentData<ZoneData>(zonePrefab);
            ZoneType any = ZoneType.None, otherArea = ZoneType.None;
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ZoneData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var e in ents)
                {
                    if (e == zonePrefab || !EntityManager.IsComponentEnabled<PrefabData>(e)) continue;
                    var z = EntityManager.GetComponentData<ZoneData>(e);
                    if (z.m_ZoneType.m_Index == 0 || z.m_ZoneType.m_Index == mine.m_ZoneType.m_Index || z.m_AreaType == AreaType.None) continue;
                    if (any.Equals(ZoneType.None) || z.m_ZoneType.m_Index < any.m_Index) any = z.m_ZoneType;
                    if (z.m_AreaType != mine.m_AreaType && (otherArea.Equals(ZoneType.None) || z.m_ZoneType.m_Index < otherArea.m_Index)) otherArea = z.m_ZoneType;
                }
            return otherArea.Equals(ZoneType.None) ? any : otherArea;
        }

        /// <summary>A vanilla L1 of the zone, at most 5 x 6, lowest name first (deterministic).</summary>
        private Entity VanillaControl(Entity zonePrefab, out int2 lot)
        {
            lot = default;
            Entity pick = Entity.Null;
            string pickName = null;
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SpawnableBuildingData>(), ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var e in ents)
                {
                    if (PrefabRegistry.TryGetByEntity(e, out _, out _) || !EntityManager.IsComponentEnabled<PrefabData>(e)) continue;
                    if (EntityManager.HasComponent<SignatureBuildingData>(e) || EntityManager.HasComponent<PlaceableZonedBuildingData>(e)) continue;
                    var s = EntityManager.GetComponentData<SpawnableBuildingData>(e);
                    var l = EntityManager.GetComponentData<BuildingData>(e).m_LotSize;
                    if (s.m_ZonePrefab != zonePrefab || s.m_Level != 1 || l.x > 5 || l.y > 6) continue;
                    var name = m_PrefabSystem.GetPrefabName(e);
                    if (pickName == null || string.CompareOrdinal(name, pickName) < 0) { pick = e; pickName = name; lot = l; }
                }
            return pick;
        }

        private void FinishConstruction(Entity b)
        {
            if (!EntityManager.HasComponent<UnderConstruction>(b)) return;
            var c = EntityManager.GetComponentData<UnderConstruction>(b);
            c.m_Progress = 100;
            EntityManager.SetComponentData(b, c);
        }

        private bool Alive(Entity b) => b != Entity.Null && EntityManager.Exists(b) && !EntityManager.HasComponent<Deleted>(b);
        private bool Busy(Entity b) => Alive(b) && EntityManager.HasComponent<UnderConstruction>(b);
        private bool ControlGone() => m_ProtControl != Entity.Null && (!Alive(m_ProtControl) || EntityManager.HasComponent<Condemned>(m_ProtControl));

        private string Describe(Entity b)
        {
            if (b == Entity.Null) return "-";
            if (!Alive(b)) return $"{b.Index}:{b.Version} gone (deleted)";
            var prefab = EntityManager.GetComponentData<PrefabRef>(b).m_Prefab;
            var cond = EntityManager.HasComponent<BuildingCondition>(b) ? EntityManager.GetComponentData<BuildingCondition>(b).m_Condition : 0;
            var renters = EntityManager.HasBuffer<Renter>(b) ? EntityManager.GetBuffer<Renter>(b, true).Length : 0;
            var road = EntityManager.HasComponent<Building>(b) && EntityManager.GetComponentData<Building>(b).m_RoadEdge != Entity.Null;
            return $"{b.Index}:{b.Version} '{m_PrefabSystem.GetPrefabName(prefab)}' L{Level(b)} condemned={EntityManager.HasComponent<Condemned>(b)} abandoned={EntityManager.HasComponent<Abandoned>(b)} " +
                   $"tagged={EntityManager.HasComponent<PlaceableZonedBuildingData>(prefab)} condition={cond} renters={renters} roadEdge={road}";
        }

        /// <summary>Zone / flag counts of the lot cells (ours get the building's zone back as an override).</summary>
        private string CellSummary(Entity block, int x0, int w, int d)
        {
            if (!EntityManager.Exists(block) || !EntityManager.HasBuffer<Cell>(block)) return "block gone";
            var size = EntityManager.GetComponentData<Block>(block).m_Size;
            var cells = EntityManager.GetBuffer<Cell>(block, true);
            var zones = new Dictionary<int, int>();
            int overridden = 0, occupied = 0, visible = 0;
            for (var x = x0; x < x0 + w && x < size.x; x++)
                for (var y = 0; y < d && y < size.y; y++)
                {
                    var c = cells[y * size.x + x];
                    zones[c.m_Zone.m_Index] = (zones.TryGetValue(c.m_Zone.m_Index, out var n) ? n : 0) + 1;
                    if ((c.m_State & CellFlags.Overridden) != 0) overridden++;
                    if ((c.m_State & CellFlags.Occupied) != 0) occupied++;
                    if ((c.m_State & CellFlags.Visible) != 0) visible++;
                }
            return $"zones {{{string.Join(", ", zones.Select(kv => $"{kv.Key}:{kv.Value}"))}}} overridden={overridden} occupied={occupied} visible={visible}";
        }

        // ------------------------------------------------------------------ inspector

        private void ProtectedUiOn(Entity building)
        {
            AutoTestCapture.SetUIVisible(true);
            m_RenderingSystem.hideOverlay = false;
            // The inspector only shows with the default tool and our panel closed (the build tool test leaves both).
            try { World.GetOrCreateSystemManaged<BuildInCityToolSystem>().Deactivate(); } catch (Exception e) { AutoTestResult.Warn("protected: tool deactivate: " + e.Message); }
            World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
            var ts = World.GetOrCreateSystemManaged<ToolSystem>();
            ts.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            ts.selected = building;
        }

        private void ProtectedUiOff()
        {
            try
            {
                var ts = World.GetOrCreateSystemManaged<ToolSystem>();
                if (ts.selected != Entity.Null) ts.selected = Entity.Null;
                if (!m_Options.UiTour) { AutoTestCapture.SetUIVisible(false); m_RenderingSystem.hideOverlay = true; }
            }
            catch (Exception e) { AutoTestResult.Warn("protected: UI reset failed: " + e.Message); }
        }

        private bool ProtInspectorReady()
        {
            var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
            return info.visible && info.Levelling != null && !info.Levelling.IsUnderConstruction;
        }

        private void HoldCamera(Entity building)
        {
            if (!Alive(building)) return;
            var ts = World.GetOrCreateSystemManaged<ToolSystem>();
            if (ts.selected != building) ts.selected = building; // a tool switch can clear the selection
            var cam = GetCamera();
            if (cam == null) return;
            var t = EntityManager.GetComponentData<Transform>(building);
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var h = EntityManager.HasComponent<ObjectGeometryData>(prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(prefab).m_Size.y : 20f;
            var lot = EntityManager.HasComponent<BuildingData>(prefab) ? EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize : new int2(4, 4);
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z)) - 30f;
            cam.pivot = new Vector3(t.m_Position.x, t.m_Position.y + h * 0.4f, t.m_Position.z);
            cam.zoom = math.clamp(math.max(lot.x * 8f, h) * 2.2f + 30f, 60f, 400f);
            cam.rotation = new Vector3(25f, yaw, 0f);
        }

        /// <summary>The section's JSON (what the UI receives) must carry the level fields with sane values, and the
        /// vanilla LevelSection must be hidden (it skips tagged prefabs).</summary>
        private bool CheckInspector(string step, Entity building, int expectLevel)
        {
            var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
            var vanillaLevel = World.GetExistingSystemManaged<LevelSection>();
            var w = new StringJsonWriter();
            info.Write(w);
            var json = w.ToString();
            var problems = new List<string>();
            if (!Json.TryParse(json, out var root, out var perr) || root == null || root.Kind != JsonKind.Object) problems.Add("JSON parse: " + (perr ?? "not an object"));
            else
            {
                var lv = root["levelling"];
                if (lv == null || lv.Kind != JsonKind.Object) problems.Add("no 'levelling' object");
                else
                {
                    foreach (var k in new[] { "zone", "level", "maxLevel", "isUnderConstruction", "progress", "tooltipKeys", "condition", "levelingCost", "upkeep", "rentPerRenter", "renters", "properties", "freeProperties", "residents", "workers" })
                        if (lv[k] == null) problems.Add("missing " + k);
                    if (lv["level"] != null && lv["level"].TryGetInt64(out var l) && l != expectLevel) problems.Add($"level {l} != {expectLevel}");
                    if (lv["maxLevel"] != null && lv["maxLevel"].TryGetInt64(out var ml) && ml != 5) problems.Add($"maxLevel {ml} != 5");
                    if (lv["progress"] != null && (lv["progress"].AsDouble < 0 || lv["progress"].AsDouble > 100)) problems.Add("progress out of 0..100");
                    if (lv["zone"] != null && string.IsNullOrEmpty(lv["zone"].AsString)) problems.Add("empty zone");
                }
            }
            if (vanillaLevel != null && vanillaLevel.visible) problems.Add("vanilla LevelSection is visible too");
            var selected = World.GetOrCreateSystemManaged<SelectedInfoUISystem>().selectedEntity;
            if (selected != building) problems.Add($"selected {selected.Index}:{selected.Version}, not the building");
            var ok = problems.Count == 0;
            m_Result.Step(step, ok, (ok ? "" : string.Join("; ", problems) + " | ") + $"levelling: {info.Levelling}; vanilla LevelSection visible={vanillaLevel?.visible}; JSON: {json}");
            return ok;
        }

        // ------------------------------------------------------------------ names (Patches/AddressNamePatch)

        private const string AddressFormat = "Assets.ADDRESS_NAME_FORMAT";
        private const string NamedAddressFormat = "Assets.NAMED_ADDRESS_NAME_FORMAT";

        private static string NameJson(NameSystem.Name n)
        {
            var w = new StringJsonWriter();
            n.Write(w);
            return w.ToString();
        }

        /// <summary>Our building is named by its street address (what vanilla gives an ordinary growable), a player's
        /// custom name still wins, vanilla growables keep their address and vanilla signature (tagged) prefabs are
        /// still seen as tagged.</summary>
        private void CheckNames(Entity building)
        {
            var ns = World.GetOrCreateSystemManaged<NameSystem>();
            var patched = string.Join(",", Patches.AddressNamePatch.Patched);
            m_Result.Step("protected.names.patched", patched == "GetName,GetId", $"NameSystem methods patched: [{patched}]");

            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var ourKey = Architecte.Mod.Prefabs.PrefabLocale.NameKey(m_PrefabSystem.GetPrefabName(prefab));
            var plain = NameJson(ns.GetName(building, omitBrand: true));
            var full = NameJson(ns.GetName(building));
            var okAddress = plain.Contains("\"" + AddressFormat + "\"") && (full.Contains("\"" + AddressFormat + "\"") || full.Contains("\"" + NamedAddressFormat + "\""));
            m_Result.Step("protected.names.address", okAddress, $"GetName(ours, omitBrand)={plain}; GetName(ours)={full}; shown as '{ResolveName(ns.GetName(building))}'");

            var kb = NameJson(ns.GetNameForVirtualKeyboard(building));
            m_Result.Step("protected.names.id", !kb.Contains(ourKey), $"GetId path (rename box default) = {kb}; must be the zone's title like vanilla, not {ourKey}");

            // SetCustomName needs the UI phase (EndFrameBarrier command buffer), like the rename box that calls it.
            AutoTestUiPhaseSystem.Run(() =>
            {
                try
                {
                    const string custom = "Architecte AutoTest Custom";
                    ns.SetCustomName(building, custom);
                    var withCustom = NameJson(ns.GetName(building));
                    ns.SetCustomName(building, "");
                    var after = NameJson(ns.GetName(building, omitBrand: true));
                    m_Result.Step("protected.names.customWins", withCustom.Contains("names.CustomName") && withCustom.Contains(custom) && after == plain,
                        $"after SetCustomName: {withCustom}; after clearing it: {after}");
                }
                catch (Exception e) { m_Result.Step("protected.names.customWins", false, "exception: " + e.Message); }
            });

            // A vanilla growable (not ours, not tagged), if the city has one alive.
            string vanilla = null;
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Temp>()))
            using (var all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var b in all)
                {
                    var p = EntityManager.GetComponentData<PrefabRef>(b).m_Prefab;
                    if (!EntityManager.HasComponent<SpawnableBuildingData>(p) || EntityManager.HasComponent<PlaceableZonedBuildingData>(p) || PrefabRegistry.TryGetByEntity(p, out _, out _)) continue;
                    if (EntityManager.GetComponentData<Building>(b).m_RoadEdge == Entity.Null) continue;
                    vanilla = $"'{m_PrefabSystem.GetPrefabName(p)}' -> {NameJson(ns.GetName(b, omitBrand: true))}";
                    m_Result.Step("protected.names.vanillaGrowable", vanilla.Contains("\"" + AddressFormat + "\""), vanilla);
                    break;
                }
            }
            if (vanilla == null) m_Result.Fact("names.vanillaGrowable", "none with a road in this city");

            // Vanilla signature buildings (tagged, not ours) must still count as tagged (named after their prefab).
            var em = EntityManager;
            int sig = 0, sigWrong = 0;
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<PlaceableZonedBuildingData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var all = q.ToEntityArray(Allocator.Temp))
            {
                foreach (var p in all)
                {
                    if (PrefabRegistry.TryGetByEntity(p, out _, out _)) continue;
                    sig++;
                    if (!Patches.AddressNamePatch.HasTagUnlessArchitecte(ref em, p)) sigWrong++;
                }
            }
            var oursTagged = Patches.AddressNamePatch.HasTagUnlessArchitecte(ref em, prefab);
            m_Result.Step("protected.names.signatureUnaffected", sig > 0 && sigWrong == 0 && !oursTagged,
                $"{sig} vanilla tagged prefabs, {sigWrong} misread as ours; our prefab read as tagged={oursTagged}");
        }

        /// <summary>Best-effort display text of a name (active locale), for the log only.</summary>
        private static string ResolveName(NameSystem.Name n)
        {
            try
            {
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
                object boxed = n;
                var id = (string)typeof(NameSystem.Name).GetField("m_NameID", F).GetValue(boxed);
                var args = (string[])typeof(NameSystem.Name).GetField("m_NameArgs", F).GetValue(boxed);
                var dict = Game.SceneFlow.GameManager.instance.localizationManager.activeDictionary;
                string L(string k) => k != null && dict.TryGetValue(k, out var v) ? v : k;
                var text = L(id);
                for (var i = 0; args != null && i + 1 < args.Length; i += 2) text = text.Replace("{" + args[i] + "}", L(args[i + 1]));
                return text;
            }
            catch (Exception e) { return "? (" + e.Message + ")"; }
        }

        private void WriteProtReady(string what)
        {
            try { Directory.CreateDirectory(AutoTestOptions.OutputFolder); File.WriteAllText(ProtReadyPath, what); if (File.Exists(ProtAckPath)) File.Delete(ProtAckPath); }
            catch (Exception e) { AutoTestResult.Warn("protected: ready file: " + e.Message); }
        }

        private bool ProtAcked()
        {
            try { return m_ProtFrames % 10 == 0 && File.Exists(ProtAckPath); }
            catch { return false; }
        }

        // ------------------------------------------------------------------ after save + reload

        private void TickProtectedReload()
        {
            m_ProtFrames++;
            if (m_PhaseFrames == 1)
            {
                m_ProtFrames = 0;
                m_ProtBuilding = Entity.Null;
                // Entities are new after a load: find the building by prefab name and position.
                Entity prefab = Entity.Null;
                PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
                for (var level = 1; level <= 5 && m_ProtVariant != null; level++)
                {
                    var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_ProtVariant, level);
                    if (e != Entity.Null && m_PrefabSystem.GetPrefabName(e) == m_ProtFinalPrefabName) prefab = e;
                }
                if (prefab != Entity.Null) m_ProtBuilding = FindBuilding(prefab, m_ProtPos, 2f);
                var ok = Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding)
                         && EntityManager.HasComponent<PlaceableZonedBuildingData>(EntityManager.GetComponentData<PrefabRef>(m_ProtBuilding).m_Prefab);
                var groups = new List<string>();
                var natural = SpawnPolicy.IsNatural(m_ProtVariant);
                var bad = 0;
                for (var level = 1; level <= 5 && m_ProtVariant != null; level++)
                {
                    var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_ProtVariant, level);
                    var g = ArchitecteSpawnGateSystem.SpawnGroupIndex(EntityManager, e);
                    var zp = e != Entity.Null ? EntityManager.GetComponentData<SpawnableBuildingData>(e).m_ZonePrefab : Entity.Null;
                    var want = ProtectedLevelling.SpawnGroupUsesRealZone(level, natural) && zp != Entity.Null ? EntityManager.GetComponentData<ZoneData>(zp).m_ZoneType.m_Index : 0;
                    if (g != want) bad++;
                    groups.Add($"L{level}={g}");
                }
                m_Result.Step("protected.afterReload", ok && bad == 0, $"'{m_ProtFinalPrefabName}' at ({m_ProtPos.x:0.0},{m_ProtPos.z:0.0}): {Describe(m_ProtBuilding)}; spawn groups {string.Join(" ", groups)} ({bad} wrong)");
                if (!Alive(m_ProtBuilding)) { m_ProtReloadDone = true; QueueShots(true); Enter(Phase.Shots); return; }
                SimWindow(true); // a little simulation after the load: still not condemned
                return;
            }
            if (m_ProtFrames == 300)
            {
                SimWindow(false);
                m_Result.Step("protected.afterReloadSim", Alive(m_ProtBuilding) && !EntityManager.HasComponent<Condemned>(m_ProtBuilding), $"after 300 frames of simulation: {Describe(m_ProtBuilding)}");
                ProtectedUiOn(m_ProtBuilding);
                return;
            }
            if (m_ProtFrames < 300) return;
            HoldCamera(m_ProtBuilding);
            if (!ProtInspectorReady() && m_ProtFrames < 540) return;
            if (m_ProtFrames < 420) return;
            CheckInspector("protected.infoSectionAfterReload", m_ProtBuilding, Level(m_ProtBuilding));
            m_ProtReloadDone = true;
            ProtectedUiOff();
            QueueShots(true);
            Enter(Phase.Shots);
        }
    }
}
