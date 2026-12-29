using System.Collections.Generic;
using Colossal.Collections;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems
{
    /// <summary>Keeps a placed building's car park from capturing car trips it can't serve (rear / side access,
    /// core SiteLanes: a driveway that reaches only the back or a side edge of the lot).
    ///
    /// Each street entry of the drive pathway is a dead end that attaches itself to a road within reach
    /// (GenerateEdgesSystem.FindNodeConnections: the road's half width + the pathway's half width + 4 m search
    /// distance, +8 m next to zoning roads). Net/ReferencesSystem keeps a back / side attachment only when the
    /// building prefab allows access on that side (SiteLaneBuilder.AccessFor sets it from the entry sides).
    /// The attachment is the pathway node listed in the road edge's ConnectedNode buffer. With no road behind the
    /// lot, a rear-only driveway stays an island.
    ///
    /// That matters because PathfindTargetSeeker.AddBuildingTargets (PathfindTargetSeeker.cs:451-511) targets a
    /// building's ParkingLane spawn locations and skips the kerbside front connection as soon as ONE of them has
    /// room (AddParkingLane sets addFrontConnection = false, :608-611). If every such lane is on an island, car
    /// trips to the building could find no path at all.
    ///
    /// Fix: a parking lane linked to an island's car lane (LaneConnection.m_StartLane, owned by one of our sub-net
    /// edges) is taken out of the building's SpawnLocationElement buffer; it is put back as soon as its pathway
    /// group is attached to a road again (e.g. the player builds the rear road later). The car park is then purely
    /// decorative and trips use the front kerb, like a building without parking. The buffer is IEmptySerializable
    /// (rebuilt by Buildings/ReferencesSystem when lanes are created or loaded), so nothing is written to saves and
    /// the check simply runs again after a load or a lane rebuild (level-up).</summary>
    internal static class SiteParkingGate
    {
        /// <summary>Search box half size around a dead-end pathway node: road half width (up to ~20 m for wide
        /// avenues) + search distance + 8 m.</summary>
        private const float SearchRadius = 40f;

        public struct Result
        {
            public int Groups, ConnectedGroups, Lanes, Disabled, Enabled, Unlinked;
            public bool Changed => Disabled > 0 || Enabled > 0;
            public override string ToString() => $"pathway groups {ConnectedGroups}/{Groups} attached to a road; parking lanes {Lanes} (re-enabled {Enabled}, disabled {Disabled}, not linked yet {Unlinked})";
        }

        private struct EdgeCollector : INativeQuadTreeIterator<Entity, QuadTreeBoundsXZ>, IUnsafeQuadTreeIterator<Entity, QuadTreeBoundsXZ>
        {
            public Bounds3 m_Bounds;
            public List<Entity> m_Found;
            public bool Intersect(QuadTreeBoundsXZ bounds) => MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds.xz);
            public void Iterate(QuadTreeBoundsXZ bounds, Entity item)
            {
                if (MathUtils.Intersect(bounds.m_Bounds.xz, m_Bounds.xz)) m_Found.Add(item);
            }
        }

        /// <summary>Main thread; the caller has completed the net search tree's writers.</summary>
        public static Result Apply(EntityManager em, NativeQuadTree<Entity, QuadTreeBoundsXZ> tree, Entity building)
        {
            var r = new Result();
            if (!em.HasBuffer<Game.Net.SubNet>(building) || !em.HasBuffer<Game.Net.SubLane>(building) || !em.HasBuffer<SpawnLocationElement>(building)) return r;

            // Our pathway: edges, their nodes, groups of connected nodes (union-find).
            var edges = new HashSet<Entity>();
            var parent = new Dictionary<Entity, Entity>();
            Entity Find(Entity a)
            {
                if (!parent.TryGetValue(a, out var p)) { parent[a] = a; return a; }
                while (!p.Equals(a)) { var gp = parent[p]; parent[a] = gp; a = p; p = gp; }
                return a;
            }
            var nets = em.GetBuffer<Game.Net.SubNet>(building, true);
            for (var i = 0; i < nets.Length; i++)
            {
                var n = nets[i].m_SubNet;
                if (!em.Exists(n) || em.HasComponent<Deleted>(n) || !em.HasComponent<Edge>(n)) continue;
                edges.Add(n);
                var e = em.GetComponentData<Edge>(n);
                var ra = Find(e.m_Start); var rb = Find(e.m_End);
                if (!ra.Equals(rb)) parent[ra] = rb;
            }
            if (edges.Count == 0) return r;

            var connected = new HashSet<Entity>();
            var roots = new HashSet<Entity>();
            var found = new List<Entity>();
            foreach (var node in new List<Entity>(parent.Keys))
            {
                var root = Find(node);
                roots.Add(root);
                if (connected.Contains(root) || !em.Exists(node)) continue;
                // snapped onto a road node: a non-owned edge in the node's ConnectedEdge buffer
                var own = 0;
                var attached = false;
                if (em.HasBuffer<ConnectedEdge>(node))
                {
                    var ce = em.GetBuffer<ConnectedEdge>(node, true);
                    for (var j = 0; j < ce.Length; j++)
                    {
                        var ed = ce[j].m_Edge;
                        if (edges.Contains(ed)) own++;
                        else if (em.Exists(ed) && !em.HasComponent<Deleted>(ed)) attached = true;
                    }
                }
                // a dead end attached to the middle of a road: listed in that edge's ConnectedNode buffer
                if (!attached && own <= 1 && em.HasComponent<Node>(node))
                {
                    var pos = em.GetComponentData<Node>(node).m_Position;
                    found.Clear();
                    var it = new EdgeCollector { m_Bounds = new Bounds3(pos - SearchRadius, pos + SearchRadius), m_Found = found };
                    tree.Iterate(ref it);
                    foreach (var ed in found)
                    {
                        if (edges.Contains(ed) || !em.Exists(ed) || em.HasComponent<Deleted>(ed) || !em.HasBuffer<ConnectedNode>(ed)) continue;
                        var cn = em.GetBuffer<ConnectedNode>(ed, true);
                        for (var j = 0; j < cn.Length && !attached; j++) attached = cn[j].m_Node.Equals(node);
                        if (attached) break;
                    }
                }
                if (attached) connected.Add(root);
            }
            r.Groups = roots.Count;
            r.ConnectedGroups = connected.Count;

            // Parking lanes -> their pathway group -> in or out of the spawn locations.
            var lanes = em.GetBuffer<Game.Net.SubLane>(building, true);
            var want = new List<(Entity lane, bool reachable)>();
            for (var i = 0; i < lanes.Length; i++)
            {
                var l = lanes[i].m_SubLane;
                if (!em.Exists(l) || em.HasComponent<Deleted>(l) || !em.HasComponent<Game.Net.ParkingLane>(l)) continue;
                r.Lanes++;
                if (!em.HasComponent<LaneConnection>(l)) { r.Unlinked++; continue; }
                var car = em.GetComponentData<LaneConnection>(l).m_StartLane;
                if (car == Entity.Null || !em.Exists(car) || !em.HasComponent<Owner>(car)) { r.Unlinked++; continue; }
                var edge = em.GetComponentData<Owner>(car).m_Owner;
                if (!edges.Contains(edge)) { r.Unlinked++; continue; } // linked to something else: not ours to judge
                want.Add((l, connected.Contains(Find(em.GetComponentData<Edge>(edge).m_Start))));
            }
            if (want.Count == 0) return r;

            var spawn = em.GetBuffer<SpawnLocationElement>(building, true);
            var present = new HashSet<Entity>();
            for (var i = 0; i < spawn.Length; i++) if (spawn[i].m_Type == SpawnLocationType.ParkingLane) present.Add(spawn[i].m_SpawnLocation);
            var changes = false;
            foreach (var (lane, reachable) in want) if (reachable != present.Contains(lane)) { changes = true; break; }
            if (!changes) return r;

            var buf = em.GetBuffer<SpawnLocationElement>(building); // read-write only when something changes
            foreach (var (lane, reachable) in want)
            {
                var el = new SpawnLocationElement(lane, SpawnLocationType.ParkingLane);
                if (reachable && !present.Contains(lane)) { CollectionUtils.TryAddUniqueValue(buf, el); r.Enabled++; }
                else if (!reachable && present.Contains(lane)) { CollectionUtils.RemoveValue(buf, el); r.Disabled++; }
            }
            return r;
        }
    }
}
