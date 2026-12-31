using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Stats;
using Architecte.Core.Styles;

namespace Architecte.Core.Tests.Services
{
    /// <summary>1.3.1: service building height (one floor count per service design) and the bay fleet rule (more bays →
    /// more vehicles, up to 4× the template, paid like a vanilla garage extension).</summary>
    public class ServiceFloorsAndFleetTests
    {
        private static BuildingConfig Service(ServiceType t, int w = 5, int d = 5, ulong seed = 11)
        {
            var c = new BuildingConfig { Id = "svc_" + t.Id, Name = "Svc", Width = w, Depth = d, Seed = seed };
            BuildingProfile.SetServiceType(c, t);
            return c;
        }

        private static BuildingConfig WithCells(BuildingConfig c, string rows)
        {
            var l = Architecte.Core.Tests.Layout.LayoutValidatorTests.L(rows);
            c.Width = l.Width;
            c.Depth = l.Depth;
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = l.ToArray();
            return c;
        }

        // ------------------------------------------------------------------ floors: storage

        [Fact]
        public void OldServiceDesign_KeepsAutomaticHeight_AndItsJson()
        {
            // Jacob's police station as saved by 1.3.0 (no minFloors/maxFloors).
            const string json = "{\"formatVersion\":1,\"generatorVersion\":3,\"id\":\"arch_b453b917334d\",\"name\":\"Building 31\",\"width\":13,\"depth\":7," +
                                "\"zone\":\"Office\",\"density\":\"Low\",\"styleId\":\"brick\",\"seed\":\"7424951675217447\",\"layoutMode\":\"Manual\"," +
                                "\"cells\":\"0700000000007/8780000000007/8780000000007/8780000030007/8780000373007/8780000373007/8780000377777\"," +
                                "\"geometryLevels\":[1],\"styleOptions\":{\"basementParking\":\"off\",\"parking\":\"surface\"},\"kind\":\"Service\",\"service\":\"Police\"}";
            var c = BuildingConfigSerializer.FromJson(json);
            Assert.Equal(0, FloorRange.ServiceFloors(c));
            Assert.Empty(BuildingConfigSerializer.Validate(c));
            Assert.Equal(json, BuildingConfigSerializer.ToJson(c, pretty: false));
            var g = new BuildingGenerator().Generate(c);
            Assert.Equal(2, g.ForLevel(1).Floors); // the log's "2fl/8.1m"
        }

        [Fact]
        public void ServiceFloors_RoundTrip_AsMinEqualsMax()
        {
            var c = Service(ServiceTypes.Police);
            FloorRange.SetServiceFloors(c, 5);
            Assert.Equal(5, c.MinFloors);
            Assert.Equal(5, c.MaxFloors);
            var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
            Assert.Equal(5, FloorRange.ServiceFloors(back));
            Assert.Empty(BuildingConfigSerializer.Validate(back));
            var shared = ShareCode.Decode(ShareCode.Encode(c));
            Assert.Equal(5, FloorRange.ServiceFloors(shared));
        }

        [Fact]
        public void ServiceFloors_AreClampedToTheTypeCap()
        {
            foreach (var t in ServiceTypes.All)
            {
                var c = Service(t);
                FloorRange.SetServiceFloors(c, 99);
                Assert.Equal(t.MaxFloors, FloorRange.ServiceFloors(c));
                c.MinFloors = c.MaxFloors = 99;
                Assert.Null(FloorRange.Validate(c)); // clamped, never a load error
                Assert.Equal(t.MaxFloors, FloorRange.ServiceFloors(c));
                FloorRange.Clamp(c);
                Assert.Equal(t.MaxFloors, c.MaxFloors);
                Assert.Equal(c.MaxFloors, c.MinFloors);
                Assert.Null(FloorRange.Validate(c));
                FloorRange.SetServiceFloors(c, 0);
                Assert.Equal(0, FloorRange.ServiceFloors(c));
            }
            Assert.Equal(8, ServiceTypes.Police.MaxFloors);
            Assert.True(ServiceTypes.Gas.MaxFloors <= 3 && ServiceTypes.Solar.MaxFloors <= 3, "plants look industrial: low");
        }

        [Fact]
        public void ServiceWithAnUnequalRange_StaysAutomatic()
        {
            var c = Service(ServiceTypes.Police);
            c.MinFloors = 3; c.MaxFloors = 8;
            Assert.Equal(0, FloorRange.ServiceFloors(c));
            FloorRange.Clamp(c);
            Assert.Equal(0, c.MinFloors);
            Assert.Equal(0, c.MaxFloors);
        }

        [Fact]
        public void Growables_IgnoreTheServiceFloorRules()
        {
            var g = new BuildingConfig { Id = "g", Name = "G", Width = 4, Depth = 4, Zone = ZoneKind.Residential, Density = Density.Medium, MinFloors = 3, MaxFloors = 8 };
            Assert.Equal(0, FloorRange.ServiceFloors(g));
            Assert.Equal(0, FloorRange.ServiceCap(g));
            Assert.True(FloorRange.IsSet(g));
            FloorRange.Clamp(g);
            Assert.Equal(3, g.MinFloors);
            Assert.Equal(8, g.MaxFloors);
        }

        // ------------------------------------------------------------------ floors: generation

