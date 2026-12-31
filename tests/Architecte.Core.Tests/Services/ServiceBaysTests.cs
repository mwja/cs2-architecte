using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Stats;
using Architecte.Core.Tests.Layout;

namespace Architecte.Core.Tests.Services
{
    public class ServiceBaysTests
    {
        private static LotLayout L(string s) => LayoutValidatorTests.L(s);
        private static readonly BayFootprint Car = BayFootprint.Default(ServiceVehicleClass.Car);
        private static readonly BayFootprint Truck = BayFootprint.Default(ServiceVehicleClass.Truck);

        private static ServiceBayPlan Plan(string layout, BayFootprint fp)
        {
            var l = L(layout);
            return ServiceBays.Plan(l, SiteLanes.Plan(l), fp);
        }

        private static BuildingConfig Service(ServiceType t, int w, int d, string? cells = null)
        {
            var c = new BuildingConfig { Id = "svc_" + t.Id, Name = "Svc", Width = w, Depth = d, Seed = 7 };
            BuildingProfile.SetServiceType(c, t);
            if (cells != null)
            {
                var l = L(cells);
                c.LayoutMode = LayoutMode.Manual;
                c.Cells = l.ToArray();
            }
            return c;
        }

        // ------------------------------------------------------------------ cell value

        [Fact]
        public void ServiceBay_IsAppendedAndDefined()
        {
            Assert.Equal(8, (int)CellFunction.ServiceBay);
            Assert.Equal(CellFunction.ServiceBay, CellFunctionExtensions.MaxDefined);
            Assert.True(LayoutValidator.IsDefined(CellFunction.ServiceBay));
            Assert.False(LayoutValidator.IsDefined((CellFunction)9));
        }

        [Fact]
        public void ServiceBay_RoundTripsThroughJsonAndShareCode()
        {
            var c = Service(ServiceTypes.Police, 3, 2, "171/178");
            var json = BuildingConfigSerializer.ToJson(c);
            Assert.Contains("178", json);
            var back = BuildingConfigSerializer.FromJson(json);
            Assert.Equal(c.Cells, back.Cells);
            Assert.Empty(BuildingConfigSerializer.Validate(back));
            Assert.Equal(c.Cells, ShareCode.Decode(ShareCode.Encode(c)).Cells);
        }

        // ------------------------------------------------------------------ site plan

        [Fact]
        public void BayFacing_PointsAtTheRoad_AndBaysAreNotCarParking()
        {
            var l = L("171/178/178");
            var site = SiteLanes.Plan(l);
            Assert.Equal(0, site.BayFacingAt(1 * 3 + 2)); // -x: the road is to its left
            Assert.Equal(0, site.BayFacingAt(2 * 3 + 2));
            Assert.Equal(-1, site.BayFacingAt(0));
            Assert.Equal(0, site.ParkingSpotCount);
            Assert.All(site.ParkingFacing, f => Assert.Equal(-1, (int)f));
        }

        [Fact]
        public void BayWithoutRoad_HasNoFacing_AndAWarning()
        {
            var l = L("11/88");
            Assert.Equal(-1, SiteLanes.Plan(l).BayFacingAt(2));
            var issue = Assert.Single(LayoutValidator.Validate(l), i => i.Kind == LayoutIssueKind.ServiceBayWithoutRoad);
            Assert.Equal(LayoutIssueSeverity.Warning, issue.Severity);
            Assert.DoesNotContain(LayoutValidator.Validate(L("17/18")), i => i.Kind == LayoutIssueKind.ServiceBayWithoutRoad);
        }

        // ------------------------------------------------------------------ slots

        [Fact]
        public void Cars_TwoSlotsPerServedCell()
        {
            Assert.Equal(2, ServiceBays.SlotsPerCell(Car));
            Assert.Equal(1, ServiceBays.CellsDeep(Car));
            var p = Plan("171/178/178", Car);
            Assert.Equal(4, p.Count);
            Assert.Equal(2, p.BayCells);
            Assert.Equal(0, p.UnusedCells);
            Assert.All(p.Slots, s => Assert.Equal(1, s.CellsDeep));
        }

