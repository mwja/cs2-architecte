using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Systems.Placement;
using Colossal.Mathematics;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Game.Tools;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>One straight test road and the zone its blocks get.</summary>
    public sealed class RoadPlan
    {
        public int Index;
        public string ZoneName;
        public ZoneInfo Zone;
        public ZoneType ZoneType;
        /// <summary>Length in 8 m cells.</summary>
        public int Cells;
        public float3 Start, End;
        public Entity Edge;
        public readonly List<Entity> Blocks = new List<Entity>();
        /// <summary>Blocks south of the road (their buildings face +Z, like the bare-land rows).</summary>
        public readonly List<Entity> SouthBlocks = new List<Entity>();
        /// <summary>Columns reserved by the harness per block (allocated lots + a 1-cell gap).</summary>
        public readonly Dictionary<Entity, HashSet<int>> Used = new Dictionary<Entity, HashSet<int>>();
        public int ZonedCells, VisibleCells;
        /// <summary>Left unzoned on purpose (the "build without zoning" test road). ZonedCells then counts cells
        /// that have ANY zone.</summary>
        public bool Unzoned;
        public float3 Mid => (Start + End) * 0.5f;
        public float Length => Cells * 8f;
        public override string ToString() => $"road#{Index} zone '{(Unzoned ? "(none)" : ZoneName)}' {Cells} cells ({Length:0} m) ({Start.x:0},{Start.z:0})->({End.x:0},{End.z:0})";
    }

    /// <summary>Roads + zoning for the AutoTest city. Roads: a CreationDefinition(Permanent) + NetCourse entity per
    /// road, the pattern UpgradeDeletedSystem.CreateSubNet / NetToolSystem use (IsFirst/IsLast, IsLeft|IsRight for
    /// roads); GenerateNodes/EdgesSystem build the edge, LaneSystem its sub-lanes, BlockSystem its zone blocks (all
    /// modification phases, so it works paused). Zoning: what ApplyZonesSystem does after the zone tool: write
    /// Cell.m_Zone on the visible cells of the original block and add Updated (CellCheckSystem re-checks).</summary>
    public static class AutoTestRoads
    {
        public const int MaxCells = 80;
        /// <summary>Distance between parallel roads: blocks reach 48 m + the road half-width on both sides.</summary>
        public const float RoadPitch = 170f;
        public const float Margin = 60f;

        public static Entity FindRoadPrefab(EntityManager em, PrefabSystem ps, string name, out string detail)
        {
            if (ps.TryGetPrefab(new PrefabID("RoadPrefab", name), out var p) && p != null && ps.TryGetEntity(p, out var e))
            {
                detail = $"'{name}' (RoadPrefab) entity {e.Index}:{e.Version}";
                return e;
            }
            // Fallback: any road prefab with that name, else the first zoning two-lane road found.
            Entity first = Entity.Null;
            string firstName = null;
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<RoadData>(), ComponentType.ReadOnly<NetGeometryData>(), ComponentType.ReadOnly<PrefabData>()))
            using (var ents = q.ToEntityArray(Allocator.Temp))
                foreach (var r in ents)
                {
                    var n = ps.GetPrefabName(r);
                    if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) { detail = $"'{n}' by name scan, entity {r.Index}:{r.Version}"; return r; }
                    if (first == Entity.Null && n != null && n.IndexOf("Small Road", StringComparison.OrdinalIgnoreCase) >= 0) { first = r; firstName = n; }
                }
            detail = first != Entity.Null ? $"'{name}' not found; using '{firstName}'" : $"no road prefab '{name}'";
            return first;
        }

        /// <summary>Zone info + ZoneType of a registered variant's zone.</summary>
        public static bool TryZone(EntityManager em, string zoneName, out ZoneInfo zone, out ZoneType type)
        {
            zone = ZoneCatalog.Snapshot.FirstOrDefault(z => z.Name == zoneName);
            type = default;
            if (zone == null || zone.Entity == Entity.Null || !em.Exists(zone.Entity) || !em.HasComponent<ZoneData>(zone.Entity)) return false;
            type = em.GetComponentData<ZoneData>(zone.Entity).m_ZoneType;
            return true;
        }

        /// <summary>One or more roads per zone, long enough for 'columns' lot cells (south side; spare for block
        /// splits and road ends).</summary>
        public static List<RoadPlan> Plan(EntityManager em, IEnumerable<KeyValuePair<string, int>> columnsByZone, List<string> notes)
        {
            var plans = new List<RoadPlan>();
            foreach (var kv in columnsByZone)
            {
                if (!TryZone(em, kv.Key, out var zone, out var type)) { notes.Add($"zone '{kv.Key}' not in the zone catalog; no road for it"); continue; }
                var cells = (int)math.ceil(kv.Value * 1.5f) + 6;
                var roads = math.max(1, (int)math.ceil(cells / (float)MaxCells));
                var each = math.clamp((int)math.ceil(cells / (float)roads), 12, MaxCells);
                for (var i = 0; i < roads; i++)
                    plans.Add(new RoadPlan { Index = plans.Count, ZoneName = kv.Key, Zone = zone, ZoneType = type, Cells = each });
            }
            return plans;
        }

        public static float2 AreaSize(List<RoadPlan> plans)
            => plans.Count == 0 ? float2.zero : new float2(plans.Max(p => p.Length) + 2f * Margin, plans.Count * RoadPitch + Margin);

        /// <summary>Roads run along +X, stacked in Z around 'centre'; ends at terrain height.</summary>
        public static void Layout(List<RoadPlan> plans, float2 centre, ref TerrainHeightData terrain)
        {
            for (var i = 0; i < plans.Count; i++)
            {
                var p = plans[i];
                var z = centre.y + ((plans.Count - 1) * 0.5f - i) * RoadPitch;
                var half = p.Length * 0.5f;
                p.Start = new float3(centre.x - half, 0f, z);
                p.End = new float3(centre.x + half, 0f, z);
                if (terrain.isCreated)
                {
                    p.Start.y = TerrainUtils.SampleHeight(ref terrain, p.Start);
                    p.End.y = TerrainUtils.SampleHeight(ref terrain, p.End);
                }
            }
        }

        /// <summary>The definition entity: CreationDefinition(Permanent) + NetCourse + Updated. CourseSplitSystem /
        /// the default tool clean the definition up afterwards (like UpgradeDeletedSystem's sub-net courses).</summary>
        public static Entity CreateCourse(EntityManager em, Entity prefab, float3 start, float3 end, int seed)
        {
            var curve = NetUtils.StraightCurve(start, end);
            var flags = CoursePosFlags.IsLeft | CoursePosFlags.IsRight;
            var course = new NetCourse
            {
                m_Curve = curve,
                m_Length = MathUtils.Length(curve),
                m_FixedIndex = -1,
                m_Elevation = float2.zero,
                m_StartPosition = new CoursePos
                {
                    m_Entity = Entity.Null,
                    m_Position = curve.a,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.StartTangent(curve)),
                    m_CourseDelta = 0f,
                    m_Elevation = float2.zero,
                    m_Flags = flags | CoursePosFlags.IsFirst,
                    m_ParentMesh = -1,
                },
                m_EndPosition = new CoursePos
                {
                    m_Entity = Entity.Null,
                    m_Position = curve.d,
                    m_Rotation = NetUtils.GetNodeRotation(MathUtils.EndTangent(curve)),
                    m_CourseDelta = 1f,
                    m_Elevation = float2.zero,
                    m_Flags = flags | CoursePosFlags.IsLast,
                    m_ParentMesh = -1,
                },
            };
            var e = em.CreateEntity();
            em.AddComponentData(e, new CreationDefinition { m_Prefab = prefab, m_RandomSeed = seed, m_Flags = CreationFlags.Permanent });
            em.AddComponentData(e, course);
            em.AddComponent<Updated>(e);
            return e;
        }

        /// <summary>The permanent edge of that prefab whose ends are at the planned points (either direction).</summary>
        public static Entity FindEdge(EntityManager em, Entity prefab, float3 start, float3 end)
        {
            var desc = new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            };
            using (var q = em.CreateEntityQuery(desc))
            using (var ents = q.ToEntityArray(Allocator.Temp))
            using (var curves = q.ToComponentDataArray<Curve>(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                for (var i = 0; i < ents.Length; i++)
                {
                    if (refs[i].m_Prefab != prefab) continue;
                    var b = curves[i].m_Bezier;
                    var fwd = math.distance(b.a.xz, start.xz) < 2f && math.distance(b.d.xz, end.xz) < 2f;
                    var rev = math.distance(b.a.xz, end.xz) < 2f && math.distance(b.d.xz, start.xz) < 2f;
                    if (fwd || rev) return ents[i];
                }
            return Entity.Null;
        }

        /// <summary>All edges of the prefab within the road's bounding box (in case the course was split).</summary>
        public static int CountEdgesNear(EntityManager em, Entity prefab, RoadPlan p)
        {
            var n = 0;
            using (var q = em.CreateEntityQuery(new EntityQueryDesc
                   {
                       All = new[] { ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<PrefabRef>() },
                       None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
                   }))
            using (var curves = q.ToComponentDataArray<Curve>(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                for (var i = 0; i < curves.Length; i++)
                {
                    if (refs[i].m_Prefab != prefab) continue;
                    var m = MathUtils.Position(curves[i].m_Bezier, 0.5f);
                    if (math.abs(m.z - p.Start.z) < 4f && m.x >= p.Start.x - 4f && m.x <= p.End.x + 4f) n++;
                }
            return n;
        }

        public struct EdgeInfo
        {
            public int SubLanes, CarLanes, PedestrianLanes, Blocks;
            public float Length;
            public bool ZoningComposition;
            public string Nodes;
        }

        public static EdgeInfo Inspect(EntityManager em, Entity edge)
        {
            var info = new EdgeInfo();
            if (edge == Entity.Null || !em.Exists(edge)) return info;
            if (em.HasComponent<Curve>(edge)) info.Length = em.GetComponentData<Curve>(edge).m_Length;
            if (em.HasBuffer<Game.Net.SubLane>(edge))
            {
                var lanes = em.GetBuffer<Game.Net.SubLane>(edge, true);
                info.SubLanes = lanes.Length;
                for (var i = 0; i < lanes.Length; i++)
                {
                    var l = lanes[i].m_SubLane;
                    if (em.HasComponent<Game.Net.CarLane>(l)) info.CarLanes++;
                    if (em.HasComponent<Game.Net.PedestrianLane>(l)) info.PedestrianLanes++;
                }
            }
            if (em.HasBuffer<SubBlock>(edge)) info.Blocks = em.GetBuffer<SubBlock>(edge, true).Length;
            if (em.HasComponent<Composition>(edge))
            {
                var c = em.GetComponentData<Composition>(edge).m_Edge;
                if (c != Entity.Null && em.HasComponent<RoadComposition>(c))
                    info.ZoningComposition = (em.GetComponentData<RoadComposition>(c).m_Flags & Game.Prefabs.RoadFlags.EnableZoning) != 0;
            }
            if (em.HasComponent<Edge>(edge))
            {
                var e = em.GetComponentData<Edge>(edge);
                info.Nodes = $"{e.m_Start.Index}:{e.m_Start.Version}->{e.m_End.Index}:{e.m_End.Version}";
            }
            return info;
        }

        /// <summary>Refresh the road's block lists from the edge's SubBlock buffer.</summary>
        public static void ReadBlocks(EntityManager em, RoadPlan p)
        {
            p.Blocks.Clear();
            p.SouthBlocks.Clear();
            if (p.Edge == Entity.Null || !em.Exists(p.Edge) || !em.HasBuffer<SubBlock>(p.Edge)) return;
            var subs = em.GetBuffer<SubBlock>(p.Edge, true);
            var list = new List<(Entity e, float x, bool south)>();
            for (var i = 0; i < subs.Length; i++)
            {
                var b = subs[i].m_SubBlock;
                if (!em.Exists(b) || !em.HasComponent<Block>(b)) continue;
                var bd = em.GetComponentData<Block>(b);
                // Block.m_Direction points toward the road; south of a +X road = +Z.
                list.Add((b, bd.m_Position.x, bd.m_Direction.y > 0.5f));
            }
            foreach (var t in list.OrderBy(t => t.x))
            {
                p.Blocks.Add(t.e);
                if (t.south) p.SouthBlocks.Add(t.e);
            }
        }

        public static int VisibleCells(EntityManager em, Entity block)
        {
            if (!em.HasBuffer<Cell>(block)) return 0;
            var cells = em.GetBuffer<Cell>(block, true);
            var n = 0;
            for (var i = 0; i < cells.Length; i++) if ((cells[i].m_State & CellFlags.Visible) != 0) n++;
            return n;
        }

        /// <summary>ApplyZonesSystem's write: zone every visible cell of the road's blocks, then Updated.</summary>
        public static int Zone(EntityManager em, RoadPlan p)
        {
            var n = 0;
            foreach (var b in p.Blocks)
            {
                if (!em.Exists(b) || !em.HasBuffer<Cell>(b)) continue;
                var cells = em.GetBuffer<Cell>(b);
                var changed = false;
                for (var i = 0; i < cells.Length; i++)
                {
                    var c = cells[i];
                    if ((c.m_State & CellFlags.Visible) == 0) continue;
                    c.m_Zone = p.ZoneType;
                    c.m_State &= ~CellFlags.Overridden;
                    cells[i] = c;
                    n++;
                    changed = true;
                }
                if (changed && !em.HasComponent<Updated>(b)) em.AddComponent<Updated>(b);
            }
            return n;
        }

        public static void CountZoned(EntityManager em, RoadPlan p)
        {
            p.ZonedCells = p.VisibleCells = 0;
            foreach (var b in p.Blocks)
            {
                if (!em.Exists(b) || !em.HasBuffer<Cell>(b)) continue;
                var cells = em.GetBuffer<Cell>(b, true);
                for (var i = 0; i < cells.Length; i++)
                {
                    if ((cells[i].m_State & CellFlags.Visible) == 0) continue;
                    p.VisibleCells++;
                    if (p.Unzoned ? !cells[i].m_Zone.Equals(ZoneType.None) : cells[i].m_Zone.Equals(p.ZoneType)) p.ZonedCells++;
                }
            }
        }

        /// <summary>A free lot of w x d cells on a south block of one of the zone's roads, by the LotPicker rules the
        /// tool uses (whole width zoned with the zone, unoccupied, deep enough) and not reserved by the harness.
        /// Reserves it plus a one-cell gap on each side.</summary>
        public static bool TryAllocate(EntityManager em, IEnumerable<RoadPlan> roads, int w, int d, out RoadPlan road, out Entity block, out int x0)
        {
            foreach (var p in roads)
                foreach (var b in p.SouthBlocks)
                {
                    if (!LotAnalyzer.TryReadGrid(em, b, out _, out var grid)) continue;
                    if (!p.Used.TryGetValue(b, out var used)) p.Used[b] = used = new HashSet<int>();
                    for (var x = 0; x + w <= grid.Width; x++)
                    {
                        var clash = false;
                        for (var i = x; i < x + w && !clash; i++) clash = used.Contains(i);
                        if (clash) continue;
                        var sel = LotPicker.Evaluate(grid, x, w, p.ZoneType.m_Index, false);
                        if (sel.Status != LotStatus.Ok || sel.AvailableDepth < d || grid[x, 0].Zone != p.ZoneType.m_Index) continue;
                        for (var i = x - 1; i <= x + w; i++) used.Add(i);
                        road = p;
                        block = b;
                        x0 = x;
                        return true;
                    }
                }
            road = null;
            block = Entity.Null;
            x0 = -1;
            return false;
        }

        /// <summary>A free, fully unzoned w x d site lot on a south block of an unzoned road (EvaluateSite Ok and
        /// every lot cell zone 0). Reserves it plus a gap of <paramref name="gap"/> cells on each side (blocks are ~10 cells, so a wide gap means about one lot per block).</summary>
        public static bool TryAllocateUnzoned(EntityManager em, RoadPlan p, int w, int d, out Entity block, out int x0, int gap = 1)
        {
            foreach (var b in p.SouthBlocks)
            {
                if (!LotAnalyzer.TryReadGrid(em, b, out _, out var grid)) continue;
                if (!p.Used.TryGetValue(b, out var used)) p.Used[b] = used = new HashSet<int>();
                for (var x = 1; x + w < grid.Width; x++) // keep off the block ends (road ends / junction cells); the gap only spaces lots on one block
                {
                    var clash = false;
                    for (var i = x; i < x + w && !clash; i++) clash = used.Contains(i);
                    if (clash) continue;
                    var sel = LotPicker.EvaluateSite(grid, x, w, d, false);
                    if (sel.Status != LotStatus.Ok) continue;
                    var anyZone = false;
                    for (var i = x; i < x + w && !anyZone; i++)
                        for (var y = 0; y < d && !anyZone; y++) anyZone = grid[i, y].Zone != 0;
                    if (anyZone) continue;
                    for (var i = x - gap; i < x + w + gap; i++) used.Add(i);
                    block = b;
                    x0 = x;
                    return true;
                }
            }
            block = Entity.Null;
            x0 = -1;
            return false;
        }

        /// <summary>Lot cells x0..x0+w-1, rows 0..d-1: visible ones, and how many have the zone. Plus cells right
        /// behind the lot (row d) that have any zone (should be none: only the lot is zoned).</summary>
        public static void CountLotZone(EntityManager em, Entity block, int x0, int w, int d, ZoneType zone, out int visible, out int zoned, out int behindZoned)
        {
            visible = zoned = behindZoned = 0;
            if (!em.Exists(block) || !em.HasBuffer<Cell>(block) || !em.HasComponent<Block>(block)) return;
            var size = em.GetComponentData<Block>(block).m_Size;
            var cells = em.GetBuffer<Cell>(block, true);
            for (var y = 0; y <= d && y < size.y; y++)
                for (var x = x0; x < x0 + w && x < size.x; x++)
                {
                    var c = cells[y * size.x + x];
                    if ((c.m_State & CellFlags.Visible) == 0) continue;
                    if (y == d) { if (!c.m_Zone.Equals(ZoneType.None)) behindZoned++; continue; }
                    visible++;
                    if (c.m_Zone.Equals(zone)) zoned++;
                }
        }

        public static string DescribeBlock(EntityManager em, Entity block)
        {
            if (!LotAnalyzer.TryReadGrid(em, block, out var b, out var grid)) return $"block {block.Index}:{block.Version} unreadable";
            int usable = 0, occupied = 0;
            for (var y = 0; y < grid.Depth; y++)
                for (var x = 0; x < grid.Width; x++)
                {
                    if (grid[x, y].Usable) usable++;
                    if (grid[x, y].Occupied) occupied++;
                }
            return $"block {block.Index}:{block.Version} {b.m_Size.x}x{b.m_Size.y} at ({b.m_Position.x:0},{b.m_Position.z:0}) dir ({b.m_Direction.x:0.00},{b.m_Direction.y:0.00}) usable={usable} occupied={occupied} zone@0,0={grid[0, 0].Zone}";
        }
    }
}
