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

        public ServiceType(string id, ServiceKind kind, string variant, string template, int templateW, int templateD,
            ZoneKind zone, Density density, ServiceScaleBasis basis, bool solarField, string toolbarCategory)
        {
            Id = id; Kind = kind; Variant = variant; DefaultTemplate = template; TemplateLotWidth = templateW; TemplateLotDepth = templateD;
            AppearanceZone = zone; AppearanceDensity = density; Basis = basis; SolarField = solarField; ToolbarCategory = toolbarCategory;
        }

        public override string ToString() => Id;
    }

    /// <summary>The service types Architecte can build (phase B: police, fire, clinic, solar and gas power).</summary>
    public static class ServiceTypes
    {
        public static readonly ServiceType Police = new ServiceType("police", ServiceKind.Police, "", "PoliceStation02", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Police");
        public static readonly ServiceType Fire = new ServiceType("fire", ServiceKind.Fire, "", "FireHouse01", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Fire & Rescue");
        public static readonly ServiceType Clinic = new ServiceType("clinic", ServiceKind.Healthcare, "", "MedicalClinic02", 5, 5,
            ZoneKind.Office, Density.Low, ServiceScaleBasis.FloorArea, false, "Healthcare");
        public static readonly ServiceType Solar = new ServiceType("power-solar", ServiceKind.Power, "solar", "SolarPowerStation01", 36, 69,
            ZoneKind.Industrial, Density.Low, ServiceScaleBasis.LotArea, true, "Electricity");
        public static readonly ServiceType Gas = new ServiceType("power-gas", ServiceKind.Power, "gas", "GasPowerPlant01", 27, 38,
            ZoneKind.Industrial, Density.Low, ServiceScaleBasis.LotArea, false, "Electricity");

        /// <summary>In UI order.</summary>
        public static readonly IReadOnlyList<ServiceType> All = new[] { Police, Fire, Clinic, Solar, Gas };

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
