using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Layout;

namespace Architecte.Core.Generation
{
    /// <summary>How a service type's capacities are scaled from its template (see Stats/ServiceScaling).</summary>
    public enum ServiceScaleBasis : byte
    {
        /// <summary>Our gross floor area against the template's estimated floor area (civic buildings).</summary>
        FloorArea = 0,
        /// <summary>Our lot area against the template's lot area (plants, yards, panel fields).</summary>
        LotArea = 1,
    }

    /// <summary>What one vehicle beyond the size-scaled fleet costs (a service bay fleet larger than template × r).
    /// Taken per vehicle from the vanilla garage extension of the type's building family (prefab dump, game 1.7.0f1),
    /// the only place vanilla ties extra vehicles to money: PoliceStation01 Garage Extension +6 cars ¢9 000/month,
    /// 8 workers, ¢18 000; FireHouse01 Garage Extension +4 engines ¢5 500, 8 workers, ¢10 000; MedicalClinic01 Ambulance
    /// Depot +5 ambulances ¢3 500, 8 workers, ¢25 000.</summary>
    public readonly struct ExtraVehicleCost
    {
        public readonly int Upkeep;
        public readonly float Workers;
        public readonly int Cost;
        public ExtraVehicleCost(int upkeep, float workers, int cost) { Upkeep = upkeep; Workers = workers; Cost = cost; }
        public bool IsZero => Upkeep == 0 && Workers == 0f && Cost == 0;
        public static ExtraVehicleCost PerVehicle(int upkeep, int workers, int cost, int vehicles)
            => new ExtraVehicleCost(upkeep / vehicles, (float)workers / vehicles, cost / vehicles);
    }

    /// <summary>One pickable service type: what the design is, which vanilla prefab it clones its function from, and
    /// how it looks. Template names and lot sizes are from the game's own prefabs (dump of game 1.7.0f1); the game
    /// layer reads the real lot size from the template at registration.</summary>
    public sealed class ServiceType
    {
        /// <summary>Stable id used by the UI and the autotest ("police", "fire", "clinic", "power-solar", "power-gas").</summary>
        public string Id { get; }
        public ServiceKind Kind { get; }
        /// <summary>BuildingConfig.ServiceVariant for this type ("" for services with a single type).</summary>
        public string Variant { get; }
        /// <summary>Vanilla BuildingPrefab whose functional components are cloned.</summary>
        public string DefaultTemplate { get; }
        public int TemplateLotWidth { get; }
        public int TemplateLotDepth { get; }
        /// <summary>The zone/density the styles, massing and auto layout use instead of the config's zone.</summary>
        public ZoneKind AppearanceZone { get; }
        public Density AppearanceDensity { get; }
        public ServiceScaleBasis Basis { get; }
        /// <summary>Garden cells become a solar panel field (no trees) and Empty cells are filled for one.</summary>
        public bool SolarField { get; }
        /// <summary>Vanilla toolbar category (UIAssetCategoryPrefab name) of the template, for the shortcut tile.</summary>
        public string ToolbarCategory { get; }
        /// <summary>The vehicles this type parks in its <see cref="CellFunction.ServiceBay"/> cells (None: no bays).</summary>
        public ServiceVehicleClass Vehicles { get; }
        /// <summary>Lower clamp of the size ratio r (<see cref="Stats.ServiceScaling.MinFor"/>).</summary>
        public float MinRatio { get; }
        /// <summary>Toolbar priority of the type's "Architecte …" shortcut tile; null = after every vanilla tile.
        /// Schools share one vanilla category (Education) ordered by level, so each level's tile sits right after
        /// that level's vanilla schools.</summary>
        public int? ShortcutPriority { get; }
        /// <summary>Vanilla SchoolLevel of an education type (1 elementary, 2 high school, 3 college, 4 university), else 0.</summary>
        public int EducationLevel { get; }
        /// <summary>Most floors the editor offers for this type (<see cref="FloorRange.ServiceCap"/>); the minimum is 1.
        /// Industrial-looking plants stay low (the styles cap industrial massing at 3 storeys).</summary>
        public int MaxFloors { get; }
        /// <summary>Upkeep, workers and construction cost of each bay vehicle beyond the size-scaled fleet.</summary>
        public ExtraVehicleCost ExtraVehicle { get; }

