using System.Collections.Generic;
using Architecte.Core.Layout;
using Architecte.Mod.Assets;
using Colossal.Mathematics;
using Game.Prefabs;
using Unity.Mathematics;
using UnityEngine;

namespace Architecte.Mod.Prefabs
{
    /// <summary>What a design's Road / Parking cells add to its BuildingPrefabs.</summary>
    public sealed class SiteNetPlan
    {
        /// <summary>ObjectSubNets: the invisible drive pathway (street entry -> road cell centres).</summary>
        public ObjectSubNetInfo[] Nets;
        /// <summary>ObjectSubLanes: one invisible 90° parking lane per bay (one slot each).</summary>
        public ObjectSubLaneInfo[] ParkingLanes;
        public int Edges, Spots, Entries;
        /// <summary>The building prefab's access type: Front, or the sides that have street entries (see
        /// <see cref="SiteLaneBuilder.AccessFor"/>).</summary>
        public BuildingAccessType Access = BuildingAccessType.Front;
    }

    /// <summary>Core <see cref="SitePlan"/> -> the BuildingPrefab's ObjectSubNets + ObjectSubLanes, the way vanilla
    /// buildings with parking are made (see <see cref="LaneCatalog"/> for the evidence):
    /// <list type="bullet">
    /// <item>Road cells become an invisible drivable <see cref="PathwayPrefab"/> sub-net. Each SitePlan node gets a
    /// sub-net node index, so edges meeting at a road-cell centre share one node (ZoneSpawnSystem.Spawn /
    /// BuildingConstructionSystem.CreateNets average the positions per node index, ZoneSpawnSystem.cs:784-817).
    /// The street-entry node sits exactly on the lot's front edge (building-local z = +depth*4). It is a dead end,
    /// and pathways LocalConnect dead ends to a road within width/2 + 4 m (+8 m for owned sub-nets next to a
    /// zoning road: GenerateNodesSystem.cs:922-930, 373-376), so it attaches to the street edge; the street then
    /// builds car/pedestrian connection lanes to it (LaneSystem.CreateEdgeConnectionLanes, :2183-2260).
    /// Rear access (core SiteLanes): a driveway that reaches only the back or a side edge gets its entries on that
    /// edge (building-local z = -depth*4 or x = ±width*4). The road finds such a dead end the same way as a front one, within
    /// in reach (GenerateEdgesSystem.FindNodeConnections), but Net/ReferencesSystem then drops the attachment unless
    /// the owning building allows access on that side: AllowConnection rejects a link that crosses the lot's back /
    /// left / right edge without BuildingData.BackAccess / LeftAccess / RightAccess, and ValidateConnection rejects
    /// a dead end pointing backwards or sideways without them. So the prefab's m_AccessType is set from the entry
    /// sides (<see cref="AccessFor"/>; BuildingInitializeSystem turns it into those flags). With no road there they
    /// stay dead ends and <see cref="Systems.SiteParkingGate"/> keeps that car park from capturing car trips.</item>
    /// <item>Parking cells become the invisible 90° parking lane in the building's ObjectSubLanes, one lane per
    /// bay, one slot long (slot count = floor((length + 0.01) / slot interval), NetUtils.cs:1022-1025). Slots lie to
    /// the RIGHT of the curve: the core orders AisleA -> AisleB that way. LaneConnectionSystem links each one to
    /// the nearest car lane of the building's sub-nets (search point = slot depth/2 into the aisle,
    /// LaneConnectionSystem.cs:497-506), i.e. our drive pathway in the adjacent road cell.</item>
    /// <item>Parking lanes owned (directly or through sub-objects/sub-nets) by a building are its ParkingLane spawn
    /// locations (Buildings/ReferencesSystem.cs:52-110). Car trips to the building then target them, and the
    /// kerbside "front connection" is skipped while one has room (PathfindTargetSeeker.cs:451-494, 563-615).</item>
    /// </list>
    /// Replaces the first attempt (car + pedestrian lanes as ObjectSubLanes), which could never reach the street:
    /// object sub-lanes only connect to each other through PathNode(building, index).</summary>
    public static class SiteLaneBuilder
    {
        /// <summary>Set at boot from the settings (or an autotest run).</summary>
        public static bool Enabled;

        /// <summary>autotest.json "siteLanes", read in ArchitectePrefabSystem.OnCreate: the autotest renames the
        /// file (runOnce) when it arms, which is before registration.</summary>
        public static bool AutoTestWanted { get; private set; }

        public static void ReadAutoTestFlagEarly()
        {
            try { AutoTestWanted = Systems.AutoTest.AutoTestOptions.WantsSiteLanes(); }
            catch { AutoTestWanted = false; }
        }

