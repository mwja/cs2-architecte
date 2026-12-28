using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Placement;
using Architecte.Mod.Assets;
using Architecte.Mod.Library;
using Architecte.Mod.Prefabs;
using Game;
using Game.Buildings;
using Game.Objects;
using Game.Common;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>In-game check of place-only designs and the lot spawn path, run in a LOADED CITY with zoned
    /// roads. Does nothing unless ModsData/Architecte/lottest.json exists. The file is renamed to
    /// lottest.json.done when the run starts, so it runs once. Results: log lines "[Architecte] LotTest ..." and
    /// ModsData/Architecte/lottest-result.txt. It changes the city (builds a building and may level up a vanilla
    /// building), so run it on a throwaway save.
    ///
    /// Options (all optional):
    ///   "design": "&lt;config id or variant id&gt;"  which design to place (default: first place-only design that fits a free lot)
    ///   "construction": false   true = construction site first, like the tool (slower)
    ///   "forceLevelUp": true    emulate BuildingUpkeepSystem's level-up pick (a random candidate, vanilla if possible), check we end on our L2
    ///   "guardTest": true       give a vanilla L1 of the same zone/lot our place-only L2 as its level-up target, check the guard re-rolls it
    ///   "fastLeveling": false   real level-up path: BuildingUpkeepSystem.debugFastLeveling until our building reaches the next level (needs a working economy)
    ///   "unpause": true         set simulation speed 1 once our building stands (spawning works paused)
    ///   "spawnVanilla": false   guard test: when the city has no vanilla L1 of the zone/lot, spawn one on a free lot first
    ///   "timeoutFrames": 6000
    ///
    /// The AutoTest harness drives the same checks without lottest.json (autotest.json "lotTest": true) through
    /// <see cref="StartEmbedded"/>, on the road it built and zoned; it then reads <see cref="Results"/>.</summary>
    public partial class LotTestSystem : GameSystemBase
    {
        private enum Step { Off, WaitCity, Audit, Place, WaitBuilding, Checks, ForceLevelUp, WaitLevelUp, GuardTest, WaitGuardSpawn, WaitGuard, FastLevel, WaitFastLevel, Finish, Done }

        /// <summary>One PASS/FAIL line of the run.</summary>
        public sealed class CheckResult
        {
            public string Name;
            public bool Ok;
            public string Detail;
        }

        private const string FileName = "lottest.json";
        private static string FilePath => Path.Combine(ArchitecteDatabase.ModsDataPath, FileName);
        private static string ResultPath => Path.Combine(ArchitecteDatabase.ModsDataPath, "lottest-result.txt");

        private Step m_Step = Step.Off;
        private int m_Frames, m_StepFrames;
        private readonly StringBuilder m_Out = new StringBuilder();
        private int m_Pass, m_Fail;

        // options
        private string m_Design;
        private bool m_Construction, m_ForceLevelUp = true, m_GuardTest = true, m_FastLeveling, m_Unpause = true, m_SpawnVanilla;
        private bool m_Embedded;
        private readonly List<CheckResult> m_Checks = new List<CheckResult>();

        /// <summary>Embedded run (AutoTest) finished: <see cref="Results"/>, <see cref="Building"/> are final.</summary>
        public bool IsDone => m_Step == Step.Done;
        public bool IsRunning => m_Step != Step.Off && m_Step != Step.Done;
        public IReadOnlyList<CheckResult> Results => m_Checks;
        public int Passed => m_Pass;
        public int Failed => m_Fail;
        /// <summary>The building the test placed (Null if none).</summary>
        public Entity Building => m_Building;
        public Entity GuardBuilding => m_GuardBuilding;
        public string DesignId => m_Variant?.DesignId;
        private int m_Timeout = 6000;

        // run state
        private PrefabSystem m_PrefabSystem;
        private SimulationSystem m_Sim;
        private BuildingUpkeepSystem m_Upkeep;
        private float m_SpeedBefore;
        private RegisteredDesign m_Variant;
        private LotOrder m_Order, m_GuardOrder;
        private Entity m_Building, m_GuardBuilding, m_GuardTarget;
        private int m_LevelBefore;
        private Dictionary<Entity, int> m_PlaceOnlyBaseline;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Sim = World.GetOrCreateSystemManaged<SimulationSystem>();
            m_Upkeep = World.GetOrCreateSystemManaged<BuildingUpkeepSystem>();
            if (m_Embedded) return; // StartEmbedded ran first (system created on demand)
            bool exists;
            try { exists = File.Exists(FilePath); } catch { exists = false; }
            if (!exists) { Enabled = false; return; }
            LoadOptions();
            m_Step = Step.WaitCity;
            Mod.Log.Info($"[Architecte] LotTest armed ({FilePath}): design={m_Design ?? "<auto>"} construction={m_Construction} forceLevelUp={m_ForceLevelUp} guardTest={m_GuardTest} fastLeveling={m_FastLeveling} unpause={m_Unpause} timeout={m_Timeout}. Load a city with zoned roads.");
        }

        private void LoadOptions()
        {
            try
            {
                var text = File.ReadAllText(FilePath);
                if (string.IsNullOrWhiteSpace(text) || !Json.TryParse(text, out var root, out _) || root == null || root.Kind != JsonKind.Object) return;
                string S(string k) { var v = root[k]; return v != null && v.Kind == JsonKind.String && !string.IsNullOrWhiteSpace(v.AsString) ? v.AsString.Trim() : null; }
                bool B(string k, bool d) { var v = root[k]; return v != null && v.Kind == JsonKind.Bool ? v.AsBool : d; }
                m_Design = S("design");
                m_Construction = B("construction", m_Construction);
                m_ForceLevelUp = B("forceLevelUp", m_ForceLevelUp);
                m_GuardTest = B("guardTest", m_GuardTest);
                m_FastLeveling = B("fastLeveling", m_FastLeveling);
                m_Unpause = B("unpause", m_Unpause);
                m_SpawnVanilla = B("spawnVanilla", m_SpawnVanilla);
                var t = root["timeoutFrames"];
                if (t != null && t.Kind == JsonKind.Number && t.TryGetInt64(out var tv)) m_Timeout = (int)Math.Max(600, tv);
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] LotTest: bad lottest.json, using defaults"); }
        }

        /// <summary>Starts the checks from code (AutoTest harness), in the current city, without lottest.json.
        /// Construction off, forced level-up + guard test on, the guard's vanilla building spawned when missing,
        /// simulation unpaused once our building stands. Poll <see cref="IsDone"/>.</summary>
        public void StartEmbedded(string design, int timeoutFrames = 6000)
        {
            if (IsRunning) { Mod.Log.Warn("[Architecte] LotTest: StartEmbedded while a run is active; ignored"); return; }
            m_Embedded = true;
            m_Design = design;
            m_Construction = false;
            m_ForceLevelUp = true;
            m_GuardTest = true;
            m_FastLeveling = false;
            m_Unpause = true;
            m_SpawnVanilla = true;
            m_Timeout = Math.Max(600, timeoutFrames);
            m_Out.Clear();
            m_Checks.Clear();
            m_Pass = m_Fail = 0;
            m_Frames = 0;
            m_Variant = null; m_Order = null; m_GuardOrder = null;
            m_Building = m_GuardBuilding = m_GuardTarget = Entity.Null;
            m_PlaceOnlyBaseline = null;
            Enabled = true;
            Go(Step.WaitCity);
            Mod.Log.Info($"[Architecte] LotTest started by the AutoTest harness: design={m_Design ?? "<auto>"} timeout={m_Timeout}");
        }

        private void Go(Step s) { m_Step = s; m_StepFrames = 0; }
        private void Line(string s) { m_Out.AppendLine(s); Mod.Log.Info("[Architecte] LotTest " + s); }
        private void Check(string name, bool ok, string detail)
        {
            if (ok) m_Pass++; else m_Fail++;
            m_Checks.Add(new CheckResult { Name = name, Ok = ok, Detail = detail });
            Line($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");
        }

        protected override void OnUpdate()
        {
            if (m_Step == Step.Off || m_Step == Step.Done) return;
            m_Frames++;
            m_StepFrames++;
            try { Tick(); }
            catch (Exception e)
            {
                Mod.Log.Error(e, "[Architecte] LotTest crashed");
                Check("run", false, "exception: " + e.Message);
                Go(Step.Finish);
            }
        }

        private void Tick()
        {
            switch (m_Step)
            {
                case Step.WaitCity:
                    if (Game.SceneFlow.GameManager.instance?.gameMode != GameMode.Game || !ArchitectePrefabSystem.Done) { m_StepFrames = 0; return; }
                    if (!m_Embedded)
                    {
                        if (m_StepFrames < 300) return; // let the city settle
                        try { File.Move(FilePath, FilePath + ".done"); } catch (Exception e) { Mod.Log.Warn($"[Architecte] LotTest: could not rename {FileName}: {e.Message}"); }
                    }
                    m_SpeedBefore = m_Sim.selectedSpeed;
                    Line($"start: {PrefabRegistry.Count} registered variant(s){(m_Embedded ? " (AutoTest)" : "")}");
                    Go(Step.Audit);
                    return;
                case Step.Audit: Audit(); Go(Step.Place); return;
                case Step.Place: Place(); return;
                case Step.WaitBuilding: WaitBuilding(); return;
                case Step.Checks: Checks(); return;
                case Step.ForceLevelUp: ForceLevelUp(); return;
                case Step.WaitLevelUp: WaitLevelUp(); return;
                case Step.GuardTest: GuardTest(); return;
                case Step.WaitGuardSpawn: WaitGuardSpawn(); return;
                case Step.WaitGuard: WaitGuard(); return;
                case Step.FastLevel: FastLevel(); return;
                case Step.WaitFastLevel: WaitFastLevel(); return;
                case Step.Finish: Finish(); return;
            }
        }

        // ------------------------------------------------------------------ 1. spawn-group audit

        private void Audit()
        {
            SpawnPolicy.Refresh();
            int ok = 0, bad = 0;
            foreach (var d in PrefabRegistry.Growables.OrderBy(x => x.DesignId, StringComparer.Ordinal))
            {
                var natural = SpawnPolicy.IsNatural(d);
                var idx = new int[5];
                for (var l = 1; l <= 5; l++) idx[l - 1] = ArchitecteSpawnGateSystem.SpawnGroupIndex(EntityManager, PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, l));
                var real = idx[1];
                var good = natural ? idx[0] == real && real > 0 : idx[0] == 0 && real > 0 && idx.Skip(1).All(i => i == real);
                if (good) ok++; else bad++;
                Line($"audit {d.DesignId} {(natural ? "natural" : "place-only")} spawnGroup L1..L5=[{string.Join(",", idx)}]{(good ? "" : "  <-- unexpected")}");
            }
            Check("spawn groups", bad == 0, $"{ok} variant(s) as expected, {bad} unexpected (place-only: L1=0 and L2..L5=zone; natural: all=zone)");
            m_PlaceOnlyBaseline = CountPlaceOnlyBuildings();
            Line($"baseline: {m_PlaceOnlyBaseline.Values.Sum()} building(s) already use place-only L1 prefabs");
        }

        private Dictionary<Entity, int> CountPlaceOnlyBuildings()
        {
            var placeOnlyL1 = new HashSet<Entity>();
            foreach (var d in PrefabRegistry.Growables)
                if (!SpawnPolicy.IsNatural(d)) { var e = PrefabRegistry.GetLevelEntity(m_PrefabSystem, d, 1); if (e != Entity.Null) placeOnlyL1.Add(e); }
            var counts = new Dictionary<Entity, int>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                foreach (var r in refs)
                    if (placeOnlyL1.Contains(r.m_Prefab)) counts[r.m_Prefab] = (counts.TryGetValue(r.m_Prefab, out var n) ? n : 0) + 1;
            return counts;
        }

        // ------------------------------------------------------------------ 2. find a lot and place

        private void Place()
        {
            var lib = DesignLibrary.Instance;
            var variants = PrefabRegistry.Growables
                .Where(d => d.ConfigId != null && (m_Design == null ? !SpawnPolicy.IsNatural(d) : (d.DesignId == m_Design || d.ConfigId == m_Design)))
                .OrderBy(d => d.DesignId, StringComparer.Ordinal).ToList();
            if (variants.Count == 0) { Check("place", false, m_Design == null ? "no place-only design registered (save a design with 'Only where I build it')" : $"design '{m_Design}' not registered"); Go(Step.Finish); return; }

            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var blocks = q.ToEntityArray(Allocator.Temp))
            {
                Line($"searching {blocks.Length} zone block(s) for {variants.Count} variant(s)");
                foreach (var v in variants)
                {
                    var cfg = lib?.Get(v.ConfigId);
                    if (cfg == null) continue;
                    var zone = ZoneCatalog.Snapshot.FirstOrDefault(z => z.Name == v.ZoneName);
                    if (zone == null || !EntityManager.HasComponent<ZoneData>(zone.Entity)) continue;
                    var zoneIndex = EntityManager.GetComponentData<ZoneData>(zone.Entity).m_ZoneType.m_Index;
                    foreach (var b in blocks)
                    {
                        if (!LotAnalyzer.TryReadGrid(EntityManager, b, out _, out var grid)) continue;
                        for (var x0 = 0; x0 + v.LotWidth <= grid.Width; x0++)
                        {
                            var pre = LotPicker.Evaluate(grid, x0, v.LotWidth, zoneIndex, false);
                            if (pre.Status != LotStatus.Ok || pre.AvailableDepth < v.LotDepth) continue;
                            if (grid[x0, 0].Zone != zoneIndex) continue;
                            var lot = LotAnalyzer.Pick(EntityManager, b, x0, x0, v.LotWidth);
                            if (lot == null || lot.Selection.Status != LotStatus.Ok) continue;
                            var cand = LotAnalyzer.Candidates(EntityManager, m_PrefabSystem, lot, new[] { cfg }).FirstOrDefault();
                            if (cand == null || cand.Fit != LotFit.Fits) continue;
                            m_Variant = v;
                            m_Order = new LotOrder
                            {
                                Prefab = cand.L1, PrefabName = m_PrefabSystem.GetPrefabName(cand.L1), Block = b, X0 = x0, Width = v.LotWidth, Depth = v.LotDepth,
                                Construction = m_Construction, Seed = 12345, Source = "lottest",
                            };
                            LotSpawnSystem.Enqueue(m_Order);
                            Check("lot found", true, $"{v.DesignId} on {BuildInCityToolSystem.Describe(lot)}");
                            Go(Step.WaitBuilding);
                            return;
                        }
                    }
                }
            }
            Check("lot found", false, "no free zoned lot matched any place-only design (zone a road for the design's zone type, at least W cells wide and D deep)");
            Go(Step.Finish);
        }

        private void WaitBuilding()
        {
            if (m_StepFrames < 5) return;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < ents.Length; i++)
                    if (refs[i].m_Prefab == m_Order.Prefab && math.distance(ts[i].m_Position.xz, m_Order.Position.xz) < 2f)
                    {
                        m_Building = ents[i];
                        Check("spawned", true, $"building {m_Building.Index}:{m_Building.Version} '{m_Order.PrefabName}' at ({m_Order.Position.x:0.0},{m_Order.Position.z:0.0}) after {m_StepFrames} frames");
                        // Spawning works paused (GenerateObjectsSystem); construction / level-ups need the simulation.
                        if (m_Unpause) { m_Sim.selectedSpeed = 1f; Line("simulation speed 1 (unpause)"); }
                        Go(Step.Checks);
                        return;
                    }
            if (m_StepFrames > 600) { Check("spawned", false, "no building with our L1 prefab appeared at the lot within 600 frames"); Go(Step.Finish); }
        }

        // ------------------------------------------------------------------ 3. zone check + level-up candidates

        private void Checks()
        {
            if (m_Construction && EntityManager.HasComponent<UnderConstruction>(m_Building) && EntityManager.GetComponentData<UnderConstruction>(m_Building).m_Progress < 255)
            {
                if (m_StepFrames > m_Timeout) { Check("construction", false, "still under construction at timeout (is the simulation running?)"); Go(Step.Finish); }
                return;
            }
            if (m_StepFrames < 240) return; // ZoneCheckSystem / CellOccupy settle
            Check("not condemned", !EntityManager.HasComponent<Condemned>(m_Building), "ZoneCheckSystem accepted the placed building (no Condemned component)");
            var cands = LevelUpCandidates(m_Building, out var ourNext, out var detail);
            Check("level-up candidates", ourNext, detail);
            m_LevelBefore = Level(m_Building);
            Go(m_ForceLevelUp ? Step.ForceLevelUp : m_GuardTest ? Step.GuardTest : m_FastLeveling ? Step.FastLevel : Step.Finish);
        }

        private int Level(Entity building)
        {
            var p = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            return EntityManager.HasComponent<SpawnableBuildingData>(p) ? EntityManager.GetComponentData<SpawnableBuildingData>(p).m_Level : 0;
        }

        private List<Entity> LevelUpCandidates(Entity building, out bool ourNextIncluded, out string detail)
            => LevelUpCandidates(EntityManager, m_PrefabSystem, building, out ourNextIncluded, out detail);

        /// <summary>BuildingUpkeepSystem.LevelupJob.SelectSpawnableBuilding's filter (minus the zone height limit).
        /// Shared with the AutoTest harness (build-tool level-ups).</summary>
        public static List<Entity> LevelUpCandidates(EntityManager EntityManager, PrefabSystem m_PrefabSystem, Entity building, out bool ourNextIncluded, out string detail)
        {
            var list = new List<Entity>();
            var prefab = EntityManager.GetComponentData<PrefabRef>(building).m_Prefab;
            var s = EntityManager.GetComponentData<SpawnableBuildingData>(prefab);
            var bd = EntityManager.GetComponentData<BuildingData>(prefab);
            var bp = EntityManager.GetComponentData<BuildingPropertyData>(prefab);
            var zoneType = EntityManager.GetComponentData<ZoneData>(s.m_ZonePrefab).m_ZoneType;
            var access = bd.m_Flags & (Game.Prefabs.BuildingFlags.LeftAccess | Game.Prefabs.BuildingFlags.RightAccess);
            PrefabRegistry.EnsureEntityMap(m_PrefabSystem);
            PrefabRegistry.TryGetByEntity(prefab, out var design, out var level);
            var ourNext = design != null ? PrefabRegistry.GetLevelEntity(m_PrefabSystem, design, level + 1) : Entity.Null;
            int ours = 0, vanilla = 0;
            using (var q = EntityManager.CreateEntityQuery(VanillaLevelupGuard.CandidateQuery))
            {
                q.SetSharedComponentFilter(new BuildingSpawnGroupData(zoneType));
                using (var ents = q.ToEntityArray(Allocator.Temp))
                    foreach (var e in ents)
                    {
                        if (EntityManager.GetComponentData<SpawnableBuildingData>(e).m_Level != s.m_Level + 1) continue;
                        var b = EntityManager.GetComponentData<BuildingData>(e);
                        if (!b.m_LotSize.Equals(bd.m_LotSize) || (b.m_Flags & (Game.Prefabs.BuildingFlags.LeftAccess | Game.Prefabs.BuildingFlags.RightAccess)) != access) continue;
                        var p = EntityManager.GetComponentData<BuildingPropertyData>(e);
                        if (bp.m_ResidentialProperties > p.m_ResidentialProperties || bp.m_AllowedManufactured != p.m_AllowedManufactured || bp.m_AllowedInput != p.m_AllowedInput
                            || bp.m_AllowedSold != p.m_AllowedSold || bp.m_AllowedStored != p.m_AllowedStored) continue;
                        list.Add(e);
                        if (PrefabRegistry.TryGetByEntity(e, out _, out _)) ours++; else vanilla++;
                    }
            }
            ourNextIncluded = ourNext != Entity.Null && list.Contains(ourNext);
            detail = $"L{s.m_Level}->L{s.m_Level + 1} candidates in zone {zoneType.m_Index}, lot {bd.m_LotSize.x}x{bd.m_LotSize.y}: {list.Count} ({ours} Architecte, {vanilla} vanilla); our '{(ourNext != Entity.Null ? m_PrefabSystem.GetPrefabName(ourNext) : "-")}' included={ourNextIncluded}";
            return list;
        }

        // ------------------------------------------------------------------ 4. forced level-up through the remap

        private void ForceLevelUp()
        {
            var cands = LevelUpCandidates(m_Building, out _, out _);
            if (cands.Count == 0) { Check("forced level-up", false, "no candidate (the game could not level this building either)"); Go(m_GuardTest ? Step.GuardTest : Step.Finish); return; }
            var vanilla = cands.Where(c => !PrefabRegistry.TryGetByEntity(c, out _, out _)).ToList();
            var pick = vanilla.Count > 0 ? vanilla[0] : cands[0];
            EntityManager.AddComponentData(m_Building, new UnderConstruction { m_NewPrefab = pick, m_Progress = byte.MaxValue });
            Line($"forced level-up: UnderConstruction(m_NewPrefab='{m_PrefabSystem.GetPrefabName(pick)}', progress 255), as BuildingUpkeepSystem.LevelupJob would add it");
            Go(Step.WaitLevelUp);
        }

        private void WaitLevelUp()
        {
            if (!EntityManager.Exists(m_Building)) { Check("forced level-up", false, "building vanished"); Go(Step.Finish); return; }
            if (EntityManager.HasComponent<UnderConstruction>(m_Building))
            {
                if (m_StepFrames > m_Timeout) { Check("forced level-up", false, "UnderConstruction never completed (is the simulation running?)"); Go(Step.Finish); }
                return;
            }
            var prefab = EntityManager.GetComponentData<PrefabRef>(m_Building).m_Prefab;
            PrefabRegistry.TryGetByEntity(prefab, out var d, out var level);
            Check("forced level-up", d == m_Variant && level == m_LevelBefore + 1, $"building now '{m_PrefabSystem.GetPrefabName(prefab)}' (expected {m_Variant.DesignId} L{m_LevelBefore + 1})");
            m_LevelBefore = level;
            Go(m_GuardTest ? Step.GuardTest : m_FastLeveling ? Step.FastLevel : Step.Finish);
        }

        // ------------------------------------------------------------------ 5. vanilla building must not become our place-only design

        private void GuardTest()
        {
            if (SpawnPolicy.IsNatural(m_Variant)) { Line("guard test skipped: the design grows naturally"); Go(m_FastLeveling ? Step.FastLevel : Step.Finish); return; }
            var ourL1 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_Variant, 1);
            var zonePrefab = EntityManager.GetComponentData<SpawnableBuildingData>(ourL1).m_ZonePrefab;
            var lot = EntityManager.GetComponentData<BuildingData>(ourL1).m_LotSize;
            m_GuardBuilding = Entity.Null;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<UnderConstruction>(), ComponentType.ReadOnly<Condemned>(), ComponentType.ReadOnly<Abandoned>() } }))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                for (var i = 0; i < ents.Length && m_GuardBuilding == Entity.Null; i++)
                {
                    var p = refs[i].m_Prefab;
                    if (PrefabRegistry.TryGetByEntity(p, out _, out _) || !EntityManager.HasComponent<SpawnableBuildingData>(p) || !EntityManager.HasComponent<BuildingData>(p)) continue;
                    var s = EntityManager.GetComponentData<SpawnableBuildingData>(p);
                    if (s.m_ZonePrefab != zonePrefab || s.m_Level != 1 || !EntityManager.GetComponentData<BuildingData>(p).m_LotSize.Equals(lot)) continue;
                    m_GuardBuilding = ents[i];
                }
            if (m_GuardBuilding == Entity.Null && m_SpawnVanilla && SpawnGuardVanilla(zonePrefab, lot)) { Go(Step.WaitGuardSpawn); return; }
            if (m_GuardBuilding == Entity.Null) { Line($"guard test skipped: no vanilla L1 building of zone '{m_Variant.ZoneName}' with lot {lot.x}x{lot.y} in this city"); Go(m_FastLeveling ? Step.FastLevel : Step.Finish); return; }
            StartGuard();
        }

        private void StartGuard()
        {
            var ourL2 = PrefabRegistry.GetLevelEntity(m_PrefabSystem, m_Variant, 2);
            m_GuardTarget = ourL2;
            Line($"guard test: vanilla building {m_GuardBuilding.Index}:{m_GuardBuilding.Version} '{m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(m_GuardBuilding).m_Prefab)}' gets UnderConstruction(m_NewPrefab='{m_PrefabSystem.GetPrefabName(ourL2)}')");
            EntityManager.AddComponentData(m_GuardBuilding, new UnderConstruction { m_NewPrefab = ourL2, m_Progress = byte.MaxValue });
            Go(Step.WaitGuard);
        }

        /// <summary>No vanilla L1 of the zone/lot in the city (a fresh AutoTest city): spawn one on a free lot of
        /// the same zone, through the same LotSpawnSystem path as our building.</summary>
        private bool SpawnGuardVanilla(Entity zonePrefab, int2 lot)
        {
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
                    if (s.m_ZonePrefab != zonePrefab || s.m_Level != 1 || !EntityManager.GetComponentData<BuildingData>(e).m_LotSize.Equals(lot)) continue;
                    var name = m_PrefabSystem.GetPrefabName(e);
                    if (pickName == null || string.CompareOrdinal(name, pickName) < 0) { pick = e; pickName = name; }
                }
            if (pick == Entity.Null) { Line($"guard test: no vanilla L1 prefab of zone '{m_Variant.ZoneName}' with lot {lot.x}x{lot.y} to spawn"); return false; }
            var zoneIndex = EntityManager.GetComponentData<ZoneData>(zonePrefab).m_ZoneType.m_Index;
            if (!FindFreeLot(zoneIndex, lot.x, lot.y, out var block, out var x0)) { Line($"guard test: no free zoned lot {lot.x}x{lot.y} for a vanilla '{pickName}'"); return false; }
            m_GuardOrder = new LotOrder { Prefab = pick, PrefabName = pickName, Block = block, X0 = x0, Width = lot.x, Depth = lot.y, Construction = false, Seed = 54321, Source = "lottest-guard" };
            LotSpawnSystem.Enqueue(m_GuardOrder);
            Line($"guard test: spawning vanilla L1 '{pickName}' on block {block.Index}:{block.Version} x{x0}+{lot.x} (the city has none)");
            return true;
        }

        /// <summary>First free lot (whole width zoned with the zone, unoccupied, deep enough) on any zone block.</summary>
        private bool FindFreeLot(int zoneIndex, int w, int d, out Entity block, out int x0)
        {
            block = Entity.Null;
            x0 = -1;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var blocks = q.ToEntityArray(Allocator.Temp))
                foreach (var b in blocks)
                {
                    if (!LotAnalyzer.TryReadGrid(EntityManager, b, out _, out var grid)) continue;
                    for (var x = 0; x + w <= grid.Width; x++)
                    {
                        var pre = LotPicker.Evaluate(grid, x, w, zoneIndex, false);
                        if (pre.Status != LotStatus.Ok || pre.AvailableDepth < d || grid[x, 0].Zone != zoneIndex) continue;
                        var lot = LotAnalyzer.Pick(EntityManager, b, x, x, w);
                        if (lot == null || lot.Selection.Status != LotStatus.Ok) continue;
                        block = b;
                        x0 = x;
                        return true;
                    }
                }
            return false;
        }

        private void WaitGuardSpawn()
        {
            if (m_StepFrames < 5) return;
            if (m_GuardBuilding == Entity.Null)
            {
                using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
                using (var ents = q.ToEntityArray(Allocator.Temp))
                using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                    for (var i = 0; i < ents.Length; i++)
                        if (refs[i].m_Prefab == m_GuardOrder.Prefab && math.distance(ts[i].m_Position.xz, m_GuardOrder.Position.xz) < 2f) { m_GuardBuilding = ents[i]; m_StepFrames = 0; break; }
                if (m_GuardBuilding == Entity.Null)
                {
                    if (m_StepFrames > 600) { Line("guard test skipped: the spawned vanilla building did not appear within 600 frames"); Go(m_FastLeveling ? Step.FastLevel : Step.Finish); }
                    return;
                }
                Line($"guard test: vanilla building {m_GuardBuilding.Index}:{m_GuardBuilding.Version} '{m_GuardOrder.PrefabName}' stands");
                return;
            }
            if (m_StepFrames < 120) return; // zone check / cell occupy settle
            if (!EntityManager.Exists(m_GuardBuilding) || EntityManager.HasComponent<Condemned>(m_GuardBuilding)) { Line("guard test skipped: the spawned vanilla building was condemned or removed"); Go(m_FastLeveling ? Step.FastLevel : Step.Finish); return; }
            StartGuard();
        }

        private void WaitGuard()
        {
            if (!EntityManager.Exists(m_GuardBuilding)) { Check("level-up guard", false, "vanilla building vanished"); Go(Step.Finish); return; }
            if (EntityManager.HasComponent<UnderConstruction>(m_GuardBuilding))
            {
                if (m_StepFrames > m_Timeout) { Check("level-up guard", false, "UnderConstruction never completed"); Go(Step.Finish); }
                return;
            }
            var prefab = EntityManager.GetComponentData<PrefabRef>(m_GuardBuilding).m_Prefab;
            Check("level-up guard", prefab != m_GuardTarget && !PrefabRegistry.TryGetByEntity(prefab, out _, out _), $"vanilla building is now '{m_PrefabSystem.GetPrefabName(prefab)}' (must not be '{m_PrefabSystem.GetPrefabName(m_GuardTarget)}')");
            Go(m_FastLeveling ? Step.FastLevel : Step.Finish);
        }

        // ------------------------------------------------------------------ 6. real level-up path (optional)

        private void FastLevel()
        {
            m_LevelBefore = Level(m_Building);
            if (m_LevelBefore >= 5) { Line("fast leveling skipped: already L5"); Go(Step.Finish); return; }
            m_Upkeep.debugFastLeveling = true;
            Line($"fast leveling ON (BuildingUpkeepSystem.debugFastLeveling); waiting for '{m_Variant.DesignId}' to leave L{m_LevelBefore} via the real upkeep path (needs level-up resource deliveries)");
            Go(Step.WaitFastLevel);
        }

        private void WaitFastLevel()
        {
            if (!EntityManager.Exists(m_Building)) { m_Upkeep.debugFastLeveling = false; Check("real level-up", false, "building vanished"); Go(Step.Finish); return; }
            var prefab = EntityManager.GetComponentData<PrefabRef>(m_Building).m_Prefab;
            PrefabRegistry.TryGetByEntity(prefab, out var d, out var level);
            if (level > m_LevelBefore || d != m_Variant)
            {
                m_Upkeep.debugFastLeveling = false;
                Check("real level-up", d == m_Variant && level == m_LevelBefore + 1, $"building now '{m_PrefabSystem.GetPrefabName(prefab)}' after {m_StepFrames} frames");
                Go(Step.Finish);
                return;
            }
            if (m_StepFrames > m_Timeout * 4) { m_Upkeep.debugFastLeveling = false; Check("real level-up", false, $"still L{level} after {m_StepFrames} frames (deliveries may be slow; not conclusive)"); Go(Step.Finish); }
        }

        // ------------------------------------------------------------------ finish

        private void Finish()
        {
            if (m_PlaceOnlyBaseline != null)
            {
                var now = CountPlaceOnlyBuildings();
                var grew = now.Sum(kv => Math.Max(0, kv.Value - (m_PlaceOnlyBaseline.TryGetValue(kv.Key, out var b) ? b : 0)));
                var ours = m_Building != Entity.Null && EntityManager.Exists(m_Building) && m_Order != null && EntityManager.GetComponentData<PrefabRef>(m_Building).m_Prefab == m_Order.Prefab ? 1 : 0;
                Check("no spontaneous spawns", grew - ours <= 0, $"place-only L1 buildings: {m_PlaceOnlyBaseline.Values.Sum()} before, {now.Values.Sum()} after ({ours} placed by this test) over {m_Frames} frames");
            }
            if (m_Unpause) m_Sim.selectedSpeed = m_SpeedBefore;
            Line($"DONE: {m_Pass} passed, {m_Fail} failed");
            if (!m_Embedded)
                try { File.WriteAllText(ResultPath, m_Out.ToString()); } catch (Exception e) { Mod.Log.Warn($"[Architecte] LotTest: could not write {ResultPath}: {e.Message}"); }
            Go(Step.Done);
            Enabled = false;
        }
    }
}
