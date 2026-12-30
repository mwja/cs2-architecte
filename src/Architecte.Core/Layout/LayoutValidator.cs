using System;
using System.Collections.Generic;
using Architecte.Core.Config;

namespace Architecte.Core.Layout
{
    public enum LayoutIssueSeverity : byte { Warning = 0, Error = 1 }

    /// <summary>Kinds of layout problems. Stable numbering (the UI may map them to localised strings).</summary>
    public enum LayoutIssueKind : byte
    {
        // ---- errors: the building cannot be generated sensibly ----
        /// <summary>Lot size outside 1..<see cref="LotLayout.MaxWidth"/> x 1..<see cref="LotLayout.MaxDepth"/>.</summary>
        InvalidSize = 0,
        /// <summary>Cell array length does not match Width x Depth.</summary>
        CellCountMismatch = 1,
        /// <summary>A cell value that is not a defined <see cref="CellFunction"/>.</summary>
        UnknownCellFunction = 2,
        /// <summary>No Building cell at all.</summary>
        NoBuilding = 3,
        /// <summary>Building cells form more than one 4-connected group (reported once per extra group).</summary>
        BuildingDisconnected = 4,
        /// <summary>No Building cell in the front row (z = 0): the building would not face the road.</summary>
        BuildingNotAtFront = 5,
        /// <summary>A Parking cell that cars cannot reach: its open-space region does not touch the front row.</summary>
        ParkingUnreachable = 6,
        /// <summary>Road cells exist and this 4-connected road group touches no lot edge (front row, back edge or a
        /// side edge): no way to any street.</summary>
        RoadNotConnected = 7,
        /// <summary>Road cells exist and this Parking cell has no Road cell on any of its four sides.</summary>
        ParkingNotAdjacentToRoad = 8,

        // ---- warnings: generated, but probably not what the player wants ----
        /// <summary>Empty cells remain (rendered as plain ground; auto/partial-manual fills them).</summary>
        EmptyCells = 20,
        /// <summary>A courtyard group is not enclosed by building on at least half of its perimeter.</summary>
        CourtyardNotEnclosed = 21,
        /// <summary>A plaza (public space) that cannot be reached from the street without walking through the building.</summary>
        PlazaNotPublic = 22,
        /// <summary>Parking cells but no Road cell: the parking is plain paving, no parking spots in game.</summary>
        ParkingWithoutRoad = 23,
        /// <summary>Underground parking mode, but the layout has Parking cells: they are built as open space
        /// (<see cref="ParkingModes.ReplacementFor"/>), no surface spots.</summary>
        ParkingIgnoredUnderground = 24,
        /// <summary>A road group reaches only the back or a side edge (<see cref="SiteAccess.Rear"/>): it works only
        /// where a road runs behind / beside the lot in game; otherwise its parking stays empty.</summary>
        RoadRearAccess = 25,
        /// <summary>A group of <see cref="CellFunction.ServiceBay"/> cells with no Road cell next to any of them: no
        /// vehicle can park there (it counts no vehicles).</summary>
        ServiceBayWithoutRoad = 26,
    }

    public sealed class LayoutIssue
    {
        public LayoutIssueKind Kind { get; }
        public LayoutIssueSeverity Severity { get; }
        public string Message { get; }
        /// <summary>A representative cell (x, z), or (-1, -1) for whole-lot issues.</summary>
        public int CellX { get; }
        public int CellZ { get; }
        public bool HasCell => CellX >= 0 && CellZ >= 0;

        public LayoutIssue(LayoutIssueKind kind, LayoutIssueSeverity severity, string message, int cellX = -1, int cellZ = -1)
        {
            Kind = kind; Severity = severity; Message = message; CellX = cellX; CellZ = cellZ;
        }

        public override string ToString() => HasCell ? $"{Severity} {Kind} at ({CellX},{CellZ}): {Message}" : $"{Severity} {Kind}: {Message}";
    }

