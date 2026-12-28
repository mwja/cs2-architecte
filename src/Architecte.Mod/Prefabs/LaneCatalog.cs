using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Prefabs;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Finds the vanilla lane prefabs Architecte uses for site roads and parking (read from MANAGED prefab
    /// components: we run before PrefabInitializeSystem, when ECS prefab data may still be zero), and logs a
    /// diagnostic of how vanilla buildings with parking define their sub-lanes / sub-objects / sub-nets.</summary>
    public static class LaneCatalog
    {
        /// <summary>Two-way car lane for driveways (null = site lanes disabled).</summary>
        public static NetLanePrefab DriveLane { get; private set; }
        /// <summary>Car parking lane with perpendicular (90°) slots.</summary>
        public static NetLanePrefab ParkingLane90 { get; private set; }
        /// <summary>Car parking lane with parallel (0°) slots (kerbside).</summary>
        public static NetLanePrefab ParkingLane0 { get; private set; }
        /// <summary>Pedestrian lane used by vanilla building sub-lanes (links parking to the street pavement).</summary>
        public static NetLanePrefab PedestrianLane { get; private set; }
        public static float2 ParkingSlotSize90 { get; private set; }
        public static string Summary { get; private set; } = "not read";

        public static bool Ready => DriveLane != null && ParkingLane90 != null;

        public static void Read(EntityManager em, PrefabSystem prefabSystem, bool logDiagnostics)
        {
            var lanes = new List<NetLanePrefab>();
            var laneQuery = em.CreateEntityQuery(ComponentType.ReadOnly<NetLaneData>(), ComponentType.ReadOnly<PrefabData>());
            using (var es = laneQuery.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                    if (prefabSystem.TryGetPrefab<NetLanePrefab>(e, out var p) && p != null) lanes.Add(p);
            lanes.Sort((a, b) => string.CompareOrdinal(a.name, b.name));

            // Usage count of each lane prefab in vanilla building sub-lanes: prefer what vanilla buildings use.
            var usage = new Dictionary<NetLanePrefab, int>();
            var buildings = new List<BuildingPrefab>();
            var bq = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<PrefabData>());
            using (var es = bq.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    if (!prefabSystem.TryGetPrefab<BuildingPrefab>(e, out var b) || b == null) continue;
                    if (b.name.StartsWith("Architecte", StringComparison.Ordinal)) continue;
                    if (!b.TryGet<ObjectSubLanes>(out var sl) || sl.m_SubLanes == null) continue;
                    var hasParking = false;
                    foreach (var s in sl.m_SubLanes)
                    {
                        if (s?.m_LanePrefab == null) continue;
                        usage.TryGetValue(s.m_LanePrefab, out var n);
                        usage[s.m_LanePrefab] = n + 1;
                        if (s.m_LanePrefab.Has<Game.Prefabs.ParkingLane>()) hasParking = true;
                    }
                    if (hasParking) buildings.Add(b);
                }
            buildings.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            int Used(NetLanePrefab p) => p != null && usage.TryGetValue(p, out var n) ? n : 0;

            DriveLane = Best(lanes.Where(p => p.TryGet<Game.Prefabs.CarLane>(out var c) && c.m_RoadType == Game.Net.RoadTypes.Car && c.m_Twoway && !c.m_BusLane
                                              && !p.Has<Game.Prefabs.ConnectionLane>() && !p.Has<Game.Prefabs.ParkingLane>()), Used);
            ParkingLane90 = Best(lanes.Where(p => p.TryGet<Game.Prefabs.ParkingLane>(out var pl) && pl.m_RoadType == Game.Net.RoadTypes.Car && !pl.m_SpecialVehicles
                                                  && math.abs(pl.m_SlotAngle - 90f) < 1f), Used);
            ParkingLane0 = Best(lanes.Where(p => p.TryGet<Game.Prefabs.ParkingLane>(out var pl) && pl.m_RoadType == Game.Net.RoadTypes.Car && !pl.m_SpecialVehicles
                                                 && pl.m_SlotAngle < 1f), Used);
            PedestrianLane = Best(lanes.Where(p => p.TryGet<Game.Prefabs.PedestrianLane>(out var pl) && !pl.m_OnWater && !p.Has<Game.Prefabs.ConnectionLane>()), Used);
            if (ParkingLane90 != null && ParkingLane90.TryGet<Game.Prefabs.ParkingLane>(out var p90)) ParkingSlotSize90 = p90.m_SlotSize;

            Summary = $"drive='{DriveLane?.name}'(used {Used(DriveLane)}) parking90='{ParkingLane90?.name}'(used {Used(ParkingLane90)}, slot {ParkingSlotSize90}) " +
                      $"parking0='{ParkingLane0?.name}'(used {Used(ParkingLane0)}) pedestrian='{PedestrianLane?.name}'(used {Used(PedestrianLane)})";
            Mod.Log.Info($"[Architecte] Site lane prefabs: {Summary}; {lanes.Count} lane prefabs, {buildings.Count} vanilla buildings with parking sub-lanes");
            if (!logDiagnostics) return;

            try { LogDiagnostics(lanes, usage, buildings); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Lane diagnostics failed"); }
        }

        private static NetLanePrefab Best(IEnumerable<NetLanePrefab> candidates, Func<NetLanePrefab, int> used)
        {
            NetLanePrefab best = null;
            foreach (var p in candidates)
                if (best == null || used(p) > used(best)) best = p;
            return best;
        }

        public static string DescribeLane(NetLanePrefab p)
        {
            if (p == null) return "null";
            var sb = new StringBuilder($"'{p.name}' ({p.GetType().Name})");
            if (p.TryGet<Game.Prefabs.CarLane>(out var c)) sb.Append($" Car[road={c.m_RoadType} width={c.m_Width} twoway={c.m_Twoway} start={c.m_StartingLane} end={c.m_EndingLane} bus={c.m_BusLane} maxSize={c.m_MaxSize}]");
            if (p.TryGet<Game.Prefabs.ParkingLane>(out var pl)) sb.Append($" Parking[road={pl.m_RoadType} slot={pl.m_SlotSize} angle={pl.m_SlotAngle} special={pl.m_SpecialVehicles}]");
            if (p.TryGet<Game.Prefabs.PedestrianLane>(out var pe)) sb.Append($" Ped[width={pe.m_Width} water={pe.m_OnWater}]");
            if (p.Has<Game.Prefabs.ConnectionLane>()) sb.Append(" Connection");
            sb.Append(" comps=[").Append(string.Join(",", p.components.Select(x => x.GetType().Name))).Append(']');
            return sb.ToString();
        }

        private static string V(float3 v) => $"({v.x:0.##},{v.y:0.##},{v.z:0.##})";

        private static void LogDiagnostics(List<NetLanePrefab> lanes, Dictionary<NetLanePrefab, int> usage, List<BuildingPrefab> buildings)
        {
            var sb = new StringBuilder("[Architecte] ===== Lane diagnostics (managed prefab data) =====");
            sb.Append("\n  Car / parking / connection / pedestrian lane prefabs:");
            foreach (var p in lanes)
            {
                if (!p.Has<Game.Prefabs.CarLane>() && !p.Has<Game.Prefabs.ParkingLane>() && !p.Has<Game.Prefabs.ConnectionLane>() && !p.Has<Game.Prefabs.PedestrianLane>()) continue;
                usage.TryGetValue(p, out var n);
                sb.Append($"\n    used={n} ").Append(DescribeLane(p));
            }
            // A few growables first (what zoned buildings do), then service buildings named like parking lots.
            var picks = new List<BuildingPrefab>();
            picks.AddRange(buildings.Where(b => b.Has<SpawnableBuilding>()).Take(5));
            picks.AddRange(buildings.Where(b => !b.Has<SpawnableBuilding>() && b.name.IndexOf("Parking", StringComparison.OrdinalIgnoreCase) >= 0).Take(2));
            sb.Append($"\n  Vanilla buildings with parking sub-lanes: {buildings.Count} (growable {buildings.Count(b => b.Has<SpawnableBuilding>())}); e.g. {string.Join(", ", buildings.Take(30).Select(b => b.name))}");
            foreach (var b in picks)
            {
                sb.Append($"\n  --- {b.name} lot={b.m_LotWidth}x{b.m_LotDepth} access={b.m_AccessType} comps=[{string.Join(",", b.components.Select(x => x.GetType().Name))}]");
                if (b.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null)
                    for (var i = 0; i < sl.m_SubLanes.Length; i++)
                    {
                        var s = sl.m_SubLanes[i];
                        sb.Append($"\n    lane[{i}] {s.m_LanePrefab?.name} a={V(s.m_BezierCurve.a)} b={V(s.m_BezierCurve.b)} c={V(s.m_BezierCurve.c)} d={V(s.m_BezierCurve.d)} node={s.m_NodeIndex} parentMesh={s.m_ParentMesh}");
                    }
                if (b.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
                    for (var i = 0; i < so.m_SubObjects.Length; i++)
                    {
                        var o = so.m_SubObjects[i];
                        var spawn = o.m_Object != null && o.m_Object.TryGet<Game.Prefabs.SpawnLocation>(out var sp) ? $" SPAWN[{sp.m_ConnectionType} road={sp.m_RoadTypes}]" : "";
                        if (spawn.Length == 0 && i > 40) continue;
                        sb.Append($"\n    obj[{i}] {o.m_Object?.name} pos={V(o.m_Position)} rot={o.m_Rotation.value} group={o.m_GroupIndex} parentMesh={o.m_ParentMesh}{spawn}");
                    }
                if (b.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null)
                    for (var i = 0; i < sn.m_SubNets.Length; i++)
                    {
                        var s = sn.m_SubNets[i];
                        sb.Append($"\n    net[{i}] {s.m_NetPrefab?.name} a={V(s.m_BezierCurve.a)} d={V(s.m_BezierCurve.d)} node={s.m_NodeIndex}");
                    }
            }
            Mod.Log.Info(sb.ToString());
        }
    }
}
