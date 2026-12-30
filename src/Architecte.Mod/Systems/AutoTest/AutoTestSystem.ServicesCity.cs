using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Generation;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Game.Buildings;
using Game.Common;
using Game.Events;
using Game.Prefabs;
using Game.SceneFlow;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>"loadSave" + "services": our city service designs in a POPULATED city (e.g. the built-in Benchmark city)
    /// instead of on a test road. Main menu → load the save (read only, never saved) → find the densest residential
    /// area (renters per 256 m cell) → per service type: a lot of road frontage near it (empty lots first, else a lot
    /// whose growables get replaced, like the tool does) → the same player path as the new-map services run (toolbar
    /// shortcut tile → ChooseLot → BuildDraft → LotSpawner, cost charged) → the vanilla template (PoliceStation02,
    /// FireHouse01, MedicalClinic02) on a lot nearby through LotSpawner with its sub-nets (the ZoneSpawnSystem way) as a
    /// control → simulate "servicesMinutes" real minutes at "servicesSpeed", trackers updated every ~2 s, a log line
    /// per station every "servicesSampleSeconds" → per-type pass/fail (workers, efficiency, police dispatch; fire
    /// dispatch only when a fire happened nearby: "servicesIgnite" starts one next to each fire station through the
    /// game's fire event) → money restored, nothing saved.</summary>
    public partial class AutoTestSystem
    {
        private sealed class CityControl
        {
            public ServiceType Type;
            public Entity Prefab;
            public string PrefabName;
            public int W, D;
            public Entity Block;
            public int X0;
            public LotOrder Order;
            public Entity Building;
            public bool Spawned, Failed;
            public int SubNetDefs;
            public readonly StationTracker Tracker = new StationTracker();
        }

        private const int CityTrackFrames = 120;

        private bool m_ServicesInCity;
        private readonly List<CityControl> m_CityControls = new List<CityControl>();
        private readonly Dictionary<ServiceRun, StationTracker> m_CityTrackers = new Dictionary<ServiceRun, StationTracker>();
        private readonly Dictionary<Entity, List<int2>> m_CityUsed = new Dictionary<Entity, List<int2>>();
        private List<(Entity e, float3 pos)> m_CityBlocks;
        private float2 m_CityCentre;
        private float m_CityRunStart, m_CityLastSample;
        private uint m_CityStartFrame;
        private int m_CityLastTrackFrame;
        private bool m_CityIgnited;
        private readonly List<string> m_CityFires = new List<string>();

        /// <summary>From TickParkSettle when "services" is on with "loadSave".</summary>
        private void StartServicesInCity()
        {
            m_ServicesInCity = true;
            if (m_Options.SaveLoadTest) AutoTestResult.Info("services in a loaded city: saveLoadTest ignored (the city is never saved)");
            m_Options.SaveLoadTest = false;
            ApplyEnvironment(m_Options.TimeOfDay); // daylight for the shots and the solar plant, UI hidden
            m_CityCentre = DenseCentre(out var detail);
            m_Result.Step("services.city.area", true, detail);
            Enter(Phase.Services);
        }

        /// <summary>Renter-weighted centre of the 256 m cell with the most renters (households + companies).</summary>
        private float2 DenseCentre(out string detail)
        {
            var cells = new Dictionary<int2, (float w, float2 sum, int n)>();
            var total = 0;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Renter>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    var renters = EntityManager.GetBuffer<Renter>(e, true).Length;
                    if (renters == 0) continue;
                    total += renters;
                    var p = EntityManager.GetComponentData<Transform>(e).m_Position.xz;
                    var k = (int2)math.floor(p / 256f);
                    cells.TryGetValue(k, out var c);
                    cells[k] = (c.w + renters, c.sum + p * renters, c.n + 1);
                }
            if (cells.Count == 0)
            {
                CountBuildings(out var centre);
                detail = $"no renters found; using the centre of buildings ({centre.x:0},{centre.y:0})";
                return centre;
            }
            var best = cells.OrderByDescending(kv => kv.Value.w).First();
            var at = best.Value.sum / best.Value.w;
            detail = $"densest 256 m cell {best.Key}: {best.Value.w:0} renter(s) in {best.Value.n} building(s), centre ({at.x:0},{at.y:0}); city renters {total}";
            return at;
        }

        /// <summary>Plans every lot up front: ours near the dense centre, each vanilla control near ours.</summary>
        private void PlanCityServices()
        {
            m_CityBlocks = new List<(Entity, float3)>();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Block>(), ComponentType.ReadOnly<Cell>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var bs = q.ToComponentDataArray<Block>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++) m_CityBlocks.Add((es[i], bs[i].m_Position));
            AutoTestResult.Info($"services.city: {m_CityBlocks.Count} zone blocks");
            foreach (var s in m_Services)
            {
                var id = s.Type.Id;
                var template = ServicePrefabBuilder.Template(s.Type.DefaultTemplate, s.Type);
                if (!m_Options.ServicesLotExplicit && template != null && !id.StartsWith("power", StringComparison.Ordinal))
                {
                    s.W = Math.Min(8, template.LotWidth);
                    s.D = Math.Min(6, template.LotDepth);
                }
                if (!FindCityLot(m_CityCentre, s.W, s.D, 0f, out s.Block, out s.X0, out var lot, out var why))
                {
                    m_Result.Step($"services.city.{id}.lot", false, why);
                    s.Block = Entity.Null;
                    continue;
                }
                s.ZonedBefore = ZonedCells(s.Block, s.X0, s.W, s.D);
                var at = LotCentre(s.Block, s.X0, s.W, s.D);
                m_Result.Step($"services.city.{id}.lot", true, $"ours {s.W}x{s.D}: block {s.Block.Index}:{s.Block.Version} x{s.X0} at ({at.x:0},{at.y:0}), {math.distance(at, m_CityCentre):0} m from the dense centre; {lot.Growables.Count} growable(s) to replace, {s.ZonedBefore} zoned cell(s) (left as they are)");

                if (!m_Options.ServicesCityControls || id.StartsWith("power", StringComparison.Ordinal)) continue; // vanilla plants don't fit a block
                if (template == null || !m_PrefabSystem.TryGetEntity(template.Prefab, out var prefab))
                {
                    m_Result.Step($"services.city.{id}.controlLot", false, $"template '{s.Type.DefaultTemplate}' not found");
                    continue;
                }
                var size = EntityManager.GetComponentData<BuildingData>(prefab).m_LotSize;
                var c = new CityControl { Type = s.Type, Prefab = prefab, PrefabName = template.Prefab.name, W = size.x, D = size.y };
                var cwhy = "";
                PickedLot clot = null;
                if (size.x > 8 || size.y > 6 || !FindCityLot(at, size.x, size.y, 40f, out c.Block, out c.X0, out clot, out cwhy))
                {
                    m_Result.Step($"services.city.{id}.controlLot", false, size.x > 8 || size.y > 6 ? $"'{c.PrefabName}' lot {size.x}x{size.y} is larger than a zone block" : cwhy);
                    continue;
                }
                var cat = LotCentre(c.Block, c.X0, c.W, c.D);
                m_CityControls.Add(c);
                m_Result.Step($"services.city.{id}.controlLot", true, $"vanilla '{c.PrefabName}' {c.W}x{c.D}: block {c.Block.Index}:{c.Block.Version} x{c.X0} at ({cat.x:0},{cat.y:0}), {math.distance(cat, at):0} m from ours; {clot.Growables.Count} growable(s) to replace");
            }
        }

        private float2 LotCentre(Entity block, int x0, int w, int d)
        {
            LotSpawner.LotFrame(EntityManager.GetComponentData<Block>(block), x0, w, d, out var c, out _, out _);
            return c.xz;
        }

        private int ZonedCells(Entity block, int x0, int w, int d)
        {
            var n = 0;
            if (LotAnalyzer.TryReadGrid(EntityManager, block, out _, out var grid))
                for (var x = x0; x < x0 + w && x < grid.Width; x++)
                    for (var y = 0; y < d && y < grid.Depth; y++) if (grid[x, y].Zone != 0) n++;
            return n;
        }

        /// <summary>A w×d lot of road frontage near <paramref name="near"/> (at least <paramref name="minDist"/> m away):
        /// first an empty one within 600 m, else the nearest one whose only buildings are replaceable growables.
        /// The span (plus a cell each side) is reserved.</summary>
        private bool FindCityLot(float2 near, int w, int d, float minDist, out Entity block, out int x0, out PickedLot picked, out string why)
        {
            block = Entity.Null; x0 = -1; picked = null;
            var sorted = m_CityBlocks.Select(b => (b.e, dist: math.distance(b.pos.xz, near))).OrderBy(b => b.dist).ThenBy(b => b.e.Index).ToList();
            var tried = 0;
            for (var pass = 0; pass < 2; pass++)
            {
                tried = 0;
                foreach (var (e, dist) in sorted)
                {
                    if (pass == 0 && dist > 600f) break;
                    if (tried++ > 1500) break;
                    if (!EntityManager.Exists(e)) continue;
                    var b = EntityManager.GetComponentData<Block>(e);
                    if (b.m_Size.x < w || b.m_Size.y < d) continue;
                    for (var x = 0; x + w <= b.m_Size.x; x++)
                    {
                        if (m_CityUsed.TryGetValue(e, out var spans) && spans.Any(s => x < s.y && s.x < x + w)) continue;
                        if (minDist > 0f && math.distance(LotCentre(e, x, w, d), near) < minDist) continue;
                        var lot = LotAnalyzer.PickSite(EntityManager, e, x, w, d);
                        if (lot == null || !lot.Selection.CanBuild || lot.Others > 0 || lot.Selection.AvailableDepth < d) continue;
                        if (pass == 0 && lot.Growables.Count > 0) continue;
                        if (lot.Growables.Any(g => !LotSpawner.IsReplaceableGrowable(EntityManager, g))) continue;
                        block = e; x0 = x; picked = lot;
                        if (!m_CityUsed.TryGetValue(e, out var list)) m_CityUsed[e] = list = new List<int2>();
                        list.Add(new int2(x - 1, x + w + 1));
                        why = "";
                        return true;
                    }
                }
            }
            why = $"no free or replaceable {w}x{d} lot of road frontage found ({tried} block(s) tried)";
            return false;
        }

        /// <summary>After our stations: the vanilla controls through LotSpawner (demolish growables, spawn finished) with
        /// their sub-nets in the same frame (OwnerDefinition, like ZoneSpawnSystem).</summary>
        private void StartCityControls()
        {
            World.GetOrCreateSystemManaged<Systems.UI.ArchitecteUISystem>().SetPanelOpenForTest(false);
            var seed = 9100;
            foreach (var c in m_CityControls)
            {
                var cc = c;
                c.Order = new LotOrder
                {
                    Prefab = c.Prefab,
                    PrefabName = c.PrefabName,
                    Name = c.PrefabName,
                    Block = c.Block,
                    X0 = c.X0,
                    Width = c.W,
                    Depth = c.D,
                    ZoneLot = false,
                    Recheck = true,
                    Construction = false,
                    Seed = seed++,
                    Source = "autotest-services-control",
                    OnSpawned = o =>
                    {
                        cc.Spawned = true;
                        cc.SubNetDefs = LotSpawner.CreateSubNetDefinitions(EntityManager, o.Prefab, o.Position, o.Rotation, o.Seed + 500);
                    },
                    OnFailed = (o, w) => cc.Failed = true,
                };
                LotSpawnSystem.Enqueue(c.Order);
            }
            m_ServiceStage = 30;
            m_ServiceFrames = 0;
        }

        private void TickCityServices()
        {
            if (m_ServiceStage == 30)
            {
                var pending = m_CityControls.Count(c => !c.Spawned && !c.Failed);
                if (pending > 0 && m_ServiceFrames < 600) return;
                foreach (var c in m_CityControls)
                    if (c.Spawned && c.Building == Entity.Null) c.Building = FindBuilding(c.Prefab, c.Order.Position, 2f);
                if (m_CityControls.Any(c => c.Spawned && c.Building == Entity.Null) && m_ServiceFrames < 900) return;
                if (m_CityControls.Count > 0)
                    m_Result.Step("services.city.controls", m_CityControls.All(c => c.Building != Entity.Null),
                        string.Join("; ", m_CityControls.Select(c => $"{c.Type.Id}: '{c.PrefabName}' " + (c.Building != Entity.Null ? $"building {c.Building.Index}:{c.Building.Version}, {c.SubNetDefs} sub-net def(s)" : $"not built ({c.Order?.Problem ?? "building not found"})"))));
                foreach (var s in m_Services) if (s.Building != Entity.Null) m_CityTrackers[s] = new StationTracker();
                if (m_CityTrackers.Count == 0) { FinishServices(); return; }
                m_SimSpeed = math.pow(2f, math.clamp(m_Options.ServicesSpeed, 1, 3) - 1);
                SimWindow(true);
                m_CityRunStart = m_CityLastSample = Now;
                m_CityStartFrame = m_SimulationSystem.frameIndex;
                m_CityLastTrackFrame = m_PhaseFrames;
                AutoTestResult.Info($"services.city: simulating {m_Options.ServicesMinutes:0.#} real minute(s) at speed {m_Options.ServicesSpeed} (selectedSpeed {m_SimSpeed}), a log line per station every {m_Options.ServicesSampleSeconds:0} s");
                SampleCity(true);
                m_ServiceStage = 31;
                m_ServiceFrames = 0;
                return;
            }

            var elapsed = Now - m_CityRunStart;
            if (m_PhaseFrames - m_CityLastTrackFrame >= CityTrackFrames) { m_CityLastTrackFrame = m_PhaseFrames; SampleCity(false); }
            if (Now - m_CityLastSample >= m_Options.ServicesSampleSeconds) { m_CityLastSample = Now; SampleCity(true); }
            if (!m_CityIgnited && m_Options.ServicesIgnite && elapsed >= m_Options.ServicesMinutes * 15f) { m_CityIgnited = true; IgniteNearFireStations(); }
            if (elapsed < m_Options.ServicesMinutes * 60f) return;
            SampleCity(true);
            SimWindow(false);
            m_SimSpeed = 1f;
            ReportCity();
            FinishServices();
        }

        private string GameClock(out float hours)
        {
            hours = (m_SimulationSystem.frameIndex - m_CityStartFrame) / (float)TimeSystem.kTicksPerDay * 24f;
            var tod = World.GetOrCreateSystemManaged<TimeSystem>().normalizedTime * 24f;
            return $"{(int)tod:00}:{(int)((tod - (int)tod) * 60f):00}";
        }

        private void SampleCity(bool log)
        {
            var clock = GameClock(out var hours);
            var head = $"services.city {(Now - m_CityRunStart) / 60f:0.0}/{m_Options.ServicesMinutes:0.#} min, game {clock} (+{hours * 60f:0} game min)";
            if (log) AutoTestResult.Info(head + $" [sim frame {m_SimulationSystem.frameIndex} selectedSpeed {m_SimulationSystem.selectedSpeed} smooth {m_SimulationSystem.smoothSpeed:0.##} loading {m_SimulationSystem.loadingProgress:0.###} gameLoading {GameManager.instance.isGameLoading}]: {CityContext()}");
            foreach (var kv in m_CityTrackers)
            {
                var s = kv.Key;
                var line = AutoTestServiceStats.Sample(EntityManager, s.Building, kv.Value);
                if (s.Type.Id == "fire") kv.Value.FiresNearSeen += FiresNear(s.Building, 500f);
                if (log) AutoTestResult.Info($"  ours    {s.Type.Id,-12} {line}");
                var c = m_CityControls.FirstOrDefault(x => x.Type == s.Type);
                if (c == null || c.Building == Entity.Null) continue;
                var cline = AutoTestServiceStats.Sample(EntityManager, c.Building, c.Tracker);
                if (s.Type.Id == "fire") c.Tracker.FiresNearSeen += FiresNear(c.Building, 500f);
                if (log) AutoTestResult.Info($"  vanilla {s.Type.Id,-12} {cline}");
            }
        }

        /// <summary>City-wide: crime scenes, burning buildings, citizens waiting for an ambulance; and the crime level
        /// around our police station.</summary>
        private string CityContext()
        {
            int crimeScenes = 0, fires = 0, needTransport = 0;
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<AccidentSite>()))
            using (var a = q.ToComponentDataArray<AccidentSite>(Allocator.Temp))
                for (var i = 0; i < a.Length; i++) if ((a[i].m_Flags & AccidentSiteFlags.CrimeScene) != 0) crimeScenes++;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<OnFire>(), ComponentType.ReadOnly<Building>() }, None = new[] { ComponentType.ReadOnly<Deleted>() } }))
                fires = q.CalculateEntityCount();
            using (var q = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<Game.Citizens.HealthProblem>()))
            using (var h = q.ToComponentDataArray<Game.Citizens.HealthProblem>(Allocator.Temp))
                for (var i = 0; i < h.Length; i++) if ((h[i].m_Flags & Game.Citizens.HealthProblemFlags.RequireTransport) != 0) needTransport++;
            var police = m_Services.FirstOrDefault(s => s.Type.Id == "police" && s.Building != Entity.Null);
            var crime = police != null ? CrimeNear(police.Building, 400f) : "-";
            return $"city: {crimeScenes} crime scene(s), {fires} building(s) on fire, {needTransport} citizen(s) needing an ambulance; crime around our police station: {crime}";
        }

        private string CrimeNear(Entity building, float radius)
        {
            if (!EntityManager.Exists(building)) return "-";
            var at = EntityManager.GetComponentData<Transform>(building).m_Position.xz;
            int n = 0, high = 0;
            float sum = 0f, max = 0f;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<CrimeProducer>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() } }))
            using (var cp = q.ToComponentDataArray<CrimeProducer>(Allocator.Temp))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < cp.Length; i++)
                {
                    if (math.distance(ts[i].m_Position.xz, at) > radius) continue;
                    n++;
                    sum += cp[i].m_Crime;
                    max = math.max(max, cp[i].m_Crime);
                    if (cp[i].m_PatrolRequest != Entity.Null) high++;
                }
            return n == 0 ? "no crime producers within 400 m" : $"{n} building(s) within {radius:0} m, crime avg {sum / n:0} max {max:0}, {high} with a patrol request";
        }

        private int FiresNear(Entity building, float radius)
        {
            if (!EntityManager.Exists(building)) return 0;
            var at = EntityManager.GetComponentData<Transform>(building).m_Position.xz;
            var n = 0;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<OnFire>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Deleted>() } }))
            using (var ts = q.ToComponentDataArray<Transform>(Allocator.Temp))
                for (var i = 0; i < ts.Length; i++) if (math.distance(ts[i].m_Position.xz, at) <= radius) n++;
            return n;
        }

        // ------------------------------------------------------------------ fire

        /// <summary>One building fire next to each fire station (ours, the vanilla control): an event entity of a fire
        /// prefab whose random target type is Building, with the target in its TargetElement buffer: exactly what
        /// FireHazardSystem.CreateFireEvent does; Game.Events.InitializeSystem then ignites the target.</summary>
        private void IgniteNearFireStations()
        {
            var stations = new List<(string label, Entity b)>();
            var ours = m_Services.FirstOrDefault(s => s.Type.Id == "fire" && s.Building != Entity.Null);
            if (ours == null) return;
            stations.Add(("ours", ours.Building));
            var control = m_CityControls.FirstOrDefault(c => c.Type.Id == "fire" && c.Building != Entity.Null);
            if (control != null) stations.Add(("vanilla", control.Building));

            Entity firePrefab = Entity.Null;
            EventData eventData = default;
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<EventData>(), ComponentType.ReadOnly<FireData>() }, None = new[] { ComponentType.ReadOnly<Locked>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                    if (EntityManager.GetComponentData<FireData>(e).m_RandomTargetType == EventTargetType.Building) { firePrefab = e; eventData = EntityManager.GetComponentData<EventData>(e); break; }
            if (firePrefab == Entity.Null) { m_Result.Step("services.city.ignite", true, "informational: no unlocked building-fire event prefab; no fire started"); return; }

            var taken = new HashSet<Entity>();
            foreach (var (label, b) in stations)
            {
                var at = EntityManager.GetComponentData<Transform>(b).m_Position.xz;
                var others = stations.Where(x => x.b != b).Select(x => EntityManager.GetComponentData<Transform>(x.b).m_Position.xz).ToList();
                var target = Entity.Null;
                var best = float.MaxValue;
                using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Renter>(), ComponentType.ReadOnly<Transform>(), ComponentType.ReadOnly<PrefabRef>() }, None = new[] { ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<OnFire>(), ComponentType.ReadOnly<Destroyed>() } }))
                using (var es = q.ToEntityArray(Allocator.Temp))
                    foreach (var e in es)
                    {
                        if (taken.Contains(e)) continue;
                        var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                        if (!EntityManager.HasComponent<SpawnableBuildingData>(prefab) || PrefabRegistry.TryGetByEntity(prefab, out _, out _)) continue; // vanilla growables only
                        var p = EntityManager.GetComponentData<Transform>(e).m_Position.xz;
                        var d = math.distance(p, at);
                        if (d < 30f || d > 300f || d >= best) continue;
                        if (others.Any(o => math.distance(p, o) < d)) continue; // nearer to this station than to the other one
                        best = d; target = e;
                    }
                if (target == Entity.Null) { m_CityFires.Add($"{label}: no growable 30-300 m away (and nearer to it than to the other station)"); continue; }
                taken.Add(target);
                // FireHazardSystem.CreateFireEvent, line for line (through a command buffer played back right away).
                var ecb = new EntityCommandBuffer(Allocator.Temp);
                try
                {
                    var ev = ecb.CreateEntity(eventData.m_Archetype);
                    ecb.SetComponent(ev, new PrefabRef { m_Prefab = firePrefab });
                    ecb.SetBuffer<TargetElement>(ev).Add(new TargetElement(target));
                    ecb.Playback(EntityManager);
                }
                finally { ecb.Dispose(); }
                m_CityFires.Add($"{label}: '{PrefabName(target)}' building {target.Index}:{target.Version} {best:0} m away ('{m_PrefabSystem.GetPrefabName(firePrefab)}' event)");
            }
            AutoTestResult.Info("services.city: fires started: " + string.Join("; ", m_CityFires));
        }

        // ------------------------------------------------------------------ report

        private void ReportCity()
        {
            var clock = GameClock(out var hours);
            foreach (var kv in m_CityTrackers)
            {
                var s = kv.Key;
                var t = kv.Value;
                var id = s.Type.Id;
                var c = m_CityControls.FirstOrDefault(x => x.Type == s.Type);
                var vt = c != null && c.Building != Entity.Null ? c.Tracker : null;
                var vs = vt != null ? $" | vanilla '{c.PrefabName}': {vt}" : " | no vanilla control";
                var gone = !EntityManager.Exists(s.Building) || EntityManager.HasComponent<Deleted>(s.Building);
                if (gone) { m_Result.Step($"services.city.{id}", false, "our building is gone (demolished/destroyed?)"); continue; }

                m_Result.Step($"services.city.{id}.workers", t.MaxWorkers > 0, $"ours: max {t.MaxWorkers}/{t.Workplaces} worker(s){(vt != null ? $"; vanilla {vt.MaxWorkers}/{vt.Workplaces}" : "")}");
                m_Result.Step($"services.city.{id}.efficiency", t.LastEfficiency > 0f, $"ours: last {t.LastEfficiency:0.00}, max {t.MaxEfficiency:0.00}{(vt != null ? $"; vanilla last {vt.LastEfficiency:0.00}" : "")}; {t.LastLine}");
                bool ok;
                string detail;
                switch (id)
                {
                    case "police":
                        ok = t.Moving.Count > 0;
                        detail = $"ours dispatched {t.Moving.Count} patrol car(s) (want ≥ 1), {t.Requests.Count} request(s), {t.Arrested.Count} arrested, {t.Prisoners.Count} jailed{(vt != null ? $"; vanilla {vt.Moving.Count} car(s), {vt.Requests.Count} request(s), {vt.Arrested.Count} arrested, {vt.Prisoners.Count} jailed" : "")}";
                        break;
                    case "fire":
                    {
                        var fireNear = t.FiresNearSeen > 0;
                        var vanillaWent = vt != null && vt.Moving.Count > 0;
                        ok = t.Moving.Count > 0 || !fireNear;
                        detail = t.Moving.Count > 0 ? $"ours dispatched {t.Moving.Count} engine(s), extinguishing seen {t.ExtinguishingSeen}"
                            : fireNear ? $"a fire burned within 500 m of ours ({t.FiresNearSeen} sample hit(s)) but ours sent no engine{(vanillaWent ? " (the vanilla station did)" : "")}"
                            : "no fire happened near ours: nothing to dispatch (informational)";
                        detail += $"{(vt != null ? $"; vanilla {vt.Moving.Count} engine(s), extinguishing {vt.ExtinguishingSeen}, fires near {vt.FiresNearSeen}" : "")}; fires started: {(m_CityFires.Count > 0 ? string.Join("; ", m_CityFires) : m_Options.ServicesIgnite ? "none" : "ignite off")}";
                        break;
                    }
                    case "clinic":
                        ok = true;
                        detail = $"informational: ours {t.Moving.Count} ambulance(s) out, {t.Transported.Count} transported, {t.Patients.Count} patient(s){(vt != null ? $"; vanilla {vt.Moving.Count} out, {vt.Transported.Count} transported, {vt.Patients.Count} patient(s)" : "")}" +
                                 (t.Moving.Count == 0 && vt != null && vt.Moving.Count > 0 ? " — WARNING: the vanilla clinic dispatched and ours didn't" : "");
                        break;
                    default:
                        ok = true;
                        detail = "no vehicles for this type";
                        break;
                }
                if (s.Type.Kind == Architecte.Core.Config.ServiceKind.Education)
                {
                    m_Result.Step($"services.city.{id}.students", t.MaxStudents > 0 && t.EducationLevel == s.Type.EducationLevel,
                        $"ours: max {t.MaxStudents}/{t.StudentCapacity} student(s), {t.Students.Count} distinct, level {t.EducationLevel} (want {s.Type.EducationLevel}){(vt != null ? $"; vanilla max {vt.MaxStudents}/{vt.StudentCapacity}" : "")}");
                }
                var design = PrefabRegistry.ServiceFor(s.ConfigId);
                if (design?.Figures != null && design.Figures.Bays.Count > 0)
                {
                    var own = ParkedOnOwnLanes(s.Building, out var parkedNow, out var ownedNow);
                    // Returning vehicles park again in the bays (PoliceCarAISystem etc.: ParkingSpaceReached → ParkCar).
                    var bayOk = t.Moving.Count == 0 || t.Returned.Count > 0 || own > 0;
                    m_Result.Step($"services.city.{id}.baysReturn", bayOk,
                        $"{design.Figures.Bays.Count} bay slot(s); now owned {ownedNow}, parked {parkedNow} ({own} on our bay lanes); during the window parked max {t.MaxParked}, {t.Moving.Count} went out, {t.Returned.Count} came back and parked again");
                }
                m_Result.Step($"services.city.{id}.dispatch", ok, detail);
                m_Result.Step($"services.city.{id}.compare", true, $"ours: {t}{vs}");
                m_Result.Fact($"serviceCity.{id}", $"ours {t.Moving.Count} vehicle(s) out, workers {t.MaxWorkers}/{t.Workplaces}, eff {t.LastEfficiency:0.00}" + (vt != null ? $"; vanilla {vt.Moving.Count}, workers {vt.MaxWorkers}/{vt.Workplaces}, eff {vt.LastEfficiency:0.00}" : ""));
            }
            // Power plants among ours: on the city grid?
            foreach (var s in m_Services)
            {
                if (s.Building == Entity.Null || !EntityManager.Exists(s.Building) || !EntityManager.HasComponent<ElectricityProducer>(s.Building)) continue;
                var sum = AutoTestElectricity.Summarize(EntityManager, s.Building);
                AutoTestResult.Info($"services.city.{s.Type.Id} electricity: {AutoTestElectricity.Describe(EntityManager, s.Building, m_PrefabSystem)}");
                m_Result.Step($"services.city.{s.Type.Id}.grid", sum.Connection && sum.MarkersLinkedToRoad > 0 && sum.Capacity > 0,
                    $"{sum}; {AutoTestElectricity.SunFactor(World)} (lastProduction depends on the city's demand)");
            }
            m_Result.Fact("serviceCityWindow", $"{(Now - m_CityRunStart) / 60f:0.0} real min, {hours:0.0} game h (ended at {clock})");
        }

        /// <summary>One wide aerial per station (ours and the vanilla control), at the end of the run.</summary>
        private void QueueCityServiceShots()
        {
            foreach (var s in m_Services) AddStationShot($"city_{s.Type.Id}_ours", s.Building);
            foreach (var s in m_Services)
                if (s.Type.HasVehicles && s.Building != Entity.Null && EntityManager.Exists(s.Building)) AddBayShot($"city_bays_{s.Type.Id}", s.Building);
            AddEducationMenuShot();
            foreach (var c in m_CityControls) AddStationShot($"city_{c.Type.Id}_vanilla", c.Building);
        }

        private void AddStationShot(string name, Entity building)
        {
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasComponent<Transform>(building)) return;
            var t = EntityManager.GetComponentData<Transform>(building);
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
            m_Shots.Enqueue(new Shot { Name = name, Pivot = t.m_Position + fwd * 12f, Yaw = yaw - 30f, Pitch = 38f, Zoom = 170f });
        }
    }
}
