using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Simulation;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Electricity diagnostics of one building for the services autotest: how far it got into the grid.
    ///
    /// Vanilla chain (decomp ElectricityBuildingGraphSystem / ElectricityRoadConnectionGraphSystem): a producer gets
    /// ElectricityBuildingConnection with m_ProducerEdge (source → producer node); every marker sub-net node
    /// (Low/High-voltage Marker, net prefab with ElectricityConnectionData) gets ElectricityValveConnection (valve
    /// node) + ElectricityNodeConnection (marker flow node), edges producer node → valve → marker node, and marker
    /// node → the flow node of each net edge in the marker's ConnectedEdge buffer (the road edge it LocalConnected
    /// to). Consumers without their own connection hang on the road edge's sink edge. PowerPlantAISystem only
    /// ticks producers WITH ElectricityBuildingConnection, so "capacity=0, no connection" means the graph system
    /// never saw marker nodes.</summary>
    public static class AutoTestElectricity
    {
        public struct Summary
        {
            public bool Connection;
            public int Markers, MarkersLinkedToRoad;
            public int ProducerNodeEdges;
            public int Capacity, LastProduction;
            public bool IsProducer;
            public override string ToString()
                => $"connection={Connection} markers={Markers} markersLinkedToRoad={MarkersLinkedToRoad} producerNodeEdges={ProducerNodeEdges}" +
                   (IsProducer ? $" capacity={Capacity} lastProduction={LastProduction}" : "");
        }

        /// <summary>Short facts used by the pass/fail checks.</summary>
        public static Summary Summarize(EntityManager em, Entity building)
        {
            var s = new Summary();
            if (!em.Exists(building)) return s;
            s.Connection = em.HasComponent<ElectricityBuildingConnection>(building);
            if (s.Connection)
            {
                var c = em.GetComponentData<ElectricityBuildingConnection>(building);
                if (c.m_ProducerEdge != Entity.Null && em.HasComponent<ElectricityFlowEdge>(c.m_ProducerEdge))
                {
                    var node = em.GetComponentData<ElectricityFlowEdge>(c.m_ProducerEdge).m_End;
                    s.ProducerNodeEdges = FlowEdgeCount(em, node);
                }
            }
            if (em.HasComponent<ElectricityProducer>(building))
            {
                s.IsProducer = true;
                var p = em.GetComponentData<ElectricityProducer>(building);
                s.Capacity = p.m_Capacity;
                s.LastProduction = p.m_LastProduction;
            }
            foreach (var m in MarkerNodes(em, building))
            {
                s.Markers++;
                if (MarkerRoadLinks(em, m) > 0) s.MarkersLinkedToRoad++;
            }
            return s;
        }

        /// <summary>Multi-line dump: components, prefab flags, sub-nets with their electricity links, the building's
        /// flow nodes/edges, the road edge's flow node and sink edge.</summary>
        public static string Describe(EntityManager em, Entity building, PrefabSystem prefabs)
        {
            var sb = new StringBuilder();
            if (!em.Exists(building)) return "building gone";
            var sinkNode = Entity.Null;
            var sourceNode = Entity.Null;
            try
            {
                var flow = em.World.GetExistingSystemManaged<ElectricityFlowSystem>();
                if (flow != null) { sinkNode = flow.sinkNode; sourceNode = flow.sourceNode; }
            }
            catch { /* diagnostics only */ }

            string Name(Entity e)
            {
                if (e == Entity.Null) return "null";
                if (e == sinkNode) return "SINK";
                if (e == sourceNode) return "SOURCE";
                if (!em.Exists(e)) return $"{e.Index}:{e.Version}(gone)";
                if (em.HasComponent<PrefabRef>(e))
                {
                    var p = em.GetComponentData<PrefabRef>(e).m_Prefab;
                    try { return $"{e.Index}:{e.Version}'{prefabs.GetPrefabName(p)}'"; } catch { }
                }
                return $"{e.Index}:{e.Version}";
            }
            string Edges(Entity flowNode)
            {
                if (flowNode == Entity.Null || !em.Exists(flowNode) || !em.HasBuffer<ConnectedFlowEdge>(flowNode)) return "[]";
                var buf = em.GetBuffer<ConnectedFlowEdge>(flowNode, true);
                var parts = new List<string>();
                for (var i = 0; i < buf.Length && i < 12; i++)
                {
                    var fe = buf[i].m_Edge;
                    if (!em.HasComponent<ElectricityFlowEdge>(fe)) { parts.Add($"{fe.Index}(no edge data)"); continue; }
                    var d = em.GetComponentData<ElectricityFlowEdge>(fe);
                    var other = d.m_Start == flowNode ? d.m_End : d.m_Start;
                    var dir = d.m_Start == flowNode ? "->" : "<-";
                    parts.Add($"{dir}{Name(other)} cap={d.m_Capacity} flow={d.m_Flow} dir={d.direction}{(d.isDisconnected ? " DISCONNECTED" : "")}{(d.isBottleneck ? " bottleneck" : "")}");
                }
                if (buf.Length > 12) parts.Add($"+{buf.Length - 12} more");
                return $"[{string.Join("; ", parts)}]";
            }

            var prefab = em.HasComponent<PrefabRef>(building) ? em.GetComponentData<PrefabRef>(building).m_Prefab : Entity.Null;
            sb.Append($"building {Name(building)}");
            using (var types = em.GetComponentTypes(building))
                sb.Append($"\n      components[{types.Length}]: {string.Join(", ", types.Select(t => t.GetManagedType()?.Name ?? t.ToString()).OrderBy(x => x))}");
            if (prefab != Entity.Null)
            {
                if (em.HasComponent<BuildingData>(prefab)) sb.Append($"\n      prefab BuildingData flags: {em.GetComponentData<BuildingData>(prefab).m_Flags}");
                var pdata = new List<string>();
                if (em.HasComponent<PowerPlantData>(prefab)) pdata.Add($"PowerPlantData={em.GetComponentData<PowerPlantData>(prefab).m_ElectricityProduction}");
                if (em.HasComponent<SolarPoweredData>(prefab)) pdata.Add($"SolarPoweredData={em.GetComponentData<SolarPoweredData>(prefab).m_Production}");
                if (em.HasComponent<WindPoweredData>(prefab)) pdata.Add($"WindPoweredData={em.GetComponentData<WindPoweredData>(prefab).m_Production}");
                if (em.HasComponent<BatteryData>(prefab)) { var b = em.GetComponentData<BatteryData>(prefab); pdata.Add($"BatteryData cap={b.m_Capacity} out={b.m_PowerOutput}"); }
                if (em.HasComponent<Game.Prefabs.TransformerData>(prefab)) pdata.Add("TransformerData");
                if (em.HasBuffer<Game.Prefabs.SubNet>(prefab))
                {
                    var psn = em.GetBuffer<Game.Prefabs.SubNet>(prefab, true);
                    var markers = new List<string>();
                    for (var i = 0; i < psn.Length; i++)
                        if (em.HasComponent<ElectricityConnectionData>(psn[i].m_Prefab))
                        {
                            var ec = em.GetComponentData<ElectricityConnectionData>(psn[i].m_Prefab);
                            markers.Add($"'{prefabs.GetPrefabName(psn[i].m_Prefab)}' {ec.m_Voltage} cap={ec.m_Capacity} local={F(psn[i].m_Curve.a)} nodes={psn[i].m_NodeIndex}");
                        }
                    pdata.Add($"prefab SubNet[{psn.Length}] markers: {(markers.Count == 0 ? "none" : string.Join("; ", markers))}");
                }
                sb.Append($"\n      prefab: {string.Join(", ", pdata)}");
            }
            if (em.HasComponent<ElectricityProducer>(building))
            {
                var p = em.GetComponentData<ElectricityProducer>(building);
                sb.Append($"\n      ElectricityProducer capacity={p.m_Capacity} lastProduction={p.m_LastProduction}");
            }
            if (em.HasComponent<ElectricityConsumer>(building))
            {
                var c = em.GetComponentData<ElectricityConsumer>(building);
                sb.Append($"\n      ElectricityConsumer wanted={c.m_WantedConsumption} fulfilled={c.m_FulfilledConsumption} flags={c.m_Flags}");
            }
            if (em.HasComponent<Game.Buildings.Battery>(building))
            {
                var b = em.GetComponentData<Game.Buildings.Battery>(building);
                sb.Append($"\n      Battery stored={b.m_StoredEnergy} capacity={b.m_Capacity} lastFlow={b.m_LastFlow}");
            }
            if (em.HasComponent<ElectricityBuildingConnection>(building))
            {
                var c = em.GetComponentData<ElectricityBuildingConnection>(building);
                sb.Append("\n      ElectricityBuildingConnection:");
                if (c.m_TransformerNode != Entity.Null) sb.Append($"\n        transformerNode {Name(c.m_TransformerNode)} edges {Edges(c.m_TransformerNode)}");
                void EdgeLine(string label, Entity fe, bool endIsBuildingNode)
                {
                    if (fe == Entity.Null) return;
                    if (!em.HasComponent<ElectricityFlowEdge>(fe)) { sb.Append($"\n        {label} {fe.Index} (no flow edge data)"); return; }
                    var d = em.GetComponentData<ElectricityFlowEdge>(fe);
                    var node = endIsBuildingNode ? d.m_End : d.m_Start;
                    sb.Append($"\n        {label} cap={d.m_Capacity} flow={d.m_Flow}{(d.isDisconnected ? " DISCONNECTED" : "")}; node {Name(node)} edges {Edges(node)}");
                }
                EdgeLine("producerEdge", c.m_ProducerEdge, true);
                EdgeLine("consumerEdge", c.m_ConsumerEdge, false);
                EdgeLine("chargeEdge", c.m_ChargeEdge, false);
                EdgeLine("dischargeEdge", c.m_DischargeEdge, true);
            }
            else sb.Append("\n      NO ElectricityBuildingConnection");

            // Sub-nets.
            if (em.HasBuffer<Game.Net.SubNet>(building))
            {
                var buf = em.GetBuffer<Game.Net.SubNet>(building, true);
                sb.Append($"\n      sub-nets[{buf.Length}]:");
                var shown = 0;
                for (var i = 0; i < buf.Length; i++)
                {
                    var sn = buf[i].m_SubNet;
                    var isMarker = em.Exists(sn) && em.HasComponent<PrefabRef>(sn) && em.HasComponent<ElectricityConnectionData>(em.GetComponentData<PrefabRef>(sn).m_Prefab);
                    if (!isMarker && shown >= 6) continue; // site paths: a few are enough
                    shown++;
                    sb.Append($"\n        {Name(sn)}");
                    if (!em.Exists(sn)) continue;
                    if (em.HasComponent<Deleted>(sn)) sb.Append(" DELETED");
                    if (em.HasComponent<Node>(sn)) sb.Append($" node pos={F(em.GetComponentData<Node>(sn).m_Position)}");
                    if (em.HasComponent<Edge>(sn)) { var ed = em.GetComponentData<Edge>(sn); sb.Append($" edge {ed.m_Start.Index}->{ed.m_End.Index}"); }
                    if (em.HasComponent<Orphan>(sn)) sb.Append(" Orphan");
                    if (em.HasComponent<Owner>(sn)) sb.Append($" owner={em.GetComponentData<Owner>(sn).m_Owner.Index}");
                    if (!isMarker) continue;
                    if (em.HasComponent<ElectricityValveConnection>(sn))
                    {
                        var v = em.GetComponentData<ElectricityValveConnection>(sn).m_ValveNode;
                        sb.Append($"\n          valve {Name(v)} edges {Edges(v)}");
                    }
                    else sb.Append("\n          no ElectricityValveConnection");
                    if (em.HasComponent<ElectricityNodeConnection>(sn))
                    {
                        var n = em.GetComponentData<ElectricityNodeConnection>(sn).m_ElectricityNode;
                        sb.Append($"\n          markerNode {Name(n)} edges {Edges(n)}");
                    }
                    else sb.Append("\n          no ElectricityNodeConnection");
                    if (em.HasBuffer<ConnectedEdge>(sn))
                    {
                        var ce = em.GetBuffer<ConnectedEdge>(sn, true);
                        var parts = new List<string>();
                        for (var j = 0; j < ce.Length; j++)
                        {
                            var e = ce[j].m_Edge;
                            var enc = em.Exists(e) && em.HasComponent<ElectricityNodeConnection>(e);
                            parts.Add($"{Name(e)}{(em.Exists(e) && em.HasComponent<Owner>(e) ? " owned" : "")} elecNode={(enc ? Name(em.GetComponentData<ElectricityNodeConnection>(e).m_ElectricityNode) : "none")}");
                        }
                        sb.Append($"\n          ConnectedEdge[{ce.Length}]: {string.Join("; ", parts)}");
                    }
                    else sb.Append("\n          no ConnectedEdge buffer");
                }
            }
            else sb.Append("\n      no Game.Net.SubNet buffer");

            // Road edge.
            if (em.HasComponent<Building>(building))
            {
                var road = em.GetComponentData<Building>(building).m_RoadEdge;
                sb.Append($"\n      roadEdge {Name(road)}");
                if (road != Entity.Null && em.Exists(road))
                {
                    if (em.HasComponent<ElectricityNodeConnection>(road))
                    {
                        var n = em.GetComponentData<ElectricityNodeConnection>(road).m_ElectricityNode;
                        sb.Append($" flowNode {Name(n)} edges {Edges(n)}");
                    }
                    else sb.Append(" NO ElectricityNodeConnection (road carries no low-voltage graph)");
                    if (em.HasBuffer<ConnectedBuilding>(road)) sb.Append($"; connectedBuildings={em.GetBuffer<ConnectedBuilding>(road, true).Length}");
                    if (em.HasComponent<Edge>(road))
                    {
                        var ed = em.GetComponentData<Edge>(road);
                        foreach (var end in new[] { ed.m_Start, ed.m_End })
                            if (em.Exists(end) && em.HasComponent<ElectricityNodeConnection>(end))
                                sb.Append($"\n        road node {Name(end)} flowNode edges {Edges(em.GetComponentData<ElectricityNodeConnection>(end).m_ElectricityNode)}");
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>Sun factor exactly as PowerPlantAISystem.OnUpdate computes it (max(0, -sun.forward.y) ×
        /// intensity / 110000, × the cloudiness penalty). The HDRP light data is read by reflection.</summary>
        public static string SunFactor(World world)
        {
            try
            {
                var planetary = world.GetExistingSystemManaged<PlanetarySystem>();
                if (planetary == null) return "sun: no PlanetarySystem";
                var sun = planetary.SunLight;
                if (!sun.isValid) return "sun: light not valid -> solar factor 0";
                var fy = sun.transform != null ? sun.transform.forward.y : 0f;
                var data = typeof(PlanetarySystem.LightData).GetProperty("additionalData")?.GetValue(sun); // HDRP type: not referenced
                float intensity = -1f;
                if (data != null)
                {
                    var pi = data.GetType().GetProperty("intensity");
                    if (pi != null) intensity = Convert.ToSingle(pi.GetValue(data));
                }
                var raw = math.max(0f, -fy) * intensity / 110000f;
                var climate = world.GetExistingSystemManaged<ClimateSystem>();
                var cloud = climate != null ? climate.cloudiness.value : 0f;
                return $"sun: forward.y={fy:0.###} intensity={intensity:0} raw={raw:0.###} cloudiness={cloud:0.##} (solar output = production x efficiency x raw x lerp(1, 1-penalty, cloudiness))";
            }
            catch (Exception e) { return "sun: " + e.Message; }
        }

        private static IEnumerable<Entity> MarkerNodes(EntityManager em, Entity building)
        {
            if (!em.HasBuffer<Game.Net.SubNet>(building)) yield break;
            var buf = em.GetBuffer<Game.Net.SubNet>(building, true);
            var list = new List<Entity>();
            for (var i = 0; i < buf.Length; i++)
            {
                var sn = buf[i].m_SubNet;
                if (!em.Exists(sn) || em.HasComponent<Deleted>(sn) || !em.HasComponent<Node>(sn) || !em.HasComponent<PrefabRef>(sn)) continue;
                if (em.HasComponent<ElectricityConnectionData>(em.GetComponentData<PrefabRef>(sn).m_Prefab)) list.Add(sn);
            }
            foreach (var e in list) yield return e;
        }

        /// <summary>Flow edges from the marker's flow node to a net edge's flow node (the road).</summary>
        private static int MarkerRoadLinks(EntityManager em, Entity marker)
        {
            if (!em.HasComponent<ElectricityNodeConnection>(marker) || !em.HasBuffer<ConnectedEdge>(marker)) return 0;
            var mnode = em.GetComponentData<ElectricityNodeConnection>(marker).m_ElectricityNode;
            if (!em.Exists(mnode) || !em.HasBuffer<ConnectedFlowEdge>(mnode)) return 0;
            var targets = new HashSet<Entity>();
            var ce = em.GetBuffer<ConnectedEdge>(marker, true);
            for (var j = 0; j < ce.Length; j++)
                if (em.Exists(ce[j].m_Edge) && em.HasComponent<ElectricityNodeConnection>(ce[j].m_Edge))
                    targets.Add(em.GetComponentData<ElectricityNodeConnection>(ce[j].m_Edge).m_ElectricityNode);
            var n = 0;
            var fb = em.GetBuffer<ConnectedFlowEdge>(mnode, true);
            for (var i = 0; i < fb.Length; i++)
            {
                if (!em.HasComponent<ElectricityFlowEdge>(fb[i].m_Edge)) continue;
                var d = em.GetComponentData<ElectricityFlowEdge>(fb[i].m_Edge);
                if (targets.Contains(d.m_Start == mnode ? d.m_End : d.m_Start)) n++;
            }
            return n;
        }

        private static int FlowEdgeCount(EntityManager em, Entity node)
            => node != Entity.Null && em.Exists(node) && em.HasBuffer<ConnectedFlowEdge>(node) ? em.GetBuffer<ConnectedFlowEdge>(node, true).Length : 0;

        private static string F(float3 p) => $"({p.x:0.#},{p.y:0.#},{p.z:0.#})";
    }
}
