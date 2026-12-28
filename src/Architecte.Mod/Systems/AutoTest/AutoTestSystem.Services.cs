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
    /// ToolbarUISystem.SelectAsset does) → our tool active, panel open on New building, draft preset to the type →
    /// ChooseLot → Build (save, runtime registration, spawn) → checks: cloned prefab data (vehicles, capacity, MW,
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
            public bool Ok;
        }

        private readonly List<ServiceRun> m_Services = new List<ServiceRun>();
        private int m_ServiceIndex = -1, m_ServiceStage, m_ServiceFrames;
        private bool m_ServicesDone, m_ServiceMoneyWasUnlimited;
        private RoadPlan m_ServiceRoad;

        private ServiceRun CurrentService => m_ServiceIndex >= 0 && m_ServiceIndex < m_Services.Count ? m_Services[m_ServiceIndex] : null;

        /// <summary>Road cells the services run needs (PlanRoads).</summary>
        private int ServiceRoadCells() => m_Options.ServiceTypes.Sum(id => LotFor(id).x + 2) + 8;

        private int2 LotFor(string id)
            => id.StartsWith("power", StringComparison.Ordinal) ? new int2(m_Options.ServicesPowerWidth, m_Options.ServicesPowerDepth) : new int2(m_Options.ServicesWidth, m_Options.ServicesDepth);

        private void TickServices()
        {
            if (m_ServiceIndex < 0)
            {
                m_ServiceRoad = m_Roads.LastOrDefault(r => r.Unzoned);
                if (m_ServiceRoad == null) { m_Result.Step("services.road", false, "no unzoned test road was built"); FinishServices(); return; }
                AutoTestRoads.ReadBlocks(EntityManager, m_ServiceRoad);
                foreach (var id in m_Options.ServiceTypes)
                {
                    var type = ServiceTypes.ById(id);
                    if (type == null) { m_Result.Step($"services.{id}.type", false, "unknown service type"); continue; }
                    if (ServicePrefabBuilder.Template(type.DefaultTemplate, type) == null) { m_Result.Step($"services.{id}.template", false, $"template '{type.DefaultTemplate}' not in this game"); continue; }
                    var lot = LotFor(id);
                    m_Services.Add(new ServiceRun { Type = type, W = lot.x, D = lot.y });
                }
                m_Tool = World.GetOrCreateSystemManaged<BuildInCityToolSystem>();
                // Money: unlimited money hides the charge; make it limited for the run (restored at the end).
                var city = World.GetOrCreateSystemManaged<CitySystem>().City;
                if (city != Entity.Null && EntityManager.HasComponent<Game.City.PlayerMoney>(city))
                {
                    var m = EntityManager.GetComponentData<Game.City.PlayerMoney>(city);
                    m_ServiceMoneyWasUnlimited = m.m_Unlimited;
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
            if (s == null) { ServicesSimulate(); return; }
            if (!AutoTestRoads.TryAllocateUnzoned(EntityManager, m_ServiceRoad, s.W, s.D, out s.Block, out s.X0))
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
                m_Result.Step($"services.{s.Type.Id}.shortcut", false, "no shortcut tile registered; using the panel's New building + service picker");
                World.GetOrCreateSystemManaged<ArchitecteUISystem>().SetPanelOpenForTest(true);
                m_Tool.ActivateNew();
                World.GetOrCreateSystemManaged<ArchitecteUISystem>().PrepareNewService(s.Type.Id);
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
            if (s == null) return;
            var main = World.GetOrCreateSystemManaged<ArchitecteUISystem>();
            var ui = World.GetOrCreateSystemManaged<BuildInCityUISystem>();
            switch (m_ServiceStage)
            {
                case 1: // shortcut → our tool picking, panel open on New building, draft = the service type
                {
                    if (m_ServiceFrames < 15) return;
                    var active = World.GetOrCreateSystemManaged<ToolSystem>().activeTool == m_Tool;
                    var draft = main.CurrentDraft;
                    var type = BuildingProfile.ServiceTypeOf(draft);
                    var ok = active && m_Tool.Phase == BuildToolPhase.Picking && m_Tool.Mode == BuildToolMode.New && main.IsPanelOpen && type == s.Type;
                    if (!ok && m_ServiceFrames < 120) return;
                    if (ShortcutTiles.For(s.Type.Id) != null)
                        m_Result.Step($"services.{s.Type.Id}.shortcut", ok,
                            $"tile '{ShortcutTiles.PrefabName(s.Type)}': active={active} phase={m_Tool.Phase} mode={m_Tool.Mode} panelOpen={main.IsPanelOpen} newRequest={main.NewRequestSerial} draft kind={draft.Kind} type={type?.Id ?? "-"} zone={draft.Zone}/{draft.Density} levels=[{string.Join(",", draft.GeometryLevels)}]");
                    if (!active) { main.SetPanelOpenForTest(true); m_Tool.ActivateNew(); main.PrepareNewService(s.Type.Id); }
                    m_ServiceStage = 2;
                    m_ServiceFrames = 0;
                    return;
                }
                case 2: // pick the lot
                {
                    if (m_ServiceFrames < 5) return;
                    var chosen = m_Tool.ChooseLot(s.Block, s.X0, s.X0, s.W, s.D);
                    if (!chosen)
                    {
                        m_Result.Step($"services.{s.Type.Id}.chooseLot", false, $"{BuildInCityToolSystem.Describe(m_Tool.Lot)}; message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                        m_Tool.Deactivate();
                        NextService();
                        return;
                    }
                    m_ServiceStage = 3;
                    m_ServiceFrames = 0;
                    return;
                }
                case 3: // the preset draft keeps the service type; Build
                {
                    if (m_ServiceFrames < 3) return;
                    ui.SyncDraftWithLot();
                    var draft = main.CurrentDraft;
                    var keeps = BuildingProfile.ServiceTypeOf(draft) == s.Type && draft.Width == s.W && draft.Depth == s.D;
                    m_Result.Step($"services.{s.Type.Id}.draftPreset", keeps, $"draft {draft.Width}x{draft.Depth} kind={draft.Kind} type={BuildingProfile.ServiceTypeOf(draft)?.Id ?? "-"} (want {s.Type.Id} {s.W}x{s.D})");
                    if (!keeps) BuildingProfile.SetServiceType(draft, s.Type);
                    draft.Name = $"AutoTest {s.Type.Id} {DateTime.Now:HHmmss}";
                    draft.Seed = 4242;
                    draft.LayoutMode = LayoutMode.Auto;
                    draft.Cells = null;
                    if (!string.IsNullOrEmpty(m_Options.BuildNewStyle)) draft.StyleId = m_Options.BuildNewStyle;
                    main.SetDraftConfig(draft);
                    s.MoneyBefore = CityMoney();
                    var built = ui.BuildDraft();
                    s.ConfigId = ui.LastBuiltConfigId;
                    m_Result.Step($"services.{s.Type.Id}.build", built, $"BuildDraft -> {built}; saved as '{s.ConfigId}'; phase={m_Tool.Phase} message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}; money {s.MoneyBefore}");
                    if (!built) { m_Tool.Deactivate(); NextService(); return; }
                    var block = EntityManager.GetComponentData<Block>(s.Block);
                    var hd = m_TerrainSystem.GetHeightData(true);
                    var t = LotSpawner.LotTransform(block, s.X0, s.W, s.D, ref hd);
                    s.Expected = t.m_Position;
                    s.Rotation = t.m_Rotation;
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
                        if (m_Tool.MessageKey == "Build.Msg.Failed" || m_ServiceFrames > LotSpawnSystem.RegistrationTimeoutFrames + 300)
                        {
                            m_Result.Step($"services.{s.Type.Id}.spawned", false, $"no building after {m_ServiceFrames} frames; registered={(design != null)}; outcome='{(ArchitectePrefabSystem.TryGetOutcome(s.ConfigId, out var o) ? o : "-")}' message='{m_Tool.MessageKey}' {m_Tool.MessageDetail}");
                            m_Tool.Deactivate();
                            NextService();
                        }
                        return;
                    }
                    if (m_ServiceFrames < 30) return; // let the spawn's charge and sub-objects settle
                    VerifyService(s, design);
                    m_Tool.Deactivate();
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
            m_Result.Step($"services.{id}.noZoning", zoned == 0 && !uc, $"{zoned} lot cell(s) zoned (want 0); underConstruction={uc} (want false)");

            var after = CityMoney();
            var charged = s.MoneyBefore - after;
            m_Result.Step($"services.{id}.cost", cost > 0 && charged == cost, $"money {s.MoneyBefore} -> {after}: charged {charged}, construction cost {cost}");

            var info = PrefabRegistry.TryGetByEntity(p, out var reg, out _) && reg.IsService;
            m_Result.Step($"services.{id}.infoSection", info, $"PrefabRegistry.TryGetByEntity -> {(info ? $"{reg.DesignId} service={reg.ServiceTypeId}" : "not found")} (what ArchitecteInfoSection keys on)");
            s.Ok = dataOk && expectService && groupOk && road && zoned == 0 && charged == cost;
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
            foreach (var s in m_Services)
            {
                if (s.Building == Entity.Null || !EntityManager.Exists(s.Building)) continue;
                var e = s.Building;
                var conn = EntityManager.HasComponent<ElectricityBuildingConnection>(e);
                var edges = 0;
                var flowNote = "";
                if (conn)
                {
                    var c = EntityManager.GetComponentData<ElectricityBuildingConnection>(e);
                    if (c.m_TransformerNode != Entity.Null && EntityManager.HasBuffer<ConnectedFlowEdge>(c.m_TransformerNode))
                        edges = EntityManager.GetBuffer<ConnectedFlowEdge>(c.m_TransformerNode, true).Length;
                    if (c.m_ProducerEdge != Entity.Null && EntityManager.HasComponent<ElectricityFlowEdge>(c.m_ProducerEdge))
                    {
                        var fe = EntityManager.GetComponentData<ElectricityFlowEdge>(c.m_ProducerEdge);
                        flowNote = $" producerEdge cap={fe.m_Capacity} flow={fe.m_Flow} disconnected={fe.isDisconnected}";
                    }
                }
                if (EntityManager.HasComponent<ElectricityProducer>(e))
                {
                    anyProducer = true;
                    var pr = EntityManager.GetComponentData<ElectricityProducer>(e);
                    // The transformer node has the producer edge plus one edge per marker connection to the road grid.
                    var ok = conn && pr.m_Capacity > 0 && edges >= 2 && pr.m_LastProduction > 0;
                    powerOk &= ok;
                    powerLines.Add($"{s.Type.Id}: producer capacity={pr.m_Capacity} lastProduction={pr.m_LastProduction} buildingConnection={conn} transformerEdges={edges}{flowNote}");
                    m_Result.Step($"services.{s.Type.Id}.grid", ok, powerLines[powerLines.Count - 1]);
                }
                if (EntityManager.HasComponent<ElectricityConsumer>(e))
                {
                    var cons = EntityManager.GetComponentData<ElectricityConsumer>(e);
                    powerLines.Add($"{s.Type.Id}: consumer wanted={cons.m_WantedConsumption} fulfilled={cons.m_FulfilledConsumption} connected={cons.electricityConnected}");
                }
            }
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

        private void FinishServices()
        {
            m_ServicesDone = true;
            SimWindow(false);
            try
            {
                var city = World.GetOrCreateSystemManaged<CitySystem>().City;
                if (m_ServiceMoneyWasUnlimited && city != Entity.Null && EntityManager.HasComponent<Game.City.PlayerMoney>(city))
                {
                    var m = EntityManager.GetComponentData<Game.City.PlayerMoney>(city);
                    m.m_Unlimited = true;
                    EntityManager.SetComponentData(city, m);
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
            foreach (var s in m_Services) AddBuildingShots("service_" + s.Type.Id, s.Building);
        }
    }
}
