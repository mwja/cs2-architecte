using System.Linq;
using Game.Net;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "rearRoad" (with "placeOnRoad"): after the rows are placed on the zoned road, a short
    /// road of the same prefab is built along the BACK edge of the first of our placed lots only (the others keep no
    /// road behind). Rear-access driveways (core SiteLanes) of that lot must attach to it and SiteParkingGate must
    /// re-enable their parking; the other copies keep the gate's "disabled" state. Lines: [Architecte][SiteNets].</summary>
    public partial class AutoTestSystem
    {
        private bool m_RearDone;
        private int m_RearEnabledBefore, m_RearDisabledBefore;
        private Entity m_RearBuilding;
        private float3 m_RearA, m_RearB;
        private Game.Tools.NetToolSystem.Mode m_RearOldMode;

        /// <summary>rearRoadFirst: the rear road over the west end of the first zoned road, 48 m behind its south
        /// edge, built in the same frame as the zoned road (the rows are laid out from the west end).</summary>
        private void CreateRearRoadFirst()
        {
            var r = m_Roads[0];
            var width = EntityManager.HasComponent<NetGeometryData>(m_RoadPrefab) ? EntityManager.GetComponentData<NetGeometryData>(m_RoadPrefab).m_DefaultWidth : 12f;
            var z = r.Start.z - (width + 48f + 0.5f);
            var hd = m_TerrainSystem.GetHeightData(true);
            var a = new float3(r.Start.x, 0f, z); var b = new float3(r.Start.x + 88f, 0f, z);
            a.y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, a); b.y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, b);
            AutoTestRoads.CreateCourse(EntityManager, m_RoadPrefab, a, b, 4243);
            AutoTestResult.Info($"rearRoad (first): road width {width:0.0} m from ({a.x:0.0},{a.z:0.0}) to ({b.x:0.0},{b.z:0.0}), before placing");
        }

        private void TickRearRoad()
        {
            if (m_PhaseFrames == 1)
            {
                if (m_Options.RearRoadFirst)
                {
                    m_RearBuilding = m_Rows.SelectMany(r => r.Items).Where(p => p.Ours && p.Building != Entity.Null).OrderBy(p => p.Position.x).Select(p => p.Building).FirstOrDefault();
                    m_RearEnabledBefore = SiteNetSystem.GateEnabledLanes; m_RearDisabledBefore = SiteNetSystem.GateDisabledLanes;
                    m_SimSpeed = 1f;
                    SimWindow(true);
                    return;
                }
                var first = m_Rows.SelectMany(r => r.Items).Where(p => p.Ours && p.Building != Entity.Null).OrderBy(p => p.Position.x).FirstOrDefault();
                if (first == null || m_RoadPrefab == Entity.Null) { m_Result.Step("rearRoad", false, "no placed building / road prefab"); m_RearDone = true; AfterVerify(); return; }
                m_RearBuilding = first.Building;
                var t = EntityManager.GetComponentData<Transform>(first.Building);
                var fwd = math.rotate(t.m_Rotation, new float3(0, 0, 1));
                var right = math.rotate(t.m_Rotation, new float3(1, 0, 0));
                var width = EntityManager.HasComponent<NetGeometryData>(m_RoadPrefab) ? EntityManager.GetComponentData<NetGeometryData>(m_RoadPrefab).m_DefaultWidth : 12f;
                var back = t.m_Position - fwd * (first.LotDepth * 4f + width * 0.5f + 0.5f);
                var half = first.LotWidth * 4f + 24f;
                var hd = m_TerrainSystem.GetHeightData(true);
                var a = back - right * half; var b = back + right * half;
                a.y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, a); b.y = Game.Simulation.TerrainUtils.SampleHeight(ref hd, b);
                m_RearEnabledBefore = SiteNetSystem.GateEnabledLanes; m_RearDisabledBefore = SiteNetSystem.GateDisabledLanes;
                if (m_Options.RearRoadTool)
                {
                    m_RearA = a; m_RearB = b;
                    var cam = GetCamera();
                    if (cam != null)
                    {
                        var mid = (a + b) * 0.5f;
                        cam.pivot = new UnityEngine.Vector3(mid.x, mid.y, mid.z);
                        cam.zoom = 260f;
                        cam.rotation = new UnityEngine.Vector3(70f, math.degrees(math.atan2(-fwd.x, -fwd.z)), 0f);
                    }
                    var roadPrefab = m_PrefabSystem.GetPrefab<PrefabBase>(m_RoadPrefab);
                    var ok = World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>().ActivatePrefabTool(roadPrefab);
                    var net = World.GetOrCreateSystemManaged<Game.Tools.NetToolSystem>();
                    m_RearOldMode = net.mode;
                    net.mode = Game.Tools.NetToolSystem.Mode.Straight;
                    AutoTestResult.Info($"rearRoad (net tool): '{roadPrefab?.name}' tool active={ok} ({World.GetOrCreateSystemManaged<Game.Tools.ToolSystem>().activeTool?.toolID}), clicks at ({a.x:0.0},{a.z:0.0}) and ({b.x:0.0},{b.z:0.0})");
                    return;
                }
                AutoTestRoads.CreateCourse(EntityManager, m_RoadPrefab, a, b, 4242);
                m_SimSpeed = 1f;
                SimWindow(true); // the gate runs with the building updates; give it a few simulated seconds
                AutoTestResult.Info($"rearRoad: behind building {first.Building.Index}:{first.Building.Version} '{PrefabName(first.Building)}' ({first.LotWidth}x{first.LotDepth}), road width {width:0.0} m, from ({a.x:0.0},{a.z:0.0}) to ({b.x:0.0},{b.z:0.0}); gate so far: disabled {m_RearDisabledBefore}, re-enabled {m_RearEnabledBefore}");
                return;
            }
            if (m_Options.RearRoadTool && !m_Options.RearRoadFirst && m_PhaseFrames <= 260)
            {
                // Synthetic mouse: hover A, click, glide to B, click, then the default tool.
                var f = m_PhaseFrames;
                if (f < 60) InjectCursor(m_RearA, false);
                else if (f < 66) InjectCursor(m_RearA, true);
                else if (f < 90) InjectCursor(m_RearA, false);
                else if (f < 150) InjectCursor(math.lerp(m_RearA, m_RearB, (f - 90) / 60f), false);
                else if (f < 180) InjectCursor(m_RearB, false);
                else if (f < 186) InjectCursor(m_RearB, true);
                else if (f < 230) InjectCursor(m_RearB, false);
                else if (f == 240)
                {
                    var net = World.GetOrCreateSystemManaged<Game.Tools.NetToolSystem>();
                    net.mode = m_RearOldMode;
                    Tools.activeTool = World.GetOrCreateSystemManaged<Game.Tools.DefaultToolSystem>();
                    m_SimSpeed = 1f;
                    SimWindow(true);
                    AutoTestResult.Info($"rearRoad (net tool): done ({CursorDiag()})");
                }
                return;
            }
            if (m_PhaseFrames < (m_Options.RearRoadTool ? 860 : 600)) return; // edges, lanes, LocalConnect, the gate's next pass
            SimWindow(false);
            var enabled = SiteNetSystem.GateEnabledLanes - m_RearEnabledBefore;
            foreach (var p in m_Rows.SelectMany(r => r.Items).Where(i => i.Ours && i.Building != Entity.Null))
            {
                AutoTestResult.Info($"rearRoad: {(p.Building == m_RearBuilding ? "WITH road behind" : "no road behind ")} {p.Building.Index}:{p.Building.Version} '{PrefabName(p.Building)}' | {AutoTestLanes.Describe(EntityManager, p.Building)} | {AutoTestParking.Describe(EntityManager, m_PrefabSystem, p.Building)}");
                AutoTestResult.Info($"rearRoad diag {p.Building.Index}: {AutoTestRearDiag.Describe(EntityManager, p.Building)}");
            }
            if (m_Options.RearRoadFirst)
            {
                m_Result.Step("rearRoadFirst", SiteNetSystem.GateDisabledLanes > 0,
                    $"gate totals: disabled {SiteNetSystem.GateDisabledLanes}, re-enabled {SiteNetSystem.GateEnabledLanes} (want: only the copy without a road behind disabled; see the SiteNets lines)");
                m_RearDone = true;
                AfterVerify();
                return;
            }
            // The rear copy passes when its driveway is attached to the rear road and its car park is a spawn location
            // (re-enabled by the gate, or never disabled when the gate first ran after the road), while the copy without
            // a road behind is gated (fewer parking spawn locations).
            var with = AutoTestLanes.Count(EntityManager, m_RearBuilding);
            var withAttached = AutoTestRearDiag.AttachedNodes(EntityManager, m_RearBuilding);
            var others = m_Rows.SelectMany(r => r.Items).Where(i => i.Ours && i.Building != Entity.Null && i.Building != m_RearBuilding).Select(i => i.Building).ToList();
            var otherSpawns = others.Count > 0 ? others.Max(o => AutoTestLanes.Count(EntityManager, o).ParkingSpawnLocations) : -1;
            m_Result.Step("rearRoad", withAttached > 0 && with.ParkingSpawnLocations > otherSpawns && otherSpawns >= 0,
                $"rear copy: {withAttached} driveway node(s) attached to a road, parking spawn locations {with.ParkingSpawnLocations} (copies without a road behind: {otherSpawns}); " +
                $"gate re-enabled after the road {enabled}; session totals disabled {SiteNetSystem.GateDisabledLanes} (before the road {m_RearDisabledBefore}), re-enabled {SiteNetSystem.GateEnabledLanes}");
            m_RearDone = true;
            AfterVerify();
        }
    }
}
