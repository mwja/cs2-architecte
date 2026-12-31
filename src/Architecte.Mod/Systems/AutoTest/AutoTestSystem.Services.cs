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
            /// <summary>servicesEdit: prefab entity and height before the edit, floors asked for.</summary>
            public Entity EditOldPrefab;
            public float EditOldHeight;
            public int EditFloors;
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
                // Same toolbar category as the vanilla template (toolbar mods may have moved it at runtime).
                var type = ServiceTypes.ById(tile.m_ServiceType);
                var tpl = type != null ? ServicePrefabBuilder.Template(type.DefaultTemplate, type) : null;
                var sameGroup = true;
                var tplGroup = "-";
                if (tpl?.Prefab != null && m_PrefabSystem.TryGetEntity(tpl.Prefab, out var te) && EntityManager.HasComponent<UIObjectData>(te) && EntityManager.HasComponent<UIObjectData>(e))
                {
                    var g = EntityManager.GetComponentData<UIObjectData>(te).m_Group;
                    tplGroup = g != Entity.Null ? m_PrefabSystem.GetPrefabName(g) : "-";
                    sameGroup = g == EntityManager.GetComponentData<UIObjectData>(e).m_Group;
                }
                ok &= inMenu && !locked && sameGroup;
                lines.Add($"{tile.m_ServiceType}: {line}{(locked ? " LOCKED" : "")}, template '{tpl?.Name}' in '{tplGroup}'{(sameGroup ? "" : " DIFFERENT CATEGORY")}");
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
                    // PlotUISystem clears NextServiceType the frame after the picker closes (stage 1): set it again.
                    Plots.PlotSystem.NextServiceType = s.Type.Id;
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
                    if (m_Options.ServicesBays && s.Type.HasVehicles)
                    {
                        draft.LayoutMode = LayoutMode.Manual;
                        draft.Cells = BayLayout(s.W, s.D, s.Type).ToArray();
                    }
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
                    // Parked fleet (ParkedVehiclesSystem on the Created building): give it a little longer.
                    var wantParked = design?.Figures != null ? design.Figures.Bays.Count : 0;
                    if (wantParked > 0 && ParkedOnOwnLanes(s.Building, out _, out _) < math.min(wantParked, design.Figures.BayVehicles) && m_ServiceFrames < 300) return;
                    VerifyService(s, design);
                    if (m_Options.ServicesEdit && s.Type.HasVehicles && Alive(s.Building)) { StartServiceEdit(s); return; }
                    NextService();
                    return;
                }
                case 5: // servicesEdit: the saved design re-registered, the placed building moved to the updated prefab
                    TickServiceEditApplied(s);
                    return;
                case 6: // servicesEdit: building selected; the info section, fleet, bay lanes, height
                    TickServiceEditChecks(s);
                    return;
            }
        }

        // ------------------------------------------------------------------ servicesEdit

        /// <summary>What Edit design → Save does for a placed service building: the library copy of the design gets
        /// more Service bay cells (<see cref="EditedBayLayout"/>) and a pinned floor count, then DesignLibrary.Save →
        /// runtime registration → PrefabSystem.UpdatePrefab (new prefab entity, placed buildings re-pointed and marked
        /// Updated by the game's ReplacePrefabSystem).</summary>
        private void StartServiceEdit(ServiceRun s)
        {
            var id = s.Type.Id;
            var lib = Library.DesignLibrary.Instance;
            var cfg = lib?.Get(s.ConfigId);
            if (cfg == null) { m_Result.Step($"services.{id}.edit", false, $"design '{s.ConfigId}' not in the library"); NextService(); return; }
            s.EditOldPrefab = EntityManager.GetComponentData<PrefabRef>(s.Building).m_Prefab;
            s.EditOldHeight = EntityManager.HasComponent<ObjectGeometryData>(s.EditOldPrefab) ? EntityManager.GetComponentData<ObjectGeometryData>(s.EditOldPrefab).m_Size.y : 0f;
            cfg.LayoutMode = LayoutMode.Manual;
            cfg.Cells = EditedBayLayout(s.W, s.D, s.Type).ToArray();
            s.EditFloors = Math.Min(s.Type.MaxFloors, 4);
            FloorRange.SetServiceFloors(cfg, s.EditFloors);
            lib.Save(cfg);
            AutoTestResult.Info($"services.{id}.edit: saved '{s.ConfigId}' with {cfg.Cells.Count(c => c == CellFunction.ServiceBay)} bay cells and {s.EditFloors} floors " +
                                $"(prefab entity {s.EditOldPrefab.Index}:{s.EditOldPrefab.Version}, height {s.EditOldHeight:0.#} m)");
            m_ServiceStage = 5;
            m_ServiceFrames = 0;
        }

        private void TickServiceEditApplied(ServiceRun s)
        {
            var id = s.Type.Id;
            if (m_ServiceFrames < 10 || ArchitectePrefabSystem.IsQueued(s.ConfigId)) return;
            var design = PrefabRegistry.ServiceFor(s.ConfigId);
            var current = design != null ? PrefabRegistry.GetLevelEntity(m_PrefabSystem, design, 1) : Entity.Null;
            var onBuilding = Alive(s.Building) ? EntityManager.GetComponentData<PrefabRef>(s.Building).m_Prefab : Entity.Null;
            var replaced = current != Entity.Null && current != s.EditOldPrefab && onBuilding == current;
            if (!replaced && m_ServiceFrames < 900) return;
            m_Result.Step($"services.{id}.edit.prefabReplaced", replaced,
                $"after {m_ServiceFrames} frames: prefab entity {s.EditOldPrefab.Index}:{s.EditOldPrefab.Version} -> {current.Index}:{current.Version}, building {s.Building.Index} points at {onBuilding.Index}:{onBuilding.Version}; " +
                $"outcome '{(ArchitectePrefabSystem.TryGetOutcome(s.ConfigId, out var o) ? o ?? "ok" : "-")}'");
            if (!replaced) { NextService(); return; }
            s.Prefab = current;
            ProtectedUiOn(s.Building); // select it in the default tool, as a click does: the inspector opens
            m_ServiceStage = 6;
            m_ServiceFrames = 0;
        }

        private void TickServiceEditChecks(ServiceRun s)
        {
            var id = s.Type.Id;
            var design = PrefabRegistry.ServiceFor(s.ConfigId);
            var f = design?.Figures;
            var info = World.GetOrCreateSystemManaged<ArchitecteInfoSection>();
            var ts = World.GetOrCreateSystemManaged<ToolSystem>();
            if (ts.selected != s.Building) ts.selected = s.Building;
            var sectionOk = info.visible && info.ConfigId == s.ConfigId;
            var lanes = SpecialParkingLanes(s.Building, out var laneDetail);
            var wantLanes = f != null && f.BayLane != null && SiteLaneBuilder.Enabled ? f.Bays.Count : -1;
            if ((!sectionOk || (wantLanes >= 0 && lanes != wantLanes)) && m_ServiceFrames < 300) return;

            var registry = PrefabRegistry.TryGetByEntity(s.Prefab, out var reg, out _) && reg.ConfigId == s.ConfigId;
            m_Result.Step($"services.{id}.edit.infoSection", sectionOk && registry,
                $"inspector section visible={info.visible} designId='{info.ConfigId}' name='{info.DesignName}' (want '{s.ConfigId}'); registry lookup of the new prefab entity={registry}; " +
                $"stale-map repairs so far {PrefabRegistry.StaleRepairs}");

            if (f != null)
            {
                var cap = VehicleCapacity(s.Prefab, s.Type);
                var upkeep = EntityManager.HasComponent<ConsumptionData>(s.Prefab) ? EntityManager.GetComponentData<ConsumptionData>(s.Prefab).m_Upkeep : 0;
                var workers = EntityManager.HasComponent<WorkplaceData>(s.Prefab) ? EntityManager.GetComponentData<WorkplaceData>(s.Prefab).m_MaxWorkers : 0;
                var fleetOk = f.Bays.Count > 0 && cap == f.BayVehicles && f.BayVehicles == Math.Min(f.Bays.Count, f.Fleet.Cap)
                              && Math.Abs(upkeep - f.Get("Upkeep")) < 0.5 && Math.Abs(workers - f.Get("Workers")) < 0.5;
                m_Result.Step($"services.{id}.edit.fleet", fleetOk,
                    $"ECS capacity {cap}, upkeep {upkeep}, workers {workers}; figures: {f.Bays.Count} slots, fleet {f.Fleet}, +¢{f.ExtraUpkeep}/month +{f.ExtraWorkers} workers +¢{f.ExtraCost}");
                m_Result.Step($"services.{id}.edit.lanes", wantLanes < 0 || lanes == wantLanes,
                    wantLanes < 0 ? $"site lanes off or no bay lane prefab: {lanes} special parking lane(s)" : $"{lanes} special parking lane(s) on the building (want {wantLanes} = bay slots); {laneDetail}");
                // Vehicles parked so far (the station spawns new cars on dispatch; returning ones park in the bays).
                var own = ParkedOnOwnLanes(s.Building, out var parked, out var owned);
                AutoTestResult.Info($"services.{id}.edit: owned vehicles {owned}, parked {parked}, on our bays {own} (parked cars appear as vehicles return; ParkedVehiclesSystem only fills a building's bays when it is Created)");
            }
            var height = EntityManager.HasComponent<ObjectGeometryData>(s.Prefab) ? EntityManager.GetComponentData<ObjectGeometryData>(s.Prefab).m_Size.y : 0f;
            m_Result.Step($"services.{id}.edit.floors", height > s.EditOldHeight + 1f,
                $"{s.EditFloors} floors: height {s.EditOldHeight:0.#} m -> {height:0.#} m");
            ProtectedUiOff();
            NextService();
        }

        /// <summary>Ground vehicle capacity of a service prefab (ECS data).</summary>
        private int VehicleCapacity(Entity prefab, ServiceType type)
        {
            switch (type.Vehicles)
            {
                case ServiceVehicleClass.Car: return EntityManager.HasComponent<PoliceStationData>(prefab) ? EntityManager.GetComponentData<PoliceStationData>(prefab).m_PatrolCarCapacity : -1;
                case ServiceVehicleClass.Truck: return EntityManager.HasComponent<FireStationData>(prefab) ? EntityManager.GetComponentData<FireStationData>(prefab).m_FireEngineCapacity : -1;
                case ServiceVehicleClass.Van: return EntityManager.HasComponent<HospitalData>(prefab) ? EntityManager.GetComponentData<HospitalData>(prefab).m_AmbulanceCapacity : -1;
                default: return 0;
            }
        }

        /// <summary>Special-vehicle parking lanes the building owns (its Game.Net.SubLane buffer): the bays' lanes, what
        /// vanilla parks a station's fleet on.</summary>
        private int SpecialParkingLanes(Entity building, out string detail)
        {
            detail = "";
            if (!Alive(building) || !EntityManager.HasBuffer<Game.Net.SubLane>(building)) { detail = "no SubLane buffer"; return 0; }
            int special = 0, parking = 0, all = 0;
            foreach (var sl in EntityManager.GetBuffer<Game.Net.SubLane>(building, true).AsNativeArray().ToArray())
            {
                all++;
                if (!EntityManager.HasComponent<Game.Net.ParkingLane>(sl.m_SubLane)) continue;
                parking++;
                if ((EntityManager.GetComponentData<Game.Net.ParkingLane>(sl.m_SubLane).m_Flags & Game.Net.ParkingLaneFlags.SpecialVehicles) != 0) special++;
            }
            detail = $"{all} sub-lanes, {parking} parking, {special} special";
            return special;
        }

        /// <summary>servicesEdit layout: a Road column at x = 0 with Service bay cells beside it on EVERY row (two
        /// columns for fire engines), plus the same mirrored on the right when the lot is wide enough; Building elsewhere.
        /// Always more bay slots than <see cref="BayLayout"/> on lots deeper than its rows.</summary>
        public static LotLayout EditedBayLayout(int w, int d, ServiceType type)
        {
            var l = new LotLayout(w, d);
            var deep = type.Vehicles == ServiceVehicleClass.Truck ? 2 : 1;
            var right = w >= 2 * deep + 3;
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                {
                    CellFunction c;
                    if (x == 0 || (right && x == w - 1)) c = CellFunction.Road;
                    else if (x <= deep || (right && x >= w - 1 - deep)) c = CellFunction.ServiceBay;
                    else c = CellFunction.Building;
                    l[x, z] = c;
                }
            return l;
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
            var schoolOk = true;
            if (EntityManager.HasComponent<SchoolData>(p))
            {
                var d = EntityManager.GetComponentData<SchoolData>(p);
                Check("students", d.m_StudentCapacity, f.Get("Students"));
                data.Add($"level={d.m_EducationLevel} (want {s.Type.EducationLevel})");
                schoolOk = d.m_EducationLevel == s.Type.EducationLevel && d.m_StudentCapacity > 0;
            }
            var power = 0;
            if (EntityManager.HasComponent<PowerPlantData>(p)) power += EntityManager.GetComponentData<PowerPlantData>(p).m_ElectricityProduction;
            if (EntityManager.HasComponent<SolarPoweredData>(p)) power += EntityManager.GetComponentData<SolarPoweredData>(p).m_Production;
            if (power > 0 || f.Get("Power") > 0) Check("power", power, f.Get("Power"));
            if (EntityManager.HasComponent<WorkplaceData>(p)) Check("workers", EntityManager.GetComponentData<WorkplaceData>(p).m_MaxWorkers, f.Get("Workers"));
            if (EntityManager.HasComponent<ConsumptionData>(p)) Check("upkeep", EntityManager.GetComponentData<ConsumptionData>(p).m_Upkeep, f.Get("Upkeep"));
            var cost = EntityManager.HasComponent<PlaceableObjectData>(p) ? (int)EntityManager.GetComponentData<PlaceableObjectData>(p).m_ConstructionCost : 0;
            Check("cost", cost, f.Get("Cost"));
            var expectService = id == "police" ? EntityManager.HasComponent<PoliceStationData>(p) : id == "fire" ? EntityManager.HasComponent<FireStationData>(p)
                : id == "clinic" ? EntityManager.HasComponent<HospitalData>(p)
                : s.Type.Kind == ServiceKind.Education ? EntityManager.HasComponent<SchoolData>(p) && schoolOk : power > 0;
            var spawnable = EntityManager.HasComponent<SpawnableBuildingData>(p);
            if (s.Type.HasVehicles) VerifyBays(s, f);
            m_Result.Step($"services.{id}.prefab", dataOk && expectService && !spawnable,
                $"'{m_PrefabSystem.GetPrefabName(p)}' {f.Describe()}; ECS: {string.Join(", ", data)}; serviceData={expectService} spawnable={spawnable}");

            var menu = DescribeToolbarEntry(m_PrefabSystem.GetPrefab<PrefabBase>(p), out var inMenu);
            // Built service designs stay out of the vanilla service menus (only the shortcut tiles are there).
            m_Result.Step($"services.{id}.notInVanillaMenu", !inMenu, menu);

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
            s.Ok = dataOk && expectService && !inMenu && road && (zoned == 0 || zoned == s.ZonedBefore) && charged == cost;
            m_Result.Fact($"service.{id}", $"{m_PrefabSystem.GetPrefabName(p)} building {s.Building.Index}:{s.Building.Version} {f.Describe()}");
        }

        /// <summary>The autotest's bay layout: a Road column at x = 0 from the street to the back, Service bay cells
        /// beside it (two columns for fire engines, which need two cells of depth), Building elsewhere. Cars/vans:
        /// three rows (6 slots); trucks: two rows (4 slots).</summary>
        public static LotLayout BayLayout(int w, int d, ServiceType type)
        {
            var l = new LotLayout(w, d);
            var deep = type.Vehicles == ServiceVehicleClass.Truck ? 2 : 1;
            var rows = Math.Min(d, type.Vehicles == ServiceVehicleClass.Truck ? 2 : 3);
            for (var z = 0; z < d; z++)
                for (var x = 0; x < w; x++)
                    l[x, z] = x == 0 ? CellFunction.Road : x <= deep && z < rows ? CellFunction.ServiceBay : CellFunction.Building;
            return l;
        }

        /// <summary>Vehicles owned by <paramref name="building"/> parked (ParkedCar) on a lane owned by the building
        /// (its sub-lanes = our bay lanes); <paramref name="parked"/> counts every parked owned vehicle.</summary>
        private int ParkedOnOwnLanes(Entity building, out int parked, out int owned)
        {
            parked = owned = 0;
            var own = 0;
            if (building == Entity.Null || !EntityManager.Exists(building) || !EntityManager.HasBuffer<Game.Vehicles.OwnedVehicle>(building)) return 0;
            foreach (var ov in EntityManager.GetBuffer<Game.Vehicles.OwnedVehicle>(building, true).AsNativeArray().ToArray())
            {
                var v = ov.m_Vehicle;
                if (!EntityManager.Exists(v) || EntityManager.HasComponent<Deleted>(v)) continue;
                owned++;
                if (!EntityManager.HasComponent<Game.Vehicles.ParkedCar>(v)) continue;
                parked++;
                if (OwnedBy(EntityManager.GetComponentData<Game.Vehicles.ParkedCar>(v).m_Lane, building)) own++;
            }
            return own;
        }

        private bool OwnedBy(Entity e, Entity owner)
        {
            for (var i = 0; i < 8 && e != Entity.Null && EntityManager.Exists(e); i++)
            {
                if (e == owner) return true;
                if (!EntityManager.HasComponent<Owner>(e)) return false;
                e = EntityManager.GetComponentData<Owner>(e).m_Owner;
            }
            return false;
        }

        /// <summary>Bays: the prefab's vehicle capacity = bay vehicle count, and that many vehicles parked on our bay
        /// lanes, visible (no Hidden/Deleted), each within the lot.</summary>
        private void VerifyBays(ServiceRun s, ServiceFigures f)
        {
            var id = s.Type.Id;
            if (f.Bays.Count == 0)
            {
                m_Result.Step($"services.{id}.bays", !m_Options.ServicesBays, $"no bay slots (layout {(m_Options.ServicesBays ? "should have them" : "auto")}); vehicles hidden as vanilla stations without parking");
                return;
            }
            var own = ParkedOnOwnLanes(s.Building, out var parked, out var owned);
            var lines = new List<string>();
            var hidden = 0;
            var far = 0;
            var bt = EntityManager.GetComponentData<Transform>(s.Building);
            var half = new float2(s.W, s.D) * 4f + 1f;
            foreach (var ov in EntityManager.GetBuffer<Game.Vehicles.OwnedVehicle>(s.Building, true).AsNativeArray().ToArray())
            {
                var v = ov.m_Vehicle;
                if (!EntityManager.Exists(v) || !EntityManager.HasComponent<Game.Vehicles.ParkedCar>(v)) continue;
                if (EntityManager.HasComponent<Hidden>(v)) hidden++;
                var vt = EntityManager.GetComponentData<Transform>(v);
                var local = math.rotate(math.inverse(bt.m_Rotation), vt.m_Position - bt.m_Position);
                if (math.abs(local.x) > half.x || math.abs(local.z) > half.y) far++;
                if (lines.Count < 8) lines.Add($"'{m_PrefabSystem.GetPrefabName(EntityManager.GetComponentData<PrefabRef>(v).m_Prefab)}' at ({local.x:0.0},{local.z:0.0})");
            }
            var want = f.BayVehicles;
            var ok = want == f.Bays.Count && own == want && hidden == 0 && far == 0;
            m_Result.Step($"services.{id}.bays", ok,
                $"{f.Bays.Count} slot(s) in {f.Bays.BayCells} bay cell(s) ({f.Bays.UnusedCells} unused), lane '{f.BayLane?.name ?? "-"}' footprint {f.Bays.Footprint}; capacity {want}; " +
                $"owned {owned}, parked {parked}, on our bay lanes {own}, hidden {hidden}, off-lot {far}; {string.Join("; ", lines)}");
            m_Result.Fact($"serviceBays.{id}", $"{own}/{f.Bays.Count} parked on bays");
        }

        private void AddBayShot(string name, Entity building)
        {
            var t = EntityManager.GetComponentData<Transform>(building);
            var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
            var yaw = math.degrees(math.atan2(-fwd.x, -fwd.z));
            // Straight down on the parked fleet (the bays), else the lot centre: from an angle, neighbouring towers lean
            // over the lot in perspective and hide the bays.
            var sum = float3.zero;
            var n = 0;
            if (EntityManager.HasBuffer<Game.Vehicles.OwnedVehicle>(building))
                foreach (var ov in EntityManager.GetBuffer<Game.Vehicles.OwnedVehicle>(building, true).AsNativeArray().ToArray())
                    if (EntityManager.Exists(ov.m_Vehicle) && EntityManager.HasComponent<Game.Vehicles.ParkedCar>(ov.m_Vehicle) && EntityManager.HasComponent<Transform>(ov.m_Vehicle))
                    { sum += EntityManager.GetComponentData<Transform>(ov.m_Vehicle).m_Position; n++; }
            var pivot = n > 0 ? sum / n : t.m_Position;
            m_Shots.Enqueue(new Shot { Name = name, Pivot = pivot, Yaw = yaw, Pitch = 89f, Zoom = 110f });
        }

        /// <summary>The vanilla Education menu open (ToolbarUISystem.SelectUIObject on the category, what its tab
        /// does) with the UI kept: our four school tiles among the vanilla schools.</summary>
        private void AddEducationMenuShot()
        {
            var tile = ShortcutTiles.Tiles.FirstOrDefault(t => ServiceTypes.ById(t.m_ServiceType)?.Kind == ServiceKind.Education);
            if (tile == null || !m_PrefabSystem.TryGetEntity(tile, out var te) || !EntityManager.HasComponent<UIObjectData>(te)) return;
            var cat = EntityManager.GetComponentData<UIObjectData>(te).m_Group;
            if (cat == Entity.Null) return;
            var cam = GetCamera();
            var pivot = cam != null ? new float3(cam.pivot.x, cam.pivot.y, cam.pivot.z) : float3.zero;
            m_Shots.Enqueue(new Shot
            {
                Name = "education_menu", Pivot = pivot, Yaw = cam != null ? cam.rotation.y : 0f, Pitch = 45f, Zoom = 300f, KeepUI = true,
                Before = () => { DismissSignatureDialogs(); AutoTestCapture.SetUIVisible(true); m_RenderingSystem.hideOverlay = false; World.GetOrCreateSystemManaged<Game.UI.InGame.ToolbarUISystem>().SelectUIObject(cat); },
                AtCapture = () => AutoTestResult.Info($"education menu: active tool '{World.GetOrCreateSystemManaged<ToolSystem>().activeTool?.toolID}', tiles: " +
                    string.Join(", ", ShortcutTiles.Tiles.Select(t => DescribeToolbarEntry(t, out _)))),
                After = () =>
                {
                    var tools = World.GetOrCreateSystemManaged<ToolSystem>();
                    tools.activeTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
                },
            });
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
                if (s.Type.HasVehicles && s.Building != Entity.Null && EntityManager.Exists(s.Building)) AddBayShot($"bays_{s.Type.Id}", s.Building);
            AddEducationMenuShot();
            foreach (var s in m_Services)
                if (m_Options.Stills) AddStillShots("service_" + s.Type.Id, s.Building);
                else AddBuildingShots("service_" + s.Type.Id, s.Building);
        }
    }
}
