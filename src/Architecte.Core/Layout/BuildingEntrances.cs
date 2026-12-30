using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>What an entrance's facade looks out on (best first).</summary>
    public enum EntranceFacing : byte
    {
        /// <summary>The street: a front-row Building cell's front edge.</summary>
        Street = 0,
        /// <summary>Open ground reachable from the street on foot (plaza, walkway, garden, courtyard, empty).</summary>
        Open = 1,
        /// <summary>A driveway (Road cell connected to the street; its invisible path has pavements).</summary>
        Driveway = 2,
        /// <summary>A Parking cell (last resort).</summary>
        Parking = 3,
    }

    /// <summary>One door: where citizens walk into (and come out of) the building.</summary>
    public readonly struct Entrance
    {
        /// <summary>Lot space (X along the frontage, Z from the street, y = 0), <see cref="BuildingEntrances.DoorInset"/>
        /// behind the facade, inside the Building cell.</summary>
        public readonly Vec3 Position;
        /// <summary>The Building cell (index z * Width + x).</summary>
        public readonly int Cell;
        /// <summary>LayoutGrid direction the facade faces (0 -x, 1 +x, 2 -z towards the street, 3 +z).</summary>
        public readonly int Direction;
        public readonly EntranceFacing Facing;
        /// <summary>Index of the 4-connected group of Building cells ("building cluster") the door belongs to.</summary>
        public readonly int Cluster;

        public Entrance(Vec3 position, int cell, int direction, EntranceFacing facing, int cluster)
        {
            Position = position; Cell = cell; Direction = direction; Facing = facing; Cluster = cluster;
        }

        public override string ToString() => $"door {Position} cell {Cell} dir {Direction} {Facing} cluster {Cluster}";
    }

    /// <summary>Where a building's doors (the game's pedestrian spawn locations) go. Pure and deterministic.
    ///
    /// <para>Why (decompiled Game.dll): a building's pedestrian spawn locations ARE its doors. A trip to the building
    /// ends at one of them (PathfindTargetSeeker.FindTargets adds every pedestrian SpawnLocationElement as an end
    /// target, picking one at random when the query has a random cost, PathfindTargetSeeker.cs:452-493), the citizen
    /// walks from the spawn location's connected lane to the marker and is removed there (ResidentAISystem.ReachTarget,
    /// :2425-2445); citizens leaving the building appear at one. As long as one spawn location is connected, the
    /// public kerbside "front connection" is not used at all (addFrontConnection, :495-507). With a single spawn
    /// location every visitor, resident and worker comes and goes through that one point, so a busy building gets one
    /// big clump there. Each spawn location is hooked to the nearest pedestrian lane within 32 m
    /// (SpawnLocationConnectionSystem.cs:633-666): the sidewalk, or the pavements of our driveway path.</para>
    ///
    /// <para>Rules:</para>
    /// <list type="bullet">
    /// <item>Candidates: the middle of every outer edge of a Building cell that faces the street (front row) or a
    /// non-Building cell that is reachable on foot from the street (4-connected open cells touching the front row:
    /// enclosed courtyards don't count). The door sits <see cref="DoorInset"/> m inside the cell, behind the wall
    /// (styles inset the front wall up to 1.8 m), so citizens vanish inside.</item>
    /// <item>Reach: the door must be within <see cref="MaxStreetDepth"/> m of the street, or within
    /// <see cref="DrivewayReach"/> m of a driveway cell connected to the front street, and nearer to those than to
    /// any rear-access driveway (that one only works when a road runs behind the lot). A door facing a parking bay or
    /// open cell that itself touches a front driveway is reached across that cell (<see cref="DrivewayReach"/> + one
    /// cell): the shop behind a row of bays.</item>
    /// <item>Per building cluster, only the best facing class present is used (street and open ground together,
    /// else driveway, else parking). The first door is the one nearest the cluster's middle (street facing first),
    /// more are added farthest-first, at least <see cref="MinSpacing"/> m apart: one door per two candidate edges,
    /// up to <see cref="MaxPerCluster"/>. When that leaves the facade short of doors, the next class down tops it up
    /// (street/open -> driveway, driveway -> parking; one class only, same spacing).</item>
    /// <item>Clusters take turns (largest first), so every reachable cluster gets a door before any gets a second;
    /// at most <see cref="MaxTotal"/> doors. The first door in the list is the main entrance.</item>
    /// </list></summary>
    public static class BuildingEntrances
    {
        /// <summary>Metres behind the facade line (inside the Building cell).</summary>
        public const float DoorInset = 2f;
        /// <summary>Deepest door (metres from the street) that still counts as reached from the sidewalk.</summary>
        public const float MaxStreetDepth = 16f;
        /// <summary>A door this close to the centre of a front-access driveway cell is reached from its pavements.</summary>
        public const float DrivewayReach = 8f;
        /// <summary>Approximate distance from a lane's centre to its pavement / from the lot edge to the sidewalk.</summary>
        private const float PavementOffset = 2f;
        public const float MinSpacing = 12f;
        public const int MaxPerCluster = 4;
        public const int MaxTotal = 8;

        public static IReadOnlyList<Entrance> Plan(LotLayout layout, SitePlan site)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            site ??= SitePlan.Empty;
            int w = layout.Width, d = layout.Depth, n = w * d;

            // Driveways with lanes: front access (reached from the street) and rear access (dead unless a road runs
            // behind / beside the lot). Without lanes Road cells are just paved ground.
            var hasLanes = site.HasLanes && site.RoadConnections.Count == n;
            var frontRoad = new bool[n];
            var rearRoad = new bool[n];
            if (hasLanes)
                foreach (var group in LayoutGrid.Components(layout, c => c == CellFunction.Road))
                {
                    var a = SiteLanes.AccessOf(layout, group);
                    foreach (var i in group)
                    {
                        if (site.RoadConnections[i] == 0) continue;
                        if (a == SiteAccess.Front) frontRoad[i] = true;
                        else if (a == SiteAccess.Rear) rearRoad[i] = true;
                    }
                }

            // Open ground reachable on foot from the street: non-Building cells 4-connected to the front row.
            var walkable = new bool[n];
            var queue = new Queue<int>();
            for (var x = 0; x < w; x++)
                if (layout[x, 0] != CellFunction.Building) { walkable[x] = true; queue.Enqueue(x); }
            while (queue.Count > 0)
            {
                var i = queue.Dequeue();
                int cx = i % w, cz = i / w;
                for (var k = 0; k < 4; k++)
                {
                    int nx = cx + LayoutGrid.Dx[k], nz = cz + LayoutGrid.Dz[k];
                    if (!layout.InBounds(nx, nz) || layout[nx, nz] == CellFunction.Building) continue;
                    var j = nz * w + nx;
                    if (walkable[j]) continue;
                    walkable[j] = true;
                    queue.Enqueue(j);
                }
            }

            var clusters = LayoutGrid.Components(layout, c => c == CellFunction.Building);
            var perCluster = new List<List<Entrance>>();
            for (var ci = 0; ci < clusters.Count; ci++)
            {
                var cands = new List<Entrance>();
                foreach (var i in clusters[ci])
                {
                    int x = i % w, z = i / w;
                    for (var k = 0; k < 4; k++)
                    {
                        int nx = x + LayoutGrid.Dx[k], nz = z + LayoutGrid.Dz[k];
                        EntranceFacing facing;
                        var across = false;
                        if (!layout.InBounds(nx, nz))
                        {
                            if (k != 2) continue; // only the front edge has a known street
                            facing = EntranceFacing.Street;
                        }
                        else
                        {
                            var f = layout[nx, nz];
                            var j = nz * w + nx;
                            if (f == CellFunction.Building || !walkable[j] || rearRoad[j]) continue;
                            facing = frontRoad[j] ? EntranceFacing.Driveway
                                : f == CellFunction.Parking ? EntranceFacing.Parking
                                : EntranceFacing.Open;
                            // A parking bay / garden between the facade and a front driveway: reached across that cell.
                            if (!frontRoad[j])
                                for (var m = 0; m < 4 && !across; m++)
                                {
                                    int ax = nx + LayoutGrid.Dx[m], az = nz + LayoutGrid.Dz[m];
                                    across = layout.InBounds(ax, az) && frontRoad[az * w + ax];
                                }
                        }
                        var door = DoorPoint(x, z, k);
                        if (!Reached(layout, door, frontRoad, rearRoad, across)) continue;
                        cands.Add(new Entrance(door, i, k, facing, ci));
                    }
                }
                perCluster.Add(Select(cands, clusters[ci], w));
            }

            // Clusters take turns, largest first (ties: lower first cell index).
            var order = new List<int>();
            for (var ci = 0; ci < clusters.Count; ci++) order.Add(ci);
            order.Sort((a, b) => clusters[a].Count != clusters[b].Count ? clusters[b].Count.CompareTo(clusters[a].Count) : clusters[a][0].CompareTo(clusters[b][0]));
            var result = new List<Entrance>();
            for (var round = 0; round < MaxPerCluster && result.Count < MaxTotal; round++)
                foreach (var ci in order)
                {
                    if (result.Count >= MaxTotal) break;
                    if (round < perCluster[ci].Count) result.Add(perCluster[ci][round]);
                }
            return result;
        }

        /// <summary>Just the door positions (lot space, y = 0), main entrance first.</summary>
        public static IReadOnlyList<Vec3> Positions(LotLayout layout, SitePlan site)
        {
            var e = Plan(layout, site);
            var r = new Vec3[e.Count];
            for (var i = 0; i < e.Count; i++) r[i] = e[i].Position;
            return r;
        }

        /// <summary>Middle of cell (x, z)'s edge in direction k, moved <see cref="DoorInset"/> into the cell.</summary>
        public static Vec3 DoorPoint(int x, int z, int k)
        {
            const float s = LotLayout.CellSize;
            var c = SiteLanes.Center(x, z);
            var dir = SiteLanes.Direction(k);
            return c + dir * (s * 0.5f - DoorInset);
        }

        private static bool Reached(LotLayout layout, Vec3 door, bool[] frontRoad, bool[] rearRoad, bool across)
        {
            var driveReach = across ? DrivewayReach + LotLayout.CellSize : DrivewayReach;
            int w = layout.Width, n = w * layout.Depth;
            var reach = door.Z <= MaxStreetDepth ? door.Z + PavementOffset : float.MaxValue;
            float rear = float.MaxValue;
            for (var i = 0; i < n; i++)
            {
                if (!frontRoad[i] && !rearRoad[i]) continue;
                var c = SiteLanes.Center(i % w, i / w);
                float dx = c.X - door.X, dz = c.Z - door.Z;
                var dist = (float)System.Math.Sqrt(dx * dx + dz * dz);
                if (frontRoad[i]) { if (dist <= driveReach) reach = System.Math.Min(reach, dist - PavementOffset); }
                else rear = System.Math.Min(rear, dist - PavementOffset);
            }
            return reach < float.MaxValue && reach < rear;
        }

        /// <summary>The cluster's doors: best facing tier only, main door first, then farthest-first.</summary>
        private static List<Entrance> Select(List<Entrance> cands, List<int> cluster, int w)
        {
            var picked = new List<Entrance>();
            if (cands.Count == 0) return picked;
            var bestTier = int.MaxValue;
            foreach (var c in cands) bestTier = System.Math.Min(bestTier, Tier(c.Facing));
            var tier = cands.FindAll(c => Tier(c.Facing) == bestTier);
            // The next facing class down (open/street -> driveway -> parking) may top up a facade that has too few
            // doors of the best class (e.g. one driveway-facing door behind a front row of parking bays).
            var nextTier = bestTier == 0 ? 2 : bestTier == 2 ? 3 : -1;
            var next = cands.FindAll(c => Tier(c.Facing) == nextTier);

            // Cluster middle along the frontage.
            float minX = float.MaxValue, maxX = float.MinValue;
            foreach (var i in cluster) { minX = System.Math.Min(minX, i % w); maxX = System.Math.Max(maxX, i % w); }
            var mid = (minX + maxX + 1f) * 0.5f * LotLayout.CellSize;

            var first = 0;
            for (var i = 1; i < tier.Count; i++)
                if (MainKey(tier[i], mid).CompareTo(MainKey(tier[first], mid)) < 0) first = i;
            picked.Add(tier[first]);

            var want = System.Math.Min(MaxPerCluster, System.Math.Max(1, (tier.Count + 1) / 2));
            AddSpread(picked, tier, want);
            if (next.Count > 0) AddSpread(picked, next, System.Math.Min(MaxPerCluster, System.Math.Max(1, (tier.Count + next.Count + 1) / 2)));
            return picked;
        }

        /// <summary>Adds candidates farthest-first (from every picked door) while they are at least
        /// <see cref="MinSpacing"/> apart, up to <paramref name="want"/> doors.</summary>
        private static void AddSpread(List<Entrance> picked, List<Entrance> pool, int want)
        {
            while (picked.Count < want)
            {
                int best = -1; float bestD = -1f;
                for (var i = 0; i < pool.Count; i++)
                {
                    var dmin = float.MaxValue;
                    foreach (var p in picked) dmin = System.Math.Min(dmin, Dist(p.Position, pool[i].Position));
                    if (dmin > bestD + 1e-4f) { bestD = dmin; best = i; } // ties: first in candidate order
                }
                if (best < 0 || bestD < MinSpacing) break;
                picked.Add(pool[best]);
            }
        }

        private static int Tier(EntranceFacing f) => f == EntranceFacing.Street || f == EntranceFacing.Open ? 0 : (int)f;

        private static (int, float, float, float) MainKey(Entrance e, float mid)
            => ((int)e.Facing, System.Math.Abs(e.Position.X - mid), e.Position.Z, e.Position.X);

        private static float Dist(Vec3 a, Vec3 b)
        {
            float dx = a.X - b.X, dz = a.Z - b.Z;
            return (float)System.Math.Sqrt(dx * dx + dz * dz);
        }
    }
}
