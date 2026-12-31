using System.Collections.Generic;
using Architecte.Core.Layout;

namespace Architecte.Core.Config
{
    public enum ZoneKind : byte { Residential = 0, Commercial = 1, Office = 2, Industrial = 3, MixedUse = 4 }

    public enum Density : byte { Low = 0, Medium = 1, High = 2 }

    /// <summary>What the design generates: zoned growables (five level prefabs per matching zone) or one city service
    /// building whose function is cloned from a vanilla template (see Generation/BuildingProfile).</summary>
    public enum BuildingKind : byte { Growable = 0, Service = 1 }

    /// <summary>City service of a <see cref="BuildingKind.Service"/> design. Never renumber (stored by name in JSON, but
    /// numbers are accepted on read).</summary>
    public enum ServiceKind : byte { None = 0, Police = 1, Fire = 2, Healthcare = 3, Power = 4, Education = 5 }

    public enum LayoutMode : byte
    {
        /// <summary>Cells are produced by the auto-layout generator from the seed.</summary>
        Auto = 0,
        /// <summary>Cells were painted by the player and are stored in <see cref="BuildingConfig.Cells"/>.</summary>
        Manual = 1,
    }

    /// <summary>Everything needed to regenerate a building design deterministically. This is what is saved
    /// (in ModsData JSON and inside the savegame) and shared between players; meshes/textures never are.
    /// Rule: Generate(config) must give the same result on every machine and every load for the same
    /// GeneratorVersion. When generation output changes incompatibly, bump GeneratorVersion and keep the
    /// old behaviour reachable for old configs where practical.</summary>
    public sealed class BuildingConfig
    {
        public const int CurrentFormatVersion = 1;
        /// <summary>1 = original. 2 = auto-layout lays Road cells (driveways) to the parking it places, so auto parking
        /// gets parking spots in game (v1 configs keep their v1 auto layouts). 3 = auto layouts come from the plot-growth
        /// planner (Layout/PlotGrowthPlanner.cs); v1/v2 configs keep their template layouts.</summary>
        public const int CurrentGeneratorVersion = 3;

        /// <summary>Stable unique id; also the base of the game prefab names (e.g. "{Id}_L3"). Safe file-name chars only.</summary>
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int FormatVersion { get; set; } = CurrentFormatVersion;
        public int GeneratorVersion { get; set; } = CurrentGeneratorVersion;

        public int Width { get; set; } = 2;
        public int Depth { get; set; } = 2;
        public ZoneKind Zone { get; set; } = ZoneKind.Residential;
        public Density Density { get; set; } = Density.Medium;
        public string StyleId { get; set; } = "vanilla";
        public ulong Seed { get; set; }

        public LayoutMode LayoutMode { get; set; } = LayoutMode.Auto;
        /// <summary>Row-major cell functions (index = z * Width + x). Required when LayoutMode == Manual;
        /// ignored (may be null) for Auto.</summary>
        public CellFunction[]? Cells { get; set; }

        /// <summary>Levels (1..5) that get distinct geometry. Other levels reuse the geometry of the nearest
        /// lower listed level, but still get their own prefab (CS2 needs one prefab per level). Default 1,3,5.</summary>
        public int[] GeometryLevels { get; set; } = { 1, 3, 5 };

        /// <summary>Growable (default; old JSON) or Service. Service designs ignore <see cref="Zone"/>/<see cref="Density"/>/
        /// <see cref="GeometryLevels"/> for generation: their profile decides (Generation/BuildingProfile).</summary>
        public BuildingKind Kind { get; set; } = BuildingKind.Growable;
        /// <summary>Service designs: which city service.</summary>
        public ServiceKind Service { get; set; } = ServiceKind.None;
        /// <summary>Service designs: variant of the service ("solar", "gas" for Power; "" = the service's default).</summary>
        public string ServiceVariant { get; set; } = "";
        /// <summary>Service designs: explicit vanilla template prefab name ("" = the service type's default template).</summary>
        public string Template { get; set; } = "";

        public bool IsService => Kind == BuildingKind.Service;

        /// <summary>Growables: floors at level 1 (see Generation/FloorRange). 0 together with <see cref="MaxFloors"/> 0 =
        /// automatic (zone/density table + seed, the behaviour of designs saved before the setting existed).
        /// Service designs: their single floor count, stored in both values (FloorRange.ServiceFloors).</summary>
        public int MinFloors { get; set; }
        /// <summary>Growables: floors at level 5; levels 2-4 are interpolated. 0 = automatic (see <see cref="MinFloors"/>).</summary>
        public int MaxFloors { get; set; }

        /// <summary>Free-form style parameters (e.g. "podium" = "true", "maxFloors" = "24"). Style-defined.</summary>
        public Dictionary<string, string> StyleOptions { get; set; } = new Dictionary<string, string>();

        /// <summary>Deep copy (cells, levels and style options are copied).</summary>
        public BuildingConfig Clone() => new BuildingConfig
        {
            Id = Id,
            Name = Name,
            FormatVersion = FormatVersion,
            GeneratorVersion = GeneratorVersion,
            Width = Width,
            Depth = Depth,
            Zone = Zone,
            Density = Density,
            StyleId = StyleId,
            Seed = Seed,
            LayoutMode = LayoutMode,
            Cells = Cells == null ? null : (CellFunction[])Cells.Clone(),
            GeometryLevels = (int[])(GeometryLevels ?? new[] { 1, 3, 5 }).Clone(),
            StyleOptions = new Dictionary<string, string>(StyleOptions ?? new Dictionary<string, string>()),
            Kind = Kind,
            Service = Service,
            ServiceVariant = ServiceVariant ?? "",
            Template = Template ?? "",
            MinFloors = MinFloors,
            MaxFloors = MaxFloors,
        };
    }
}
