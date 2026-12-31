using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Lod;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Stats;
using Architecte.Core.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Generation
{
    public sealed class GenerationOptions
    {
        /// <summary>Atlas tile size. UVs depend on it (tile padding), so the textures uploaded in game MUST be
        /// generated with the same value.</summary>
        public int AtlasTileSize { get; set; } = 256;
        /// <summary>false = massing + stats only (fast path for UI previews).</summary>
        public bool IncludeMeshes { get; set; } = true;
        public bool IncludeLods { get; set; } = true;
        /// <summary>The zone's real parameters (read from the game). Null = provisional defaults by density.</summary>
        public ZoneParams? ZoneParams { get; set; }
        /// <summary>Typical company MaxWorkersPerCell for the zone (from the game). Provisional default.</summary>
        public float TypicalMaxWorkersPerCell { get; set; } = 4f;
        public StatsTuning? Tuning { get; set; }

        /// <summary>PROVISIONAL stand-ins until the in-game diagnostics report the real ZonePropertiesData.</summary>
        public static ZoneParams DefaultZoneParams(Density density)
        {
            switch (density)
            {
                case Density.Low: return new ZoneParams(1, 1f, false);
                case Density.Medium: return new ZoneParams(4, 1f, true);
                default: return new ZoneParams(8, 1f, true);
            }
        }
    }

    /// <summary>One distinct geometry (shared by all levels mapping to the same geometry level).</summary>
    public sealed class GeneratedGeometry
    {
        public int GeometryLevel { get; internal set; }
        public BuildingMassing Massing { get; internal set; } = null!;
        /// <summary>Null when meshes were not requested.</summary>
        public MeshData? Lod0 { get; internal set; }
        /// <summary>LOD1..LODn; empty when not requested.</summary>
        public IReadOnlyList<MeshData> Lods { get; internal set; } = Array.Empty<MeshData>();
        public float HeightMeters { get; internal set; }
        public int Floors { get; internal set; }
    }

    public sealed class GeneratedBuilding
    {
        public BuildingConfig Config { get; internal set; } = null!;
        public LotLayout Layout { get; internal set; } = null!;
        public IBuildingStyle Style { get; internal set; } = null!;
        /// <summary>Texture theme this design is drawn with (style variants such as brick tones included).</summary>
        public string TextureThemeId => Style is StyleBase sb ? sb.TextureThemeFor(Config) : Style.TextureThemeId;
        public List<LayoutIssue> LayoutIssues { get; internal set; } = new List<LayoutIssue>();
        /// <summary>Driveway lanes and parking bays from Road / Parking cells (empty without Road cells).</summary>
        public SitePlan Site { get; internal set; } = SitePlan.Empty;
        /// <summary>Usable parking spots (two per Parking cell served by a road). Same for every level.</summary>
        public int ParkingSpots => Site.ParkingSpotCount;
        /// <summary>Keyed by geometry level (e.g. 1, 3, 5).</summary>
        public IReadOnlyDictionary<int, GeneratedGeometry> Geometries { get; internal set; } = null!;
        /// <summary>Stats for levels 1..5 (index = level - 1), households non-decreasing.</summary>
        public BuildingStats[] Stats { get; internal set; } = null!;
        public LevelEnvelope[] Envelopes { get; internal set; } = null!;
        /// <summary>Service designs: their type (null for growables). <see cref="Config"/> is then the generation config
        /// (appearance zone/density, one geometry level), not the stored one.</summary>
        public ServiceType? Service { get; internal set; }
        /// <summary>Gross floor area of the level-1 geometry without parking floors, m² (service capacity scaling).</summary>
        public float FloorArea { get; internal set; }
        /// <summary>Service vehicle bays with the default slot of the type's vehicle class (<see cref="ServiceBays"/>;
        /// empty for growables and services without vehicles). The game layer re-plans them with the slot of the
        /// vanilla lane it uses (<see cref="BaysFor"/>).</summary>
        public ServiceBayPlan Bays { get; internal set; } = ServiceBayPlan.Empty;
        /// <summary>Bays planned for another slot size (same layout and site plan).</summary>
        public ServiceBayPlan BaysFor(BayFootprint fp) => Service == null || !Service.HasVehicles ? ServiceBayPlan.Empty : ServiceBays.Plan(Layout, Site, fp);
        /// <summary>Solar panel rows added to LOD0 (solar service designs).</summary>
        public int SolarRows { get; internal set; }

        /// <summary>Floors the style aimed for at levels 1..5 (index = level - 1): the design's floor range when set,
        /// otherwise the automatic pick. [0] / [4] are what the editor shows as the automatic min / max.</summary>
        public int[] TargetFloors { get; internal set; } = new int[5];

        /// <summary>The geometry used by a CS2 level 1..5.</summary>
        public GeneratedGeometry ForLevel(int level) => Geometries[Envelopes[level - 1].GeometryLevel];
    }

    /// <summary>The single entry point: BuildingConfig → layout → per-geometry-level massing/mesh/LODs → stats.
    /// Deterministic: same config (and options) → identical output on every runtime.</summary>
    public sealed class BuildingGenerator
    {
        // RNG stream salts. NEVER change these: doing so changes every saved building (bump GeneratorVersion).
        private const ulong SaltLayout = 0x4C41594F5554UL;  // "LAYOUT"
        private const ulong SaltMassing = 0x4D415353UL;     // "MASS"
        private const ulong SaltMesh = 0x4D455348UL;        // "MESH"

        private readonly StyleRegistry _styles;
        private readonly ILayoutGenerator _layout;
        private readonly ILodGenerator _lod;

        public BuildingGenerator(StyleRegistry? styles = null, ILayoutGenerator? layout = null, ILodGenerator? lod = null)
        {
            _styles = styles ?? StyleRegistry.Default;
            _layout = layout ?? new AutoLayoutGenerator();
            _lod = lod ?? new MassingLodGenerator();
        }

        public StyleRegistry Styles => _styles;

        public GeneratedBuilding Generate(BuildingConfig config, GenerationOptions? options = null)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            var opts = options ?? new GenerationOptions();
            var errors = BuildingConfigSerializer.Validate(config);
            if (errors.Count > 0) throw new ArgumentException("Invalid building config: " + string.Join("; ", errors), nameof(config));
            var service = BuildingProfile.ServiceTypeOf(config);
            config = BuildingProfile.ForGeneration(config); // growables: unchanged (same instance)
            var solarRows = 0;

            var root = new DeterministicRandom(config.Seed);
            var layout = _layout.Generate(config, root.Fork(SaltLayout));
            var style = _styles.GetOrDefault(config.StyleId);
            var envelopes = LevelProgression.GetAllEnvelopes(config.Zone, config.Density, config.GeometryLevels);
            if (service == null && FloorRange.IsSet(config)) FloorRange.Apply(envelopes, config.MinFloors, config.MaxFloors);
            else if (service != null && FloorRange.ServiceFloors(config) is var sf && sf > 0) FloorRange.Apply(envelopes, sf, sf);
            var atlas = new StandardAtlasLayout(opts.AtlasTileSize);

            var geometries = new SortedDictionary<int, GeneratedGeometry>();
            foreach (var env in envelopes)
            {
                if (geometries.ContainsKey(env.GeometryLevel)) continue;
                // Same massing stream for every level: styles fork level-independent decisions from it,
                // which keeps the footprint stable as the building grows.
                var massing = style.BuildMassing(config, layout, env, root.Fork(SaltMassing));
                var g = new GeneratedGeometry
                {
                    GeometryLevel = env.GeometryLevel,
                    Massing = massing,
                    HeightMeters = massing.TotalHeight,
                    Floors = MaxFloors(massing),
                };
                if (opts.IncludeMeshes)
                {
                    var lod0 = style.BuildMesh(massing, layout, atlas, root.Fork(SaltMesh + (ulong)env.GeometryLevel));
                    if (service != null && service.SolarField) solarRows = SolarArray.Append(lod0, layout, atlas);
                    lod0.Validate();
                    g.Lod0 = lod0;
                    if (opts.IncludeLods) g.Lods = _lod.Generate(lod0, massing, layout, atlas);
                }
                geometries.Add(env.GeometryLevel, g);
            }

            var massingByLevel = new BuildingMassing[5];
            for (var i = 0; i < 5; i++) massingByLevel[i] = geometries[envelopes[i].GeometryLevel].Massing;
            var zoneParams = opts.ZoneParams ?? GenerationOptions.DefaultZoneParams(config.Density);
            var stats = FloorAreaStats.ComputeLevels(massingByLevel, config.Width, config.Depth, config.Zone, config.Density,
                zoneParams, opts.TypicalMaxWorkersPerCell, opts.Tuning);

            var site = SiteLanes.Plan(layout);
            return new GeneratedBuilding
            {
                Config = config,
                Layout = layout,
                Style = style,
                LayoutIssues = Issues(config, layout),
                Site = site,
                Bays = service != null && service.HasVehicles ? ServiceBays.Plan(layout, site, BayFootprint.Default(service.Vehicles)) : ServiceBayPlan.Empty,
                Geometries = geometries,
                Stats = stats,
                Envelopes = envelopes,
                Service = service,
                FloorArea = UsableFloorArea(geometries[envelopes[0].GeometryLevel].Massing),
                SolarRows = solarRows,
                TargetFloors = TargetFloorsFor(config, envelopes, root.Fork(SaltMassing)),
            };
        }

        /// <summary>The layout the generator builds for <paramref name="config"/> (same rng stream as <see cref="Generate"/>),
        /// without meshes or stats.</summary>
        public static LotLayout LayoutFor(BuildingConfig config)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            return new AutoLayoutGenerator().Generate(BuildingProfile.ForGeneration(config), new DeterministicRandom(config.Seed).Fork(SaltLayout));
        }

        /// <summary>Validator issues plus the Underground "Parking cells ignored" warning (the layout no longer has them).</summary>
        private static List<LayoutIssue> Issues(BuildingConfig config, LotLayout layout)
        {
            var issues = LayoutValidator.Validate(layout);
            var ignored = ParkingModes.IgnoredParkingIssue(config);
            if (ignored != null) issues.Add(ignored);
            return issues;
        }

        /// <summary>The floor count the built-in styles aim for at each level: the floor range when set, otherwise the
        /// envelope pick with the styles' level-independent fraction (massing stream, Fork(2)).</summary>
        private static int[] TargetFloorsFor(BuildingConfig config, LevelEnvelope[] envelopes, DeterministicRandom massingRng)
        {
            var frac = massingRng.Fork(2).NextFloat();
            var r = new int[5];
            for (var i = 0; i < 5; i++)
            {
                var f = StyleBase.ChooseFloors(envelopes[i], frac);
                if (config.Zone == ZoneKind.Industrial && f > 3) f = 3;
                r[i] = f;
            }
            return r;
        }

        private static float UsableFloorArea(BuildingMassing m)
        {
            var a = FloorAreas.From(m);
            return a.Total - a.Parking;
        }

        private static int MaxFloors(BuildingMassing m)
        {
            // Floors of the tallest stack: sum floors of volumes stacked at the highest point (approximate by
            // the volume reaching TotalHeight plus everything below it overlapping its footprint centre).
            MassVolume? top = null;
            foreach (var v in m.Volumes) if (v.Role != VolumeRole.Canopy && (top == null || v.TopY > top.TopY)) top = v;
            if (top == null) return 0;
            var cx = (top.Footprint.MinX + top.Footprint.MaxX) * 0.5f;
            var cz = (top.Footprint.MinZ + top.Footprint.MaxZ) * 0.5f;
            var floors = 0;
            foreach (var v in m.Volumes)
                if (v.Role != VolumeRole.Canopy && v.Footprint.MinX <= cx && cx <= v.Footprint.MaxX && v.Footprint.MinZ <= cz && cz <= v.Footprint.MaxZ && v.TopY <= top.TopY + 0.01f)
                    floors += v.Floors;
            return floors;
        }
    }
}