    /// <summary>Checks a lot layout against the layout rules. Rules (shared with <see cref="AutoLayoutGenerator"/>):
    /// <list type="bullet">
    /// <item>ERROR: at least one Building cell; all Building cells 4-connected; at least one Building cell in the
    /// front row (z = 0).</item>
    /// <item>"Open region" = a 4-connected group of non-Building cells. A region touching the front row is
    /// street-accessible. A region that doesn't is still reachable on foot through the building (a back door);
    /// with a valid building every region touches the building, so no region is ever truly sealed. What
    /// matters is the function: ERROR when a Parking cell lies in a region not touching the front row (no
    /// car access); WARNING when a Plaza does (a plaza is public space).</item>
    /// <item>Courtyard enclosure (WARNING): for each 4-connected group of Courtyard cells, count its perimeter
    /// edges (cell sides facing a non-Courtyard cell or the lot boundary). At least half of these edges must
    /// face Building cells. A full ring scores 100 %, a U open at the rear 75 %, a strip behind a full-width
    /// block about 33 % (that should be a Garden instead).</item>
    /// <item>WARNING: remaining Empty cells.</item>
    /// <item>Road cells (Citystate-style driveways). A layout WITHOUT any Road cell keeps the original rules (parking
    /// is paved ground reached through open cells; WARNING <see cref="LayoutIssueKind.ParkingWithoutRoad"/> says it
    /// gets no parking spots). Once any Road cell exists: ERROR when a 4-connected road group touches no lot edge
    /// (no way to any street), WARNING <see cref="LayoutIssueKind.RoadRearAccess"/> when it touches the back or a
    /// side edge but not the front row (rear access: needs a road there in game, <see cref="SiteLanes"/>), ERROR when a Parking cell has no Road cell on one of its four sides
    /// (reported once per group of such cells); the open-region parking reachability rule is then replaced by
    /// these two.</item>
    /// </list></summary>
    public static class LayoutValidator
    {
        /// <summary>Minimum share of a courtyard group's perimeter edges that must face Building cells.</summary>
        public const float CourtyardMinEnclosure = 0.5f;

        public static bool HasErrors(IReadOnlyList<LayoutIssue> issues)
        {
            foreach (var i in issues) if (i.Severity == LayoutIssueSeverity.Error) return true;
            return false;
        }

        /// <summary>Validate a raw cell array (e.g. from a config), including size and count checks.</summary>
        public static List<LayoutIssue> Validate(int width, int depth, IReadOnlyList<CellFunction>? cells)
        {
            var issues = new List<LayoutIssue>();
            if (width < LotLayout.MinSize || width > LotLayout.MaxWidth || depth < LotLayout.MinSize || depth > LotLayout.MaxDepth)
            {
                issues.Add(new LayoutIssue(LayoutIssueKind.InvalidSize, LayoutIssueSeverity.Error,
                    $"Lot size {width}x{depth} is outside 1..{LotLayout.MaxWidth} x 1..{LotLayout.MaxDepth}."));
                return issues;
            }
            if (cells == null || cells.Count != width * depth)
            {
                issues.Add(new LayoutIssue(LayoutIssueKind.CellCountMismatch, LayoutIssueSeverity.Error,
                    $"Expected {width * depth} cells, got {(cells == null ? 0 : cells.Count)}."));
                return issues;
            }
            for (var i = 0; i < cells.Count; i++)
            {
                if (!IsDefined(cells[i]))
                {
                    issues.Add(new LayoutIssue(LayoutIssueKind.UnknownCellFunction, LayoutIssueSeverity.Error,
                        $"Unknown cell function value {(byte)cells[i]}.", i % width, i / width));
                    return issues;
                }
            }
            issues.AddRange(Validate(new LotLayout(width, depth, cells)));
            return issues;
        }

        public static bool IsDefined(CellFunction f) => f >= CellFunction.Empty && f <= CellFunctionExtensions.MaxDefined;

        /// <summary>Validate for a parking mode. Surface = <see cref="Validate(LotLayout)"/>. Underground: Parking cells are
        /// checked as the open space the generator builds instead (<see cref="ParkingModes.ReplaceParking"/>), with one
        /// <see cref="LayoutIssueKind.ParkingIgnoredUnderground"/> warning; no surface-parking rule applies.</summary>
        public static List<LayoutIssue> Validate(LotLayout layout, ParkingMode mode, ZoneKind zone)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            if (mode == ParkingMode.Surface || layout.Count(CellFunction.Parking) == 0) return Validate(layout);
            var first = Array.IndexOf(layout.ToArray(), CellFunction.Parking);
            var converted = layout.Clone();
            ParkingModes.ReplaceParking(converted, zone);
            var issues = Validate(converted);
            issues.Add(new LayoutIssue(LayoutIssueKind.ParkingIgnoredUnderground, LayoutIssueSeverity.Warning,
                ParkingModes.IgnoredParkingMessage, first % layout.Width, first / layout.Width));
            return issues;
        }

        public static List<LayoutIssue> Validate(LotLayout layout)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var issues = new List<LayoutIssue>();
            int w = layout.Width, d = layout.Depth;

