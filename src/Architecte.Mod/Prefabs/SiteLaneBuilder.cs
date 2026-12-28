using System.Collections.Generic;
using Architecte.Core.Layout;
using Architecte.Mod.Assets;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Mathematics;
using UnityEngine;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Core <see cref="SitePlan"/> -> the BuildingPrefab's <see cref="ObjectSubLanes"/> (building-local game
    /// space via <see cref="BuildingSpace"/>, the street side is +Z).
    ///
    /// What the decompiled game code says (Game.Net.LaneSystem, LaneConnectionSystem, Buildings.ReferencesSystem):
    /// <list type="bullet">
    /// <item>Prefab sub-lanes with m_NodeIndex.x != y become real lanes owned by the building; lanes sharing a node
    /// index share a pathfinding node (PathNode(building, index)) = they are connected. m_ParentMesh = -1 makes the
    /// curve follow the terrain.</item>
    /// <item>A parking lane gets ParkingLaneFlags.FindConnections; LaneConnectionSystem then links it to the nearest
    /// car lane and pedestrian lane among the BUILDING's own sub-lanes (or its sub-nets / sub-areas). So we add a
    /// car lane network and a pedestrian lane network.</item>
    /// <item>Parking lanes owned by a building become that building's spawn locations (type ParkingLane): trips to
    /// the building by car target them directly.</item>
    /// <item>For a 90° parking lane the slots extend to the RIGHT of the curve direction (CalculateParkingSpaceTarget)
    /// and slot count = floor(curve length / slot width). The core gives each bay's aisle segment with the stall on
    /// its right; we emit one lane per bay, one slot long, so each parking cell has exactly 2 spaces.</item>
    /// </list>
    /// NOT verified: how lanes ending on the lot's front edge are joined to the street's lanes. Vanilla pathways
    /// do it with LocalConnect sub-nets; for building car lanes we follow the asset-editor convention (end exactly on
    /// the lot edge). LaneCatalog logs what vanilla parking buildings use, and the autotest counts lanes and parking
    /// connections, to settle it in game. Hence the experimental setting.</summary>
    public static class SiteLaneBuilder
    {
        /// <summary>Set at boot from the settings (or an autotest run).</summary>
        public static bool Enabled;

        private const int PedestrianNodeOffset = 100;
        private const int ParkingNodeOffset = 200;

        public static ObjectSubLaneInfo[] Build(SitePlan plan, BuildingSpace space, out string summary)
        {
            summary = null;
            if (!Enabled || plan == null || !plan.HasLanes) return null;
            if (!LaneCatalog.Ready) { summary = "site lanes skipped: lane prefabs not found (" + LaneCatalog.Summary + ")"; return null; }

            var list = new List<ObjectSubLaneInfo>();
            int drive = 0, ped = 0, park = 0;
            foreach (var l in plan.Lanes)
            {
                list.Add(Lane(LaneCatalog.DriveLane, space, l.Start, l.End, l.StartNode, l.EndNode));
                drive++;
                if (LaneCatalog.PedestrianLane != null)
                {
                    list.Add(Lane(LaneCatalog.PedestrianLane, space, l.Start, l.End, PedestrianNodeOffset + l.StartNode, PedestrianNodeOffset + l.EndNode));
                    ped++;
                }
            }
            var slot = LaneCatalog.ParkingSlotSize90.x > 0.5f ? LaneCatalog.ParkingSlotSize90.x : 2.5f;
            var len = Mathf.Min(SiteLanes.BayWidth, slot) + 0.005f; // exactly one slot per bay
            var node = ParkingNodeOffset;
            foreach (var s in plan.Spots)
            {
                var mid = (s.AisleA + s.AisleB) * 0.5f;
                var dir = (s.AisleB - s.AisleA).Normalized;
                list.Add(Lane(LaneCatalog.ParkingLane90, space, mid - dir * (len * 0.5f), mid + dir * (len * 0.5f), node, node + 1));
                node += 2;
                park++;
            }
            summary = $"site lanes: {drive} drive, {ped} pedestrian, {park} parking ({plan.ParkingSpotCount} spots, {plan.StreetEntryCount} street entries)";
            return list.ToArray();
        }

        private static ObjectSubLaneInfo Lane(NetLanePrefab prefab, BuildingSpace space, Architecte.Core.Math.Vec3 a, Architecte.Core.Math.Vec3 d, int na, int nd)
        {
            Vector3 ga = space.Point(a), gd = space.Point(d);
            float3 fa = new float3(ga.x, ga.y, ga.z), fd = new float3(gd.x, gd.y, gd.z);
            return new ObjectSubLaneInfo
            {
                m_LanePrefab = prefab,
                m_BezierCurve = new Bezier4x3(fa, math.lerp(fa, fd, 1f / 3f), math.lerp(fa, fd, 2f / 3f), fd),
                m_NodeIndex = new int2(na, nd),
                m_ParentMesh = new int2(-1, -1),
            };
        }

        /// <summary>Replace (or remove) the ObjectSubLanes component of a building prefab.</summary>
        public static void Apply(BuildingPrefab prefab, ObjectSubLaneInfo[] lanes)
        {
            if (prefab.TryGet<ObjectSubLanes>(out var old))
            {
                if (lanes == null) { prefab.Remove<ObjectSubLanes>(); return; }
                old.m_SubLanes = lanes;
                return;
            }
            if (lanes == null) return;
            prefab.AddComponent<ObjectSubLanes>().m_SubLanes = lanes;
        }
    }
}
