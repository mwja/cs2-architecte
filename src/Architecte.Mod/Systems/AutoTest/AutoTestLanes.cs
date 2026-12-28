using System.Text;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Runtime check of a placed building's lanes (site lanes from Road / Parking cells): counts the
    /// Game.Net.SubLane entities by kind, how many parking lanes the LaneConnectionSystem linked to a car lane
    /// (LaneConnection.m_StartLane) and a pedestrian lane (m_EndLane), how many slots they have, and whether they
    /// are registered as the building's ParkingLane spawn locations.</summary>
    public static class AutoTestLanes
    {
        public struct Counts
        {
            public int Lanes, Car, Parking, Pedestrian, Connection, ParkingLinkedCar, ParkingLinkedPed, ParkingLinkedOwnCar, ParkingSpawnLocations, Slots;
            public override string ToString() =>
                $"lanes={Lanes} car={Car} parking={Parking} ped={Pedestrian} connection={Connection} parkingLinked(car={ParkingLinkedCar}, own car={ParkingLinkedOwnCar}, ped={ParkingLinkedPed}) slots={Slots} parkingSpawnLocations={ParkingSpawnLocations}";
        }

        public static Counts Count(EntityManager em, Entity building)
        {
            var c = new Counts();
            if (building == Entity.Null || !em.HasBuffer<Game.Net.SubLane>(building)) return c;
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
                if (em.HasComponent<LaneConnection>(e))
                {
                    var lc = em.GetComponentData<LaneConnection>(e);
                    if (lc.m_StartLane != Entity.Null)
                    {
                        c.ParkingLinkedCar++;
                        if (em.HasComponent<Owner>(lc.m_StartLane) && em.GetComponentData<Owner>(lc.m_StartLane).m_Owner == building) c.ParkingLinkedOwnCar++;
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
            if (em.HasBuffer<SpawnLocationElement>(building))
            {
                var sl = em.GetBuffer<SpawnLocationElement>(building, true);
                for (var i = 0; i < sl.Length; i++) if (sl[i].m_Type == SpawnLocationType.ParkingLane) c.ParkingSpawnLocations++;
            }
            return c;
        }

        public static string Describe(EntityManager em, Entity building)
        {
            var sb = new StringBuilder();
            sb.Append(Count(em, building));
            if (em.HasComponent<Building>(building))
                sb.Append(em.GetComponentData<Building>(building).m_RoadEdge != Entity.Null ? " roadEdge=yes" : " roadEdge=none");
            return sb.ToString();
        }
    }
}
