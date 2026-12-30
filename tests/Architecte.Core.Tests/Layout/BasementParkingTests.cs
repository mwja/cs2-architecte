using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Stats;

namespace Architecte.Core.Tests.Layout
{
    public class BasementParkingTests
    {
        private static LotLayout L(string s) => LayoutValidatorTests.L(s);

        private static BuildingConfig Cfg(ZoneKind zone, Density density, int w, int d, int? setting = null)
        {
            var c = new BuildingConfig { Id = "t", Name = "t", Zone = zone, Density = density, Width = w, Depth = d };
            if (setting.HasValue) BasementParking.SetSetting(c, setting.Value);
            return c;
        }

        private static BuildingStats[] Stats(params (int hh, int jobs)[] levels)
            => levels.Select((v, i) => new BuildingStats { Level = i + 1, Households = v.hh, Jobs = v.jobs, SpaceMultiplier = 1f }).ToArray();

        private static readonly int[] Per1 = { 1, 1, 1, 1, 1 };

        [Fact]
        public void Setting_DefaultsToAuto_AndRoundTripsThroughJson()
        {
            var c = Cfg(ZoneKind.Residential, Density.High, 3, 3);
            Assert.Equal(BasementParking.Auto, BasementParking.GetSetting(c));
            Assert.False(c.StyleOptions.ContainsKey(BasementParking.OptionKey)); // Auto = no key: old designs unchanged

            foreach (var v in new[] { BasementParking.Off, 1, 2, 3, BasementParking.Auto })
            {
                BasementParking.SetSetting(c, v);
                var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
                Assert.Equal(v, BasementParking.GetSetting(back));
            }
            BasementParking.SetSetting(c, 9);
            Assert.Equal(BasementParking.MaxLevels, BasementParking.GetSetting(c));
            c.StyleOptions[BasementParking.OptionKey] = "nonsense";
            Assert.Equal(BasementParking.Auto, BasementParking.GetSetting(c));
        }

        [Fact]
        public void OldJsonWithoutKey_IsAuto()
        {
            var c = BuildingConfigSerializer.FromJson("{\"id\":\"old\",\"name\":\"Old\",\"width\":3,\"depth\":3,\"zone\":\"Residential\",\"density\":\"High\"}");
            Assert.Equal(BasementParking.Auto, BasementParking.GetSetting(c));
        }

        [Theory]
        [InlineData(0.3f, 1)]
        [InlineData(1.4f, 1)]
        [InlineData(1.5f, 2)]
        [InlineData(2.5f, 2)] // half to even, like Mathf.RoundToInt
        [InlineData(3.5f, 4)]
        [InlineData(0f, 1)]
        public void PerMarker_MatchesVanillaRounding(float sm, int expected) => Assert.Equal(expected, BasementParking.PerMarker(sm));

        [Fact]
        public void Targets_ByZone()
        {
            Assert.Equal(40, BasementParking.TargetSpaces(ZoneKind.Residential, Density.High, 40, 0));
            Assert.Equal(6, BasementParking.TargetSpaces(ZoneKind.Residential, Density.Low, 4, 0));
            Assert.Equal(2, BasementParking.TargetSpaces(ZoneKind.Commercial, Density.High, 0, 25));
            Assert.Equal(5, BasementParking.TargetSpaces(ZoneKind.Office, Density.High, 0, 100));
            Assert.Equal(20 + 3, BasementParking.TargetSpaces(ZoneKind.MixedUse, Density.Medium, 20, 60));
            Assert.Equal(0, BasementParking.TargetSpaces(ZoneKind.Commercial, Density.High, 0, 0));
        }

        [Fact]
        public void Auto_OnForDenseResidentialAndLargerCommercial_OffForLowAndSmallLots()
        {
            Assert.True(BasementParking.AutoEnabled(Cfg(ZoneKind.Residential, Density.Medium, 2, 2)));
            Assert.True(BasementParking.AutoEnabled(Cfg(ZoneKind.Residential, Density.High, 4, 3)));
            Assert.True(BasementParking.AutoEnabled(Cfg(ZoneKind.Commercial, Density.Low, 2, 2)));
            Assert.True(BasementParking.AutoEnabled(Cfg(ZoneKind.Office, Density.High, 3, 2)));
            Assert.False(BasementParking.AutoEnabled(Cfg(ZoneKind.Residential, Density.Low, 4, 4)));
            Assert.False(BasementParking.AutoEnabled(Cfg(ZoneKind.Residential, Density.High, 1, 3)));
            Assert.False(BasementParking.AutoEnabled(Cfg(ZoneKind.Commercial, Density.High, 1, 2)));
            Assert.False(BasementParking.AutoEnabled(Cfg(ZoneKind.Industrial, Density.High, 4, 4)));
        }