            // --- building rules ---
            var buildingComponents = LayoutGrid.Components(layout, c => c == CellFunction.Building);
            if (buildingComponents.Count == 0)
            {
                issues.Add(new LayoutIssue(LayoutIssueKind.NoBuilding, LayoutIssueSeverity.Error, "The lot has no Building cell."));
            }
            else
            {
                for (var i = 1; i < buildingComponents.Count; i++)
                {
                    var c = buildingComponents[i][0];
                    issues.Add(new LayoutIssue(LayoutIssueKind.BuildingDisconnected, LayoutIssueSeverity.Error,
                        "Building cells must form one connected group (share edges).", c % w, c / w));
                }
                var atFront = false;
                for (var x = 0; x < w; x++) if (layout[x, 0] == CellFunction.Building) { atFront = true; break; }
                if (!atFront)
                {
                    var c = buildingComponents[0][0];
                    issues.Add(new LayoutIssue(LayoutIssueKind.BuildingNotAtFront, LayoutIssueSeverity.Error,
                        "At least one Building cell must be in the front row (next to the road).", c % w, c / w));
                }
            }

            var hasRoad = layout.Count(CellFunction.Road) > 0;

            // --- open-space rules ---
            foreach (var region in LayoutGrid.Components(layout, c => c != CellFunction.Building))
            {
                var touchesFront = false;
                foreach (var i in region) if (i < w) { touchesFront = true; break; }
                if (touchesFront) continue;
                int parking = -1, plaza = -1;
                foreach (var i in region)
                {
                    var f = layout[i % w, i / w];
                    if (f == CellFunction.Parking && parking < 0) parking = i;
                    if (f == CellFunction.Plaza && plaza < 0) plaza = i;
                }
                if (parking >= 0 && !hasRoad)
                    issues.Add(new LayoutIssue(LayoutIssueKind.ParkingUnreachable, LayoutIssueSeverity.Error,
                        "Parking is cut off from the road: connect it to the front row with open cells (e.g. a driveway).", parking % w, parking / w));
                if (plaza >= 0)
                    issues.Add(new LayoutIssue(LayoutIssueKind.PlazaNotPublic, LayoutIssueSeverity.Warning,
                        "This plaza can only be reached through the building; consider a Courtyard or Garden.", plaza % w, plaza / w));
            }

            AddRoadIssues(layout, hasRoad, issues);

            foreach (var group in LayoutGrid.Components(layout, c => c == CellFunction.ServiceBay))
            {
                var served = false;
                foreach (var i in group) if (TouchesRoad(layout, i % w, i / w)) { served = true; break; }
                if (served) continue;
                issues.Add(new LayoutIssue(LayoutIssueKind.ServiceBayWithoutRoad, LayoutIssueSeverity.Warning,
                    ServiceBayWithoutRoadMessage, group[0] % w, group[0] / w));
            }

            foreach (var group in LayoutGrid.Components(layout, c => c == CellFunction.Courtyard))
            {
                if (!IsEnclosedCourtyard(layout, group))
                {
                    var c = group[0];
                    issues.Add(new LayoutIssue(LayoutIssueKind.CourtyardNotEnclosed, LayoutIssueSeverity.Warning,
                        "Courtyard is not enclosed by the building on at least half of its sides; consider a Garden.", c % w, c / w));
                }
            }

