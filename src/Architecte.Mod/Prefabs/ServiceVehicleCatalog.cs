using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Architecte.Core.Layout;
using Architecte.Mod.Assets;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Parking for a service building's own vehicles on its service bay cells, the vanilla way.
    ///
    /// <para>How vanilla shows parked service vehicles (decompile, game 1.7): <c>Game.Vehicles.ParkedVehiclesSystem</c>
    /// runs on every new (Created + Updated) building with OwnedVehicle and, for police stations, fire stations,
    /// hospitals, depots, ... creates the station's full fleet as PARKED vehicles (ParkedCar on a lane, PoliceCar /
    /// FireEngine / Ambulance flagged Disabled until needed). The spots come from the building's
    /// SpawnLocationElement buffer (Buildings/ReferencesSystem: every parking lane owned by the building, directly or
    /// through sub-objects/sub-nets), but only lanes with <c>ParkingLaneFlags.SpecialVehicles</c> (prefab
    /// <c>ParkingLane.m_SpecialVehicles</c>, LaneSystem: LaneFlags.PublicOnly) that are not virtual, slot by slot,
    /// skipping slots overlapped by other lanes; a vehicle only takes a slot it fits (VehicleUtils.GetParkingSize:
    /// vehicle bounds vs slot width × (slot depth + 0.4 m) for perpendicular slots, NetInitializeSystem:1655). No
    /// such lane, no parked vehicles: FireHouse01 has none, so its engines are spawned on dispatch at the building and
    /// deleted on return (PoliceCarAISystem/FireEngineAISystem: Returning + ParkingSpaceReached → ParkCar, else
    /// Deleted). With them, dispatch reuses a parked vehicle (PoliceStationAISystem.SpawnVehicle: PathInformation
    /// origin = a parked car → ParkedToMoving), the station's AI deletes parked ones beyond its capacity, and a car
    /// returning to the building targets those lanes (PathfindTargetSeeker: ParkingLane spawn locations with
    /// SpecialVehicles answer PathMethod.SpecialParking) and parks there again.</para>
    ///
    /// <para>Vanilla puts those lanes in its service parking decals ("ParkingLotServiceDecal01" … = lane
    /// "Invisible SpecialParking Lane - Perpendicular 2.9x5.9", 3x7.7, LongServiceDecal 4x10.5 / 4x13). We put the
    /// lane straight into the building's ObjectSubLanes, one lane per slot, like our car parking
    /// (<see cref="SiteLaneBuilder"/>): LaneConnectionSystem links it to our drive pathway in the adjacent road cell.
    /// The lane per vehicle class is the smallest special perpendicular lane whose slot fits the largest ground vehicle
    /// of that service (ObjectGeometryData of the PoliceCarData / FireEngineData / AmbulanceData prefabs; read after
    /// prefab initialisation, at registration).</para></summary>
    public static class ServiceVehicleCatalog
    {
        public sealed class Entry
        {
            public ServiceVehicleClass Class;
            public NetLanePrefab Lane;
            public BayFootprint Footprint;
            /// <summary>Largest vehicle (width x length, m) and how many prefabs were measured.</summary>
            public float2 Vehicle;
            public int Measured;
            public string Note = "";
        }

        private static readonly Dictionary<ServiceVehicleClass, Entry> s_Entries = new Dictionary<ServiceVehicleClass, Entry>();
        public static string Summary { get; private set; } = "not read";
        public static List<NetLanePrefab> SpecialLanes { get; } = new List<NetLanePrefab>();

        public static Entry For(ServiceVehicleClass c) => s_Entries.TryGetValue(c, out var e) ? e : null;

        /// <summary>The slot the bays are planned with: the chosen lane's, else the core default for the class.</summary>
        public static BayFootprint FootprintFor(ServiceVehicleClass c)
        {
            var e = For(c);
            return e != null && e.Footprint.IsValid ? e.Footprint : BayFootprint.Default(c);
        }

        public static void Read(EntityManager em, PrefabSystem prefabs = null)
        {
            s_Entries.Clear();
            SpecialLanes.Clear();
            foreach (var p in VanillaPrefabIndex.OfType<NetLanePrefab>())
            {
                if (p == null || p.GetType() != typeof(NetLanePrefab)) continue; // geometry-less = invisible
                if (!p.TryGet<Game.Prefabs.ParkingLane>(out var pl) || !pl.m_SpecialVehicles) continue;
                if ((pl.m_RoadType & Game.Net.RoadTypes.Car) == 0 || math.abs(pl.m_SlotAngle - 90f) > 1f || pl.m_SlotSize.x < 1.5f) continue;
                SpecialLanes.Add(p);
            }
            SpecialLanes.Sort((a, b) => Area(a).CompareTo(Area(b)) != 0 ? Area(a).CompareTo(Area(b)) : string.CompareOrdinal(a.name, b.name));

            var sb = new StringBuilder($"special perpendicular lanes [{string.Join(", ", SpecialLanes.Select(l => $"'{l.name}' {Slot(l).x:0.##}x{Slot(l).y:0.##}"))}]");
            foreach (ServiceVehicleClass c in Enum.GetValues(typeof(ServiceVehicleClass)))
            {
                if (c == ServiceVehicleClass.None) continue;
                var e = new Entry { Class = c };
                try { Measure(em, prefabs, c, e); }
                catch (Exception ex) { e.Note = "measure failed: " + ex.Message; }
                Choose(e);
                s_Entries[c] = e;
                sb.Append($"; {c}: lane '{e.Lane?.name ?? "-"}' slot {e.Footprint} vehicle {e.Vehicle.x:0.##}x{e.Vehicle.y:0.##} ({e.Measured} prefabs){(e.Note.Length > 0 ? " " + e.Note : "")}");
            }
            Summary = sb.ToString();
            Mod.Log.Info("[Architecte] Service vehicle bays: " + Summary);
        }

        private static float2 Slot(NetLanePrefab p) => p.TryGet<Game.Prefabs.ParkingLane>(out var pl) ? pl.m_SlotSize : default;
        private static float Area(NetLanePrefab p) { var s = Slot(p); return s.x * s.y; }

        private static void Measure(EntityManager em, PrefabSystem prefabs, ServiceVehicleClass c, Entry e)
        {
            ComponentType kind;
            switch (c)
            {
                case ServiceVehicleClass.Car: kind = ComponentType.ReadOnly<PoliceCarData>(); break;
                case ServiceVehicleClass.Van: kind = ComponentType.ReadOnly<AmbulanceData>(); break;
                case ServiceVehicleClass.Truck: kind = ComponentType.ReadOnly<FireEngineData>(); break;
                default: return;
            }
            using var q = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { kind, ComponentType.ReadOnly<ObjectGeometryData>(), ComponentType.ReadOnly<CarData>(), ComponentType.ReadOnly<PrefabData>() },
                None = new[] { ComponentType.ReadOnly<HelicopterData>(), ComponentType.ReadOnly<AircraftData>() },
            });
            using var geos = q.ToComponentDataArray<ObjectGeometryData>(Allocator.Temp);
            using var ents = q.ToEntityArray(Allocator.Temp);
            var max = float2.zero;
            var measured = 0;
            for (var i = 0; i < geos.Length; i++)
            {
                var size = MathUtils.Size(geos[i].m_Bounds.xz); // (width, length): what VehicleUtils.GetParkingSize compares
                // At WorldReady the vehicles' ObjectGeometryData bounds can still be empty (mesh bounds are filled in
                // later): fall back to the serialized RenderPrefab bounds of the prefab's meshes.
                if ((size.x < 0.5f || size.y < 0.5f) && prefabs != null) size = MeshSize(prefabs, ents[i]);
                if (size.x < 0.5f || size.y < 0.5f) continue;
                max = math.max(max, size);
                measured++;
            }
            e.Vehicle = max;
            e.Measured = measured;
            if (measured == 0 && geos.Length > 0) e.Note = $"{geos.Length} prefab(s) without bounds: default slot";
        }

        private static float2 MeshSize(PrefabSystem prefabs, Entity e)
        {
            if (!(prefabs.GetPrefab<PrefabBase>(e) is ObjectGeometryPrefab og) || og.m_Meshes == null) return float2.zero;
            var any = false;
            var b = default(Colossal.Mathematics.Bounds3);
            foreach (var m in og.m_Meshes)
            {
                if (!(m?.m_Mesh is RenderPrefab r)) continue;
                var mb = r.bounds;
                mb.min += m.m_Position; mb.max += m.m_Position;
                b = any ? b | mb : mb;
                any = true;
            }
            return any ? MathUtils.Size(b.xz) : float2.zero;
        }

        /// <summary>Smallest special lane that fits the measured vehicle (perpendicular slot: width x (depth + 0.4));
        /// without measurements the lane whose slot is the core default for the class.</summary>
        private static void Choose(Entry e)
        {
            var def = BayFootprint.Default(e.Class);
            NetLanePrefab pick = null;
            if (e.Measured > 0)
                pick = SpecialLanes.FirstOrDefault(l => Slot(l).x + 0.001f >= e.Vehicle.x && Slot(l).y + 0.4f + 0.001f >= e.Vehicle.y);
            if (pick == null)
                pick = SpecialLanes.FirstOrDefault(l => math.abs(Slot(l).x - def.Width) < 0.05f && math.abs(Slot(l).y - def.Depth) < 0.05f);
            if (pick == null && e.Measured > 0) { pick = SpecialLanes.LastOrDefault(); e.Note = "no lane fits; largest used"; }
            e.Lane = pick;
            e.Footprint = pick != null ? new BayFootprint(Slot(pick).x, Slot(pick).y) : def;
        }

        /// <summary>One special parking lane per bay slot (exactly one slot long; slots lie to the right of the curve,
        /// which the core orders AisleA → AisleB), node indices after <paramref name="firstNode"/>.</summary>
        public static List<ObjectSubLaneInfo> Lanes(ServiceBayPlan plan, NetLanePrefab lane, BuildingSpace space, int firstNode)
        {
            var list = new List<ObjectSubLaneInfo>();
            if (plan == null || lane == null || plan.Count == 0) return list;
            var node = firstNode;
            foreach (var s in plan.Slots)
            {
                var mid = (s.AisleA + s.AisleB) * 0.5f;
                var dir = (s.AisleB - s.AisleA).Normalized;
                var half = plan.Footprint.Width * 0.5f + 0.0025f;
                UnityEngine.Vector3 ga = space.Point(mid - dir * half), gd = space.Point(mid + dir * half);
                float3 fa = new float3(ga.x, 0f, ga.z), fd = new float3(gd.x, 0f, gd.z);
                list.Add(new ObjectSubLaneInfo
                {
                    m_LanePrefab = lane,
                    m_BezierCurve = new Bezier4x3(fa, math.lerp(fa, fd, 1f / 3f), math.lerp(fa, fd, 2f / 3f), fd),
                    m_NodeIndex = new int2(node, node + 1),
                    m_ParentMesh = new int2(-1, -1),
                });
                node += 2;
            }
            return list;
        }

        /// <summary>Appends the bay lanes to the prefab's ObjectSubLanes (after the site parking lanes; call before
        /// PropAttacher, which appends boundary lanes above the highest node index).</summary>
        public static int Apply(BuildingPrefab prefab, ServiceBayPlan plan, NetLanePrefab lane, BuildingSpace space)
        {
            if (plan == null || lane == null || plan.Count == 0) return 0;
            var existing = prefab.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null ? sl.m_SubLanes : new ObjectSubLaneInfo[0];
            var baseNode = 0;
            foreach (var l in existing) if (l != null) baseNode = math.max(baseNode, math.cmax(l.m_NodeIndex) + 1);
            var lanes = Lanes(plan, lane, space, baseNode);
            if (sl == null) sl = prefab.AddComponent<ObjectSubLanes>();
            sl.m_SubLanes = existing.Concat(lanes).ToArray();
            return lanes.Count;
        }
    }
}