        [Theory]
        [InlineData("police")]
        [InlineData("fire")]
        [InlineData("clinic")]
        [InlineData("school-elementary")]
        [InlineData("school-college")]
        public void EveryStyle_BuildsThePinnedFloors_OneToCap(string id)
        {
            var t = ServiceTypes.ById(id)!;
            foreach (var style in StyleRegistry.Default.Styles)
            {
                foreach (var floors in new[] { 1, 3, t.MaxFloors })
                {
                    var c = Service(t, 6, 5);
                    c.StyleId = style.Id;
                    FloorRange.SetServiceFloors(c, floors);
                    var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = floors == t.MaxFloors, IncludeLods = false });
                    Assert.True(g.ForLevel(1).Floors == floors, $"{id} {style.Id}: asked {floors} floors, got {g.ForLevel(1).Floors}");
                }
            }
        }

        [Fact]
        public void MoreFloors_MoreFloorArea_HigherRatio()
        {
            var t = ServiceTypes.Police;
            float Raw(int floors)
            {
                var c = Service(t, 4, 4);
                FloorRange.SetServiceFloors(c, floors);
                var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
                return ServiceScaling.RawRatio(t, c.Width, c.Depth, g.FloorArea, t.TemplateLotWidth, t.TemplateLotDepth);
            }
            var one = Raw(1);
            var three = Raw(3);
            var six = Raw(6);
            Assert.True(one < three && three < six, $"raw ratios {one} {three} {six}");
            // Within the existing clamp: capacities follow r = clamp(raw, 0.5, 2).
            Assert.Equal(ServiceScaling.MinRatio, ServiceScaling.Clamp(t, 0.01f));
            Assert.True(ServiceScaling.Scale(6, ServiceScaling.Clamp(t, three)) >= ServiceScaling.Scale(6, ServiceScaling.Clamp(t, one)));
        }

        [Fact]
        public void PowerPlants_StayLotAreaBased_WhateverTheFloors()
        {
            var t = ServiceTypes.Gas;
            var a = Service(t, 8, 6);
            var b = Service(t, 8, 6);
            FloorRange.SetServiceFloors(b, t.MaxFloors);
            var ga = new BuildingGenerator().Generate(a, new GenerationOptions { IncludeMeshes = false });
            var gb = new BuildingGenerator().Generate(b, new GenerationOptions { IncludeMeshes = false });
            Assert.Equal(ServiceScaling.RawRatio(t, 8, 6, ga.FloorArea, 27, 38), ServiceScaling.RawRatio(t, 8, 6, gb.FloorArea, 27, 38));
        }

        // ------------------------------------------------------------------ fleet

        [Fact]
        public void JacobsPoliceStation_TwentyFourSlots_GiveTwentyFourCars()
        {
            // 1.3.0: r = 2 → 12 cars without bays; 24 bay slots were clamped to 2 × 6 = 12, so the edit changed nothing.
            var f = ServiceScaling.Fleet(24, 6, 2f);
            Assert.Equal(12, f.Base);
            Assert.Equal(24, f.Cap);
            Assert.Equal(24, f.Vehicles);
            Assert.Equal(12, f.Extra);
            Assert.False(f.Capped);
            Assert.Null(f.Hint());
            var (upkeep, workers, cost) = ServiceScaling.FleetExtras(ServiceTypes.Police, f);
            Assert.Equal(12 * 1500, upkeep);  // PoliceStation01 Garage Extension: ¢9 000 for 6 cars
            Assert.Equal(16, workers);        // 8 workers for 6 cars
            Assert.Equal(12 * 3000, cost);    // ¢18 000 for 6 cars
        }

        [Fact]
        public void MoreBays_MoreVehicles_UpToTheCap()
        {
            var prev = 0;
            for (var slots = 1; slots <= 40; slots++)
            {
                var f = ServiceScaling.Fleet(slots, 6, 1f);
                Assert.True(f.Vehicles >= prev);
                Assert.InRange(f.Vehicles, 1, 24);
                prev = f.Vehicles;
            }
            var over = ServiceScaling.Fleet(30, 6, 1f);
            Assert.True(over.Capped);
            Assert.Equal(6, over.EmptySlots);
            Assert.Contains("capped at 24", over.Hint());
            Assert.Equal(16, ServiceScaling.BayFleetCap(4));  // fire engines
            Assert.Equal(12, ServiceScaling.BayFleetCap(3));  // ambulances
        }

        [Fact]
        public void FewBays_FewerVehicles_NoExtraCost_AndAHint()
        {
            var f = ServiceScaling.Fleet(2, 6, 2f);
            Assert.Equal(2, f.Vehicles);
            Assert.Equal(0, f.Extra);
            Assert.Equal((0, 0, 0), ServiceScaling.FleetExtras(ServiceTypes.Police, f));
            Assert.Contains("without bays this building would get 12", f.Hint());
            Assert.Equal(0, ServiceScaling.Fleet(4, 0, 1f).Vehicles); // a service without such vehicles
        }

        [Fact]
        public void ExtraVehicleCosts_FollowTheVanillaGarages()
        {
            Assert.Equal(1375, ServiceTypes.Fire.ExtraVehicle.Upkeep);
            Assert.Equal(2f, ServiceTypes.Fire.ExtraVehicle.Workers);
            Assert.Equal(700, ServiceTypes.Clinic.ExtraVehicle.Upkeep);
            Assert.True(ServiceTypes.Solar.ExtraVehicle.IsZero);
            var fire = ServiceScaling.FleetExtras(ServiceTypes.Fire, ServiceScaling.Fleet(16, 4, 1f));
            Assert.Equal((12 * 1375, 24, 12 * 2500), fire);
        }

        [Fact]
        public void GeneratedStation_BayCountDrivesTheFleet()
        {
            // Road column on the left, bays beside it on every row: 5 rows × 2 slots = 10 car slots.
            var c = WithCells(Service(ServiceTypes.Police), "78111/78111/78111/78111/78111");
            var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
            Assert.Equal(10, g.Bays.Count);
            var f = ServiceScaling.Fleet(g.Bays.Count, 6, 1f);
            Assert.Equal(10, f.Vehicles);
            Assert.Equal(4, f.Extra);
        }
    }
}
