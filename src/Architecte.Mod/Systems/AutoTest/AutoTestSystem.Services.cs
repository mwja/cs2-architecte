using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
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
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "services": city service designs (docs/SERVICES_DESIGN.md) through the real flows, on an
    /// unzoned test road. Per service type: the type's toolbar shortcut tile → ToolSystem.ActivatePrefabTool (what
    /// ToolbarUISystem.SelectAsset does) → the plot size picker open for that service type → a plot of the lot's size
    /// placed on the lot (definition at the lot transform, as the object tool's click would) → its draft is a service
    /// design of the type → the plot's Build (save, runtime registration, spawn on the plot) → checks: cloned prefab data (vehicles, capacity, MW,
    /// workers, upkeep, cost), prefab in the template's toolbar category, building on the lot with a road edge, lot
    /// left unzoned, finished (no construction phase), money charged by the construction cost, inspector section
    /// would show (registry lookup). Then a simulation window: power plants connected to the grid
    /// (ElectricityBuildingConnection, flow edges to the road), producing, consumers on the same road supplied.</summary>
    public partial class AutoTestSystem
    {
        private sealed class ServiceRun
        {
            public ServiceType Type;
            public int W, D;
            public Entity Block;
            public int X0;
            public float3 Expected;
            public quaternion Rotation;
            public string ConfigId = "";
            public Entity Prefab, Building;
            public int MoneyBefore;
            /// <summary>Lot cells zoned before the build (0 on the test road; a city lot may already be zoned).</summary>
            public int ZonedBefore;
            public bool Ok;
        }

        /// <summary>A vanilla control building (electricity diagnostics), see <see cref="StartControls"/>.</summary>
        private sealed class ControlRun
        {
            public string Variant;
            public Entity Block;
            public int X0;
            public float3 Position;
            public quaternion Rotation;
            public Entity Building;
            public bool Emitted, Touched;
            public int SubNetDefs;
        }

        private readonly List<ServiceRun> m_Services = new List<ServiceRun>();
        private readonly List<ControlRun> m_Controls = new List<ControlRun>();
        private bool m_ControlsStarted;
        private Entity m_ControlPrefab;
        private int m_ServiceIndex = -1, m_ServiceStage, m_ServiceFrames;
        private bool m_ServicesDone, m_ServiceMoneyWasUnlimited, m_ServiceMoneySaved;
        private int m_ServiceMoneyOriginal;
        private RoadPlan m_ServiceRoad;
        private int m_ServicePlotsBefore;
        private LotOrder m_ServiceOrder;

        private ServiceRun CurrentService => m_ServiceIndex >= 0 && m_ServiceIndex < m_Services.Count ? m_Services[m_ServiceIndex] : null;

        /// <summary>Road cells the services run needs (PlanRoads).</summary>
        private int ServiceRoadCells() => m_Options.ServiceTypes.Sum(id => LotFor(id).x + 2 * m_Options.ServicesGapCells) + 8 + (ControlsWanted() ? 3 * (ControlLotWidth() + 2) : 0);

        private bool ControlsWanted() => m_Options.ServicesControls && m_Options.ServiceTypes.Any(id => id.StartsWith("power", StringComparison.Ordinal));

        private int ControlLotWidth()
        {
            var p = VanillaPrefabIndex.Built ? VanillaPrefabIndex.Find<BuildingPrefab>(m_Options.ServicesControlPrefab) : null;
            return p != null ? Math.Max(1, Math.Min(8, p.m_LotWidth)) : 3;
        }

        private int2 LotFor(string id)
            => id.StartsWith("power", StringComparison.Ordinal) ? new int2(m_Options.ServicesPowerWidth, m_Options.ServicesPowerDepth) : new int2(m_Options.ServicesWidth, m_Options.ServicesDepth);

        private void TickServices()
        {
            if (m_ServiceIndex < 0)
            {
                if (!m_ServicesInCity)
                {
                    m_ServiceRoad = m_Roads.LastOrDefault(r => r.Unzoned);
                    if (m_ServiceRoad == null) { m_Result.Step("services.road", false, "no unzoned test road was built"); FinishServices(); return; }
                    AutoTestRoads.ReadBlocks(EntityManager, m_ServiceRoad);
                }
                foreach (var id in m_Options.ServiceTypes)
                {
                    var type = ServiceTypes.ById(id);
                    if (type == null) { m_Result.Step($"services.{id}.type", false, "unknown service type"); continue; }
                    if (ServicePrefabBuilder.Template(type.DefaultTemplate, type) == null) { m_Result.Step($"services.{id}.template", false, $"template '{type.DefaultTemplate}' not in this game"); continue; }
                    var lot = LotFor(id);
                    m_Services.Add(new ServiceRun { Type = type, W = lot.x, D = lot.y });
                }
                if (m_ServicesInCity) PlanCityServices(); // lots near the dense centre + the vanilla controls' lots
                // Money: unlimited money hides the charge; make it limited for the run (restored at the end).
                var city = World.GetOrCreateSystemManaged<CitySystem>().City;
                if (city != Entity.Null && EntityManager.HasComponent<Game.City.PlayerMoney>(city))
                {
                    var m = EntityManager.GetComponentData<Game.City.PlayerMoney>(city);
                    m_ServiceMoneyWasUnlimited = m.m_Unlimited;
                    var raw = m;
                    raw.m_Unlimited = false; // PlayerMoney.money reads 2e9 while unlimited
                    m_ServiceMoneyOriginal = raw.money;
                    m_ServiceMoneySaved = true;
                    if (m.m_Unlimited) { m.m_Unlimited = false; EntityManager.SetComponentData(city, m); }
                    if (m.money < 10000000) { m.Add(10000000 - m.money); EntityManager.SetComponentData(city, m); }
                }
                CheckShortcutTiles();
                m_ServiceIndex = 0;
                StartService();
                return;
            }
            TickServiceRun();
        }

        /// <summary>Every shortcut tile is a prefab in the right toolbar category (UIObjectData + the category's
        /// UIGroupElement buffer), not locked.</summary>
        private void CheckShortcutTiles()
        {
            var lines = new List<string>();
            var ok = ShortcutTiles.Tiles.Count > 0;
            foreach (var tile in ShortcutTiles.Tiles)
            {
                var line = DescribeToolbarEntry(tile, out var inMenu);
                var locked = m_PrefabSystem.TryGetEntity(tile, out var e) && EntityManager.HasComponent<Locked>(e) && EntityManager.IsComponentEnabled<Locked>(e);
                ok &= inMenu && !locked;
                lines.Add($"{tile.m_ServiceType}: {line}{(locked ? " LOCKED" : "")}");
            }
            m_Result.Step("services.shortcutTiles", ok, $"{ShortcutTiles.Tiles.Count} tile(s): {string.Join("; ", lines)}");
        }

        private string DescribeToolbarEntry(PrefabBase prefab, out bool inMenu)
        {
            inMenu = false;
            if (!m_PrefabSystem.TryGetEntity(prefab, out var e)) return $"'{prefab.name}' has no entity";
            if (!EntityManager.HasComponent<UIObjectData>(e)) return $"'{prefab.name}' has no UIObjectData";
            var ui = EntityManager.GetComponentData<UIObjectData>(e);
            if (ui.m_Group == Entity.Null) return $"'{prefab.name}' has no group";
            var listed = EntityManager.HasBuffer<UIGroupElement>(ui.m_Group) && EntityManager.GetBuffer<UIGroupElement>(ui.m_Group, true).AsNativeArray().Any(x => x.m_Prefab == e);
            inMenu = listed;
            return $"'{prefab.name}' in '{m_PrefabSystem.GetPrefabName(ui.m_Group)}' prio {ui.m_Priority} listed={listed}";
        }

        private void StartService()
        {
            var s = CurrentService;
            if (s == null)
            {
                if (m_ServicesInCity) { StartCityControls(); return; } // then the long simulation window (ServicesCity.cs)
                if (!m_ControlsStarted && StartControls()) return;
                ServicesSimulate();
                return;
            }
            if (m_ServicesInCity)
            {
                if (s.Block == Entity.Null) { NextService(); return; } // no lot found (step already recorded)
            }
            else if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_ServiceRoad, s.W, s.D, out s.Block, out s.X0, m_Options.ServicesGapCells))
            {
                m_Result.Step($"services.{s.Type.Id}.lot", false, $"no free unzoned {s.W}x{s.D} lot on road#{m_ServiceRoad.Index}");
                NextService();
                return;
            }
            World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
            // The toolbar click on the shortcut tile.
            var tile = ShortcutTiles.For(s.Type.Id);
            var toolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            if (tile != null)
            {
                var accepted = toolSystem.ActivatePrefabTool(tile);
                AutoTestResult.Info($"services.{s.Type.Id}: ActivatePrefabTool('{tile.name}') -> {accepted}");
            }
            else
            {
                m_Result.Step($"services.{s.Type.Id}.shortcut", false, "no shortcut tile registered; plots get the service type directly");
                Plots.PlotSystem.NextServiceType = s.Type.Id;
            }
            m_ServiceStage = 1;
            m_ServiceFrames = 0;
        }

        private void NextService()
        {
            m_ServiceIndex++;
            m_ServiceStage = 0;
            StartService();
        }

        private void TickServiceRun()
        {
            m_ServiceFrames++;
            var s = CurrentService;
            if (m_ServiceStage == 10) { TickServicesSimulate(); return; }
            if (m_ServiceStage >= 30) { TickCityServices(); return; }
            if (m_ServiceStage >= 20) { TickControls(); return; }
            if (s == null) return;
            var picker = World.GetOrCreateSystemManaged<Plots.PlotPickerToolSystem>();
            switch (m_ServiceStage)
            {
                case 1: // shortcut → the plot size picker for this service type
                {
                    if (m_ServiceFrames < 15) return;
                    var active = World.GetOrCreateSystemManaged<ToolSystem>().activeTool == picker;
                    var ok = active && picker.ServiceType == s.Type.Id && Plots.PlotSystem.NextServiceType == s.Type.Id;
                    if (!ok && m_ServiceFrames < 120) return;
                    if (ShortcutTiles.For(s.Type.Id) != null)
                        m_Result.Step($"services.{s.Type.Id}.shortcut", ok,
                            $"tile '{ShortcutTiles.PrefabName(s.Type)}': picker active={active} serviceType='{picker.ServiceType}' next plots '{Plots.PlotSystem.NextServiceType}'");
                    picker.Close(); // the click in the world: placed below by definition instead
                    Plots.PlotSystem.NextServiceType = s.Type.Id;
                    m_ServiceStage = 2;
                    m_ServiceFrames = 0;
                    return;
                }
                case 2: // a plot of the lot's size on the lot (what the vanilla object tool's click creates)
                {
                    var prefab = PlotPrefabFactory.Request(s.W, s.D);
                    if (prefab == null || !m_PrefabSystem.TryGetEntity(prefab, out var pe) || !EntityManager.HasComponent<ObjectGeometryData>(pe))
                    {
                        if (m_ServiceFrames > 600) { m_Result.Step($"services.{s.Type.Id}.plot", false, $"plot prefab {s.W}x{s.D} not ready"); NextService(); }
                        return;
                    }
                    var block = EntityManager.GetComponentData<Block>(s.Block);
                    var hd = m_TerrainSystem.GetHeightData(true);
                    var t = LotSpawner.LotTransform(block, s.X0, s.W, s.D, ref hd);
                    s.Expected = t.m_Position;
                    s.Rotation = t.m_Rotation;
                    m_ServicePlotsBefore = Plots.PlotSystem.PlacedCount;
                    LotSpawner.CreateDefinition(EntityManager, pe, t.m_Position, t.m_Rotation, 4800 + m_ServiceIndex, construction: false);
                    m_ServiceStage = 3;
                    m_ServiceFrames = 0;
                    return;
                }
                case 3: // the plot's draft is the service type; the plot's Build
                {
                    if (Plots.PlotSystem.PlacedCount == m_ServicePlotsBefore || !Plots.PlotSystem.IsLivePlot(EntityManager, Plots.PlotSystem.LastPlaced))
                    {
                        if (m_ServiceFrames > 300) { m_Result.Step($"services.{s.Type.Id}.plot", false, "the plot wasn't placed"); Plots.PlotSystem.NextServiceType = ""; NextService(); }
                        return;
                    }
                    var plot = Plots.PlotSystem.LastPlaced;
                    Plots.PlotSystem.NextServiceType = "";
                    var draft = Plots.PlotSystem.DraftOf(EntityManager, plot);
                    var keeps = draft != null && BuildingProfile.ServiceTypeOf(draft) == s.Type && draft.Width == s.W && draft.Depth == s.D;
                    m_Result.Step($"services.{s.Type.Id}.draftPreset", keeps, draft == null ? "no draft" : $"plot draft {draft.Width}x{draft.Depth} kind={draft.Kind} type={BuildingProfile.ServiceTypeOf(draft)?.Id ?? "-"} (want {s.Type.Id} {s.W}x{s.D})");
                    if (draft == null) { NextService(); return; }
                    if (!keeps) BuildingProfile.SetServiceType(draft, s.Type);
                    draft.Name = $"AutoTest {s.Type.Id} {DateTime.Now:HHmmss}";
                    draft.Seed = 4242;
                    draft.LayoutMode = LayoutMode.Auto;
                    draft.Cells = null;
                    if (!string.IsNullOrEmpty(m_Options.BuildNewStyle)) draft.StyleId = m_Options.BuildNewStyle;
                    s.MoneyBefore = CityMoney();
                    m_ServiceOrder = Plots.PlotSystem.Build(EntityManager, plot, draft, "autotest-service");
                    s.ConfigId = m_ServiceOrder?.ConfigId ?? "";
                    m_Result.Step($"services.{s.Type.Id}.build", m_ServiceOrder != null, $"plot Build -> {(m_ServiceOrder != null ? "ordered" : "refused")}; saved as '{s.ConfigId}'; money {s.MoneyBefore}");
                    if (m_ServiceOrder == null) { NextService(); return; }
                    m_ServiceStage = 4;
                    m_ServiceFrames = 0;
                    return;
                }
                case 4: // registration → spawn
                {
                    var design = PrefabRegistry.ServiceFor(s.ConfigId);
                    if (design != null && s.Prefab == Entity.Null) s.Prefab = PrefabRegistry.GetLevelEntity(m_PrefabSystem, design, 1);
                    if (s.Prefab != Entity.Null) s.Building = FindBuilding(s.Prefab, s.Expected, 2f);
                    if (s.Building == Entity.Null)
                    {
                        if (m_ServiceOrder?.Problem != null || m_ServiceFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                        {
                            m_Result.Step($"services.{s.Type.Id}.spawned", false, $"no building after {m_ServiceFrames} frames; registered={(design != null)}; outcome='{(ArchitectePrefabSystem.TryGetOutcome(s.ConfigId, out var o) ? o : "-")}' problem='{m_ServiceOrder?.Problem}'");
                            NextService();
                        }
                        return;
                    }
                    if (m_ServiceFrames < 30) return; // let the spawn's charge and sub-objects settle
                    VerifyService(s, design);
                    NextService();
                    return;
                }
            }
        }

        private int CityMoney()
        {
            var city = World.GetOrCreateSystemManaged<CitySystem>().City;
            return city != Entity.Null && EntityManager.HasComponent<Game.City.PlayerMoney>(city) ? EntityManager.GetComponentData<Game.City.PlayerMoney>(city).money : 0;
        }

        private void VerifyService(ServiceRun s, RegisteredDesign design)
        {
            var id = s.Type.Id;
            var p = s.Prefab;
            var f = design.Figures;
            // Cloned data, as initialised by the game's own prefab systems.
            var data = new List<string>();
            var dataOk = true;
            void Check(string label, double got, double want)
            {
                data.Add($"{label}={got}{(Math.Abs(got - want) > 0.5 ? $" (want {want})" : "")}");
                if (want > 0 && Math.Abs(got - want) > 0.5) dataOk = false;
            }
            if (EntityManager.HasComponent<PoliceStationData>(p)) { var d = EntityManager.GetComponentData<PoliceStationData>(p); Check("patrolCars", d.m_PatrolCarCapacity, f.Get("PatrolCars")); Check("jail", d.m_JailCapacity, f.Get("JailCells")); }
            if (EntityManager.HasComponent<FireStationData>(p)) { var d = EntityManager.GetComponentData<FireStationData>(p); Check("fireEngines", d.m_FireEngineCapacity, f.Get("FireEngines")); }
            if (EntityManager.HasComponent<HospitalData>(p)) { var d = EntityManager.GetComponentData<HospitalData>(p); Check("ambulances", d.m_AmbulanceCapacity, f.Get("Ambulances")); Check("patients", d.m_PatientCapacity, f.Get("Patients")); }
            var power = 0;
            if (EntityManager.HasComponent<PowerPlantData>(p)) power += EntityManager.GetComponentData<PowerPlantData>(p).m_ElectricityProduction;
            if (EntityManager.HasComponent<SolarPoweredData>(p)) power += EntityManager.GetComponentData<SolarPoweredData>(p).m_Production;
            if (power > 0 || f.Get("Power") > 0) Check("power", power, f.Get("Power"));
            if (EntityManager.HasComponent<WorkplaceData>(p)) Check("workers", EntityManager.GetComponentData<WorkplaceData>(p).m_MaxWorkers, f.Get("Workers"));
            if (EntityManager.HasComponent<ConsumptionData>(p)) Check("upkeep", EntityManager.GetComponentData<ConsumptionData>(p).m_Upkeep, f.Get("Upkeep"));
            var cost = EntityManager.HasComponent<PlaceableObjectData>(p) ? (int)EntityManager.GetComponentData<PlaceableObjectData>(p).m_ConstructionCost : 0;
            Check("cost", cost, f.Get("Cost"));
            var expectService = id == "police" ? EntityManager.HasComponent<PoliceStationData>(p) : id == "fire" ? EntityManager.HasComponent<FireStationData>(p)
                : id == "clinic" ? EntityManager.HasComponent<HospitalData>(p) : power > 0;
            var spawnable = EntityManager.HasComponent<SpawnableBuildingData>(p);
            m_Result.Step($"services.{id}.prefab", dataOk && expectService && !spawnable,
                $"'{m_PrefabSystem.GetPrefabName(p)}' {f.Describe()}; ECS: {string.Join(", ", data)}; serviceData={expectService} spawnable={spawnable}");

            var menu = DescribeToolbarEntry(m_PrefabSystem.GetPrefab<PrefabBase>(p), out var inMenu);
            var templateGroup = f.Template?.Group;
            var groupOk = inMenu && templateGroup != null && m_PrefabSystem.TryGetEntity(templateGroup, out var tg) && EntityManager.GetComponentData<UIObjectData>(p).m_Group == tg;
            m_Result.Step($"services.{id}.toolbar", groupOk, $"{menu}; template group '{(templateGroup != null ? templateGroup.name : "-")}'");

            var t = EntityManager.GetComponentData<Transform>(s.Building);
            var dist = math.distance(t.m_Position.xz, s.Expected.xz);
            var facing = math.dot(math.rotate(t.m_Rotation, new float3(0, 0, 1)), math.rotate(s.Rotation, new float3(0, 0, 1)));
            var b = EntityManager.GetComponentData<Building>(s.Building);
            var road = b.m_RoadEdge != Entity.Null;
            m_Result.Step($"services.{id}.placed", dist < 1f && facing > 0.99f && road,
                $"building {s.Building.Index}:{s.Building.Version} {dist:0.00} m from the lot centre, facing dot={facing:0.000}, roadEdge={(road ? b.m_RoadEdge.Index.ToString() : "none")}");

            var uc = EntityManager.HasComponent<UnderConstruction>(s.Building);
            var zoned = 0;
            if (LotAnalyzer.TryReadGrid(EntityManager, s.Block, out _, out var grid))
                for (var x = s.X0; x < s.X0 + s.W; x++)
                    for (var y = 0; y < s.D; y++) if (grid[x, y].Zone != 0) zoned++;
            // We never zone for a service; the game itself blocks the cells under a building, so 0 is fine too.
            m_Result.Step($"services.{id}.noZoning", (zoned == 0 || zoned == s.ZonedBefore) && !uc, $"{zoned} lot cell(s) zoned (before {s.ZonedBefore}; we add none, the game may block the cells under the building); underConstruction={uc} (want false)");

            var after = CityMoney();
            var charged = s.MoneyBefore - after;
            m_Result.Step($"services.{id}.cost", cost > 0 && charged == cost, $"money {s.MoneyBefore} -> {after}: charged {charged}, construction cost {cost}");

            var info = PrefabRegistry.TryGetByEntity(p, out var reg, out _) && reg.IsService;
            m_Result.Step($"services.{id}.infoSection", info, $"PrefabRegistry.TryGetByEntity -> {(info ? $"{reg.DesignId} service={reg.ServiceTypeId}" : "not found")} (what ArchitecteInfoSection keys on)");
            s.Ok = dataOk && expectService && groupOk && road && (zoned == 0 || zoned == s.ZonedBefore) && charged == cost;
            m_Result.Fact($"service.{id}", $"{m_PrefabSystem.GetPrefabName(p)} building {s.Building.Index}:{s.Building.Version} {f.Describe()}");
        }

        private void ServicesSimulate()
        {
            World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(false);
            if (m_Services.All(x => x.Building == Entity.Null)) { FinishServices(); return; }
            m_ServiceStage = 10;
            m_ServiceFrames = 0;
            SimWindow(true);
        }

        /// <summary>After <c>servicesSimFrames</c>: producers connected to the grid and producing; consumers supplied.</summary>
        private void TickServicesSimulate()
        {
            if (m_ServiceFrames < m_Options.ServicesSimFrames) return;
            SimWindow(false);
            var powerLines = new List<string>();
            var powerOk = true;
            var anyProducer = false;
            var sun = AutoTestElectricity.SunFactor(World);
            AutoTestResult.Info($"services electricity: {sun}; SiteNetSystem electricity nudges this session={SiteNetSystem.ElectricityTouches}");
            foreach (var s in m_Services)
            {
                if (s.Building == Entity.Null || !EntityManager.Exists(s.Building)) continue;
                var e = s.Building;
                AutoTestResult.Info($"services.{s.Type.Id} electricity: {AutoTestElectricity.Describe(EntityManager, e, m_PrefabSystem)}");
                var sum = AutoTestElectricity.Summarize(EntityManager, e);
                if (EntityManager.HasComponent<ElectricityProducer>(e))
                {
                    anyProducer = true;
                    // Grid: connection built, a marker linked to the road's flow node, the producer node wired
                    // (source edge + valve edge), a capacity (sun at timeOfDay) and production drawn by the consumers.
                    var ok = sum.Connection && sum.MarkersLinkedToRoad > 0 && sum.ProducerNodeEdges >= 2 && sum.Capacity > 0 && sum.LastProduction > 0;
                    powerOk &= ok;
                    powerLines.Add($"{s.Type.Id}: producer {sum}");
                    m_Result.Step($"services.{s.Type.Id}.grid", ok, powerLines[powerLines.Count - 1] + $"; {sun}");
                }
                if (EntityManager.HasComponent<ElectricityConsumer>(e))
                {
                    var cons = EntityManager.GetComponentData<ElectricityConsumer>(e);
                    // "connected" = fulfilled >= wanted (DispatchElectricitySystem.cs:118), i.e. supplied, not wired.
                    powerLines.Add($"{s.Type.Id}: consumer wanted={cons.m_WantedConsumption} fulfilled={cons.m_FulfilledConsumption} supplied={cons.electricityConnected}");
                }
            }
            ReportControls();
            if (anyProducer)
            {
                var consumers = m_Services.Where(x => x.Building != Entity.Null && EntityManager.Exists(x.Building) && EntityManager.HasComponent<ElectricityConsumer>(x.Building)).ToList();
                var supplied = consumers.Count(x => EntityManager.GetComponentData<ElectricityConsumer>(x.Building).m_FulfilledConsumption > 0);
                m_Result.Step("services.powerSupply", powerOk && (consumers.Count == 0 || supplied > 0),
                    $"after {m_ServiceFrames} frames: {supplied}/{consumers.Count} consumer(s) on the test road supplied; " + string.Join("; ", powerLines));
            }
            else m_Result.Step("services.power", true, "no power plant in this run; " + string.Join("; ", powerLines));
            FinishServices();
        }

        // ------------------------------------------------------------------ vanilla controls

        /// <summary>Vanilla controls for the electricity diagnostics, on the same road: the vanilla producer
        /// <c>servicesControlPrefab</c> (default WindTurbine03, 3x3, one low-voltage marker) spawned by the same
        /// Permanent CreationDefinition path as our LotSpawnSystem, three ways:
        /// "ownerdef" = sub-nets in the same frame via OwnerDefinition (ZoneSpawnSystem.Spawn, the vanilla way);
        /// "late" = sub-nets ~10 frames later via m_Owner (what SiteNetSystem did before the fix), no nudge;
        /// "lateTouch" = like late, then the building marked Updated (what SiteNetSystem does now).
        /// The vanilla object tool path needs mouse raycasts and is not driven here.</summary>
        private bool StartControls()
        {
            m_ControlsStarted = true;
            if (!ControlsWanted()) return false;
            var prefab = VanillaPrefabIndex.Built ? VanillaPrefabIndex.Find<BuildingPrefab>(m_Options.ServicesControlPrefab) : null;
            if (prefab == null || !m_PrefabSystem.TryGetEntity(prefab, out m_ControlPrefab))
            {
                m_Result.Step("services.controls", false, $"control prefab '{m_Options.ServicesControlPrefab}' not found");
                return false;
            }
            var lot = EntityManager.GetComponentData<BuildingData>(m_ControlPrefab).m_LotSize;
            var hd = m_TerrainSystem.GetHeightData(true);
            var seed = 7100;
            foreach (var variant in new[] { "ownerdef", "late", "lateTouch" })
            {
                if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_ServiceRoad, lot.x, lot.y, out var block, out var x0))
                {
                    m_Result.Step($"services.control.{variant}", false, $"no free unzoned {lot.x}x{lot.y} lot on road#{m_ServiceRoad.Index}");
                    continue;
                }
                var t = LotSpawner.LotTransform(EntityManager.GetComponentData<Block>(block), x0, lot.x, lot.y, ref hd);
                var c = new ControlRun { Variant = variant, Block = block, X0 = x0, Position = t.m_Position, Rotation = t.m_Rotation };
                LotSpawner.CreateDefinition(EntityManager, m_ControlPrefab, t.m_Position, t.m_Rotation, seed++, construction: false);
                if (variant == "ownerdef") c.SubNetDefs = LotSpawner.CreateSubNetDefinitions(EntityManager, m_ControlPrefab, t.m_Position, t.m_Rotation, seed++);
                m_Controls.Add(c);
            }
            AutoTestResult.Info($"services.controls: '{prefab.name}' lot {lot.x}x{lot.y}: {string.Join(", ", m_Controls.Select(c => $"{c.Variant} x0={c.X0}"))}");
            if (m_Controls.Count == 0) return false;
            m_ServiceStage = 20;
            m_ServiceFrames = 0;
            return true;
        }

        private void TickControls()
        {
            if (m_ServiceStage == 20)
            {
                if (m_ServiceFrames < 10) return;
                var all = true;
                foreach (var c in m_Controls)
                {
                    if (c.Building == Entity.Null) c.Building = FindBuilding(m_ControlPrefab, c.Position, 2f);
                    if (c.Building == Entity.Null) { all = false; continue; }
                    if (c.Variant != "ownerdef" && !c.Emitted)
                    {
                        c.SubNetDefs = SiteNetSystem.EmitSubNetDefinitions(EntityManager, c.Building, m_ControlPrefab);
                        c.Emitted = true;
                    }
                }
                if (!all && m_ServiceFrames < 120) return;
                m_ServiceStage = 21;
                m_ServiceFrames = 0;
                return;
            }
            if (m_ServiceFrames < 12) return;
            foreach (var c in m_Controls)
            {
                if (c.Variant != "lateTouch" || c.Building == Entity.Null || c.Touched) continue;
                var markers = SiteNetSystem.CountMarkerNodes(EntityManager, c.Building);
                if (markers == 0 && m_ServiceFrames < 60) return; // sub-nets not live yet
                EntityManager.AddComponent<Updated>(c.Building);
                c.Touched = true;
                AutoTestResult.Info($"services.control.lateTouch: {markers} marker node(s) live; building marked Updated");
            }
            foreach (var c in m_Controls)
                AutoTestResult.Info($"services.control.{c.Variant} before the simulation: building={(c.Building == Entity.Null ? "none" : $"{c.Building.Index}:{c.Building.Version}")} subNetDefs={c.SubNetDefs} {(c.Building != Entity.Null ? AutoTestElectricity.Summarize(EntityManager, c.Building).ToString() : "")}");
            ServicesSimulate();
        }

        private void ReportControls()
        {
            foreach (var c in m_Controls)
            {
                if (c.Building == Entity.Null || !EntityManager.Exists(c.Building))
                {
                    m_Result.Step($"services.control.{c.Variant}", false, $"'{m_Options.ServicesControlPrefab}' control building was not spawned");
                    continue;
                }
                var sum = AutoTestElectricity.Summarize(EntityManager, c.Building);
                AutoTestResult.Info($"services.control.{c.Variant} electricity: {AutoTestElectricity.Describe(EntityManager, c.Building, m_PrefabSystem)}");
                var wired = sum.Connection && sum.MarkersLinkedToRoad > 0;
                string expect;
                bool ok;
                switch (c.Variant)
                {
                    case "late": ok = true; expect = $"informational: wired={wired}; False confirms that sub-nets arriving after the Created frame are never seen without an Updated nudge"; break;
                    case "ownerdef": ok = wired; expect = "vanilla ZoneSpawnSystem path, expected wired (if not, the road/harness is the problem, not our clone)"; break;
                    default: ok = wired; expect = "late sub-nets + Updated nudge (the fix), expected wired"; break;
                }
                m_Result.Step($"services.control.{c.Variant}", ok, $"'{m_Options.ServicesControlPrefab}' {sum} subNetDefs={c.SubNetDefs}; {expect}");
            }
        }

        private void FinishServices()
        {
            m_ServicesDone = true;
            SimWindow(false);
            try
            {
                var city = World.GetOrCreateSystemManaged<CitySystem>().City;
                if (m_ServiceMoneySaved && city != Entity.Null && EntityManager.HasComponent<Game.City.PlayerMoney>(city))
                {
                    // Back to the city's own balance and unlimited setting (the run topped it up and made it limited).
                    var m = EntityManager.GetComponentData<Game.City.PlayerMoney>(city);
                    var before = m.money;
                    m.m_Unlimited = false;
                    if (m.money > m_ServiceMoneyOriginal) m.Subtract(m.money - m_ServiceMoneyOriginal);
                    else if (m.money < m_ServiceMoneyOriginal) m.Add(m_ServiceMoneyOriginal - m.money);
                    m.m_Unlimited = m_ServiceMoneyWasUnlimited;
                    EntityManager.SetComponentData(city, m);
                    m_ServiceMoneySaved = false;
                    AutoTestResult.Info($"services: city money restored {before} -> {m.money} (original {m_ServiceMoneyOriginal}), unlimited={m.m_Unlimited}");
                }
            }
            catch { /* best effort */ }
            var built = m_Services.Count(s => s.Building != Entity.Null);
            m_Result.Step("services", m_Services.Count > 0 && m_Services.All(s => s.Ok),
                $"{built}/{m_Services.Count} service design(s) built: " + string.Join("; ", m_Services.Select(s => $"{s.Type.Id} {s.W}x{s.D} {(s.Ok ? "ok" : "FAILED")}")));
            AfterVerify();
        }

        private void QueueServiceShots()
        {
            if (m_ServicesInCity) { QueueCityServiceShots(); return; }
            foreach (var s in m_Services)
                if (m_Options.Stills) AddStillShots("service_" + s.Type.Id, s.Building);
                else AddBuildingShots("service_" + s.Type.Id, s.Building);
        }
    }
}
