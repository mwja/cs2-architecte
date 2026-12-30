using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Layout;
using Game.Common;
using Game.Creatures;
using Game.Objects;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>Where citizens stand, appear and vanish on and around one placed Architecte lot (doors check,
    /// BuildingEntrances). Samples walking Human creatures (Game.Creatures.Human + Resident, no CurrentVehicle,
    /// not Unspawned) inside the lot or on the sidewalk strip in front of it, in core lot space
    /// (x along the frontage, z from the street). Each sample is classed: on a Parking cell, within
    /// <see cref="DoorRadius"/> of a door (per door), on the lot elsewhere, or on the sidewalk strip. A creature
    /// first seen, or last seen, at least <see cref="EdgeMargin"/> inside the watched area counts as an appearance /
    /// vanishing there (spawned at a door, got out of / into a car, deleted at a door); distinct positions on a 2 m grid.</summary>
    public sealed class PedestrianWatch
    {
        public const float DoorRadius = 4f;
        public const float EdgeMargin = 2f;
        private const float Front = 6f; // metres of street side (sidewalk) watched in front of the lot

        public readonly Entity Building;
        private readonly float3 m_Pos;
        private readonly quaternion m_InvRot;
        private readonly int m_W, m_D;
        private readonly LotLayout m_Layout;
        private readonly List<float2> m_Doors;
        private Dictionary<Entity, float2> m_Prev = new Dictionary<Entity, float2>();

        public int Samples, Seen, OnParking, NearDoor, OnLot, Sidewalk;
        private readonly int[] m_PerDoor;
        private readonly HashSet<Entity> m_People = new HashSet<Entity>();
        private readonly Dictionary<int2, int> m_Appear = new Dictionary<int2, int>(), m_Vanish = new Dictionary<int2, int>();
        private readonly int[] m_AppearDoor, m_VanishDoor;
        private int m_AppearParking, m_VanishParking, m_AppearOther, m_VanishOther, m_VanishCar;

        public PedestrianWatch(EntityManager em, Entity building, int lotW, int lotD, LotLayout layout, List<float2> doors)
        {
            Building = building;
            var t = em.GetComponentData<Transform>(building);
            m_Pos = t.m_Position; m_InvRot = math.inverse(t.m_Rotation);
            m_W = lotW; m_D = lotD;
            m_Layout = layout != null && layout.Width == lotW && layout.Depth == lotD ? layout : null;
            m_Doors = doors ?? new List<float2>();
            m_PerDoor = new int[m_Doors.Count];
            m_AppearDoor = new int[m_Doors.Count];
            m_VanishDoor = new int[m_Doors.Count];
        }

        private float2 Core(float3 world)
        {
            var local = math.mul(m_InvRot, world - m_Pos);
            return new float2(m_W * 4f - local.x, m_D * 4f - local.z);
        }

        private bool Inside(float2 p, float margin) =>
            p.x >= -2f + margin && p.x <= m_W * 8f + 2f - margin && p.y >= -Front + margin && p.y <= m_D * 8f + 2f - margin;

        private bool IsParking(float2 p)
        {
            if (m_Layout == null || p.y < 0f) return false;
            int x = (int)math.floor(p.x / 8f), z = (int)math.floor(p.y / 8f);
            return m_Layout.InBounds(x, z) && m_Layout[x, z] == CellFunction.Parking;
        }

        private int Door(float2 p)
        {
            int best = -1; var bd = DoorRadius;
            for (var i = 0; i < m_Doors.Count; i++) { var d = math.distance(p, m_Doors[i]); if (d <= bd) { bd = d; best = i; } }
            return best;
        }

        private void Event(float2 p, bool appear)
        {
            var key = new int2((int)math.floor(p.x / 2f), (int)math.floor(p.y / 2f));
            var map = appear ? m_Appear : m_Vanish;
            map.TryGetValue(key, out var n); map[key] = n + 1;
            var door = Door(p);
            if (door >= 0) { if (appear) m_AppearDoor[door]++; else m_VanishDoor[door]++; }
            else if (IsParking(p)) { if (appear) m_AppearParking++; else m_VanishParking++; }
            else { if (appear) m_AppearOther++; else m_VanishOther++; }
        }

        /// <summary>One sample: <paramref name="humans"/>/<paramref name="positions"/> = every walking human now.</summary>
        public void Sample(EntityManager em, NativeArray<Entity> humans, NativeArray<Transform> positions)
        {
            Samples++;
            var now = new Dictionary<Entity, float2>();
            for (var i = 0; i < humans.Length; i++)
            {
                var p = Core(positions[i].m_Position);
                if (!Inside(p, 0f)) continue;
                now[humans[i]] = p;
                Seen++;
                m_People.Add(humans[i]);
                var door = Door(p);
                if (p.y < 0f) Sidewalk++;
                else if (IsParking(p)) OnParking++;
                else if (door >= 0) { NearDoor++; m_PerDoor[door]++; }
                else OnLot++;
                if (Samples > 1 && !m_Prev.ContainsKey(humans[i]) && Inside(p, EdgeMargin)) Event(p, true);
            }
            foreach (var kv in m_Prev)
            {
                if (now.ContainsKey(kv.Key) || !Inside(kv.Value, EdgeMargin)) continue;
                var e = kv.Key;
                var gone = !em.Exists(e) || em.HasComponent<Deleted>(e) || em.HasComponent<Unspawned>(e);
                var inCar = !gone && em.HasComponent<CurrentVehicle>(e);
                if (!gone && !inCar) continue; // walked out of the area (or jumped): not a vanishing
                if (inCar) m_VanishCar++;
                Event(kv.Value, false);
            }
            m_Prev = now;
        }

        public int AppearPositions => m_Appear.Count;
        public int VanishPositions => m_Vanish.Count;
        public int DoorsUsed => Enumerable.Range(0, m_Doors.Count).Count(i => m_AppearDoor[i] + m_VanishDoor[i] > 0);
        public int AppearAtDoors => m_AppearDoor.Sum();
        public int VanishAtDoors => m_VanishDoor.Sum();
        public int AppearParking => m_AppearParking;
        public int VanishParking => m_VanishParking;
        public int People => m_People.Count;

        private static string Top(Dictionary<int2, int> m) =>
            string.Join(" ", m.OrderByDescending(kv => kv.Value).Take(6).Select(kv => $"({kv.Key.x * 2 + 1},{kv.Key.y * 2 + 1})x{kv.Value}"));

        public override string ToString() =>
            $"pedestrians: {Samples} samples, {People} people, {Seen} sightings: parking {OnParking}, nearDoor {NearDoor}, lotElsewhere {OnLot}, sidewalk {Sidewalk}" +
            (m_Layout == null ? " (no layout: parking cells unknown)" : "") +
            $" | perDoor [{string.Join(" ", m_Doors.Select((d, i) => $"({d.x:0.#},{d.y:0.#}):{m_PerDoor[i]}"))}]" +
            $" | appear {m_Appear.Values.Sum()} at {AppearPositions} position(s) (doors [{string.Join(",", m_AppearDoor)}], parking {m_AppearParking}, other {m_AppearOther}) top {Top(m_Appear)}" +
            $" | vanish {m_Vanish.Values.Sum()} at {VanishPositions} position(s) (doors [{string.Join(",", m_VanishDoor)}], parking {m_VanishParking}, other {m_VanishOther}; into a car {m_VanishCar}) top {Top(m_Vanish)}" +
            $" | doorsUsed {DoorsUsed}/{m_Doors.Count}";

        /// <summary>Every walking human: Human + Resident + Transform, not in a vehicle, not hidden.</summary>
        public static EntityQuery Query(EntityManager em) => em.CreateEntityQuery(new EntityQueryDesc
        {
            All = new[] { ComponentType.ReadOnly<Human>(), ComponentType.ReadOnly<Resident>(), ComponentType.ReadOnly<Transform>() },
            None = new[] { ComponentType.ReadOnly<CurrentVehicle>(), ComponentType.ReadOnly<Unspawned>(), ComponentType.ReadOnly<Deleted>(), ComponentType.ReadOnly<Temp>() },
        });
    }
}
