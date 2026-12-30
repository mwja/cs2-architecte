using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    public class BuildingEntrancesTests
    {
        private static LotLayout L(string s) => LayoutValidatorTests.L(s);

        private static CellFunction CellAt(LotLayout l, Vec3 p) => l[(int)(p.X / LotLayout.CellSize), (int)(p.Z / LotLayout.CellSize)];

        private static float Dist(Vec3 a, Vec3 b) => (float)System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

        private static void AssertSane(LotLayout layout, System.Collections.Generic.IReadOnlyList<Entrance> doors)
        {
            Assert.True(doors.Count <= BuildingEntrances.MaxTotal);
            foreach (var d in doors)
            {
                Assert.Equal(0f, d.Position.Y);
                Assert.Equal(CellFunction.Building, CellAt(layout, d.Position)); // behind the wall, never on parking
                Assert.Equal(d.Cell, (int)(d.Position.Z / 8f) * layout.Width + (int)(d.Position.X / 8f));
            }
        }

        [Fact]
        public void FrontRowBuilding_DoorsSpreadAlongTheStreetFacade()
        {
            var layout = L("11111/11111/11111");
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            AssertSane(layout, doors);
            Assert.Equal(3, doors.Count); // 5 street edges -> (5 + 1) / 2
            Assert.All(doors, d => { Assert.Equal(EntranceFacing.Street, d.Facing); Assert.Equal(2f, d.Position.Z); Assert.Equal(2, d.Direction); });
            Assert.Equal(new Vec3(20f, 0f, 2f), doors[0].Position); // main entrance in the middle
            for (var i = 0; i < doors.Count; i++)
                for (var j = i + 1; j < doors.Count; j++)
                    Assert.True(Dist(doors[i].Position, doors[j].Position) >= BuildingEntrances.MinSpacing);
        }

        [Fact]
        public void NarrowLot_OneDoor()
        {
            var doors = BuildingEntrances.Plan(L("1/1"), SitePlan.Empty);
            Assert.Single(doors);
            Assert.Equal(new Vec3(4f, 0f, 2f), doors[0].Position);
        }

        [Fact]
        public void FrontParkingAndDriveway_DoorFacesTheDriveway_NotTheBays()
        {
            // Front row: parking, driveway, parking, parking; the building behind it.
            var layout = L("3733/1111/1111");
            var site = SiteLanes.Plan(layout);
            Assert.True(site.ParkingSpotCount > 0);
            var doors = BuildingEntrances.Plan(layout, site);
            AssertSane(layout, doors);
            Assert.NotEmpty(doors);
            Assert.Equal(EntranceFacing.Driveway, doors[0].Facing);
            Assert.Equal(new Vec3(12f, 0f, 10f), doors[0].Position); // main: behind the facade facing the driveway cell
            // Topped up from the facade behind the bays (one class down), so shoppers don't all use one door.
            Assert.Equal(2, doors.Count);
            Assert.Equal(EntranceFacing.Parking, doors[1].Facing);
            Assert.Equal(new Vec3(28f, 0f, 10f), doors[1].Position);
        }

        [Fact]
        public void ParkingRowBetweenDrivewayAndFacade_DoorsBehindTheBays()
        {
            // Commercial strip: gardens/driveways at the street, bays, a cross driveway, a second bay row, the shop at the back.
            var layout = L("75555555557/73333333337/77777777777/33333333333/11111111111/11111111111");
            var site = SiteLanes.Plan(layout);
            Assert.True(site.HasLanes);
            var doors = BuildingEntrances.Plan(layout, site);
            AssertSane(layout, doors);
            Assert.Equal(BuildingEntrances.MaxPerCluster, doors.Count);
            Assert.All(doors, d => { Assert.Equal(EntranceFacing.Parking, d.Facing); Assert.Equal(34f, d.Position.Z); });
            for (var i = 0; i < doors.Count; i++)
                for (var j = i + 1; j < doors.Count; j++)
                    Assert.True(Dist(doors[i].Position, doors[j].Position) >= BuildingEntrances.MinSpacing);
        }

        [Fact]
        public void PlazaInFront_DoorsFaceThePlaza_AndBeatTheDriveway()
        {
            var layout = L("6766/1111/1111");
            var doors = BuildingEntrances.Plan(layout, SiteLanes.Plan(layout));
            AssertSane(layout, doors);
            Assert.All(doors, d => { Assert.Equal(EntranceFacing.Open, d.Facing); Assert.Equal(10f, d.Position.Z); });
            Assert.Equal(2, doors.Count);
        }

        [Fact]
        public void ParkingOnly_IsTheLastResort()
        {
            // Parking in front with no driveway anywhere: just paved ground, but still parking-class.
            var layout = L("3333/1111");
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            AssertSane(layout, doors);
            Assert.NotEmpty(doors);
            Assert.All(doors, d => Assert.Equal(EntranceFacing.Parking, d.Facing));

            // One garden cell in the row wins over every parking edge.
            var mixed = L("3353/1111");
            var d2 = BuildingEntrances.Plan(mixed, SitePlan.Empty);
            Assert.Single(d2);
            Assert.Equal(EntranceFacing.Open, d2[0].Facing);
            Assert.Equal(new Vec3(20f, 0f, 10f), d2[0].Position);
        }

        [Fact]
        public void EnclosedCourtyard_GetsNoDoor()
        {
            var layout = L("11111/14441/11111");
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            AssertSane(layout, doors);
            Assert.All(doors, d => Assert.Equal(EntranceFacing.Street, d.Facing));
        }

        [Fact]
        public void CourtyardOpenToTheStreet_CountsAsOpenGround()
        {
            // U-shaped building around a forecourt that opens onto the street.
            var layout = L("44444/14441/11111");
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            AssertSane(layout, doors);
            Assert.NotEmpty(doors);
            Assert.All(doors, d => Assert.Equal(EntranceFacing.Open, d.Facing));
            Assert.Contains(doors, d => d.Direction == 2 && d.Position.Z == 10f); // the facade at the back of the forecourt
        }

        [Fact]
        public void TwoClusters_EachGetsADoor_LargestFirst()
        {
            var layout = L("11511/11511/11555");
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            AssertSane(layout, doors);
            Assert.Equal(2, doors.Select(d => d.Cluster).Distinct().Count());
            Assert.True(doors[0].Position.X < 16f); // the left cluster (6 cells) before the right one (4 cells)
            Assert.True(doors[1].Position.X > 24f);
        }

        [Fact]
        public void DeepBuilding_OutOfReach_NoDoor()
        {
            Assert.Empty(BuildingEntrances.Plan(L("555/555/555/111"), SitePlan.Empty));
            Assert.Empty(BuildingEntrances.Plan(L("555/555/555"), SitePlan.Empty)); // no Building cell at all
        }

        [Fact]
        public void DeepBuilding_ReachedThroughAFrontDriveway()
        {
            // A driveway runs from the street along the side of a building set deep in the lot.
            var layout = L("755/755/711/711");
            var site = SiteLanes.Plan(layout);
            var doors = BuildingEntrances.Plan(layout, site);
            AssertSane(layout, doors);
            Assert.NotEmpty(doors);
            Assert.All(doors, d => Assert.True(d.Position.Z <= BuildingEntrances.MaxStreetDepth || d.Facing != EntranceFacing.Street)); // deep doors: via the driveway
        }

        [Fact]
        public void RearDriveway_IsAvoided()
        {
            // Rear-access driveway along the back edge: its path is dead unless a road runs behind the lot.
            var layout = L("11111/11111/77777");
            var site = SiteLanes.Plan(layout);
            Assert.True(site.HasRearAccess);
            var doors = BuildingEntrances.Plan(layout, site);
            AssertSane(layout, doors);
            Assert.All(doors, d => { Assert.Equal(EntranceFacing.Street, d.Facing); Assert.Equal(2f, d.Position.Z); });
        }

        [Fact]
        public void WideLot_CappedPerClusterAndInTotal()
        {
            var row = new string('1', 16);
            var layout = L(row + "/" + row);
            var doors = BuildingEntrances.Plan(layout, SitePlan.Empty);
            Assert.Equal(BuildingEntrances.MaxPerCluster, doors.Count);

            // Many clusters: total cap.
            var comb = L("1515151515151515/1515151515151515");
            var many = BuildingEntrances.Plan(comb, SitePlan.Empty);
            Assert.Equal(BuildingEntrances.MaxTotal, many.Count);
            Assert.Equal(BuildingEntrances.MaxTotal, many.Select(d => d.Cluster).Distinct().Count());
        }

        [Fact]
        public void Deterministic()
        {
            var layout = L("6713/1111/1411/1111");
            var site = SiteLanes.Plan(layout);
            var a = BuildingEntrances.Positions(layout, site);
            var b = BuildingEntrances.Positions(layout, site);
            Assert.Equal(a, b);
        }

        [Fact]
        public void GeneratedSamples_AllDoorsInsideBuildingCells()
        {
            var gen = new BuildingGenerator();
            foreach (var zone in new[] { ZoneKind.Residential, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial, ZoneKind.MixedUse })
                for (ulong seed = 1; seed <= 12; seed++)
                {
                    var cfg = new BuildingConfig { Id = "e", Name = "e", Zone = zone, Density = Density.High, Width = 2 + (int)(seed % 7), Depth = 2 + (int)(seed % 5), Seed = seed };
                    var g = gen.Generate(cfg, new GenerationOptions { IncludeMeshes = false });
                    var doors = BuildingEntrances.Plan(g.Layout, g.Site);
                    AssertSane(g.Layout, doors);
                    Assert.All(doors, d => Assert.True(d.Position.Z <= BuildingEntrances.MaxStreetDepth || d.Facing != EntranceFacing.Street, $"{zone} seed {seed}: {d}"));
                }
        }
    }
}
