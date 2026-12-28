using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>A node of the site lane graph (lot space, y = 0).</summary>
    public readonly struct SiteNode
    {
        /// <summary>Stable id: a road cell centre uses its cell index (z * Width + x); a street entry on the front
        /// edge uses Width * Depth + x.</summary>
        public readonly int Id;
        public readonly Vec3 Position;
        /// <summary>True for the node on the front lot edge (z = 0) where the driveway meets the street.</summary>
        public readonly bool IsStreetEntry;
        public SiteNode(int id, Vec3 position, bool isStreetEntry) { Id = id; Position = position; IsStreetEntry = isStreetEntry; }
        public override string ToString() => $"{(IsStreetEntry ? "entry" : "node")} {Id} {Position}";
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
        /// <summary>0 or 1: which half of the cell edge.</summary>
        public readonly int Bay;
        /// <summary>Centre of the stall (lot space, y = 0).</summary>
        public readonly Vec3 Center;
        /// <summary>Unit vector from the stall towards the road it faces (the aisle).</summary>
        public readonly Vec3 Facing;
        /// <summary>The bay's segment of the aisle edge, ordered so that the stall lies to the RIGHT of
        /// AisleA -> AisleB (Right(v) = (v.z, -v.x), the game's convention for parking-lane slots).</summary>
        public readonly Vec3 AisleA, AisleB;

        public ParkingSpot(int parkingCell, int roadCell, int bay, Vec3 center, Vec3 facing, Vec3 aisleA, Vec3 aisleB)
        {
            ParkingCell = parkingCell; RoadCell = roadCell; Bay = bay; Center = center; Facing = facing; AisleA = aisleA; AisleB = aisleB;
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
        /// <see cref="LayoutGrid"/> order (1 = -x, 2 = +x, 4 = -z (towards the street; set for front-row road
        /// cells), 8 = +z). 0 for any other cell and for road cells cut off from the street.</summary>
        public IReadOnlyList<byte> RoadConnections { get; }
        /// <summary>Per cell: for a served parking cell the direction index (0 -x, 1 +x, 2 -z, 3 +z) of the road it
        /// faces, else -1.</summary>
        public IReadOnlyList<sbyte> ParkingFacing { get; }

        public bool HasLanes => Lanes.Count > 0;
        public int ParkingSpotCount => Spots.Count;
        public int StreetEntryCount { get { var n = 0; foreach (var x in Nodes) if (x.IsStreetEntry) n++; return n; } }

        internal SitePlan(IReadOnlyList<SiteNode> nodes, IReadOnlyList<SiteDriveLane> lanes, IReadOnlyList<ParkingSpot> spots, IReadOnlyList<byte> roads, IReadOnlyList<sbyte> facing)
        {
            Nodes = nodes; Lanes = lanes; Spots = spots; RoadConnections = roads; ParkingFacing = facing;
        }
    }

    /// <summary>Turns Road and Parking cells into a lane graph and parking bays, in lot space (X along the frontage,
    /// Z from the street at z = 0, metres, y = 0). Pure and deterministic (fixed iteration order, no hashing).
    /// <para>Rules (Citystate-Metropolis style, original implementation):</para>
    /// <list type="bullet">
    /// <item>Only road groups that touch the front row are used (the others are validator errors and get no lanes,
    /// so nothing in game is ever an unreachable island).</item>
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

            // Used road cells = road groups touching the front row; network distance from the street (BFS).
            var dist = new int[n];
            for (var i = 0; i < n; i++) dist[i] = -1;
            var queue = new Queue<int>();
            for (var x = 0; x < w; x++)
                if (layout[x, 0] == CellFunction.Road) { dist[x] = 0; queue.Enqueue(x); }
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
                if (z == 0)
                {
                    var entry = new SiteNode(n + x, new Vec3(c.X, 0f, 0f), true);
                    nodes.Add(entry);
                    lanes.Add(new SiteDriveLane(entry.Id, i, entry.Position, c));
                    roads[i] |= 4;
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
            for (var i = 0; i < n; i++)
            {
                facing[i] = -1;
                if (layout[i % w, i / w] != CellFunction.Parking) continue;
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
                facing[i] = (sbyte)best;
                AddBays(spots, i, bestRoad, x, z, best);
            }
            return new SitePlan(nodes, lanes, spots, roads, facing);
        }

        public static Vec3 Center(int x, int z) => new Vec3((x + 0.5f) * LotLayout.CellSize, 0f, (z + 0.5f) * LotLayout.CellSize);

        /// <summary>Unit vector of LayoutGrid direction k (0 -x, 1 +x, 2 -z, 3 +z).</summary>
        public static Vec3 Direction(int k) => new Vec3(LayoutGrid.Dx[k], 0f, LayoutGrid.Dz[k]);

        private static void AddBays(List<ParkingSpot> spots, int cell, int roadCell, int x, int z, int k)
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
                spots.Add(new ParkingSpot(cell, roadCell, b, mid + into * (StallDepth * 0.5f), face, a, e));
            }
        }
    }
}
