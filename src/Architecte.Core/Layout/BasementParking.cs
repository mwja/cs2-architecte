using System;
using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Math;
using Architecte.Core.Stats;

namespace Architecte.Core.Layout
{
    /// <summary>Basement parking of one building level: how many spaces, and where the game-side markers go.
    /// Positions are in lot space (X along the frontage, Z from the street, metres).</summary>
    public sealed class BasementLevelPlan
    {
        public static readonly BasementLevelPlan None = new BasementLevelPlan();

        public int Level { get; internal set; }
        /// <summary>Basement levels (0..3, the same for every building level of a design).</summary>
        public int BasementLevels { get; internal set; }
        /// <summary>Spaces the building should have in total (residential ≈ 1 per household, commercial/office
        /// max(2, workers/20)), surface and basement.</summary>
        public int Target { get; internal set; }
        /// <summary>Surface spots already in the site plan.</summary>
        public int SurfaceSpots { get; internal set; }
        /// <summary>Basement spaces the basement levels can hold (levels × footprint ÷ <see cref="BasementParking.AreaPerSpace"/>).</summary>
        public int MaxCapacity { get; internal set; }
        /// <summary>Wanted basement spaces: min(Target - SurfaceSpots, MaxCapacity), never less than a lower level's.</summary>
        public int WantedCapacity { get; internal set; }
        /// <summary>Game capacity of one garage marker (max(1, round(SpaceMultiplier)), vanilla growable rule).</summary>
        public int PerMarker { get; internal set; } = 1;
        /// <summary>Garage markers ("Car Garage Location"), lot space, y = basement depth.</summary>
        public IReadOnlyList<Vec3> Markers { get; internal set; } = Array.Empty<Vec3>();
        /// <summary>The pedestrian spawn locations = the building's doors (lot space, y = 0), main entrance first
        /// (<see cref="BuildingEntrances"/>); empty when the level needs none.</summary>
        public IReadOnlyList<Vec3> PedestrianSpawns { get; internal set; } = Array.Empty<Vec3>();
        /// <summary>The main entrance (first of <see cref="PedestrianSpawns"/>), or null when there is none.</summary>
        public Vec3? PedestrianSpawn => PedestrianSpawns.Count > 0 ? PedestrianSpawns[0] : (Vec3?)null;

        /// <summary>Capacity the game will give the garage lanes: markers × per-marker capacity.</summary>
        public int Capacity => Markers.Count * PerMarker;
        public int MarkerCount => Markers.Count;

        public override string ToString()
            => $"L{Level}: {BasementLevels} basement level(s), target {Target}, surface {SurfaceSpots}, max {MaxCapacity}, wanted {WantedCapacity}, " +
               $"{Markers.Count} markers x {PerMarker} = {Capacity}{(PedestrianSpawns.Count > 0 ? $", {PedestrianSpawns.Count} pedestrian spawn(s), main {PedestrianSpawns[0]}" : "")}";
    }

    /// <summary>Underground (basement) parking: CS2 models a garage as a capacity counter (a GarageLane on a
    /// connection lane) that the game creates by itself for every "Car Garage Location" marker of a building,
    /// linked to the building's nearest pedestrian spawn location. A growable's garage holds
    /// max(1, round(SpaceMultiplier)) cars per marker, is free and private to the building (decomp
    /// ParkingLaneDataSystem.GetParkingStats, RoadConnectionSystem.UpdateLanes). So basement parking = N markers +
    /// the pedestrian spawns (the building's doors, <see cref="BuildingEntrances"/>); nothing is modelled or drawn. Pure and deterministic.
    /// <para>Whether a design has a basement at all is its <see cref="ParkingMode"/> (<see cref="ParkingModes"/>, "parking"
    /// style option; Surface = none). The level count lives in <see cref="BuildingConfig.StyleOptions"/> ("basementParking"
    /// = "1", "2" or "3"; absent = Auto; "off" is what Surface stores), so the config format is unchanged.</para></summary>
    public static class BasementParking
    {
        public const string OptionKey = "basementParking";
        /// <summary>Setting values: Auto (-1), Off (0), or 1..<see cref="MaxLevels"/> explicit basement levels.</summary>
        public const int Auto = -1, Off = 0, MaxLevels = 3;
        /// <summary>m² of basement per space, aisles and ramps included.</summary>
        public const float AreaPerSpace = 30f;
        /// <summary>Marker depth below the building origin (cosmetic: the garage is abstract).</summary>
        public const float MarkerDepth = -3f;
        public const float MarkerSpacing = 1f;
        public const int MarkerColumns = 12;
        /// <summary>Hard cap on markers per building (each one is an entity plus a lane and pathfind edges).</summary>
        public const int MaxMarkers = 128;
        /// <summary>Auto needs at least this many lot cells (2x2).</summary>
        public const int AutoMinLotCells = 4;
        /// <summary>Deepest pedestrian spawn position (m from the street), so it stays near the sidewalk.</summary>
        public const float MaxSpawnDepth = 16f;