        public static SiteNetPlan Build(SitePlan plan, BuildingSpace space, out string summary)
        {
            summary = null;
            if (!Enabled || plan == null || !plan.HasLanes) return null;
            if (!LaneCatalog.Ready) { summary = "site nets skipped: prefabs not found (" + LaneCatalog.Summary + ")"; return null; }

            var nodeIndex = new Dictionary<int, int>();
            foreach (var n in plan.Nodes) nodeIndex[n.Id] = nodeIndex.Count;
            var nets = new List<ObjectSubNetInfo>();
            foreach (var l in plan.Lanes)
            {
                Curve(space, l.Start, l.End, out var curve);
                nets.Add(new ObjectSubNetInfo
                {
                    m_NetPrefab = LaneCatalog.DriveNet,
                    m_BezierCurve = curve,
                    m_NodeIndex = new int2(nodeIndex[l.StartNode], nodeIndex[l.EndNode]),
                    m_ParentMesh = new int2(-1, -1),
                });
            }

            var slot = LaneCatalog.ParkingSlotSize90.x > 0.5f ? LaneCatalog.ParkingSlotSize90.x : 2.9f;
            var len = Mathf.Min(SiteLanes.BayWidth, slot) + 0.005f; // exactly one slot per bay
            var lanes = new List<ObjectSubLaneInfo>();
            var node = 0;
            foreach (var s in plan.Spots)
            {
                var mid = (s.AisleA + s.AisleB) * 0.5f;
                var dir = (s.AisleB - s.AisleA).Normalized;
                Curve(space, mid - dir * (len * 0.5f), mid + dir * (len * 0.5f), out var curve);
                lanes.Add(new ObjectSubLaneInfo
                {
                    m_LanePrefab = LaneCatalog.ParkingLane90,
                    m_BezierCurve = curve,
                    m_NodeIndex = new int2(node, node + 1), // x != y, else LaneSystem skips it
                    m_ParentMesh = new int2(-1, -1),        // follow the terrain
                });
                node += 2;
            }
            var r = new SiteNetPlan { Nets = nets.ToArray(), ParkingLanes = lanes.ToArray(), Edges = nets.Count, Spots = lanes.Count, Entries = plan.StreetEntryCount, Access = AccessFor(plan) };
            summary = $"site nets: {r.Edges} edges of '{LaneCatalog.DriveNet.name}' ({nodeIndex.Count} nodes, {r.Entries} street entries), " +
                      $"{r.Spots} parking lanes '{LaneCatalog.ParkingLane90.name}' ({plan.ParkingSpotCount} spots), access {r.Access}";
            return r;
        }

        /// <summary>Prefab access type for the plan's entry sides. Core left (lot x = 0) is building-local +X
        /// (<see cref="BuildingSpace"/>), which the game calls the left side (LeftAccess = the lot quad's b-c edge,
        /// local +X; RightAccess = d-a, local -X; BackAccess = c-d, local -Z). Every combination has an enum value.
        /// Besides the sub-net attachment these flags only make vanilla prefer matching corner lots when the design
        /// grows naturally (ZoneSpawnSystem), keep the level-up match among the same design's levels (all levels
        /// share the plan), and let the construction border open on those sides.</summary>
        public static BuildingAccessType AccessFor(SitePlan plan)
        {
            if (plan == null) return BuildingAccessType.Front;
            bool back = plan.HasEntryOn(EntrySide.Back), left = plan.HasEntryOn(EntrySide.Left), right = plan.HasEntryOn(EntrySide.Right);
            if (left && right) return back ? BuildingAccessType.All : BuildingAccessType.LeftAndRightCorner;
            if (left) return back ? BuildingAccessType.LeftAndBackCorner : BuildingAccessType.LeftCorner;
            if (right) return back ? BuildingAccessType.RightAndBackCorner : BuildingAccessType.RightCorner;
            return back ? BuildingAccessType.FrontAndBack : BuildingAccessType.Front;
        }

        private static void Curve(BuildingSpace space, Architecte.Core.Math.Vec3 a, Architecte.Core.Math.Vec3 d, out Bezier4x3 curve)
        {
            Vector3 ga = space.Point(a), gd = space.Point(d);
            float3 fa = new float3(ga.x, 0f, ga.z), fd = new float3(gd.x, 0f, gd.z); // y = elevation above ground: 0
            curve = new Bezier4x3(fa, math.lerp(fa, fd, 1f / 3f), math.lerp(fa, fd, 2f / 3f), fd);
        }

        /// <summary>Set, replace or remove the building prefab's ObjectSubNets and ObjectSubLanes. Architecte
        /// prefabs use these components only for site nets, so null removes them.</summary>
        public static void Apply(BuildingPrefab prefab, SiteNetPlan plan)
        {
            prefab.m_AccessType = plan?.Access ?? BuildingAccessType.Front;
            var nets = plan?.Nets != null && plan.Nets.Length > 0 ? plan.Nets : null;
            var lanes = plan?.ParkingLanes != null && plan.ParkingLanes.Length > 0 ? plan.ParkingLanes : null;

            if (prefab.TryGet<ObjectSubNets>(out var sn))
            {
                if (nets == null) prefab.Remove<ObjectSubNets>();
                else sn.m_SubNets = nets;
            }
            else if (nets != null) prefab.AddComponent<ObjectSubNets>().m_SubNets = nets;

            if (prefab.TryGet<ObjectSubLanes>(out var sl))
            {
                if (lanes == null) prefab.Remove<ObjectSubLanes>();
                else sl.m_SubLanes = lanes;
            }
            else if (lanes != null) prefab.AddComponent<ObjectSubLanes>().m_SubLanes = lanes;
        }
    }
}