        public ServiceType(string id, ServiceKind kind, string variant, string template, int templateW, int templateD,
            ZoneKind zone, Density density, ServiceScaleBasis basis, bool solarField, string toolbarCategory,
            ServiceVehicleClass vehicles = ServiceVehicleClass.None, float? minRatio = null, int? shortcutPriority = null, int educationLevel = 0,
            int maxFloors = 6, ExtraVehicleCost extraVehicle = default)
        {
            MaxFloors = System.Math.Max(1, maxFloors);
            ExtraVehicle = extraVehicle;
            Id = id; Kind = kind; Variant = variant; DefaultTemplate = template; TemplateLotWidth = templateW; TemplateLotDepth = templateD;
            AppearanceZone = zone; AppearanceDensity = density; Basis = basis; SolarField = solarField; ToolbarCategory = toolbarCategory;
            Vehicles = vehicles;
            MinRatio = minRatio ?? (basis == ServiceScaleBasis.LotArea ? Stats.ServiceScaling.PlantMinRatio : Stats.ServiceScaling.MinRatio);
            ShortcutPriority = shortcutPriority;
            EducationLevel = educationLevel;
        }

        public bool HasVehicles => Vehicles != ServiceVehicleClass.None;

        public override string ToString() => Id;
    }

    /// <summary>The service types Architecte can build: police, fire, clinic, solar and gas power, and the four school
    /// levels.</summary>
    public static class ServiceTypes
    {
        public static readonly ServiceType Police = new ServiceType("police", ServiceKind.Police, "", "PoliceStation02", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Police", ServiceVehicleClass.Car,
            maxFloors: 8, extraVehicle: ExtraVehicleCost.PerVehicle(9000, 8, 18000, 6));
        public static readonly ServiceType Fire = new ServiceType("fire", ServiceKind.Fire, "", "FireHouse01", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Fire & Rescue", ServiceVehicleClass.Truck,
            maxFloors: 6, extraVehicle: ExtraVehicleCost.PerVehicle(5500, 8, 10000, 4));
        public static readonly ServiceType Clinic = new ServiceType("clinic", ServiceKind.Healthcare, "", "MedicalClinic02", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Healthcare", ServiceVehicleClass.Van,
            maxFloors: 10, extraVehicle: ExtraVehicleCost.PerVehicle(3500, 8, 25000, 5));
        public static readonly ServiceType Solar = new ServiceType("power-solar", ServiceKind.Power, "solar", "SolarPowerStation01", 36, 69,
            ZoneKind.Industrial, Density.Low, ServiceScaleBasis.LotArea, true, "Electricity", maxFloors: 2);
        public static readonly ServiceType Gas = new ServiceType("power-gas", ServiceKind.Power, "gas", "GasPowerPlant01", 27, 38,
            ZoneKind.Industrial, Density.Low, ServiceScaleBasis.LotArea, false, "Electricity", maxFloors: 3);

