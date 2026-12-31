using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Stats;
using Architecte.Mod.Assets;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>A vanilla service building a service type clones its function from.</summary>
    public sealed class ServiceTemplate
    {
        public ServiceType Type;
        public BuildingPrefab Prefab;
        public string Name => Prefab != null ? Prefab.name : "";
        public int LotWidth, LotDepth;
        /// <summary>The template's toolbar category (UIObject.m_Group) and priority.</summary>
        public UIGroupPrefab Group;
        public int Priority;
    }

    /// <summary>One line of the service stats the panel shows (and the autotest logs). Key = localization key suffix
    /// "Service.Stat.{Key}"; Value = the number; Text = the number formatted with its unit.</summary>
    public sealed class ServiceStat
    {
        public string Key;
        public double Value;
        public string Text;
        public override string ToString() => $"{Key}={Text}";
    }

    /// <summary>Template, ratio and the scaled figures of one service design.</summary>
    public sealed class ServiceFigures
    {
        public ServiceTemplate Template;
        public float Ratio, RawRatio;
        public uint ConstructionCost;
        /// <summary>Service bays (empty without bay cells or for services without ground vehicles), planned with the
        /// slot of <see cref="BayLane"/>.</summary>
        public ServiceBayPlan Bays = ServiceBayPlan.Empty;
        public NetLanePrefab BayLane;
        /// <summary>Ground vehicle capacity set from the bays (-1: the template's capacity × r, no bay cells).</summary>
        public int BayVehicles = -1;
        /// <summary>Vehicle capacity component + field the bays drive ("PoliceStation", "m_PatrolCarCapacity"), or null.</summary>
        public string VehicleComponent, VehicleField;
        /// <summary>The bay fleet (slots, size-scaled fleet, cap, vehicles); default without bay cells.</summary>
        public BayFleet Fleet;
        /// <summary>Added for the bay vehicles beyond the size-scaled fleet (vanilla garage extension prices per
        /// vehicle, core ServiceScaling.FleetExtras): upkeep per month, workplaces, construction cost.</summary>
        public int ExtraUpkeep, ExtraWorkers, ExtraCost;
        public readonly List<ServiceStat> Stats = new List<ServiceStat>();
        public string Describe() => $"template '{Template?.Name}' r={Ratio:0.###} (raw {RawRatio:0.###}): {string.Join(", ", Stats)}" +
            (Fleet.Cap > 0 ? $"; fleet {Fleet} (+¢{ExtraUpkeep}/month, +{ExtraWorkers} workers, +¢{ExtraCost})" : "");
        public double Get(string key) => Stats.FirstOrDefault(s => s.Key == key)?.Value ?? 0;
    }

    /// <summary>Service designs, game side (docs/SERVICES_DESIGN.md §6): our generated BuildingPrefab (meshes, lot,
    /// site nets, props) with the functional components of the vanilla template copied by the game's own
    /// <see cref="PrefabBase.AddComponentFrom(ComponentBase)"/> (JsonUtility, prefab references kept), scaled by
    /// <see cref="ServiceScaling"/>, the template's electricity marker sub-nets placed on our lot, and a UIObject in the
    /// template's toolbar category with our thumbnail. No SpawnableBuilding, no BuildingProperties: never zoned, never
    /// spawned by the zone spawner. Template props, lanes, areas, terraform, effects, unlock requirements, obsolete ids
    /// and upgrades are not copied. Runs at registration (before PrefabInitializeSystem): only managed components are
    /// read; the template's ECS data is not initialised yet.</summary>
    public static class ServicePrefabBuilder
    {
        /// <summary>Components copied from the template (by type name, so missing DLC types don't matter).</summary>
        public static readonly HashSet<string> Copied = new HashSet<string>(StringComparer.Ordinal)
        {
            "ServiceObject", "CityServiceBuilding", "ServiceConsumption", "Workplace", "ServiceCoverage", "Pollution",
            "ServiceFeeCollector", "ResourceConsumer", "InitialResources", "StorageLimit", "PlaceableObject",
            "PoliceStation", "FireStation", "Hospital", "PowerPlant", "SolarPowered", "WindPowered", "GroundWaterPowered",
            "GarbagePowered", "Battery", "Transformer", "GarbageFacility", "School", "DeathcareFacility", "Prison", "EmergencyShelter",
        };

        /// <summary>Fields scaled by r (int, uint or float). Ranges, magnitudes, purposes, flags, XP are not.</summary>
        public static readonly Dictionary<string, string[]> Scaled = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "PoliceStation", new[] { "m_PatrolCarCapacity", "m_PoliceHelicopterCapacity", "m_JailCapacity" } },
            { "FireStation", new[] { "m_FireEngineCapacity", "m_FireHelicopterCapacity", "m_DisasterResponseCapacity" } },
            { "Hospital", new[] { "m_AmbulanceCapacity", "m_MedicalHelicopterCapacity", "m_PatientCapacity" } },
            { "PowerPlant", new[] { "m_ElectricityProduction" } },
            { "SolarPowered", new[] { "m_Production" } },
            { "WindPowered", new[] { "m_Production" } },
            { "GroundWaterPowered", new[] { "m_Production" } },
            { "GarbagePowered", new[] { "m_Capacity" } },
            { "Battery", new[] { "m_PowerOutput", "m_Capacity" } },
            { "ServiceConsumption", new[] { "m_Upkeep", "m_ElectricityConsumption", "m_WaterConsumption", "m_GarbageAccumulation", "m_TelecomNeed" } },
            { "Workplace", new[] { "m_Workplaces", "m_MinimumWorkersLimit" } },
            { "ServiceCoverage", new[] { "m_Capacity" } },
            { "Pollution", new[] { "m_GroundPollution", "m_AirPollution", "m_NoisePollution" } },
            { "PlaceableObject", new[] { "m_ConstructionCost" } },
            { "School", new[] { "m_StudentCapacity" } },
        };

        /// <summary>The ground vehicle capacity field of a service with vehicles (driven by its service bays).</summary>
        public static (string comp, string field) VehicleCapacityField(ServiceVehicleClass c)
        {
            switch (c)
            {
                case ServiceVehicleClass.Car: return ("PoliceStation", "m_PatrolCarCapacity");
                case ServiceVehicleClass.Truck: return ("FireStation", "m_FireEngineCapacity");
                case ServiceVehicleClass.Van: return ("Hospital", "m_AmbulanceCapacity");
                default: return (null, null);
            }
        }

        private static readonly Dictionary<string, ServiceTemplate> s_Templates = new Dictionary<string, ServiceTemplate>(StringComparer.Ordinal);

        /// <summary>The template prefab of a design (by name; null when this game has no such building prefab).</summary>
        public static ServiceTemplate TemplateFor(BuildingConfig cfg)
        {
            var type = BuildingProfile.ServiceTypeOf(cfg);
            if (type == null) return null;
            return Template(BuildingProfile.TemplateName(cfg), type);
        }

        public static ServiceTemplate Template(string name, ServiceType type)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (s_Templates.TryGetValue(name, out var t)) return t;
            var prefab = VanillaPrefabIndex.Built ? VanillaPrefabIndex.Find<BuildingPrefab>(name) : null;
            if (prefab == null) return null; // not cached: the index may be built later
            t = new ServiceTemplate { Type = type, Prefab = prefab, LotWidth = Math.Max(1, prefab.m_LotWidth), LotDepth = Math.Max(1, prefab.m_LotDepth) };
            if (prefab.TryGet<UIObject>(out var ui)) { t.Group = ui.m_Group; t.Priority = ui.m_Priority; }
            s_Templates[name] = t;
            return t;
        }

        /// <summary>Boot log: every service type's template, lot and category (or why it is missing).</summary>
        public static void LogTemplates()
        {
            var sb = new StringBuilder("[Architecte] Service templates:");
            foreach (var type in ServiceTypes.All)
            {
                var t = Template(type.DefaultTemplate, type);
                if (t == null) { sb.Append($"\n    {type.Id}: '{type.DefaultTemplate}' NOT FOUND (service type unavailable)"); continue; }
                sb.Append($"\n    {type.Id}: '{t.Name}' lot {t.LotWidth}x{t.LotDepth} group '{(t.Group != null ? t.Group.name : "-")}' prio {t.Priority} components [{string.Join(", ", t.Prefab.components.Where(c => c != null).Select(c => c.GetType().Name))}]");
                if (t.Prefab.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null)
                    foreach (var n in sn.m_SubNets)
                        if (n.m_NetPrefab != null && n.m_NetPrefab.Has<ElectricityConnection>())
                            sb.Append($"\n        marker '{n.m_NetPrefab.name}' a={Fmt(n.m_BezierCurve.a)} d={Fmt(n.m_BezierCurve.d)} nodes={n.m_NodeIndex}");
            }
            Mod.LogVerbose(sb.ToString());
        }

        private static string Fmt(float3 p) => $"({p.x:0.##},{p.y:0.##},{p.z:0.##})";

        // ------------------------------------------------------------------ figures

        public static float RawRatio(BuildingConfig cfg, GeneratedBuilding gen, ServiceTemplate t)
            => ServiceScaling.RawRatio(gen.Service, cfg.Width, cfg.Depth, gen.FloorArea, t.LotWidth, t.LotDepth);

        /// <summary>What the design will get: the template's figures × r. Same rules as <see cref="ApplyComponents"/>.</summary>
        public static ServiceFigures Figures(BuildingConfig cfg, GeneratedBuilding gen, ServiceTemplate t)
        {
            var f = new ServiceFigures { Template = t };
            if (t == null || gen.Service == null) return f;
            f.RawRatio = RawRatio(cfg, gen, t);
            f.Ratio = ServiceScaling.Clamp(gen.Service, f.RawRatio);
            var r = f.Ratio;
            if (gen.Service.HasVehicles)
            {
                (f.VehicleComponent, f.VehicleField) = VehicleCapacityField(gen.Service.Vehicles);
                var entry = ServiceVehicleCatalog.For(gen.Service.Vehicles);
                f.BayLane = entry?.Lane;
                f.Bays = gen.BaysFor(ServiceVehicleCatalog.FootprintFor(gen.Service.Vehicles));
                if (f.Bays.HasBays)
                {
                    f.Fleet = ServiceScaling.Fleet(f.Bays.Count, ReadInt(t.Prefab, f.VehicleComponent, f.VehicleField), r);
                    f.BayVehicles = f.Fleet.Vehicles;
                    (f.ExtraUpkeep, f.ExtraWorkers, f.ExtraCost) = ServiceScaling.FleetExtras(gen.Service, f.Fleet);
                }
            }
            int I(string comp, string field)
            {
                if (f.BayVehicles >= 0 && comp == f.VehicleComponent && field == f.VehicleField) return f.BayVehicles;
                var v = ServiceScaling.Scale(ReadInt(t.Prefab, comp, field), r);
                return v + Extra(f, comp, field);
            }
            void Add(string key, double v, string text) { if (v > 0) f.Stats.Add(new ServiceStat { Key = key, Value = v, Text = text }); }
            string N(double v) => v.ToString("#,0", CultureInfo.InvariantCulture);
            string Power(double v) => v < 10000 ? $"{(v / 10).ToString("0.#", CultureInfo.InvariantCulture)} kW" : $"{(v / 10000).ToString("0.##", CultureInfo.InvariantCulture)} MW";

            Add("PatrolCars", I("PoliceStation", "m_PatrolCarCapacity"), N(I("PoliceStation", "m_PatrolCarCapacity")));
            Add("JailCells", I("PoliceStation", "m_JailCapacity"), N(I("PoliceStation", "m_JailCapacity")));
            Add("FireEngines", I("FireStation", "m_FireEngineCapacity"), N(I("FireStation", "m_FireEngineCapacity")));
            Add("Ambulances", I("Hospital", "m_AmbulanceCapacity"), N(I("Hospital", "m_AmbulanceCapacity")));
            Add("Patients", I("Hospital", "m_PatientCapacity"), N(I("Hospital", "m_PatientCapacity")));
            if (f.Bays.HasBays)
            {
                Add("Bays", Math.Max(0.001, f.Bays.Count), f.Bays.UnusedCells > 0 ? $"{N(f.Bays.Count)} ({N(f.Bays.UnusedCells)} cells unused)" : N(f.Bays.Count));
                // The cap, so "more bays, same fleet" is visible (Jacob's 24 slots gave 12 cars under the 1.3.0 2× cap).
                if (f.Fleet.Cap > 0) Add("FleetCap", f.Fleet.Cap, f.Fleet.Capped ? $"{N(f.Fleet.Cap)} ({N(f.Fleet.EmptySlots)} slots empty)" : N(f.Fleet.Cap));
            }
            Add("Students", I("School", "m_StudentCapacity"), N(I("School", "m_StudentCapacity")));
            var power = (double)I("PowerPlant", "m_ElectricityProduction") + I("SolarPowered", "m_Production") + I("WindPowered", "m_Production") + I("GroundWaterPowered", "m_Production");
            Add("Power", power, Power(power));
            var battery = I("Battery", "m_Capacity");
            Add("Battery", battery, Power(battery) + "h");
            Add("Workers", I("Workplace", "m_Workplaces"), N(I("Workplace", "m_Workplaces")));
            Add("Upkeep", I("ServiceConsumption", "m_Upkeep"), "¢" + N(I("ServiceConsumption", "m_Upkeep")));
            f.ConstructionCost = (uint)Math.Max(0, I("PlaceableObject", "m_ConstructionCost"));
            Add("Cost", f.ConstructionCost, "¢" + N(f.ConstructionCost));
            Add("Electricity", I("ServiceConsumption", "m_ElectricityConsumption"), Power(I("ServiceConsumption", "m_ElectricityConsumption")));
            Add("Water", I("ServiceConsumption", "m_WaterConsumption"), N(I("ServiceConsumption", "m_WaterConsumption")) + " m³");
            return f;
        }

        /// <summary>The fleet extras on top of a scaled field (upkeep, workplaces, construction cost), else 0.</summary>
        private static int Extra(ServiceFigures f, string comp, string field)
        {
            if (f == null) return 0;
            if (comp == "ServiceConsumption" && field == "m_Upkeep") return f.ExtraUpkeep;
            if (comp == "Workplace" && field == "m_Workplaces") return f.ExtraWorkers;
            if (comp == "PlaceableObject" && field == "m_ConstructionCost") return f.ExtraCost;
            return 0;
        }

        private static int ReadInt(PrefabBase prefab, string comp, string field)
        {
            var c = prefab.components.FirstOrDefault(x => x != null && x.GetType().Name == comp);
            if (c == null) return 0;
            var fi = c.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
            if (fi == null) return 0;
            var v = fi.GetValue(c);
            switch (v)
            {
                case int i: return i;
                case uint u: return (int)Math.Min(int.MaxValue, u);
                case float fl: return (int)Math.Round(fl);
                default: return 0;
            }
        }

        // ------------------------------------------------------------------ prefab

        /// <summary>The service BuildingPrefab: lot, access, mesh; no SpawnableBuilding.</summary>
        public static BuildingPrefab Create(string name, int lotW, int lotD, RenderPrefab mesh)
        {
            var b = UnityEngine.ScriptableObject.CreateInstance<BuildingPrefab>();
            b.name = name;
            b.m_LotWidth = lotW;
            b.m_LotDepth = lotD;
            b.m_AccessType = BuildingAccessType.Front;
            b.m_Circular = false;
            SetMesh(b, mesh);
            return b;
        }

        public static void SetMesh(BuildingPrefab b, RenderPrefab mesh)
            => b.m_Meshes = new[] { new ObjectMeshInfo { m_Mesh = mesh, m_Position = float3.zero, m_Rotation = quaternion.identity } };

        /// <summary>Copies (or re-copies, on update) the template's functional components and scales them by r.
        /// Returns a log line.</summary>
        public static string ApplyComponents(BuildingPrefab prefab, ServiceTemplate t, float r, ServiceFigures figures = null)
        {
            var copied = new List<string>();
            var vehicles = "";
            foreach (var c in t.Prefab.components.ToList())
            {
                if (c == null || !Copied.Contains(c.GetType().Name)) continue;
                var mine = prefab.AddComponentFrom(c); // AddOrGet + JsonUtility overwrite: also refreshes on update
                ScaleComponent(mine, r);
                if (figures != null) AddExtras(mine, figures);
                if (figures != null && figures.BayVehicles >= 0 && mine.GetType().Name == figures.VehicleComponent)
                {
                    var fi = mine.GetType().GetField(figures.VehicleField, BindingFlags.Public | BindingFlags.Instance);
                    if (fi != null && fi.FieldType == typeof(int)) { fi.SetValue(mine, figures.BayVehicles); vehicles = $"; {figures.VehicleField}={figures.BayVehicles} from {figures.Bays.Count} bay slots"; }
                }
                copied.Add(c.GetType().Name);
            }
            if (prefab.TryGet<CityServiceBuilding>(out var csb) && csb.m_Upkeeps != null)
            {
                var ups = (ServiceUpkeepItem[])csb.m_Upkeeps.Clone();
                for (var i = 0; i < ups.Length; i++) ups[i].m_Resources.m_Amount = ServiceScaling.Scale(ups[i].m_Resources.m_Amount, r);
                csb.m_Upkeeps = ups;
            }
            return $"copied [{string.Join(", ", copied)}] scaled by {r:0.###}{vehicles}";
        }

        /// <summary>Adds the bay fleet's extra upkeep / workplaces / construction cost (same numbers as
        /// <see cref="Figures"/>) to a copied, scaled component.</summary>
        private static void AddExtras(ComponentBase c, ServiceFigures f)
        {
            foreach (var field in new[] { "m_Upkeep", "m_Workplaces", "m_ConstructionCost" })
            {
                var extra = Extra(f, c.GetType().Name, field);
                if (extra == 0) continue;
                var fi = c.GetType().GetField(field, BindingFlags.Public | BindingFlags.Instance);
                if (fi == null) continue;
                switch (fi.GetValue(c))
                {
                    case int i: fi.SetValue(c, i + extra); break;
                    case uint u: fi.SetValue(c, (uint)Math.Max(0L, u + (long)extra)); break;
                }
            }
        }

        private static void ScaleComponent(ComponentBase c, float r)
        {
            if (!Scaled.TryGetValue(c.GetType().Name, out var fields)) return;
            foreach (var name in fields)
            {
                var fi = c.GetType().GetField(name, BindingFlags.Public | BindingFlags.Instance);
                if (fi == null) continue;
                var v = fi.GetValue(c);
                switch (v)
                {
                    case int i: fi.SetValue(c, ServiceScaling.Scale(i, r)); break;
                    case uint u: fi.SetValue(c, (uint)Math.Max(0, ServiceScaling.Scale((int)Math.Min(int.MaxValue, u), r))); break;
                    case float f: fi.SetValue(c, ServiceScaling.Scale(f, r)); break;
                }
            }
        }

        /// <summary>UIObject with our thumbnail but NO toolbar group: built service designs stay out of the vanilla
        /// service menus (they are placed from Architecte's Place existing tab, or found in Find It). The vanilla menus
        /// only carry the "Architecte …" shortcut tiles that open the plot picker.</summary>
        public static void ApplyToolbar(BuildingPrefab prefab, ServiceTemplate t, string configId)
        {
            if (!prefab.TryGet<UIObject>(out var ui)) ui = prefab.AddComponent<UIObject>();
            ui.m_Group = null;
            ui.m_Priority = t.Priority + 1;
            ui.m_Icon = DesignThumbnails.IconUrl(configId);
        }

        // ------------------------------------------------------------------ electricity markers

        /// <summary>The template's electricity marker sub-nets (nets with ElectricityConnection; node-only markers in
        /// vanilla) placed on our lot, for producers, batteries and transformers only: consumers connect through their
        /// road edge. A building without marker nodes never gets an ElectricityBuildingConnection
        /// (ElectricityBuildingGraphSystem.FindMarkerNodes), so its production would never reach the grid.
        ///
        /// Low-voltage markers go on the lot's front edge: that net LocalConnects to roads (Layer.Road | PowerlineLow,
        /// search 4 m, +8 m for owned sub-nets: NetInitializeSystem.cs:2524-2553, GenerateNodesSystem.cs:927-928) and
        /// is then linked to the road's flow node (ElectricityEdgeGraphSystem.CreateEdgeMiddleNodeConnections), the same
        /// way our drive pathway attaches to the street. High-voltage markers keep their offset from the template's
        /// front edge, clamped into our lot, for player power lines. Node indices continue after the site nets'.</summary>
        public static List<ObjectSubNetInfo> ElectricityMarkers(ServiceTemplate t, int lotW, int lotD, int firstNodeIndex, out string log)
        {
            var list = new List<ObjectSubNetInfo>();
            log = "no markers";
            var producer = t.Prefab.components.Any(c => c != null && (c is PowerPlant || c is Battery || c is Transformer));
            if (!producer || !t.Prefab.TryGet<ObjectSubNets>(out var sn) || sn.m_SubNets == null) return list;
            float hw = lotW * 4f, hd = lotD * 4f, thw = t.LotWidth * 4f, thd = t.LotDepth * 4f;
            var node = firstNodeIndex;
            var lv = 0;
            var parts = new List<string>();
            foreach (var n in sn.m_SubNets)
            {
                if (n.m_NetPrefab == null || !n.m_NetPrefab.TryGet<ElectricityConnection>(out var ec)) continue;
                if (n.m_NodeIndex.x != n.m_NodeIndex.y) continue; // a marker line, not a node: none in the MVP templates
                var a = n.m_BezierCurve.a;
                float3 p;
                if (ec.m_Voltage == ElectricityConnection.Voltage.Low)
                {
                    // Front edge; several LV markers spread along it.
                    var x = math.clamp(hw - 2f - lv * 4f, -hw + 1f, hw - 1f);
                    p = new float3(x, a.y, hd);
                    lv++;
                }
                else
                {
                    var fromFront = math.clamp(thd - a.z, 1f, math.max(1f, 2f * hd - 1f));
                    var x = math.clamp(a.x * (hw / math.max(1f, thw)), -hw + 1f, hw - 1f);
                    p = new float3(x, a.y, hd - fromFront);
                }
                list.Add(new ObjectSubNetInfo
                {
                    m_NetPrefab = n.m_NetPrefab,
                    m_BezierCurve = new Bezier4x3(p, p, p, p),
                    m_NodeIndex = new int2(node, node),
                    m_ParentMesh = new int2(-1, -1),
                    m_Upgrades = n.m_Upgrades,
                });
                parts.Add($"'{n.m_NetPrefab.name}' {Fmt(a)} -> {Fmt(p)}");
                node++;
            }
            log = list.Count == 0 ? "template has no electricity markers" : string.Join("; ", parts);
            return list;
        }

        /// <summary>Our site nets plus the markers in one ObjectSubNets (null when both are empty).</summary>
        public static void ApplySubNets(BuildingPrefab prefab, SiteNetPlan site, List<ObjectSubNetInfo> markers)
        {
            SiteLaneBuilder.Apply(prefab, site);
            if (markers == null || markers.Count == 0) return;
            if (!prefab.TryGet<ObjectSubNets>(out var sn)) { sn = prefab.AddComponent<ObjectSubNets>(); sn.m_SubNets = new ObjectSubNetInfo[0]; }
            sn.m_SubNets = (sn.m_SubNets ?? new ObjectSubNetInfo[0]).Concat(markers).ToArray();
        }

        /// <summary>First free node index after the site nets.</summary>
        public static int NextNodeIndex(SiteNetPlan site)
        {
            var max = -1;
            if (site?.Nets != null) foreach (var n in site.Nets) max = Math.Max(max, Math.Max(n.m_NodeIndex.x, n.m_NodeIndex.y));
            return max + 1;
        }
    }
}