        // ------------------------------------------------------------------ setting

        public static int GetSetting(BuildingConfig config)
        {
            if (config?.StyleOptions == null || !config.StyleOptions.TryGetValue(OptionKey, out var v) || v == null) return Auto;
            v = v.Trim();
            if (string.Equals(v, "off", StringComparison.OrdinalIgnoreCase) || v == "0") return Off;
            if (int.TryParse(v, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) && n >= 1)
                return System.Math.Min(n, MaxLevels);
            return Auto; // "auto" or anything unknown
        }

        /// <summary>Auto is stored as "no key" so designs that never touched the setting stay byte-identical.</summary>
        public static void SetSetting(BuildingConfig config, int value)
        {
            if (config == null) return;
            if (config.StyleOptions == null) config.StyleOptions = new Dictionary<string, string>();
            if (value < 0) config.StyleOptions.Remove(OptionKey);
            else if (value == 0) config.StyleOptions[OptionKey] = "off";
            else config.StyleOptions[OptionKey] = System.Math.Min(value, MaxLevels).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------ capacity

        /// <summary>Vanilla per-marker capacity for a growable: max(1, Mathf.RoundToInt(SpaceMultiplier))
        /// (round half to even, as Mathf.RoundToInt).</summary>
        public static int PerMarker(float spaceMultiplier)
        {
            if (float.IsNaN(spaceMultiplier) || spaceMultiplier <= 0f) return 1;
            return System.Math.Max(1, (int)System.Math.Round((double)spaceMultiplier, MidpointRounding.ToEven));
        }

        /// <summary>Spaces one basement level holds: floor(building footprint area / <see cref="AreaPerSpace"/>).</summary>
        public static int SpacesPerLevel(LotLayout layout)
        {
            if (layout == null) return 0;
            var area = layout.Count(CellFunction.Building) * LotLayout.CellSize * LotLayout.CellSize;
            return (int)System.Math.Floor(area / AreaPerSpace);
        }

        /// <summary>Spaces a building level should have in total (surface + basement).</summary>
        public static int TargetSpaces(ZoneKind zone, Density density, int households, int jobs)
        {
            var work = jobs > 0 ? System.Math.Max(2, jobs / 20) : 0; // vanilla's workplace garage default
            switch (zone)
            {
                case ZoneKind.Residential:
                    return density == Density.Low ? (int)System.Math.Ceiling(households * 1.5) : System.Math.Max(0, households);
                case ZoneKind.MixedUse:
                    return System.Math.Max(0, households) + work;
                default:
                    return jobs > 0 ? work : 0;
            }
        }

        /// <summary>Auto turns basements on for Medium/High residential and mixed use, and for commercial and office,
        /// on lots of at least 2x2; off for Low residential, industry and small lots.</summary>
        public static bool AutoEnabled(BuildingConfig config)
        {
            if (config == null || config.Width * config.Depth < AutoMinLotCells) return false;
            switch (config.Zone)
            {
                case ZoneKind.Residential:
                case ZoneKind.MixedUse:
                    return config.Density != Density.Low;
                case ZoneKind.Commercial:
                case ZoneKind.Office:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>Basement levels for the design: none for <see cref="ParkingMode.Surface"/>; for Underground the explicit
        /// setting, or for Auto the fewest levels (1..3) that hold the largest need over all building levels (0 when
        /// nothing is needed). (Before the Surface/Underground choice, Auto also required <see cref="AutoEnabled"/>; the
        /// legacy mapping in <see cref="ParkingModes.LegacyMode"/> keeps that rule for old designs.)</summary>
        public static int EffectiveLevels(BuildingConfig config, ParkingMode mode, int spacesPerLevel, int maxNeed)
        {
            if (mode == ParkingMode.Surface || spacesPerLevel <= 0) return 0;
            var s = GetSetting(config);
            if (s > 0) return s;
            if (maxNeed <= 0) return 0;
            return System.Math.Min(MaxLevels, System.Math.Max(1, (maxNeed + spacesPerLevel - 1) / spacesPerLevel));
        }

        /// <summary>Plans levels 1..5. <paramref name="perMarker"/>[i] is the per-marker capacity of level i+1 as the
        /// game will compute it (the game layer reads the prefab's real SpaceMultiplier; previews may pass
        /// <see cref="PerMarker(float)"/> of the core stats). Wanted capacity never decreases with level.
        /// Pedestrian spawns (the doors, <see cref="BuildingEntrances"/>) are planned for every level whenever the
        /// building has a facade within the sidewalk's reach: they spread citizens over several entrances instead of
        /// the single kerbside point, and they make the building's private parking (garage, surface lots) reachable
        /// for visitors. Without such a facade, levels with markers or drive lanes keep one spawn at
        /// <see cref="PedestrianSpawnPoint"/>.</summary>
        public static BasementLevelPlan[] Plan(BuildingConfig config, LotLayout layout, SitePlan site, IReadOnlyList<BuildingStats> stats, IReadOnlyList<int> perMarker)
        {
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (stats == null || stats.Count != 5) throw new ArgumentException("Need stats for levels 1..5", nameof(stats));
            if (perMarker == null || perMarker.Count != 5) throw new ArgumentException("Need per-marker capacity for levels 1..5", nameof(perMarker));
            site ??= SitePlan.Empty;

            var surface = site.ParkingSpotCount;
            var perLevel = SpacesPerLevel(layout);
            var targets = new int[5];
            var maxNeed = 0;
            for (var i = 0; i < 5; i++)
            {
                targets[i] = TargetSpaces(config.Zone, config.Density, stats[i]?.Households ?? 0, stats[i]?.Jobs ?? 0);
                maxNeed = System.Math.Max(maxNeed, targets[i] - surface);
            }
            var levels = EffectiveLevels(config, ParkingModes.Resolve(config, layout), perLevel, maxNeed);
            var maxCap = levels * perLevel;
            var anchor = MarkerAnchor(layout, site);
            // Doors on the facade (spread over the building clusters); a design whose building is out of the
            // sidewalk's reach keeps the old single spawn point when it needs one.
            var doors = BuildingEntrances.Positions(layout, site);
            var fallback = new[] { PedestrianSpawnPoint(layout, site) };

            var result = new BasementLevelPlan[5];
            var prevWanted = 0;
            for (var i = 0; i < 5; i++)
            {
                var per = System.Math.Max(1, perMarker[i]);
                var wanted = System.Math.Max(prevWanted, System.Math.Min(System.Math.Max(0, targets[i] - surface), maxCap));
                prevWanted = wanted;
                var n = 0;
                if (wanted > 0)
                {
                    n = (wanted + per - 1) / per;
                    if (n * per > maxCap) n = System.Math.Max(1, maxCap / per); // stay within the basement when the steps allow
                    n = System.Math.Min(n, MaxMarkers);
                }
                result[i] = new BasementLevelPlan
                {
                    Level = i + 1,
                    BasementLevels = levels,
                    Target = targets[i],
                    SurfaceSpots = surface,
                    MaxCapacity = maxCap,
                    WantedCapacity = wanted,
                    PerMarker = per,
                    Markers = LayoutMarkers(n, anchor, layout),
                    PedestrianSpawns = doors.Count > 0 ? doors : n > 0 || site.HasLanes ? fallback : Array.Empty<Vec3>(),
                };
            }
            return result;
        }

        /// <summary>Same as <see cref="Plan(BuildingConfig, LotLayout, SitePlan, IReadOnlyList{BuildingStats}, IReadOnlyList{int})"/>
        /// with per-marker capacity from each level's core SpaceMultiplier (or <paramref name="fallbackSpaceMultiplier"/> when it is 0).</summary>
        public static BasementLevelPlan[] PlanFromStats(BuildingConfig config, LotLayout layout, SitePlan site, IReadOnlyList<BuildingStats> stats, float fallbackSpaceMultiplier = 1f)
        {
            var per = new int[5];
            for (var i = 0; i < 5 && stats != null && i < stats.Count; i++)
            {
                var sm = stats[i] != null && stats[i].SpaceMultiplier > 0 ? stats[i].SpaceMultiplier : fallbackSpaceMultiplier;
                per[i] = PerMarker(sm);
            }
            return Plan(config, layout, site, stats!, per);
        }

        // ------------------------------------------------------------------ placement

        /// <summary>Front-row used road cell nearest the lot's centre line (ties: lower x), or -1.</summary>
        public static int FrontRoadCell(LotLayout layout, SitePlan site)
        {
            if (layout == null || site == null || site.RoadConnections.Count != layout.Width * layout.Depth) return -1;
            var best = -1;
            var centre = layout.Width * 0.5f - 0.5f;
            for (var x = 0; x < layout.Width; x++)
            {
                if ((site.RoadConnections[x] & 4) == 0) continue;
                if (best < 0 || System.Math.Abs(x - centre) < System.Math.Abs(best - centre)) best = x;
            }
            return best;
        }

        /// <summary>The main entrance: middle of the front-most run of Building cells (the run nearest the lot's
        /// centre line), on its street-facing facade. Null when the lot has no Building cell.</summary>
        public static Vec3? EntrancePoint(LotLayout layout)
        {
            if (layout == null) return null;
            for (var z = 0; z < layout.Depth; z++)
            {
                float bestCentre = 0, bestDist = float.MaxValue;
                var found = false;
                for (var x = 0; x < layout.Width;)
                {
                    if (layout[x, z] != CellFunction.Building) { x++; continue; }
                    var start = x;
                    while (x < layout.Width && layout[x, z] == CellFunction.Building) x++;
                    var c = (start + x) * 0.5f * LotLayout.CellSize;
                    var d = System.Math.Abs(c - layout.Width * LotLayout.CellSize * 0.5f);
                    if (d < bestDist) { bestDist = d; bestCentre = c; found = true; }
                }
                if (found) return new Vec3(bestCentre, 0f, z * LotLayout.CellSize);
            }
            return null;
        }

        /// <summary>Fallback single pedestrian spawn (used only when <see cref="BuildingEntrances"/> finds no door; y = 0). With a driveway: beside the front-row road
        /// cell's drive lane, towards the entrance, 4 m from the street (its nearest pedestrian lane is the drive
        /// pathway's or the sidewalk, both reach the street). Without: 1 m in front of the main entrance, at most
        /// <see cref="MaxSpawnDepth"/> m from the street, so the sidewalk stays within the game's 32 m search.</summary>
        public static Vec3 PedestrianSpawnPoint(LotLayout layout, SitePlan site)
        {
            var w = layout.Width * LotLayout.CellSize;
            var entrance = EntrancePoint(layout) ?? new Vec3(w * 0.5f, 0f, 0f);
            var road = FrontRoadCell(layout, site);
            float x, z;
            if (road >= 0)
            {
                var rx = (road + 0.5f) * LotLayout.CellSize;
                var side = entrance.X < rx - 0.01f ? -1f : 1f;
                x = rx + side * 3f;
                z = LotLayout.CellSize * 0.5f;
            }
            else
            {
                x = entrance.X;
                z = System.Math.Min(entrance.Z - 1f, MaxSpawnDepth);
            }
            return new Vec3(Clamp(x, 0.5f, w - 0.5f), 0f, Clamp(z, 0.5f, layout.Depth * LotLayout.CellSize - 0.5f));
        }

        /// <summary>Centre of the marker grid (y = <see cref="MarkerDepth"/>): under the front-row road cell when
        /// there is a driveway (its car lane is then the nearest one), else under the building 4 m behind the
        /// main entrance (the street's car lane is then within the game's 32 m search).</summary>
        public static Vec3 MarkerAnchor(LotLayout layout, SitePlan site)
        {
            var road = FrontRoadCell(layout, site);
            if (road >= 0) return new Vec3((road + 0.5f) * LotLayout.CellSize, MarkerDepth, LotLayout.CellSize * 0.5f);
            var e = EntrancePoint(layout) ?? new Vec3(layout.Width * LotLayout.CellSize * 0.5f, 0f, 0f);
            return new Vec3(e.X, MarkerDepth, e.Z + LotLayout.CellSize * 0.5f);
        }

        /// <summary>n markers on a 1 m grid (up to <see cref="MarkerColumns"/> per row) centred on the anchor; the
        /// grid is shifted (not squashed) to stay inside the lot, so no two markers coincide when the lot is big enough.</summary>
        public static IReadOnlyList<Vec3> LayoutMarkers(int n, Vec3 anchor, LotLayout layout)
        {
            if (n <= 0) return Array.Empty<Vec3>();
            n = System.Math.Min(n, MaxMarkers);
            var cols = System.Math.Min(n, MarkerColumns);
            var rows = (n + cols - 1) / cols;
            var w = layout.Width * LotLayout.CellSize;
            var d = layout.Depth * LotLayout.CellSize;
            var x0 = Clamp(anchor.X - (cols - 1) * 0.5f * MarkerSpacing, 0.5f, System.Math.Max(0.5f, w - 0.5f - (cols - 1) * MarkerSpacing));
            var z0 = Clamp(anchor.Z - (rows - 1) * 0.5f * MarkerSpacing, 0.5f, System.Math.Max(0.5f, d - 0.5f - (rows - 1) * MarkerSpacing));
            var list = new Vec3[n];
            for (var i = 0; i < n; i++)
            {
                int c = i % cols, r = i / cols;
                list[i] = new Vec3(Clamp(x0 + c * MarkerSpacing, 0.5f, w - 0.5f), anchor.Y, Clamp(z0 + r * MarkerSpacing, 0.5f, d - 0.5f));
            }
            return list;
        }

        private static float Clamp(float v, float lo, float hi) => v < lo ? lo : v > hi ? hi : v;
    }
}
