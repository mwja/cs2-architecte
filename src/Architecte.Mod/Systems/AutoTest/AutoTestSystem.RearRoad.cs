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
                AutoTestRoads.CreateCourse(EntityManager, m_RoadPrefab, a, b, 4242);
                m_SimSpeed = 1f;
                SimWindow(true); // the gate runs with the building updates; give it a few simulated seconds
                AutoTestResult.Info($"rearRoad: behind building {first.Building.Index}:{first.Building.Version} '{PrefabName(first.Building)}' ({first.LotWidth}x{first.LotDepth}), road width {width:0.0} m, from ({a.x:0.0},{a.z:0.0}) to ({b.x:0.0},{b.z:0.0}); gate so far: disabled {m_RearDisabledBefore}, re-enabled {m_RearEnabledBefore}");
                return;
            }
            if (m_PhaseFrames < 600) return; // edges, lanes, LocalConnect, the gate's next pass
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
            m_Result.Step("rearRoad", enabled > 0,
                $"parking lanes re-enabled by the gate after the rear road: {enabled}; session totals disabled {SiteNetSystem.GateDisabledLanes} (before the road {m_RearDisabledBefore}), re-enabled {SiteNetSystem.GateEnabledLanes}");
            m_RearDone = true;
            AfterVerify();
        }
    }
}