        [Fact]
        public void Slot_LiesToTheRightOfItsAisleEdge_InsideTheBayCell()
        {
            var p = Plan("171/178", Car);
            var s = p.Slots[0];
            // bay (2,1) faces the road on its left: the aisle edge is x = 16, the slot reaches into +x
            Assert.Equal(16f, s.AisleA.X, 3);
            Assert.Equal(16f, s.AisleB.X, 3);
            Assert.Equal(Car.Width, (s.AisleB - s.AisleA).Length, 3);
            var dir = (s.AisleB - s.AisleA).Normalized;
            var right = new Vec3(dir.Z, 0f, -dir.X);
            var mid = (s.AisleA + s.AisleB) * 0.5f;
            Assert.True(Vec3.Dot(s.Center - mid, right) > 2.5f);
            Assert.InRange(s.Center.X, 16f, 24f);
            Assert.InRange(s.Center.Z, 8f, 16f);
            Assert.NotEqual(p.Slots[0].Center.Z, p.Slots[1].Center.Z);
        }

        [Fact]
        public void Trucks_NeedTwoBayCellsDeep()
        {
            Assert.Equal(2, ServiceBays.CellsDeep(Truck));
            Assert.Equal(2, ServiceBays.SlotsPerCell(Truck));
            var single = Plan("171/178/178", Truck);
            Assert.Equal(0, single.Count);
            Assert.Equal(2, single.UnusedCells);
            var deep = Plan("1711/1788/1788", Truck);
            Assert.Equal(4, deep.Count);
            Assert.Equal(0, deep.UnusedCells);
            Assert.All(deep.Slots, s => Assert.Equal(2, s.CellsDeep));
            Assert.All(deep.Slots, s => Assert.InRange(s.Center.X, 16f, 32f));
        }

        [Fact]
        public void Bays_AreDeterministic()
        {
            var a = Plan("1711/1788/1788", Truck);
            var b = Plan("1711/1788/1788", Truck);
            Assert.Equal(a.Slots.Select(s => s.ToString()), b.Slots.Select(s => s.ToString()));
        }

        [Fact]
        public void VehicleCount_FollowsSlots_WithFloorAndCap()
        {
            Assert.Equal(1, ServiceScaling.BayVehicleCount(0, 6));
            Assert.Equal(4, ServiceScaling.BayVehicleCount(4, 6));
            Assert.Equal(24, ServiceScaling.BayVehicleCount(40, 6)); // cap: 4 x the template fleet
            Assert.Equal(0, ServiceScaling.BayVehicleCount(4, 0));
        }

        // ------------------------------------------------------------------ generator

        [Fact]
        public void GeneratedPoliceStation_CountsItsBays()
        {
            var g = new BuildingGenerator().Generate(Service(ServiceTypes.Police, 4, 3, "1171/1178/1178"));
            Assert.Equal(4, g.Bays.Count);
            Assert.Equal(g.Bays.Count, g.BaysFor(Car).Count);
            Assert.Equal(0, g.BaysFor(Truck).Count);
            Assert.DoesNotContain(g.LayoutIssues, i => i.Kind == LayoutIssueKind.ServiceBayWithoutRoad);
        }

        [Fact]
        public void Growables_AndVehicleLessServices_HaveNoBays()
        {
            var growable = new BuildingConfig { Id = "g", Name = "G", Width = 3, Depth = 2, LayoutMode = LayoutMode.Manual, Cells = L("171/178").ToArray() };
            Assert.Equal(0, new BuildingGenerator().Generate(growable).Bays.Count);
            var school = new BuildingGenerator().Generate(Service(ServiceTypes.Elementary, 3, 2, "171/178"));
            Assert.Equal(0, school.Bays.Count);
            Assert.Equal(0, school.BaysFor(Car).Count);
        }

        [Fact]
        public void PartialManual_PaintedBaysGetADriveway()
        {
            var c = Service(ServiceTypes.Police, 4, 4);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = new CellFunction[16];
            c.Cells[3 * 4 + 3] = CellFunction.ServiceBay;
            c.Cells[2 * 4 + 3] = CellFunction.ServiceBay;
            var g = new BuildingGenerator().Generate(c);
            Assert.False(LayoutValidator.HasErrors(g.LayoutIssues), string.Join(" | ", g.LayoutIssues));
            Assert.True(g.Bays.Count >= 2, "bays " + g.Bays.Count);
            Assert.True(g.Layout.Count(CellFunction.Road) > 0);
        }

        [Fact]
        public void Bays_DoNotChangeGrowableAutoLayouts()
        {
            // No bay cells anywhere: BuildSiteRoads must behave exactly as before for every auto plan.
            foreach (var (w, d) in new[] { (4, 4), (6, 5), (8, 6) })
            {
                var c = new BuildingConfig { Id = "g", Name = "G", Width = w, Depth = d, Seed = 3, Zone = ZoneKind.Commercial, Density = Density.Low };
                var l = BuildingGenerator.LayoutFor(c);
                Assert.Equal(0, l.Count(CellFunction.ServiceBay));
            }
        }
    }
}
