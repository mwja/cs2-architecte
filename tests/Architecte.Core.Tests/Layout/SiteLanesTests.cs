using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    public class SiteLanesTests
    {
        private static LotLayout L(string s) => LayoutValidatorTests.L(s);

        [Fact]
        public void NoRoads_EmptyPlan_EvenWithParking()
        {
            var p = SiteLanes.Plan(L("113/333"));
            Assert.False(p.HasLanes);
            Assert.Equal(0, p.ParkingSpotCount);
        }

        [Fact]
        public void TwoSpotsPerServedParkingCell()
        {
            // road column x=2 to the back, parking on both sides of it at the back
            var l = L("1117/1137/1137");
            var p = SiteLanes.Plan(l);
            Assert.Equal(2 * l.Count(CellFunction.Parking), p.ParkingSpotCount);
            foreach (var g in p.Spots.GroupBy(s => s.ParkingCell)) Assert.Equal(new[] { 0, 1 }, g.Select(s => s.Bay).OrderBy(b => b).ToArray());
        }

        [Fact]
        public void LaneGraph_IsConnectedToTheStreet()
        {
            var p = SiteLanes.Plan(L("71117/77777/31113"));
            Assert.Equal(2, p.StreetEntryCount);
            // union-find over lane endpoints: everything in one component, which contains a street entry
            var parent = new Dictionary<int, int>();
            int Find(int a) { if (!parent.ContainsKey(a)) parent[a] = a; while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
            foreach (var ln in p.Lanes) parent[Find(ln.StartNode)] = Find(ln.EndNode);
            var roots = p.Nodes.Select(n => Find(n.Id)).Distinct().ToArray();
            Assert.Single(roots);
            // lanes: 2 entries + 4 horizontal in row 1 + 2 vertical = 8
            Assert.Equal(8, p.Lanes.Count);
            Assert.All(p.Lanes, ln => Assert.Equal(0f, ln.Start.Y));
            Assert.Contains(p.Nodes, n => n.IsStreetEntry && n.Position.Z == 0f && n.Position.X == 4f);
        }

        [Fact]
        public void RoadGroupTouchingNoLotEdge_GetsNoLanesOrSpots()
        {
            var p = SiteLanes.Plan(L("11111/17371/11111"));
            Assert.False(p.HasLanes);
            Assert.Equal(0, p.ParkingSpotCount);
        }

        // ---- rear / side access ----

        /// <summary>The in-game report (Office/Low 5x6 "Building 20"): driveway down the left side and along the
        /// back, parking rows beside it, a garden/courtyard strip between them and the building.</summary>
        private const string RearLot = "11111/44111/54111/33333/77773/73333";

        [Fact]
        public void RearOnlyDriveway_GetsBackAndSideEntries_AndCountsItsSpots()
        {
            var l = L(RearLot);
            var p = SiteLanes.Plan(l);
            Assert.True(p.HasLanes);
            Assert.True(p.HasRearAccess);
            // (0,5) on the back edge and the left edge, (0,4) on the left edge
            Assert.Equal(3, p.StreetEntryCount);
            Assert.Equal(3, p.RearEntryCount);
            Assert.DoesNotContain(p.Nodes, n => n.Side == EntrySide.Front);
            Assert.Contains(p.Nodes, n => n.Side == EntrySide.Back && n.Position.X == 4f && n.Position.Z == 48f);
            Assert.Contains(p.Nodes, n => n.Side == EntrySide.Left && n.Position.X == 0f && n.Position.Z == 44f);
            Assert.Contains(p.Nodes, n => n.Side == EntrySide.Left && n.Position.X == 0f && n.Position.Z == 36f);
            // served: row 3 x0..3, (4,4), row 5 x1..3 = 8 cells, 2 spots each; (4,3) and (4,5) touch no road
            Assert.Equal(16, p.ParkingSpotCount);
            Assert.Equal(16, p.RearAccessSpotCount);
            Assert.Equal(-1, p.ParkingFacing[3 * 5 + 4]);
            Assert.Equal(-1, p.ParkingFacing[5 * 5 + 4]);
        }

        [Fact]
        public void EntrySides_ForThePrefabAccessFlags()
        {
            var rear = SiteLanes.Plan(L(RearLot));
            Assert.True(rear.HasEntryOn(EntrySide.Back));
            Assert.True(rear.HasEntryOn(EntrySide.Left));
            Assert.False(rear.HasEntryOn(EntrySide.Right));
            Assert.False(rear.HasEntryOn(EntrySide.Front));
            var side = SiteLanes.Plan(L("1111/1137/1137/5555"));
            Assert.True(side.HasEntryOn(EntrySide.Right));
            Assert.False(side.HasEntryOn(EntrySide.Back));
            Assert.False(side.HasEntryOn(EntrySide.Left));
            var front = SiteLanes.Plan(L("17/17/17"));
            Assert.True(front.HasEntryOn(EntrySide.Front));
            Assert.False(front.HasEntryOn(EntrySide.Back));
            Assert.False(SitePlan.Empty.HasEntryOn(EntrySide.Back));
        }

        [Fact]
        public void RearEntries_AreInTheLaneGraph_AndMarkedInRoadConnections()
        {
            var l = L(RearLot);
            var p = SiteLanes.Plan(l);
            var cornerCell = 5 * 5 + 0;
            Assert.Equal(1 | 8 | 4, p.RoadConnections[cornerCell]);      // left edge + back edge + (0,4) in front of it
            Assert.Equal(1 | 2 | 8, p.RoadConnections[4 * 5 + 0]);      // left edge + (1,4) + (0,5)
            Assert.Equal(1, p.RoadConnections[4 * 5 + 3]);              // end of the back aisle: only -x
            // every entry is the start of exactly one lane, to the centre of its cell
            foreach (var e in p.Nodes.Where(n => n.IsStreetEntry))
                Assert.Single(p.Lanes, ln => ln.StartNode == e.Id);
            // entry ids are unique
            Assert.Equal(p.Nodes.Count, p.Nodes.Select(n => n.Id).Distinct().Count());
        }

        [Fact]
        public void DrivewayReachingFrontAndBack_StaysFrontOnly_NoCutThrough()
        {
            var p = SiteLanes.Plan(L("17/17/17"));
            Assert.Equal(1, p.StreetEntryCount);
            Assert.Equal(0, p.RearEntryCount);
            Assert.All(p.Nodes.Where(n => n.IsStreetEntry), n => Assert.Equal(EntrySide.Front, n.Side));
            Assert.Equal(4 | 8, p.RoadConnections[1]);
            Assert.Equal(4, p.RoadConnections[2 * 2 + 1]); // back cell: no +z entry
        }

        [Fact]
        public void FrontAndRearGroups_AreBothUsed_SpotsKnowTheirAccess()
        {
            // front group at x=0 (rows 0-1) with parking beside it; separate rear group along the back row
            var p = SiteLanes.Plan(L("7111/7311/5555/3333/7777"));
            Assert.Equal(1, p.Nodes.Count(n => n.Side == EntrySide.Front));
            Assert.True(p.RearEntryCount >= 4);
            Assert.Contains(p.Spots, s => !s.RearAccess && s.ParkingCell == 1 * 4 + 1);
            Assert.Contains(p.Spots, s => s.RearAccess && s.ParkingCell == 3 * 4 + 2);
            Assert.Equal(2, p.ParkingSpotCount - p.RearAccessSpotCount);
        }

        [Fact]
        public void SideOnlyDriveway_GetsSideEntries()
        {
            // road along the right edge, rows 1-2 of a 4-deep lot: right-edge entries only
            var p = SiteLanes.Plan(L("1111/1137/1137/5555"));
            Assert.Equal(2, p.RearEntryCount);
            Assert.All(p.Nodes.Where(n => n.IsStreetEntry), n => Assert.Equal(EntrySide.Right, n.Side));
            Assert.All(p.Nodes.Where(n => n.IsStreetEntry), n => Assert.Equal(32f, n.Position.X));
            Assert.Equal(4, p.RearAccessSpotCount);
        }

        [Fact]
        public void SpotsFaceTheirRoad_AndLieRightOfTheAisleSegment()
        {
            var l = L("1117/1137/1137");
            var p = SiteLanes.Plan(l);
            foreach (var s in p.Spots)
            {
                int w = l.Width;
                var road = SiteLanes.Center(s.RoadCell % w, s.RoadCell / w);
                var cell = SiteLanes.Center(s.ParkingCell % w, s.ParkingCell / w);
                Assert.Equal((road - cell).Normalized, s.Facing);
                var t = s.AisleB - s.AisleA;
                Assert.Equal(SiteLanes.BayWidth, t.Length, 3);
                var right = new Vec3(t.Z, 0f, -t.X).Normalized;
                Assert.True(Vec3.Dot(right, s.Center - s.AisleA) > 0.1f);         // stall on the right of the segment
                Assert.True(Vec3.Dot(s.Facing, road - s.Center) > 0f);            // and the road ahead of the car
                // the stall centre is inside its parking cell
                Assert.InRange(s.Center.X, (s.ParkingCell % w) * 8f, (s.ParkingCell % w + 1) * 8f);
                Assert.InRange(s.Center.Z, (s.ParkingCell / w) * 8f, (s.ParkingCell / w + 1) * 8f);
            }
        }

        [Fact]
        public void ParkingTouchingSeveralRoads_PicksTheOneNearestTheStreet()
        {
            // parking (1,1) touches road (1,0) [front, distance 0] and (1,2)/(2,1) further along the network
            var l = L("1771/1377/1777");
            var p = SiteLanes.Plan(l);
            var spot = p.Spots.First(s => s.ParkingCell == 1 * 4 + 1);
            Assert.Equal(0 * 4 + 1, spot.RoadCell);
            Assert.Equal(2, p.ParkingFacing[1 * 4 + 1]); // -z
        }

        [Fact]
        public void RoadConnections_MarkStreetAndNeighbours()
        {
            var p = SiteLanes.Plan(L("71/73"));
            Assert.Equal(4 | 8, p.RoadConnections[0]); // street (-z) + back (+z)
            Assert.Equal(4, p.RoadConnections[2]);     // (0,1): only towards the front
            Assert.Equal(0, p.RoadConnections[1]);
        }

        [Fact]
        public void Plan_IsDeterministic()
        {
            var a = SiteLanes.Plan(L("717171/777777/373737"));
            var b = SiteLanes.Plan(L("717171/777777/373737"));
            Assert.Equal(a.Lanes.Select(x => x.ToString()), b.Lanes.Select(x => x.ToString()));
            Assert.Equal(a.Spots.Select(x => (x.ParkingCell, x.RoadCell, x.Bay, x.Center)), b.Spots.Select(x => (x.ParkingCell, x.RoadCell, x.Bay, x.Center)));
        }

        [Fact]
        public void Generator_ExposesParkingSpots()
        {
            var c = new BuildingConfig
            {
                Id = "roads", Width = 4, Depth = 3, Zone = ZoneKind.Commercial, Density = Density.Low, Seed = 1,
                LayoutMode = LayoutMode.Manual,
                Cells = L("1117/1137/1137").ToArray(),
            };
            var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
            Assert.Equal(4, g.ParkingSpots);
            Assert.False(LayoutValidator.HasErrors(g.LayoutIssues));
        }

        [Fact]
        public void RoadCells_RoundTripThroughJson()
        {
            var c = new BuildingConfig
            {
                Id = "rt", Width = 4, Depth = 3, LayoutMode = LayoutMode.Manual, Cells = L("1117/1137/1137").ToArray(),
            };
            var json = BuildingConfigSerializer.ToJson(c);
            Assert.Contains("\"cells\":\"1117", json.Replace(" ", ""));
            var back = BuildingConfigSerializer.FromJson(json);
            Assert.Equal(c.Cells, back.Cells);
            Assert.Empty(BuildingConfigSerializer.Validate(back));
        }

        [Fact]
        public void GroundMesh_UsesDrivewayAndParkingBayTiles()
        {
            var c = new BuildingConfig
            {
                Id = "g", Width = 4, Depth = 3, Zone = ZoneKind.Commercial, Density = Density.Low, Seed = 1,
                LayoutMode = LayoutMode.Manual, Cells = L("1117/1137/1137").ToArray(),
            };
            var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeLods = false, AtlasTileSize = 256 });
            var mesh = g.ForLevel(1).Lod0!;
            var atlas = new Architecte.Core.Textures.StandardAtlasLayout(256);
            bool In(Vec2 uv, Architecte.Core.Textures.SurfaceKind k)
            {
                var r = atlas[k];
                return uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f;
            }
            Assert.Contains(mesh.Uv0, uv => In(uv, Architecte.Core.Textures.SurfaceKind.Driveway));
            Assert.Contains(mesh.Uv0, uv => In(uv, Architecte.Core.Textures.SurfaceKind.ParkingBay));
            // all ground at y ~ 0 facing up
            for (var i = 0; i < mesh.VertexCount; i++)
                if (In(mesh.Uv0[i], Architecte.Core.Textures.SurfaceKind.ParkingBay)) Assert.True(mesh.Normals[i].Y > 0.99f);
        }

        [Fact]
        public void TileCoord_IsAProperRotation()
        {
            for (var r = 0; r < 4; r++)
            {
                var o = Architecte.Core.Geometry.SiteGround.TileCoord(0, 0, r);
                var ex = Architecte.Core.Geometry.SiteGround.TileCoord(1, 0, r) - o;
                var ez = Architecte.Core.Geometry.SiteGround.TileCoord(0, 1, r) - o;
                Assert.Equal(1f, ex.X * ez.Y - ex.Y * ez.X, 3); // determinant +1: no mirroring
            }
            // parking facing +z (rot 2): the aisle edge (lz = 1) maps to t = 0
            Assert.Equal(0f, Architecte.Core.Geometry.SiteGround.TileCoord(0.3f, 1f, 2).Y, 4);
            Assert.Equal(0f, Architecte.Core.Geometry.SiteGround.TileCoord(1f, 0.3f, 1).Y, 4); // +x
            Assert.Equal(0f, Architecte.Core.Geometry.SiteGround.TileCoord(0f, 0.3f, 3).Y, 4); // -x
        }
    }
}