        [Fact]
        public void Off_NoMarkers_StillGetsDoorsOnTheFacade()
        {
            var layout = L("111/111/111");
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 3, BasementParking.Off), layout, SitePlan.Empty,
                Stats((10, 0), (12, 0), (14, 0), (16, 0), (18, 0)), Per1);
            var doors = BuildingEntrances.Positions(layout, SitePlan.Empty);
            Assert.NotEmpty(doors);
            Assert.All(plan, p => { Assert.Equal(0, p.MarkerCount); Assert.Equal(0, p.BasementLevels); Assert.Equal(doors, p.PedestrianSpawns); });
            Assert.All(doors, d => Assert.Equal(BuildingEntrances.DoorInset, d.Z)); // front facade, behind the wall
        }

        [Fact]
        public void Off_NoMarkers_NoSpawnWithoutSiteLanes_WhenNoFacadeIsInReach()
        {
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 4, BasementParking.Off), L("555/555/555/111"), SitePlan.Empty,
                Stats((10, 0), (12, 0), (14, 0), (16, 0), (18, 0)), Per1);
            Assert.All(plan, p => { Assert.Equal(0, p.MarkerCount); Assert.Null(p.PedestrianSpawn); Assert.Empty(p.PedestrianSpawns); });
        }

        [Fact]
        public void Off_WithSiteLanes_StillGetsPedestrianSpawn()
        {
            var layout = L("171/131/111");
            var site = SiteLanes.Plan(layout);
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 3, BasementParking.Off), layout, site,
                Stats((10, 0), (12, 0), (14, 0), (16, 0), (18, 0)), Per1);
            Assert.All(plan, p => { Assert.Equal(0, p.MarkerCount); Assert.NotNull(p.PedestrianSpawn); });
        }

        [Fact]
        public void Auto_DenseResidential_OneSpacePerHousehold_MinusSurface()
        {
            // 3x3, 7 building cells = 448 m² -> 14 spaces per basement level.
            // Explicit Underground: a legacy design with Parking cells now resolves to Surface (no basement), see
            // ParkingModeTests. Spots still present in a site plan are subtracted (the generator never leaves any in
            // Underground; this keeps the sizing rule visible).
            var layout = L("171/131/111");
            var site = SiteLanes.Plan(layout);
            Assert.Equal(2, site.ParkingSpotCount);
            Assert.Equal(14, BasementParking.SpacesPerLevel(layout));
            var cfg = Cfg(ZoneKind.Residential, Density.High, 3, 3);
            ParkingModes.Set(cfg, ParkingMode.Underground);
            var plan = BasementParking.Plan(cfg, layout, site,
                Stats((10, 0), (12, 0), (14, 0), (16, 0), (18, 0)), Per1);
            Assert.Equal(2, plan[0].BasementLevels); // max need 16 over 14 per level -> 2 levels
            Assert.Equal(8, plan[0].WantedCapacity);
            Assert.Equal(8, plan[0].Capacity);
            Assert.Equal(16, plan[4].Capacity);
            Assert.All(plan, p => Assert.Equal(p.WantedCapacity, p.Capacity));
        }

        [Fact]
        public void CappedByExplicitLevels()
        {
            var layout = L("111/111"); // 6 cells = 384 m² -> 12 per level
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 2, 1), layout, SitePlan.Empty,
                Stats((30, 0), (30, 0), (30, 0), (30, 0), (30, 0)), Per1);
            Assert.All(plan, p => { Assert.Equal(1, p.BasementLevels); Assert.Equal(12, p.MaxCapacity); Assert.Equal(12, p.Capacity); });

            var auto = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 2), layout, SitePlan.Empty,
                Stats((100, 0), (100, 0), (100, 0), (100, 0), (100, 0)), Per1);
            Assert.Equal(BasementParking.MaxLevels, auto[0].BasementLevels);
            Assert.Equal(36, auto[4].Capacity);
        }

        [Fact]
        public void MarkersFollowPerMarkerCapacity_AndStayWithinCap()
        {
            var layout = L("111/111"); // 12 per level
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 3, 2, 1), layout, SitePlan.Empty,
                Stats((10, 0), (10, 0), (11, 0), (12, 0), (40, 0)), new[] { 1, 2, 3, 5, 5 });
            Assert.Equal(10, plan[0].MarkerCount);
            Assert.Equal(5, plan[1].MarkerCount);
            Assert.Equal(4, plan[2].MarkerCount);  // ceil(11/3) = 4 -> 12
            Assert.Equal(2, plan[3].MarkerCount);  // ceil(12/5) = 3 -> 15 > 12: 2 markers (10)
            Assert.Equal(2, plan[4].MarkerCount);
            Assert.All(plan, p => Assert.True(p.Capacity <= p.MaxCapacity));
        }

        [Fact]
        public void WantedCapacity_NeverDecreasesWithLevel()
        {
            var layout = L("1111/1111/1111");
            var plan = BasementParking.Plan(Cfg(ZoneKind.Office, Density.High, 4, 3), layout, SitePlan.Empty,
                Stats((0, 200), (0, 160), (0, 240), (0, 100), (0, 300)), Per1);
            for (var i = 1; i < 5; i++) Assert.True(plan[i].WantedCapacity >= plan[i - 1].WantedCapacity);
            Assert.Equal(10, plan[0].Capacity);
            Assert.Equal(10, plan[1].Capacity);
            Assert.Equal(15, plan[4].Capacity);
        }

        [Fact]
        public void NeedCoveredBySurface_NoMarkers()
        {
            var layout = L("3733/3733/1111");
            var site = SiteLanes.Plan(layout);
            Assert.True(site.ParkingSpotCount >= 8);
            var plan = BasementParking.Plan(Cfg(ZoneKind.Commercial, Density.High, 4, 3), layout, site,
                Stats((0, 40), (0, 40), (0, 40), (0, 40), (0, 40)), Per1);
            Assert.All(plan, p => { Assert.Equal(0, p.MarkerCount); Assert.Equal(0, p.BasementLevels); Assert.NotNull(p.PedestrianSpawn); });
        }

        [Fact]
        public void Markers_UnderFrontRoadCell_InsideLot_OnGrid_AtBasementDepth()
        {
            var layout = L("11711/11111/11111");
            var site = SiteLanes.Plan(layout);
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 5, 3), layout, site,
                Stats((20, 0), (30, 0), (40, 0), (50, 0), (60, 0)), Per1);
            var road = new Vec3(20f, 0f, 4f);
            foreach (var p in plan)
            {
                Assert.Equal(p.MarkerCount, p.Markers.Distinct().Count());
                foreach (var m in p.Markers)
                {
                    Assert.Equal(BasementParking.MarkerDepth, m.Y);
                    Assert.InRange(m.X, 0.5f, 39.5f);
                    Assert.InRange(m.Z, 0.5f, 23.5f);
                    var dx = m.X - road.X; var dz = m.Z - road.Z;
                    Assert.True(System.Math.Sqrt(dx * dx + dz * dz) <= 8.0, $"marker {m} too far from the road cell");
                }
                // Doors on the street facade, not on the driveway strip: (12, 2) main, (36, 2).
                Assert.Equal(new[] { new Vec3(12f, 0f, 2f), new Vec3(36f, 0f, 2f) }, p.PedestrianSpawns);
            }
            Assert.Equal(60, plan[4].MarkerCount);
        }

        [Fact]
        public void NoDriveway_MarkersBehindEntrance_SpawnInFront()
        {
            var layout = L("55555/51115/51115");
            var plan = BasementParking.Plan(Cfg(ZoneKind.Residential, Density.High, 5, 3), layout, SitePlan.Empty,
                Stats((6, 0), (6, 0), (6, 0), (6, 0), (6, 0)), Per1);
            var e = BasementParking.EntrancePoint(layout)!.Value;
            Assert.Equal(new Vec3(20f, 0f, 8f), e);
            var s = plan[0].PedestrianSpawn!.Value;
            Assert.Equal(new Vec3(20f, 0f, 10f), s); // 2 m behind the front facade of the entrance cell
            Assert.All(plan[0].Markers, m => Assert.InRange(m.Z, 8f, 16f));
        }

        [Fact]
        public void DeepSetback_SpawnClampedTowardsStreet()
        {
            var layout = L("555/555/555/111");
            var s = BasementParking.PedestrianSpawnPoint(layout, SitePlan.Empty);
            Assert.Equal(BasementParking.MaxSpawnDepth, s.Z);
        }

        [Fact]
        public void Deterministic_AndMarkerCapRespected()
        {
            var layout = L("11111111/11111111/11111111/11111111/11111111/11111111");
            var cfg = Cfg(ZoneKind.Residential, Density.High, 8, 6, 3);
            var st = Stats((300, 0), (300, 0), (300, 0), (300, 0), (300, 0));
            var a = BasementParking.Plan(cfg, layout, SitePlan.Empty, st, Per1);
            var b = BasementParking.Plan(cfg, layout, SitePlan.Empty, st, Per1);
            for (var i = 0; i < 5; i++) Assert.Equal(a[i].Markers, b[i].Markers);
            Assert.Equal(BasementParking.MaxMarkers, a[0].MarkerCount);
            Assert.Equal(a[0].MarkerCount, a[0].Markers.Distinct().Count()); // shifted, never squashed onto each other
        }

        [Fact]
        public void WorksWithGeneratedSamples()
        {
            var gen = new BuildingGenerator();
            var cfg = new BuildingConfig { Id = "g", Name = "g", Zone = ZoneKind.Residential, Density = Density.High, Width = 4, Depth = 4, Seed = 42 };
            ParkingModes.Set(cfg, ParkingMode.Underground); // this seed's legacy layout has surface parking -> would be Surface
            var g = gen.Generate(cfg, new GenerationOptions { IncludeMeshes = false });
            var plan = BasementParking.PlanFromStats(cfg, g.Layout, g.Site, g.Stats);
            Assert.Equal(5, plan.Length);
            Assert.Equal(0, g.Layout.Count(CellFunction.Parking));
            Assert.True(plan[4].Capacity > 0);
            Assert.True(plan[4].Capacity <= plan[4].MaxCapacity || plan[4].MarkerCount == 1);
            Assert.True(plan[4].Capacity >= plan[0].Capacity || plan[4].PerMarker != plan[0].PerMarker);
        }
    }
}
