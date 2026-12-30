using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Which lot edge a street entry sits on.</summary>
    public enum EntrySide : byte { None = 0, Front = 1, Back = 2, Left = 3, Right = 4 }

    /// <summary>How a 4-connected group of Road cells reaches a street (see <see cref="SiteLanes.AccessOf"/>).</summary>
    public enum SiteAccess : byte
    {
        /// <summary>Touches no lot edge: no way out, no lanes (validator error).</summary>
        None = 0,
        /// <summary>Touches the front row: connects to the zoning street only.</summary>
        Front = 1,
        /// <summary>Touches the back edge and/or a side edge but not the front row: connects to a road behind or
        /// beside the lot when one exists in game (rear access). Whether one exists is only known once placed.</summary>
        Rear = 2,
    }

    /// <summary>A node of the site lane graph (lot space, y = 0).</summary>
    public readonly struct SiteNode
    {
        /// <summary>Stable id: a road cell centre uses its cell index (z * Width + x). Street entries (N = Width *
        /// Depth): front edge N + x, back edge N + Width + x, left edge N + 2 * Width + z, right edge
        /// N + 2 * Width + Depth + z.</summary>
        public readonly int Id;
        public readonly Vec3 Position;
        /// <summary>True for a node on a lot edge where the driveway meets a street (dead end in the lane graph:
        /// in game it attaches itself to a road within reach, see the mod's SiteLaneBuilder).</summary>
        public readonly bool IsStreetEntry;
        /// <summary>The lot edge of a street entry (<see cref="EntrySide.None"/> for cell centre nodes).</summary>
        public readonly EntrySide Side;
        public SiteNode(int id, Vec3 position, bool isStreetEntry) : this(id, position, isStreetEntry ? EntrySide.Front : EntrySide.None) { }
        public SiteNode(int id, Vec3 position, EntrySide side) { Id = id; Position = position; IsStreetEntry = side != EntrySide.None; Side = side; }
        public override string ToString() => $"{(IsStreetEntry ? Side + " entry" : "node")} {Id} {Position}";
    }

    /// <summary>A straight two-way drive lane between two nodes (cell centre to cell centre, or front edge to the
    /// centre of a front-row road cell).</summary>
    public readonly struct SiteDriveLane
    {
        public readonly int StartNode, EndNode;
        public readonly Vec3 Start, End;
        public SiteDriveLane(int startNode, int endNode, Vec3 start, Vec3 end) { StartNode = startNode; EndNode = endNode; Start = start; End = end; }
        public override string ToString() => $"lane {StartNode}->{EndNode} {Start}->{End}";
    }

    /// <summary>One parking bay. Bays are perpendicular to the drive lane, side by side: a parking cell holds two
    /// of them, each <see cref="SiteLanes.BayWidth"/> wide along the aisle edge.</summary>
    public readonly struct ParkingSpot
    {
        /// <summary>Cell index of the parking cell and of the road cell it is served from.</summary>
        public readonly int ParkingCell, RoadCell;
        /// <summary>True when the serving road only reaches the back or a side edge (<see cref="SiteAccess.Rear"/>):
        /// the spot works in game only if a road runs there.</summary>
        public readonly bool RearAccess;
        /// <summary>0 or 1: which half of the cell edge.</summary>
        public readonly int Bay;
        /// <summary>Centre of the stall (lot space, y = 0).</summary>
        public readonly Vec3 Center;
        /// <summary>Unit vector from the stall towards the road it faces (the aisle).</summary>
        public readonly Vec3 Facing;
        /// <summary>The bay's segment of the aisle edge, ordered so that the stall lies to the RIGHT of
        /// AisleA -> AisleB (Right(v) = (v.z, -v.x), the game's convention for parking-lane slots).</summary>
        public readonly Vec3 AisleA, AisleB;

        public ParkingSpot(int parkingCell, int roadCell, int bay, Vec3 center, Vec3 facing, Vec3 aisleA, Vec3 aisleB, bool rearAccess = false)
        {
            ParkingCell = parkingCell; RoadCell = roadCell; Bay = bay; Center = center; Facing = facing; AisleA = aisleA; AisleB = aisleB; RearAccess = rearAccess;
        }
    }

    /// <summary>The planned driveway network and parking bays of a lot (see <see cref="SiteLanes.Plan"/>).</summary>
    public sealed class SitePlan
    {
        public static readonly SitePlan Empty = new SitePlan(Array.Empty<SiteNode>(), Array.Empty<SiteDriveLane>(), Array.Empty<ParkingSpot>(),
            Array.Empty<byte>(), Array.Empty<sbyte>());

        public IReadOnlyList<SiteNode> Nodes { get; }
        public IReadOnlyList<SiteDriveLane> Lanes { get; }
        public IReadOnlyList<ParkingSpot> Spots { get; }
        /// <summary>Per cell (row-major): bit mask of drive connections of a USED road cell, bits in
        /// <see cref="LayoutGrid"/> order (1 = -x, 2 = +x, 4 = -z, 8 = +z), including the
        /// direction of a street entry on a lot edge (4 for front-access front-row cells; 8 / 1 / 2 for rear-access
        /// cells on the back / left / right edge). 0 for any other cell and for road groups touching no lot edge.</summary>
        public IReadOnlyList<byte> RoadConnections { get; }
        /// <summary>Per cell: for a served parking cell the direction index (0 -x, 1 +x, 2 -z, 3 +z) of the road it
        /// faces, else -1.</summary>
        public IReadOnlyList<sbyte> ParkingFacing { get; }
        /// <summary>Per cell: for a <see cref="CellFunction.ServiceBay"/> cell next to a used road cell the direction
        /// index of the road it faces (same rule as <see cref="ParkingFacing"/>), else -1. Empty for the
        /// <see cref="Empty"/> plan. Slots are planned from it by <see cref="ServiceBays"/>.</summary>
        public IReadOnlyList<sbyte> BayFacing { get; }

        public bool HasLanes => Lanes.Count > 0;
        public int ParkingSpotCount => Spots.Count;
        public int StreetEntryCount { get { var n = 0; foreach (var x in Nodes) if (x.IsStreetEntry) n++; return n; } }
        /// <summary>Entries on the back or a side edge (rear access).</summary>
        public int RearEntryCount { get { var n = 0; foreach (var x in Nodes) if (x.IsStreetEntry && x.Side != EntrySide.Front) n++; return n; } }
        /// <summary>Spots served by a rear-access road (they need a road behind / beside the lot in game).</summary>
        public int RearAccessSpotCount { get { var n = 0; foreach (var x in Spots) if (x.RearAccess) n++; return n; } }
        public bool HasRearAccess => RearEntryCount > 0;
        /// <summary>True when a street entry sits on that lot edge. The game only lets a building's sub-net attach
        /// to a road across its back or side edge when the building prefab allows access there (BuildingData
        /// Back/Left/RightAccess, Net/ReferencesSystem.AllowConnection + ValidateConnection), so the mod derives
        /// the prefab's access type from these.</summary>
        public bool HasEntryOn(EntrySide side) { foreach (var x in Nodes) if (x.IsStreetEntry && x.Side == side) return true; return false; }

        internal SitePlan(IReadOnlyList<SiteNode> nodes, IReadOnlyList<SiteDriveLane> lanes, IReadOnlyList<ParkingSpot> spots, IReadOnlyList<byte> roads, IReadOnlyList<sbyte> facing,
            IReadOnlyList<sbyte>? bayFacing = null)
        {
            Nodes = nodes; Lanes = lanes; Spots = spots; RoadConnections = roads; ParkingFacing = facing; BayFacing = bayFacing ?? Array.Empty<sbyte>();
        }

        /// <summary>Facing of cell i for a served service bay, -1 otherwise (also for plans without bays).</summary>
        public int BayFacingAt(int i) => i >= 0 && i < BayFacing.Count ? BayFacing[i] : -1;
    }

    /// <summary>Turns Road and Parking cells into a lane graph and parking bays, in lot space (X along the frontage,
    /// Z from the street at z = 0, metres, y = 0). Pure and deterministic (fixed iteration order, no hashing).
    /// <para>Rules (Citystate-Metropolis style, original implementation):</para>
    /// <list type="bullet">
    /// <item>A road group that touches the front row connects to the zoning street there, and only there (front
    /// access): a group reaching both the front and the back gets no rear entry, so the lot never becomes a
    /// cut-through between two streets.</item>
    /// <item>A road group that does not touch the front row but touches the back edge or a side edge gets a street
    /// entry on each such edge cell (rear access: back-row cells on the back edge, first/last column cells on the
    /// left/right edge). In game the entry attaches to a road there if one exists; otherwise the mod makes its
    /// parking decorative. A group touching no edge is a validator error and gets no lanes.</item>
    /// <item>Every used road cell has a node at its centre; 4-adjacent used road cells are joined by a straight
    /// two-way lane between their centres (corners and T-junctions meet at the shared centre node). Each front-row
    /// road cell gets a lane from a street-entry node on the front edge (x + 0.5) * 8, z = 0 to its centre.</item>
    /// <item>A Parking cell next to a used road cell becomes TWO side-by-side bays, perpendicular to the aisle, both
    /// facing that road ("2 parallel spots": the two bays are parallel to each other. True kerbside parallel parking
    /// would not fit two cars in an 8 m cell: a parallel stall is ~6 m long). If several roads touch the cell, the
    /// one nearest to the street through the network wins, then the lower z, then the direction order -x, +x, -z, +z.</item>
    /// </list></summary>
    public static class SiteLanes
    {
        public const float BayWidth = LotLayout.CellSize / 2f; // 4 m: two bays per 8 m cell edge
        /// <summary>Stall depth used for the spot centre (a car is ~4.5-5 m; the rest of the cell is buffer).</summary>
        public const float StallDepth = 5.5f;

        public static SitePlan Plan(LotLayout layout)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            int w = layout.Width, d = layout.Depth, n = w * d;
            if (layout.Count(CellFunction.Road) == 0) return SitePlan.Empty;

            // Road groups and their access; used cells = groups with front or rear access. Network distance from
            // the group's entries (multi-source BFS from its edge cells).
            var access = new SiteAccess[n];
            var dist = new int[n];
            for (var i = 0; i < n; i++) dist[i] = -1;
            var queue = new Queue<int>();
            foreach (var group in LayoutGrid.Components(layout, c => c == CellFunction.Road))
            {
                var a = AccessOf(layout, group);
                if (a == SiteAccess.None) continue;
                foreach (var i in group)
                {
                    access[i] = a;
                    if (Entries(layout, i, a) == 0) continue;
                    dist[i] = 0;
                    queue.Enqueue(i);
                }
            }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int cx = i % w, cz = i / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = cx + LayoutGrid.Dx[k], nz = cz + LayoutGrid.Dz[k];
                    if (!layout.InBounds(nx, nz) || layout[nx, nz] != CellFunction.Road) continue;
                    var j = nz * w + nx;
                    if (dist[j] >= 0) continue;
                    dist[j] = dist[i] + 1;
                    queue.Enqueue(j);
                }
            }

            var nodes = new List<SiteNode>();
            var lanes = new List<SiteDriveLane>();
            var roads = new byte[n];
            for (var i = 0; i < n; i++)
            {
                if (dist[i] < 0) continue;
                int x = i % w, z = i / w;
                var c = Center(x, z);
                var mask = Entries(layout, i, access[i]);
                for (var k = 0; k < 4; k++)
                {
                    if ((mask & (1 << k)) == 0) continue;
                    var entry = new SiteNode(EntryId(w, d, x, z, k), EdgePoint(w, d, x, z, k), SideOf(k));
                    nodes.Add(entry);
                    lanes.Add(new SiteDriveLane(entry.Id, i, entry.Position, c));
                    roads[i] |= (byte)(1 << k);
                }
                nodes.Add(new SiteNode(i, c, false));
                for (var k = 0; k < 4; k++)
                {
                    int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                    if (!layout.InBounds(nx, nz)) continue;
                    var j = nz * w + nx;
                    if (dist[j] < 0) continue;
                    roads[i] |= (byte)(1 << k);
                    if (k == 1 || k == 3) lanes.Add(new SiteDriveLane(i, j, c, Center(nx, nz))); // each pair once: towards +x / +z
                }
            }

            var spots = new List<ParkingSpot>();
            var facing = new sbyte[n];
            var bayFacing = new sbyte[n];
            for (var i = 0; i < n; i++)
            {
                facing[i] = -1;
                bayFacing[i] = -1;
                var fn = layout[i % w, i / w];
                if (fn != CellFunction.Parking && fn != CellFunction.ServiceBay) continue;
                int x = i % w, z = i / w;
                int best = -1, bestRoad = -1;
                for (var k = 0; k < 4; k++)
                {
                    int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                    if (!layout.InBounds(nx, nz)) continue;
                    var j = nz * w + nx;
                    if (dist[j] < 0) continue;
                    if (best < 0 || dist[j] < dist[bestRoad] || (dist[j] == dist[bestRoad] && nz < bestRoad / w))
                    {
                        best = k; bestRoad = j;
                    }
                }
                if (best < 0) continue;
                if (fn == CellFunction.ServiceBay) { bayFacing[i] = (sbyte)best; continue; }
                facing[i] = (sbyte)best;
                AddBays(spots, i, bestRoad, x, z, best, access[bestRoad] == SiteAccess.Rear);
            }
            return new SitePlan(nodes, lanes, spots, roads, facing, bayFacing);
        }

        public static Vec3 Center(int x, int z) => new Vec3((x + 0.5f) * LotLayout.CellSize, 0f, (z + 0.5f) * LotLayout.CellSize);

        /// <summary>Unit vector of LayoutGrid direction k (0 -x, 1 +x, 2 -z, 3 +z).</summary>
        public static Vec3 Direction(int k) => new Vec3(LayoutGrid.Dx[k], 0f, LayoutGrid.Dz[k]);

        /// <summary>Access of one 4-connected Road group (cell indices): Front if a cell is in the front row, else
        /// Rear if a cell lies on the back edge or a side edge, else None. Shared by the validator.</summary>
        public static SiteAccess AccessOf(LotLayout layout, IEnumerable<int> group)
        {
            int w = layout.Width, d = layout.Depth;
            var rear = false;
            foreach (var i in group)
            {
                int x = i % w, z = i / w;
                if (z == 0) return SiteAccess.Front;
                if (z == d - 1 || x == 0 || x == w - 1) rear = true;
            }
            return rear ? SiteAccess.Rear : SiteAccess.None;
        }

        /// <summary>Street entry directions of road cell i (bits in LayoutGrid order: 1 -x/left edge, 2 +x/right
        /// edge, 4 -z/front edge, 8 +z/back edge) for a group with the given access.</summary>
        private static int Entries(LotLayout layout, int i, SiteAccess a)
        {
            int w = layout.Width, d = layout.Depth, x = i % w, z = i / w;
            if (a == SiteAccess.Front) return z == 0 ? 4 : 0;
            if (a != SiteAccess.Rear) return 0;
            var m = 0;
            if (z == d - 1) m |= 8;
            if (x == 0) m |= 1;
            if (x == w - 1) m |= 2;
            return m;
        }

        private static EntrySide SideOf(int k) => k == 0 ? EntrySide.Left : k == 1 ? EntrySide.Right : k == 2 ? EntrySide.Front : EntrySide.Back;

        private static int EntryId(int w, int d, int x, int z, int k)
        {
            var n = w * d;
            switch (k)
            {
                case 2: return n + x;
                case 3: return n + w + x;
                case 0: return n + 2 * w + z;
                default: return n + 2 * w + d + z;
            }
        }

        /// <summary>Middle of the lot-edge side k of cell (x, z).</summary>
        private static Vec3 EdgePoint(int w, int d, int x, int z, int k)
        {
            const float s = LotLayout.CellSize;
            var c = Center(x, z);
            switch (k)
            {
                case 2: return new Vec3(c.X, 0f, 0f);
                case 3: return new Vec3(c.X, 0f, d * s);
                case 0: return new Vec3(0f, 0f, c.Z);
                default: return new Vec3(w * s, 0f, c.Z);
            }
        }

        private static void AddBays(List<ParkingSpot> spots, int cell, int roadCell, int x, int z, int k, bool rear)
        {
            const float s = LotLayout.CellSize;
            var face = Direction(k);           // towards the road
            var into = -face;                  // from the aisle edge into the parking cell
            var c = Center(x, z);
            var edgeMid = c + face * (s * 0.5f);
            // Edge direction with the stall on its right: Right(t) = (t.z, -t.x) = into  =>  t = (-into.z, 0, into.x).
            var t = new Vec3(-into.Z, 0f, into.X);
            for (var b = 0; b < 2; b++)
            {
                var a = edgeMid + t * (-s * 0.5f + b * BayWidth);
                var e = a + t * BayWidth;
                var mid = (a + e) * 0.5f;
                spots.Add(new ParkingSpot(cell, roadCell, b, mid + into * (StallDepth * 0.5f), face, a, e, rear));
            }
        }
    }
}