            var empty = layout.Count(CellFunction.Empty);
            if (empty > 0)
            {
                var first = Array.IndexOf(layout.ToArray(), CellFunction.Empty);
                issues.Add(new LayoutIssue(LayoutIssueKind.EmptyCells, LayoutIssueSeverity.Warning,
                    $"{empty} cell(s) are unassigned and will be plain ground.", first % w, first / w));
            }
            return issues;
        }

        public const string ServiceBayWithoutRoadMessage = "Service bays need a Road cell next to them (connected to the street): service vehicles park facing it.";

        public const string RearAccessMessage = "Rear access: this road reaches only the back or side of the lot. Its parking works where a road runs there in game; otherwise the parking stays empty.";

        private static void AddRoadIssues(LotLayout layout, bool hasRoad, List<LayoutIssue> issues)
        {
            int w = layout.Width;
            if (!hasRoad)
            {
                var n = layout.Count(CellFunction.Parking);
                if (n > 0)
                {
                    var first = Array.IndexOf(layout.ToArray(), CellFunction.Parking);
                    issues.Add(new LayoutIssue(LayoutIssueKind.ParkingWithoutRoad, LayoutIssueSeverity.Warning,
                        "Parking without a road is just paving: paint Road cells from the street to it to get parking spots.", first % w, first / w));
                }
                return;
            }
            foreach (var road in LayoutGrid.Components(layout, c => c == CellFunction.Road))
            {
                var access = SiteLanes.AccessOf(layout, road);
                if (access == SiteAccess.Front) continue;
                if (access == SiteAccess.Rear)
                {
                    issues.Add(new LayoutIssue(LayoutIssueKind.RoadRearAccess, LayoutIssueSeverity.Warning, RearAccessMessage, road[0] % w, road[0] / w));
                    continue;
                }
                issues.Add(new LayoutIssue(LayoutIssueKind.RoadNotConnected, LayoutIssueSeverity.Error,
                    "This road does not reach a street: connect it to the front row, or to the back or side edge of the lot for a road behind it.", road[0] % w, road[0] / w));
            }
            foreach (var group in LayoutGrid.Components(layout, c => c == CellFunction.Parking))
            {
                foreach (var i in group)
                {
                    if (TouchesRoad(layout, i % w, i / w)) continue;
                    issues.Add(new LayoutIssue(LayoutIssueKind.ParkingNotAdjacentToRoad, LayoutIssueSeverity.Error,
                        "Parking must be next to a Road cell (cars park facing the road).", i % w, i / w));
                    break; // once per group
                }
            }
        }

        /// <summary>True if one of the four neighbours of (x, z) is a Road cell.</summary>
        public static bool TouchesRoad(LotLayout layout, int x, int z)
        {
            for (var k = 0; k < 4; k++)
            {
                int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                if (layout.InBounds(nx, nz) && layout[nx, nz] == CellFunction.Road) return true;
            }
            return false;
        }

        /// <summary>Share (0..1) of a cell group's perimeter edges that face Building cells.</summary>
        public static float Enclosure(LotLayout layout, IReadOnlyList<int> group)
        {
            CountPerimeter(layout, group, out var edges, out var built);
            return edges == 0 ? 0f : (float)built / edges;
        }

        internal static bool IsEnclosedCourtyard(LotLayout layout, IReadOnlyList<int> group)
        {
            // Integer comparison avoids float rounding at exactly 50 %.
            CountPerimeter(layout, group, out var edges, out var built);
            return edges > 0 && built * 2 >= edges;
        }

        private static void CountPerimeter(LotLayout layout, IReadOnlyList<int> group, out int edges, out int built)
        {
            int w = layout.Width;
            var set = new HashSet<int>(group);
            edges = 0; built = 0;
            foreach (var i in group)
            {
                int x = i % w, z = i / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                    if (layout.InBounds(nx, nz) && set.Contains(nz * w + nx)) continue;
                    edges++;
                    if (layout.InBounds(nx, nz) && layout[nx, nz] == CellFunction.Building) built++;
                }
            }
        }
    }

    /// <summary>Grid helpers shared by the layout code. Cell index = z * Width + x.</summary>
    internal static class LayoutGrid
    {
        // Order: -x, +x, -z, +z. Fixed order keeps BFS results deterministic.
        public static readonly int[] Dx = { -1, 1, 0, 0 };
        public static readonly int[] Dz = { 0, 0, -1, 1 };

        /// <summary>4-connected components of cells matching the predicate, each sorted ascending by index;
        /// components ordered by their smallest index.</summary>
        public static List<List<int>> Components(LotLayout layout, Func<CellFunction, bool> match)
        {
            int w = layout.Width, d = layout.Depth, n = w * d;
            var seen = new bool[n];
            var result = new List<List<int>>();
            var queue = new Queue<int>();
            for (var start = 0; start < n; start++)
            {
                if (seen[start] || !match(layout[start % w, start / w])) continue;
                var comp = new List<int>();
                seen[start] = true;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    var i = queue.Dequeue();
                    comp.Add(i);
                    int x = i % w, z = i / w;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + Dx[k], nz = z + Dz[k];
                        if (!layout.InBounds(nx, nz)) continue;
                        var j = nz * w + nx;
                        if (seen[j] || !match(layout[nx, nz])) continue;
                        seen[j] = true;
                        queue.Enqueue(j);
                    }
                }
                comp.Sort();
                result.Add(comp);
            }
            return result;
        }

        /// <summary>Shortest 4-connected path (BFS, deterministic neighbour order) from any source cell to any
        /// target cell, stepping only on cells where passable(index) is true (sources/targets always allowed).
        /// Returns the path cells excluding the source but including the target (last), or null if none.</summary>
        public static List<int>? ShortestPath(int w, int d, ICollection<int> sources, Func<int, bool> isTarget, Func<int, bool> passable)
        {
            var n = w * d;
            var prev = new int[n];
            for (var i = 0; i < n; i++) prev[i] = -2;
            var queue = new Queue<int>();
            var sorted = new List<int>(sources);
            sorted.Sort();
            foreach (var s in sorted) { prev[s] = -1; queue.Enqueue(s); }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int x = i % w, z = i / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = x + Dx[k], nz = z + Dz[k];
                    if (nx < 0 || nz < 0 || nx >= w || nz >= d) continue;
                    var j = nz * w + nx;
                    if (prev[j] != -2) continue;
                    if (isTarget(j))
                    {
                        var path = new List<int>();
                        for (var c = i; prev[c] != -1; c = prev[c]) path.Add(c);
                        path.Reverse();
                        path.Add(j);
                        return path;
                    }
                    if (!passable(j)) continue;
                    prev[j] = i;
                    queue.Enqueue(j);
                }
            }
            return null;
        }
    }
}
