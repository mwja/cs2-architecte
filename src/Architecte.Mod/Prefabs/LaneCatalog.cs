using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Finds the vanilla prefabs Architecte's site roads and parking are built from, the way vanilla
    /// buildings do it, and dumps how vanilla buildings with car parking are put together (managed prefab data:
    /// at registration ECS prefab data is still zero, and dependency-only prefabs are not registered yet, see
    /// <see cref="VanillaPrefabIndex"/>).
    ///
    /// <list type="bullet">
    /// <item><b>Drive net</b>: an invisible <see cref="PathwayPrefab"/> with car lanes ("Invisible Car Path" /
    /// "Invisible Road Path" family, the nets the Parking Lot Tool mod also uses for aisles). Used as building
    /// ObjectSubNets. Pathways carry LocalConnectData (KeepOpen | RequireDeadend | ChooseBest | ChooseSides, layers
    /// incl. Road, search 4 m; NetInitializeSystem.cs:2170-2173), so the dead-end node on the lot's front edge
    /// attaches itself to the street edge and the street gets car/pedestrian connection lanes to it
    /// (GenerateNodesSystem.cs:901-967, LaneSystem.CreateEdgeConnectionLanes :2183).</item>
    /// <item><b>Parking lane</b>: the invisible 90° parking lane vanilla puts in its parking decals
    /// (ParkingLotDecal01's ObjectSubLanes = "Invisible Parking Lane - Perpendicular 2.9x5.9"). We put it straight
    /// into the building's ObjectSubLanes (no second marking on top of our own ground tiles). Any object lane with
    /// a parking lane gets ParkingLaneFlags.FindConnections (LaneSystem.cs:4697-4708), and LaneConnectionSystem
    /// links it to the nearest car lane and pedestrian lane among the owning BUILDING's sub-lanes, sub-nets and
    /// sub-areas (LaneConnectionSystem.cs:472-506, 544-662) = "parking close enough hooks onto a nearby net lane".</item>
    /// </list></summary>
    public static class LaneCatalog
    {
        /// <summary>Preferred drive nets, best first (names as in game; widths per Parking Lot Tool notes).</summary>
        public static readonly string[] DriveNetNames =
        {
            "Invisible Road Path - 1xTwoway",  // 4 m
            "Invisible Car Path - 1xTwoway",   // 3 m
            "Invisible Road Path - 2xTwoway",  // 7 m
            "Invisible Car Path - 2xTwoway",   // 6 m
        };
        public const string ParkingDecalName = "ParkingLotDecal01";
        public const string ParkingLaneName = "Invisible Parking Lane - Perpendicular 2.9x5.9";
        public const string PedestrianNetName = "Invisible Pedestrian Path";

        /// <summary>Invisible drivable pathway used as the building's sub-net (null = site lanes disabled).</summary>
        public static PathwayPrefab DriveNet { get; private set; }
        public static bool DriveNetHasPedestrian { get; private set; }
        /// <summary>Invisible car parking lane with perpendicular (90°) slots.</summary>
        public static NetLanePrefab ParkingLane90 { get; private set; }
        public static float2 ParkingSlotSize90 { get; private set; }
        /// <summary>Invisible pedestrian pathway (logged only for now).</summary>
        public static PathwayPrefab PedestrianNet { get; private set; }
        public static string Summary { get; private set; } = "not read";

        public static bool Ready => DriveNet != null && ParkingLane90 != null;

        public static void Read(EntityManager em, PrefabSystem prefabSystem, bool logDiagnostics)
        {
            VanillaPrefabIndex.Build(em, prefabSystem);

            var pathways = VanillaPrefabIndex.OfType<PathwayPrefab>().Where(p => !IsOurs(p)).ToList();
            pathways.Sort((a, b) => string.CompareOrdinal(a.name, b.name));
            // Preferred names in order; one that also has pedestrian lanes wins (parking lanes then get a
            // pedestrian link too: LaneConnection.m_EndLane needs a pedestrian lane among the building's sub-nets).
            var preferred = DriveNetNames.Select(n => pathways.FirstOrDefault(x => x.name == n)).Where(p => p != null && IsUsableDriveNet(p)).ToList();
            DriveNet = preferred.FirstOrDefault(p => NetLanes(p).Any(l => l.Has<Game.Prefabs.PedestrianLane>())) ?? preferred.FirstOrDefault();
            if (DriveNet == null) // renamed in a patch? any invisible pathway with car lanes
                DriveNet = pathways.Where(p => p.name.IndexOf("Invisible", StringComparison.OrdinalIgnoreCase) >= 0 && IsUsableDriveNet(p))
                    .OrderByDescending(p => NetLanes(p).Any(l => l.Has<Game.Prefabs.PedestrianLane>())).FirstOrDefault();
            DriveNetHasPedestrian = DriveNet != null && NetLanes(DriveNet).Any(l => l.Has<Game.Prefabs.PedestrianLane>());
            PedestrianNet = pathways.FirstOrDefault(p => p.name == PedestrianNetName);

            // The parking lane vanilla itself uses in its perpendicular parking decal; then by name; then any
            // geometry-less (= invisible) 90° car parking lane.
            ParkingLane90 = null;
            var decal = VanillaPrefabIndex.Find<ObjectPrefab>(ParkingDecalName);
            if (decal != null && decal.TryGet<ObjectSubLanes>(out var dsl) && dsl.m_SubLanes != null)
                ParkingLane90 = dsl.m_SubLanes.Select(s => s?.m_LanePrefab).FirstOrDefault(IsCarParking90);
            if (ParkingLane90 == null)
            {
                var byName = VanillaPrefabIndex.Find<NetLanePrefab>(ParkingLaneName);
                if (IsCarParking90(byName)) ParkingLane90 = byName;
            }
            if (ParkingLane90 == null)
                ParkingLane90 = VanillaPrefabIndex.OfType<NetLanePrefab>().Where(p => p.GetType() == typeof(NetLanePrefab) && IsCarParking90(p))
                    .OrderBy(p => p.name, StringComparer.Ordinal).FirstOrDefault();
            ParkingSlotSize90 = ParkingLane90 != null && ParkingLane90.TryGet<Game.Prefabs.ParkingLane>(out var p90) ? p90.m_SlotSize : default;

            Summary = $"driveNet='{DriveNet?.name}' (pedestrian lanes: {DriveNetHasPedestrian}) parking90='{ParkingLane90?.name}' slot={ParkingSlotSize90} " +
                      $"(from decal '{decal?.name}') pedestrianNet='{PedestrianNet?.name}'";
            Mod.Log.Info($"[Architecte] Site prefabs: {Summary}; prefabs registered {VanillaPrefabIndex.RegisteredCount}, reachable {VanillaPrefabIndex.All.Count}, pathways {pathways.Count}");
            if (!logDiagnostics) return;
            try { LogDiagnostics(pathways); }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Site prefab diagnostics failed"); }
        }

        private static bool IsOurs(PrefabBase p) => p.name != null && p.name.StartsWith("Architecte", StringComparison.Ordinal);

        // NOTE: vanilla's invisible pathways ARE MarkerNet prefabs, and 1640 vanilla growables use them as
        // ObjectSubNets (in-game diagnostics 2026-12-28, "Invisible Road Path - 1xTwoway" x1492). The marker flag
        // only hides them from the normal net tool, so it must not disqualify them here.
        private static bool IsUsableDriveNet(PathwayPrefab p) =>
            NetLanes(p).Any(l => l.TryGet<Game.Prefabs.CarLane>(out var c) && (c.m_RoadType & Game.Net.RoadTypes.Car) != 0 && !c.m_BusLane);

        private static bool IsCarParking90(NetLanePrefab p) =>
            p != null && p.TryGet<Game.Prefabs.ParkingLane>(out var pl) && (pl.m_RoadType & Game.Net.RoadTypes.Car) != 0 && !pl.m_SpecialVehicles
            && math.abs(pl.m_SlotAngle - 90f) < 1f && pl.m_SlotSize.x > 1.5f;

        /// <summary>Lane prefabs of a net: sections (and sub-sections) -> pieces -> NetPieceLanes.</summary>
        public static IEnumerable<NetLanePrefab> NetLanes(NetGeometryPrefab net)
        {
            var result = new List<NetLanePrefab>();
            if (net?.m_Sections == null) return result;
            var seen = new HashSet<NetSectionPrefab>();
            foreach (var s in net.m_Sections) CollectSection(s?.m_Section, seen, result);
            return result;
        }

        private static void CollectSection(NetSectionPrefab s, HashSet<NetSectionPrefab> seen, List<NetLanePrefab> result)
        {
            if (s == null || !seen.Add(s)) return;
            if (s.m_Pieces != null)
                foreach (var pi in s.m_Pieces)
                    if (pi?.m_Piece != null && pi.m_Piece.TryGet<NetPieceLanes>(out var nl) && nl.m_Lanes != null)
                        foreach (var l in nl.m_Lanes)
                            if (l?.m_Lane != null) result.Add(l.m_Lane);
            if (s.m_SubSections != null)
                foreach (var ss in s.m_SubSections) CollectSection(ss?.m_Section, seen, result);
        }

        public static string DescribeLane(NetLanePrefab p)
        {
            if (p == null) return "null";
            var sb = new StringBuilder($"'{p.name}' ({p.GetType().Name})");
            if (p.TryGet<Game.Prefabs.CarLane>(out var c)) sb.Append($" Car[road={c.m_RoadType} width={c.m_Width} twoway={c.m_Twoway} bus={c.m_BusLane} maxSize={c.m_MaxSize}]");
            if (p.TryGet<Game.Prefabs.ParkingLane>(out var pl)) sb.Append($" Parking[road={pl.m_RoadType} slot={pl.m_SlotSize} angle={pl.m_SlotAngle} special={pl.m_SpecialVehicles}]");
            if (p.TryGet<Game.Prefabs.PedestrianLane>(out var pe)) sb.Append($" Ped[width={pe.m_Width} water={pe.m_OnWater}]");
            if (p.Has<Game.Prefabs.ConnectionLane>()) sb.Append(" Connection");
            if (p.Has<Game.Prefabs.SecondaryLane>()) sb.Append(" Secondary");
            return sb.ToString();
        }

        private static string DescribeNet(NetPrefab n)
        {
            if (n == null) return "null";
            var sb = new StringBuilder($"'{n.name}' ({n.GetType().Name}{(n.Has<MarkerNet>() ? ", MARKER" : "")})");
            if (n is NetGeometryPrefab g)
            {
                var lanes = NetLanes(g).ToList();
                sb.Append($" lanes={lanes.Count}: ").Append(string.Join("; ", lanes.GroupBy(l => l).Select(x => (x.Count() > 1 ? x.Count() + "x " : "") + DescribeLane(x.Key))));
            }
            return sb.ToString();
        }

        private static string V(float3 v) => $"({v.x:0.##},{v.y:0.##},{v.z:0.##})";

        private static bool CarriesParking(ObjectPrefab o) =>
            o != null && o.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null
            && sl.m_SubLanes.Any(s => s?.m_LanePrefab != null && s.m_LanePrefab.TryGet<Game.Prefabs.ParkingLane>(out var pl) && (pl.m_RoadType & Game.Net.RoadTypes.Car) != 0);

        private static bool NetHasParking(NetPrefab n) =>
            n is NetGeometryPrefab g && NetLanes(g).Any(l => l.TryGet<Game.Prefabs.ParkingLane>(out var pl) && (pl.m_RoadType & Game.Net.RoadTypes.Car) != 0);

        /// <summary>The vanilla prefab dump: pathway nets, objects that carry parking lanes, and a handful of
        /// buildings with car parking in full (sub-nets, sub-lanes, parking sub-objects, spawn locations).</summary>
        private static void LogDiagnostics(List<PathwayPrefab> pathways)
        {
            var sb = new StringBuilder("[Architecte] ===== Site prefab diagnostics (managed prefab data) =====");
            sb.Append($"\n  Pathway nets ({pathways.Count}):");
            foreach (var p in pathways) sb.Append("\n    ").Append(DescribeNet(p));

            var carriers = VanillaPrefabIndex.OfType<ObjectPrefab>().Where(o => !(o is BuildingPrefab) && !IsOurs(o) && CarriesParking(o)).ToList();
            var carrierSet = new HashSet<ObjectPrefab>(carriers);
            sb.Append($"\n  Non-building objects with car parking sub-lanes ({carriers.Count}):");
            foreach (var o in carriers.OrderBy(o => o.name, StringComparer.Ordinal).Take(40))
            {
                o.TryGet<ObjectSubLanes>(out var sl);
                sb.Append($"\n    '{o.name}' ({o.GetType().Name}) meshes={(o is StaticObjectPrefab so && so.m_Meshes != null ? so.m_Meshes.Length : 0)} lanes: ")
                  .Append(string.Join("; ", sl.m_SubLanes.Where(s => s?.m_LanePrefab != null).Select(s => $"{s.m_LanePrefab.name} a={V(s.m_BezierCurve.a)} d={V(s.m_BezierCurve.d)} node={s.m_NodeIndex}")));
            }

            var buildings = VanillaPrefabIndex.OfType<BuildingPrefab>().Where(b => !IsOurs(b)).ToList();
            var withParking = new List<(BuildingPrefab b, string how)>();
            foreach (var b in buildings)
            {
                var how = new List<string>();
                if (CarriesParking(b)) how.Add("subLanes");
                if (b.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null && so.m_SubObjects.Any(x => x?.m_Object != null && carrierSet.Contains(x.m_Object))) how.Add("subObjects");
                if (b.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null && sn.m_SubNets.Any(x => NetHasParking(x?.m_NetPrefab))) how.Add("subNets");
                if (how.Count > 0) withParking.Add((b, string.Join("+", how)));
            }
            withParking.Sort((x, y) => string.CompareOrdinal(x.b.name, y.b.name));
            int growable = withParking.Count(x => x.b.Has<SpawnableBuilding>());
            sb.Append($"\n  Buildings with car parking: {withParking.Count} of {buildings.Count} (growable {growable}); by kind: ")
              .Append(string.Join(", ", withParking.GroupBy(x => x.how).Select(g => $"{g.Key}={g.Count()}")));
            sb.Append("\n    e.g. ").Append(string.Join(", ", withParking.Take(60).Select(x => $"{x.b.name}[{x.how}{(x.b.Has<SpawnableBuilding>() ? ",G" : "")}]")));
            var withSubNets = buildings.Count(b => b.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null && sn.m_SubNets.Length > 0);
            var growWithSubNets = buildings.Where(b => b.Has<SpawnableBuilding>() && b.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null && sn.m_SubNets.Length > 0).ToList();
            sb.Append($"\n  Buildings with ObjectSubNets: {withSubNets} (growable {growWithSubNets.Count}); sub-net prefabs used: ")
              .Append(string.Join(", ", buildings.Select(b => b.TryGet<ObjectSubNets>(out var sn) ? sn.m_SubNets : null).Where(a => a != null)
                  .SelectMany(a => a).Where(s => s?.m_NetPrefab != null)
                  .GroupBy(s => s.m_NetPrefab.name).OrderByDescending(g => g.Count()).Take(30).Select(g => $"{g.Key}x{g.Count()}")));

            // The handful dumped in full: growables with parking first, then parking lots and other services
            // with parking, then growables with sub-nets (driveways).
            var picks = new List<BuildingPrefab>();
            picks.AddRange(withParking.Where(x => x.b.Has<SpawnableBuilding>()).Select(x => x.b).Take(3));
            picks.AddRange(withParking.Where(x => !x.b.Has<SpawnableBuilding>() && x.b.name.IndexOf("ParkingLot", StringComparison.OrdinalIgnoreCase) >= 0).Select(x => x.b).Take(2));
            picks.AddRange(withParking.Where(x => !x.b.Has<SpawnableBuilding>() && x.b.name.IndexOf("ParkingLot", StringComparison.OrdinalIgnoreCase) < 0
                                                  && x.b.TryGet<ObjectSubNets>(out _)).Select(x => x.b).Take(2));
            picks.AddRange(growWithSubNets.Where(b => !picks.Contains(b)).Take(2));
            foreach (var b in picks.Distinct()) DumpBuilding(sb, b, carrierSet);
            Mod.LogVerbose(sb.ToString());
        }

        private static void DumpBuilding(StringBuilder sb, BuildingPrefab b, HashSet<ObjectPrefab> carriers)
        {
            sb.Append($"\n  --- {b.name} lot={b.m_LotWidth}x{b.m_LotDepth} access={b.m_AccessType} growable={b.Has<SpawnableBuilding>()} comps=[{string.Join(",", b.components.Select(x => x.GetType().Name))}]");
            if (b.TryGet<ObjectSubNets>(out var sn) && sn.m_SubNets != null)
            {
                sb.Append($"\n    ObjectSubNets ({sn.m_SubNets.Length}, invertWhen={sn.m_InvertWhen}):");
                var nets = new HashSet<NetPrefab>();
                for (var i = 0; i < sn.m_SubNets.Length; i++)
                {
                    var s = sn.m_SubNets[i];
                    if (s == null) continue;
                    sb.Append($"\n      net[{i}] '{s.m_NetPrefab?.name}' a={V(s.m_BezierCurve.a)} d={V(s.m_BezierCurve.d)} node={s.m_NodeIndex} parentMesh={s.m_ParentMesh} upgrades={(s.m_Upgrades?.Length ?? 0)}");
                    if (s.m_NetPrefab != null) nets.Add(s.m_NetPrefab);
                }
                foreach (var n in nets) sb.Append("\n      net prefab ").Append(DescribeNet(n));
            }
            if (b.TryGet<ObjectSubLanes>(out var sl) && sl.m_SubLanes != null)
            {
                sb.Append($"\n    ObjectSubLanes ({sl.m_SubLanes.Length}):");
                for (var i = 0; i < sl.m_SubLanes.Length && i < 40; i++)
                {
                    var s = sl.m_SubLanes[i];
                    if (s == null) continue;
                    sb.Append($"\n      lane[{i}] {DescribeLane(s.m_LanePrefab)} a={V(s.m_BezierCurve.a)} d={V(s.m_BezierCurve.d)} node={s.m_NodeIndex} parentMesh={s.m_ParentMesh}");
                }
            }
            if (b.TryGet<ObjectSubObjects>(out var so) && so.m_SubObjects != null)
            {
                int other = 0;
                sb.Append($"\n    ObjectSubObjects ({so.m_SubObjects.Length}), parking carriers and spawn locations:");
                for (var i = 0; i < so.m_SubObjects.Length; i++)
                {
                    var o = so.m_SubObjects[i];
                    if (o?.m_Object == null) continue;
                    var isCarrier = carriers.Contains(o.m_Object);
                    var spawn = o.m_Object.TryGet<Game.Prefabs.SpawnLocation>(out var sp) ? $" SPAWN[{sp.m_ConnectionType} road={sp.m_RoadTypes} track={sp.m_TrackTypes}]" : "";
                    if (!isCarrier && spawn.Length == 0) { other++; continue; }
                    sb.Append($"\n      obj[{i}] '{o.m_Object.name}' pos={V(o.m_Position)} rot={o.m_Rotation.value} parentMesh={o.m_ParentMesh}{(isCarrier ? " PARKING" : "")}{spawn}");
                }
                sb.Append($"\n      (+{other} other sub-objects)");
            }
        }
    }
}
