using System.Collections.Generic;
using System.Text;
using Colossal.Mathematics;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>rearRoad diagnostics: why a building's dead-end pathway nodes do / don't attach to a nearby road. Per
    /// sub-net node: building-local position, LocalConnect, own edges, and for every non-owned road edge within 30 m:
    /// distance to its curve minus half its width, height difference, and whether its ConnectedNode buffer lists the node.</summary>
    internal static class AutoTestRearDiag
    {
        /// <summary>Sub-net nodes of the building listed in a non-owned road edge's ConnectedNode buffer (attached).</summary>
        public static int AttachedNodes(EntityManager em, Entity building)
        {
            if (!em.Exists(building) || !em.HasBuffer<Game.Net.SubNet>(building)) return 0;
            var nodes = new HashSet<Entity>();
            var nets = em.GetBuffer<Game.Net.SubNet>(building, true);
            for (var i = 0; i < nets.Length; i++)
            {
                var n = nets[i].m_SubNet;
                if (em.Exists(n) && !em.HasComponent<Deleted>(n) && em.HasComponent<Edge>(n)) { var e = em.GetComponentData<Edge>(n); nodes.Add(e.m_Start); nodes.Add(e.m_End); }
            }
            var found = new HashSet<Entity>();
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<ConnectedNode>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Owner>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    var cn = em.GetBuffer<ConnectedNode>(e, true);
                    for (var k = 0; k < cn.Length; k++) if (nodes.Contains(cn[k].m_Node)) found.Add(cn[k].m_Node);
                }
            return found.Count;
        }

        public static string Describe(EntityManager em, Entity building)
        {
            var sb = new StringBuilder();
            if (!em.Exists(building) || !em.HasBuffer<Game.Net.SubNet>(building)) return "no sub-nets";
            var t = em.GetComponentData<Transform>(building);
            var inv = math.inverse(t.m_Rotation);
            var prefab = em.GetComponentData<PrefabRef>(building).m_Prefab;
            if (em.HasComponent<BuildingData>(prefab)) sb.Append($"prefab BuildingData flags={em.GetComponentData<BuildingData>(prefab).m_Flags}; ");
            var own = new HashSet<Entity>();
            var nodes = new HashSet<Entity>();
            var nets = em.GetBuffer<Game.Net.SubNet>(building, true);
            for (var i = 0; i < nets.Length; i++)
            {
                var n = nets[i].m_SubNet;
                if (!em.Exists(n) || em.HasComponent<Deleted>(n)) continue;
                own.Add(n);
                if (em.HasComponent<Edge>(n)) { var e = em.GetComponentData<Edge>(n); nodes.Add(e.m_Start); nodes.Add(e.m_End); }
            }
            var ownIdx = new HashSet<int>();
            foreach (var o in own) ownIdx.Add(o.Index);
            foreach (var o in nodes) ownIdx.Add(o.Index);
            var roads = new List<Entity>();
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<Edge>(), ComponentType.ReadOnly<Curve>(), ComponentType.ReadOnly<ConnectedNode>(), ComponentType.Exclude<Deleted>(), ComponentType.Exclude<Owner>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es) if (math.distance(em.GetComponentData<Curve>(e).m_Bezier.a.xz, t.m_Position.xz) < 400f || math.distance(em.GetComponentData<Curve>(e).m_Bezier.d.xz, t.m_Position.xz) < 400f) roads.Add(e);
            foreach (var node in nodes)
            {
                if (!em.Exists(node) || !em.HasComponent<Node>(node)) continue;
                var pos = em.GetComponentData<Node>(node).m_Position;
                var local = math.mul(inv, pos - t.m_Position);
                var edges = em.HasBuffer<ConnectedEdge>(node) ? em.GetBuffer<ConnectedEdge>(node, true).Length : -1;
                sb.Append($"\n    node {node.Index} local=({local.x:0.0},{local.y:0.0},{local.z:0.0}) localConnect={em.HasComponent<LocalConnect>(node)} edges={edges} owner={(em.HasComponent<Owner>(node) ? em.GetComponentData<Owner>(node).m_Owner.Index : -1)}");
                foreach (var r in roads)
                {
                    var c = em.GetComponentData<Curve>(r);
                    var d = MathUtils.Distance(c.m_Bezier.xz, pos.xz, out var tt);
                    var rp = em.GetComponentData<PrefabRef>(r).m_Prefab;
                    var hw = em.HasComponent<NetGeometryData>(rp) ? em.GetComponentData<NetGeometryData>(rp).m_DefaultWidth * 0.5f : 0f;
                    if (d - hw > 30f) continue;
                    var dy = MathUtils.Position(c.m_Bezier, tt).y - pos.y;
                    var listed = false;
                    var cn = em.GetBuffer<ConnectedNode>(r, true);
                    for (var k = 0; k < cn.Length; k++) listed |= cn[k].m_Node == node;
                    int lanes = 0, toOwnEdges = 0, laneTotal = 0;
                    if (listed && em.HasBuffer<Game.Net.SubLane>(r))
                    {
                        var rl = em.GetBuffer<Game.Net.SubLane>(r, true);
                        for (var k = 0; k < rl.Length; k++)
                        {
                            var l = rl[k].m_SubLane;
                            if (!em.HasComponent<Lane>(l) || em.HasComponent<Deleted>(l)) continue;
                            var lane = em.GetComponentData<Lane>(l);
                            if (lane.m_StartNode.GetOwnerIndex() == node.Index || lane.m_EndNode.GetOwnerIndex() == node.Index) lanes++;
                            else if (ownIdx.Contains(lane.m_StartNode.GetOwnerIndex()) || ownIdx.Contains(lane.m_EndNode.GetOwnerIndex())) toOwnEdges++;
                        }
                        laneTotal = rl.Length;
                    }
                    sb.Append($" | road {r.Index} edgeDist={d - hw:0.0} dy={dy:0.0} listed={listed}{(listed ? $" connectionLanes={lanes} (to our edges {toOwnEdges}, road sub-lanes {laneTotal})" : "")} (its ConnectedNodes={cn.Length})");
                }
            }
            return sb.ToString();
        }
    }
}
