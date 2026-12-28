using System.Collections.Generic;
using System.Text;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Runtime check of a placed building's site nets and parking (Road / Parking cells):
    /// <list type="bullet">
    /// <item>its own sub-lanes by kind (the parking lanes live here), slot count, ParkingLane spawn locations;</item>
    /// <item>its sub-nets (the invisible drive pathway): edges, nodes, their car / pedestrian lanes;</item>
    /// <item>the street link: sub-net nodes attached to the building's road edge (Edge's ConnectedNode buffer, the
    /// LocalConnect result) and the road edge's connection lanes whose path nodes belong to our sub-net;</item>
    /// <item>parking links from LaneConnectionSystem (LaneConnection.m_StartLane = car lane, m_EndLane =
    /// pedestrian lane), and whether that car lane is ours (owner chain reaches the building / is a sub-net);</item>
    /// <item>usage: parked cars on our parking lanes (ParkedCar.m_Lane) and cars whose Target is the building or
    /// one of its parking lanes.</item>
    /// </list></summary>
    public static class AutoTestLanes
    {
        public struct Counts
        {
            public int Lanes, Car, Parking, Pedestrian, Connection, Slots, ParkingSpawnLocations;
            public int ParkingLinkedCar, ParkingLinkedPed, ParkingLinkedOwnCar, ParkingLinkedSubNet;
            public int SubNetEdges, SubNetNodes, SubNetCarLanes, SubNetPedLanes;
            public int StreetAttachedNodes, StreetConnectionLanes;
            public int ParkedCars, CarsHeading;
            public bool RoadEdge;

            public override string ToString() =>
                $"lanes={Lanes} car={Car} parking={Parking} ped={Pedestrian} connection={Connection} slots={Slots} parkingSpawnLocations={ParkingSpawnLocations} " +
                $"parkingLinked(car={ParkingLinkedCar}, own car={ParkingLinkedOwnCar}, subnet car={ParkingLinkedSubNet}, ped={ParkingLinkedPed}) " +
                $"subNets(edges={SubNetEdges}, nodes={SubNetNodes}, carLanes={SubNetCarLanes}, pedLanes={SubNetPedLanes}) " +
                $"street(attachedNodes={StreetAttachedNodes}, connectionLanes={StreetConnectionLanes}) parkedCars={ParkedCars} carsHeading={CarsHeading}";
        }

        public static Counts Count(EntityManager em, Entity building)
        {
            var c = new Counts();
            if (building == Entity.Null || !em.Exists(building)) return c;

            // Sub-nets: edges and nodes owned by the building.
            var subNodes = new HashSet<int>();
            var subNetEntities = new HashSet<Entity>();
            if (em.HasBuffer<Game.Net.SubNet>(building))
            {
                var nets = em.GetBuffer<Game.Net.SubNet>(building, true);
                for (var i = 0; i < nets.Length; i++)
                {
                    var n = nets[i].m_SubNet;
                    if (!em.Exists(n) || em.HasComponent<Deleted>(n)) continue;
                    subNetEntities.Add(n);
                    if (em.HasComponent<Edge>(n))
                    {
                        c.SubNetEdges++;
                        var edge = em.GetComponentData<Edge>(n);
                        subNodes.Add(edge.m_Start.Index);
                        subNodes.Add(edge.m_End.Index);
                    }
                    else if (em.HasComponent<Node>(n)) subNodes.Add(n.Index);
                    if (!em.HasBuffer<Game.Net.SubLane>(n)) continue;
                    var sl = em.GetBuffer<Game.Net.SubLane>(n, true);
                    for (var j = 0; j < sl.Length; j++)
                    {
                        var l = sl[j].m_SubLane;
                        if (em.HasComponent<Deleted>(l) || em.HasComponent<Game.Net.ConnectionLane>(l)) continue;
                        if (em.HasComponent<Game.Net.CarLane>(l)) c.SubNetCarLanes++;
                        if (em.HasComponent<Game.Net.PedestrianLane>(l)) c.SubNetPedLanes++;
                    }
                }
                c.SubNetNodes = subNodes.Count;
                foreach (var e in subNetEntities) subNodes.Add(e.Index);
            }

            // The building's own lanes (parking lanes are object sub-lanes of the building).
            var parkingLanes = new HashSet<Entity>();
            if (em.HasBuffer<Game.Net.SubLane>(building))
            {
                var lanes = em.GetBuffer<Game.Net.SubLane>(building, true);
                for (var i = 0; i < lanes.Length; i++)
                {
                    var e = lanes[i].m_SubLane;
                    if (em.HasComponent<Deleted>(e)) continue;
                    c.Lanes++;
                    if (em.HasComponent<Game.Net.ConnectionLane>(e)) c.Connection++;
                    if (em.HasComponent<Game.Net.CarLane>(e)) c.Car++;
                    if (em.HasComponent<Game.Net.PedestrianLane>(e)) c.Pedestrian++;
                    if (!em.HasComponent<Game.Net.ParkingLane>(e)) continue;
                    c.Parking++;
                    parkingLanes.Add(e);
                    if (em.HasComponent<LaneConnection>(e))
                    {
                        var lc = em.GetComponentData<LaneConnection>(e);
                        if (lc.m_StartLane != Entity.Null)
                        {
                            c.ParkingLinkedCar++;
                            if (OwnedBy(em, lc.m_StartLane, building)) c.ParkingLinkedOwnCar++;
                            if (em.HasComponent<Owner>(lc.m_StartLane) && subNetEntities.Contains(em.GetComponentData<Owner>(lc.m_StartLane).m_Owner)) c.ParkingLinkedSubNet++;
                        }
                        if (lc.m_EndLane != Entity.Null) c.ParkingLinkedPed++;
                    }
                    if (em.HasComponent<Curve>(e) && em.HasComponent<PrefabRef>(e))
                    {
                        var prefab = em.GetComponentData<PrefabRef>(e).m_Prefab;
                        if (em.HasComponent<ParkingLaneData>(prefab))
                            c.Slots += NetUtils.GetParkingSlotCount(em.GetComponentData<Curve>(e), em.GetComponentData<Game.Net.ParkingLane>(e), em.GetComponentData<ParkingLaneData>(prefab));
                    }
                }
            }
            if (em.HasBuffer<SpawnLocationElement>(building))
            {
                var sl = em.GetBuffer<SpawnLocationElement>(building, true);
                for (var i = 0; i < sl.Length; i++) if (sl[i].m_Type == SpawnLocationType.ParkingLane) c.ParkingSpawnLocations++;
            }

            // Street link: our sub-net nodes in the road edge's ConnectedNode buffer, and the road edge's lanes
            // that start or end on one of our nodes.
            if (em.HasComponent<Building>(building))
            {
                var road = em.GetComponentData<Building>(building).m_RoadEdge;
                c.RoadEdge = road != Entity.Null;
                if (road != Entity.Null && subNodes.Count > 0)
                {
                    if (em.HasBuffer<ConnectedNode>(road))
                    {
                        var cn = em.GetBuffer<ConnectedNode>(road, true);
                        for (var i = 0; i < cn.Length; i++) if (subNodes.Contains(cn[i].m_Node.Index)) c.StreetAttachedNodes++;
                    }
                    if (em.HasBuffer<Game.Net.SubLane>(road))
                    {
                        var rl = em.GetBuffer<Game.Net.SubLane>(road, true);
                        for (var i = 0; i < rl.Length; i++)
                        {
                            var l = rl[i].m_SubLane;
                            if (!em.HasComponent<Lane>(l) || em.HasComponent<Deleted>(l)) continue;
                            var lane = em.GetComponentData<Lane>(l);
                            if (subNodes.Contains(lane.m_StartNode.GetOwnerIndex()) || subNodes.Contains(lane.m_EndNode.GetOwnerIndex())) c.StreetConnectionLanes++;
                        }
                    }
                }
            }

            if (parkingLanes.Count > 0)
            {
                var parked = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Vehicles.ParkedCar>());
                using (var cars = parked.ToComponentDataArray<Game.Vehicles.ParkedCar>(Allocator.Temp))
                    foreach (var p in cars) if (parkingLanes.Contains(p.m_Lane)) c.ParkedCars++;
                var moving = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Vehicles.Car>(), ComponentType.ReadOnly<Target>(), ComponentType.Exclude<Game.Vehicles.ParkedCar>());
                using (var targets = moving.ToComponentDataArray<Target>(Allocator.Temp))
                    foreach (var t in targets) if (t.m_Target == building || parkingLanes.Contains(t.m_Target)) c.CarsHeading++;
            }
            return c;
        }

        private static bool OwnedBy(EntityManager em, Entity e, Entity building)
        {
            for (var guard = 0; guard < 8 && em.HasComponent<Owner>(e); guard++)
            {
                e = em.GetComponentData<Owner>(e).m_Owner;
                if (e == building) return true;
            }
            return false;
        }

        public static string Describe(EntityManager em, Entity building)
        {
            var c = Count(em, building);
            return c + (c.RoadEdge ? " roadEdge=yes" : " roadEdge=none");
        }
    }
}
