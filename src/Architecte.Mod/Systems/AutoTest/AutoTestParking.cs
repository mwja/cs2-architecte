using System.Collections.Generic;
using Architecte.Mod.Prefabs;
using Game.Buildings;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Runtime check of a placed building's basement parking and visitor access (Prefabs/BasementParkingBuilder):
    /// <list type="bullet">
    /// <item>spawn-location sub-objects: "Car Garage Location" markers (SpawnLocationData Parking + Car) and their car
    /// lane (SpawnLocation.m_ConnectedLane1: our drive sub-net, or the street), pedestrian spawn locations and their
    /// pedestrian lane;</item>
    /// <item>garage lanes the game made (RoadConnectionSystem: building sub-lanes with ConnectionLane Parking +
    /// GarageLane), their capacity Σ m_VehicleCapacity against the prefab's markers × max(1, round(SpaceMultiplier)),
    /// Σ m_VehicleCount, access restriction = the building;</item>
    /// <item>parked cars in the garage and on the surface parking lanes, split into residents' cars (owner household
    /// rents in this building) and visitors' (any other owner: workers, customers, guests).</item>
    /// </list></summary>
    public static class AutoTestParking
    {
        public struct Counts
        {
            public int Markers, MarkersCarLinked, MarkersOwnLane, MarkersStreetLane;
            public int PedSpawns, PedSpawnsLinked, PedSpawnsOwnLane, OtherPedSpawns;
            public int GarageLanes, GarageRestricted, Capacity, VehicleCount, Fee;
            public int ExpectedMarkers, ExpectedPedSpawns, ExpectedCapacity, PerMarker;
            public int GarageResident, GarageVisitor, GarageUnknown;
            public int SurfaceLanes, SurfaceResident, SurfaceVisitor, SurfaceUnknown;
            public int GarageParked => GarageResident + GarageVisitor + GarageUnknown;
            public int SurfaceParked => SurfaceResident + SurfaceVisitor + SurfaceUnknown;

            public bool StructureOk =>
                Markers == ExpectedMarkers && PedSpawns == ExpectedPedSpawns && GarageLanes == ExpectedMarkers &&
                MarkersCarLinked == Markers && PedSpawnsLinked == PedSpawns && Capacity == ExpectedCapacity;

            public override string ToString() =>
                $"basement: markers={Markers}/{ExpectedMarkers} (carLinked={MarkersCarLinked}: own={MarkersOwnLane} street={MarkersStreetLane}) " +
                $"pedSpawns={PedSpawns}/{ExpectedPedSpawns} (linked={PedSpawnsLinked}, own={PedSpawnsOwnLane}; other props' spawn spots {OtherPedSpawns}) " +
                $"garageLanes={GarageLanes} restricted={GarageRestricted} capacity={Capacity}/{ExpectedCapacity} (perMarker {PerMarker}) vehicleCount={VehicleCount} fee={Fee} " +
                $"garageParked={GarageParked} (residents {GarageResident}, visitors {GarageVisitor}, unknown {GarageUnknown}) " +
                $"surfaceParked={SurfaceParked} on {SurfaceLanes} lanes (residents {SurfaceResident}, visitors {SurfaceVisitor}, unknown {SurfaceUnknown}) " +
                $"structure={(StructureOk ? "OK" : "MISMATCH")}";
        }

        public static Counts Count(EntityManager em, PrefabSystem prefabs, Entity building)
        {
            var c = new Counts();
            if (building == Entity.Null || !em.Exists(building) || !em.HasComponent<PrefabRef>(building)) return c;
            var prefabEntity = em.GetComponentData<PrefabRef>(building).m_Prefab;
            if (prefabs.TryGetPrefab<BuildingPrefab>(prefabEntity, out var bp) && bp != null)
                c.ExpectedCapacity = BasementParkingBuilder.ExpectedCapacity(bp, out c.ExpectedMarkers, out c.PerMarker, out c.ExpectedPedSpawns);

            // Our "Pedestrian Spawn Location" prefab only: vanilla benches / picnic tables add their own sit spots.
            var ourPed = ParkingMarkerCatalog.Pedestrian != null && prefabs.TryGetEntity(ParkingMarkerCatalog.Pedestrian, out var pe) ? pe : Entity.Null;
            var subNets = new HashSet<Entity>();
            if (em.HasBuffer<Game.Net.SubNet>(building))
            {
                var nets = em.GetBuffer<Game.Net.SubNet>(building, true);
                for (var i = 0; i < nets.Length; i++) subNets.Add(nets[i].m_SubNet);
            }

            if (em.HasBuffer<Game.Objects.SubObject>(building))
            {
                var subs = em.GetBuffer<Game.Objects.SubObject>(building, true);
                for (var i = 0; i < subs.Length; i++)
                {
                    var e = subs[i].m_SubObject;
                    if (!em.Exists(e) || em.HasComponent<Deleted>(e) || !em.HasComponent<Game.Objects.SpawnLocation>(e) || !em.HasComponent<PrefabRef>(e)) continue;
                    var pf = em.GetComponentData<PrefabRef>(e).m_Prefab;
                    if (!em.HasComponent<SpawnLocationData>(pf)) continue;
                    var data = em.GetComponentData<SpawnLocationData>(pf);
                    var sl = em.GetComponentData<Game.Objects.SpawnLocation>(e);
                    var own = sl.m_ConnectedLane1 != Entity.Null && em.HasComponent<Owner>(sl.m_ConnectedLane1)
                              && (subNets.Contains(em.GetComponentData<Owner>(sl.m_ConnectedLane1).m_Owner) || em.GetComponentData<Owner>(sl.m_ConnectedLane1).m_Owner == building);
                    if (data.m_ConnectionType == RouteConnectionType.Parking && (data.m_RoadTypes & RoadTypes.Car) != 0)
                    {
                        c.Markers++;
                        if (sl.m_ConnectedLane1 == Entity.Null) continue;
                        c.MarkersCarLinked++;
                        if (own) c.MarkersOwnLane++; else c.MarkersStreetLane++;
                    }
                    else if (data.m_ConnectionType == RouteConnectionType.Pedestrian)
                    {
                        if (pf != ourPed) { c.OtherPedSpawns++; continue; }
                        c.PedSpawns++;
                        if (sl.m_ConnectedLane1 == Entity.Null) continue;
                        c.PedSpawnsLinked++;
                        if (own) c.PedSpawnsOwnLane++;
                    }
                }
            }

            var garage = new HashSet<Entity>();
            var surface = new HashSet<Entity>();
            if (em.HasBuffer<Game.Net.SubLane>(building))
            {
                var lanes = em.GetBuffer<Game.Net.SubLane>(building, true);
                for (var i = 0; i < lanes.Length; i++)
                {
                    var l = lanes[i].m_SubLane;
                    if (!em.Exists(l) || em.HasComponent<Deleted>(l)) continue;
                    if (em.HasComponent<Game.Net.ParkingLane>(l)) { surface.Add(l); continue; }
                    if (!em.HasComponent<GarageLane>(l) || !em.HasComponent<Game.Net.ConnectionLane>(l)) continue;
                    var cl = em.GetComponentData<Game.Net.ConnectionLane>(l);
                    if ((cl.m_Flags & ConnectionLaneFlags.Parking) == 0) continue;
                    garage.Add(l);
                    c.GarageLanes++;
                    if (cl.m_AccessRestriction == building) c.GarageRestricted++;
                    var g = em.GetComponentData<GarageLane>(l);
                    c.Capacity += g.m_VehicleCapacity;
                    c.VehicleCount += g.m_VehicleCount;
                    c.Fee += g.m_ParkingFee;
                }
            }
            c.SurfaceLanes = surface.Count;

            if (garage.Count + surface.Count > 0)
            {
                using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Vehicles.ParkedCar>()))
                using (var cars = q.ToEntityArray(Allocator.Temp))
                using (var parked = q.ToComponentDataArray<Game.Vehicles.ParkedCar>(Allocator.Temp))
                    for (var i = 0; i < cars.Length; i++)
                    {
                        var inGarage = garage.Contains(parked[i].m_Lane);
                        if (!inGarage && !surface.Contains(parked[i].m_Lane)) continue;
                        var who = Whose(em, cars[i], building);
                        if (inGarage) { if (who > 0) c.GarageResident++; else if (who < 0) c.GarageVisitor++; else c.GarageUnknown++; }
                        else { if (who > 0) c.SurfaceResident++; else if (who < 0) c.SurfaceVisitor++; else c.SurfaceUnknown++; }
                    }
            }
            return c;
        }

        /// <summary>+1 = the car's owner household rents in this building, -1 = someone else's car, 0 = no owner household.</summary>
        private static int Whose(EntityManager em, Entity car, Entity building)
        {
            if (!em.HasComponent<Owner>(car)) return 0;
            var owner = em.GetComponentData<Owner>(car).m_Owner;
            if (owner == Entity.Null || !em.Exists(owner)) return 0;
            if (!em.HasComponent<PropertyRenter>(owner)) return em.HasComponent<Game.Citizens.Household>(owner) ? -1 : 0;
            return em.GetComponentData<PropertyRenter>(owner).m_Property == building ? 1 : -1;
        }

        public static string Describe(EntityManager em, PrefabSystem prefabs, Entity building)
        {
            try { return Count(em, prefabs, building).ToString(); }
            catch (System.Exception e) { return "basement: error " + e.Message; }
        }
    }
}