        // Schools: the smallest base-game school of each level (dump of game 1.7.0f1: ElementarySchool02 400 students,
        // HighSchool02 400, College01 10 000, University01 15 000). Capacity follows our floor area with a low floor of
        // r (0.1), so a small school is a small school; cost, upkeep and workers scale the same way. Vanilla has one
        // "Education" category for every level, ordered by priority (elementary 0-81, high school 100-192, college
        // 200-201, university 300-410): each level's tile goes right after its vanilla schools.
        public const float EducationMinRatio = 0.1f;
        public static readonly ServiceType Elementary = new ServiceType("school-elementary", ServiceKind.Education, "elementary", "ElementarySchool02", 9, 6,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Education", ServiceVehicleClass.None, EducationMinRatio, 99, 1, maxFloors: 6);
        public static readonly ServiceType HighSchool = new ServiceType("school-high", ServiceKind.Education, "high", "HighSchool02", 12, 8,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Education", ServiceVehicleClass.None, EducationMinRatio, 199, 2, maxFloors: 8);
        public static readonly ServiceType College = new ServiceType("school-college", ServiceKind.Education, "college", "College01", 22, 16,
            ZoneKind.Office, Density.Medium, ServiceScaleBasis.FloorArea, false, "Education", ServiceVehicleClass.None, EducationMinRatio, 299, 3, maxFloors: 12);
        public static readonly ServiceType University = new ServiceType("school-university", ServiceKind.Education, "university", "University01", 40, 28,
            ZoneKind.Office, Density.Medium, ServiceScaleBasis.FloorArea, false, "Education", ServiceVehicleClass.None, EducationMinRatio, null, 4, maxFloors: 12);

        /// <summary>In UI order.</summary>
        public static readonly IReadOnlyList<ServiceType> All = new[] { Police, Fire, Clinic, Solar, Gas, Elementary, HighSchool, College, University };

        /// <summary>The type for a service and variant ("" = the service's first type), or null.</summary>
        public static ServiceType? Find(ServiceKind kind, string? variant)
        {
            foreach (var t in All)
                if (t.Kind == kind && (string.IsNullOrEmpty(variant) || string.Equals(t.Variant, variant, StringComparison.OrdinalIgnoreCase)))
                    return t;
            return null;
        }

        public static ServiceType? ById(string? id)
        {
            foreach (var t in All)
                if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }
    }

    /// <summary>Resolves what a config generates. Growables: the config as it is (today's behaviour, unchanged).
    /// Services: one level, no growth, styled as the service type's appearance zone.</summary>
    public static class BuildingProfile
    {
        public static readonly int[] ServiceGeometryLevels = { 1 };

        public static ServiceType? ServiceTypeOf(BuildingConfig? config)
            => config != null && config.Kind == BuildingKind.Service ? ServiceTypes.Find(config.Service, config.ServiceVariant) : null;

        /// <summary>The vanilla template prefab name of a service design ("" for growables).</summary>
        public static string TemplateName(BuildingConfig config)
        {
            var t = ServiceTypeOf(config);
            if (t == null) return "";
            return string.IsNullOrEmpty(config.Template) ? t.DefaultTemplate : config.Template;
        }

        /// <summary>Makes <paramref name="config"/> a service design of <paramref name="type"/> (or a growable again when
        /// null), keeping lot, style, seed and cells. Zone/density become the appearance values, so code that reads them
        /// directly sees what the building looks like.</summary>
        public static void SetServiceType(BuildingConfig config, ServiceType? type)
        {
            if (type == null)
            {
                config.Kind = BuildingKind.Growable;
                config.Service = ServiceKind.None;
                config.ServiceVariant = "";
                config.Template = "";
                return;
            }
            config.Kind = BuildingKind.Service;
            config.Service = type.Kind;
            config.ServiceVariant = type.Variant;
            config.Template = "";
            config.Zone = type.AppearanceZone;
            config.Density = type.AppearanceDensity;
            config.GeometryLevels = (int[])ServiceGeometryLevels.Clone();
            ParkingModes.Set(config, ParkingMode.Surface, BasementParking.Off);
        }

        /// <summary>The config the generator works on. Growables: <paramref name="config"/> itself. Services: a copy with
        /// the appearance zone/density, a single geometry level, surface parking and (solar) the panel-field layout.</summary>
        public static BuildingConfig ForGeneration(BuildingConfig config)
        {
            var type = ServiceTypeOf(config);
            if (type == null) return config;
            var c = config.Clone();
            c.Zone = type.AppearanceZone;
            c.Density = type.AppearanceDensity;
            c.GeometryLevels = (int[])ServiceGeometryLevels.Clone();
            ParkingModes.Set(c, ParkingMode.Surface, BasementParking.Off);
            if (type.SolarField)
            {
                c.Cells = SolarCells(c);
                c.LayoutMode = LayoutMode.Manual;
            }
            return c;
        }

        /// <summary>Solar plants: the painted cells, with Empty cells filled as a panel field: a small control building
        /// at the front-left corner when none is painted, Walkway along the road, Garden (= panels) behind.</summary>
        public static CellFunction[] SolarCells(BuildingConfig c)
        {
            var n = c.Width * c.Depth;
            var cells = c.Cells != null && c.Cells.Length == n ? (CellFunction[])c.Cells.Clone() : new CellFunction[n];
            var hasBuilding = false;
            foreach (var f in cells) if (f == CellFunction.Building) { hasBuilding = true; break; }
            if (!hasBuilding && cells[0] == CellFunction.Empty) cells[0] = CellFunction.Building;
            for (var i = 0; i < n; i++)
            {
                if (cells[i] != CellFunction.Empty) continue;
                cells[i] = i < c.Width ? CellFunction.Walkway : CellFunction.Garden;
            }
            return cells;
        }
    }
}
