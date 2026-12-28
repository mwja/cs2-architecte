using Architecte.Core.Config;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Stats;

namespace Architecte.Core.Tests.Stats
{
    public class BuildingStatsTests
    {
        private static BuildingMassing Box(float w, float d, int floors, FloorUse use, int groundFloors = 0, FloorUse groundUse = FloorUse.Commercial)
        {
            var m = new BuildingMassing();
            if (groundFloors > 0)
                m.Volumes.Add(new MassVolume { Footprint = new RectXZ(0, 0, w, d), Floors = groundFloors, Use = groundUse, TopY = groundFloors * 4f });
            m.Volumes.Add(new MassVolume { Footprint = new RectXZ(0, 0, w, d), Floors = floors, Use = use, BaseY = groundFloors * 4f, TopY = groundFloors * 4f + floors * 3.2f });
            return m;
        }

        // ---------------- vanilla formula ----------------

        [Fact]
        public void Vanilla_Households_Unscaled_IsFixed()
        {
            var z = new ZoneParams(1, 1f, false);
            for (var l = 1; l <= 5; l++) Assert.Equal(1, VanillaStats.Households(z, 2, 2, l));
        }

        [Theory]
        [InlineData(1, 4, 4, 6, 96)]   // 1.00 * 16 * 6
        [InlineData(3, 4, 4, 6, 144)]  // 1.50 * 16 * 6
        [InlineData(5, 4, 4, 6, 192)]  // 2.00 * 16 * 6
        [InlineData(2, 1, 1, 2, 2)]    // 1.25 * 1 * 2 = 2.5 → 2 (round half to even, like Mathf.RoundToInt)
        [InlineData(2, 1, 1, 6, 8)]    // 1.25 * 6 = 7.5 → 8
        public void Vanilla_Households_Scaled(int level, int w, int d, int rp, int expected)
            => Assert.Equal(expected, VanillaStats.Households(new ZoneParams(rp, 1f, true), w, d, level));

        [Theory]
        [InlineData(1f, 2, 2, 1, 1f, 6)]       // 1*4*1.5*1 = 6
        [InlineData(1.1f, 2, 2, 1, 1f, 7)]     // 6.6 → 7
        [InlineData(0.5f, 4, 4, 5, 1.5f, 42)]  // 0.5*16*3.5*1.5 = 42
        public void Vanilla_Workers(float mwpc, int w, int d, int level, float sm, int expected)
            => Assert.Equal(expected, VanillaStats.Workers(mwpc, w, d, level, sm));

        // ---------------- floor-area model ----------------

        [Fact]
        public void FloorAreas_SumByUse()
        {
            var a = FloorAreas.From(Box(10, 10, 3, FloorUse.Residential, 1, FloorUse.Commercial));
            Assert.Equal(300f, a.Residential);
            Assert.Equal(100f, a.Commercial);
            Assert.Equal(400f, a.Total);
        }

        [Fact]
        public void Residential_HouseholdsFollowFloorArea()
        {
            var zp = new ZoneParams(6, 1f, true);
            var m = Box(24, 24, 5, FloorUse.Residential); // 2880 m² / 90 = 32
            var s = FloorAreaStats.Compute(m, 3, 3, ZoneKind.Residential, Density.Medium, 1, zp, 0f);
            // The game multiplies ResidentialProperties by scale = 9 here, so households come in steps of 9:
            // the model picks the smallest step ≥ the target.
            Assert.Equal(32f, s.TargetHouseholds, 3);
            Assert.Equal(36, s.Households);
            Assert.Equal(4, s.ResidentialProperties);
            Assert.Equal(s.Households, VanillaStats.Households(s.ResidentialProperties, true, 3, 3, 1));
            Assert.Equal(0, s.Jobs);
            Assert.Equal(zp.SpaceMultiplier, s.SpaceMultiplier);
        }

        [Fact]
        public void LowDensity_Unscaled_SmallHouseHasOneHousehold()
        {
            var s = FloorAreaStats.Compute(Box(10, 8, 1, FloorUse.Residential), 2, 2, ZoneKind.Residential, Density.Low, 1, new ZoneParams(1, 1f, false), 0f);
            Assert.Equal(1, s.ResidentialProperties);
            Assert.Equal(1, s.Households);
        }

        [Fact]
        public void ResidentialZone_AlwaysAtLeastOneHousehold()
        {
            var s = FloorAreaStats.Compute(Box(8, 8, 1, FloorUse.Service), 1, 1, ZoneKind.Residential, Density.High, 1, new ZoneParams(6, 1f, true), 0f);
            Assert.True(s.ResidentialProperties >= 1);
            Assert.True(s.Households >= 1);
        }

        [Fact]
        public void Jobs_MatchTargetThroughGameFormula()
        {
            var m = Box(32, 32, 3, FloorUse.Office); // 3072 m² / 20 = 153.6 jobs
            const float mwpc = 1.2f;
            for (var level = 1; level <= 5; level++)
            {
                var s = FloorAreaStats.Compute(m, 4, 4, ZoneKind.Office, Density.High, level, new ZoneParams(0, 1f, false), mwpc);
                Assert.Equal(153.6f, s.TargetJobs, 3);
                Assert.Equal(VanillaStats.Workers(mwpc, 4, 4, level, s.SpaceMultiplier), s.Jobs);
                Assert.InRange(s.Jobs, 153, 155);
                Assert.False(s.JobsClamped);
                Assert.Equal(0, s.Households);
            }
        }

        [Fact]
        public void MixedUse_HasBothHouseholdsAndJobs()
        {
            var s = FloorAreaStats.Compute(Box(16, 16, 4, FloorUse.Residential, 1, FloorUse.Commercial), 2, 2, ZoneKind.MixedUse, Density.Medium, 2,
                new ZoneParams(4, 1f, true), 1f);
            Assert.True(s.Households > 0);
            Assert.True(s.Jobs > 0);
        }

        [Fact]
        public void GiantTower_IsClamped()
        {
            var t = StatsTuning.Default;
            var m = Box(32, 32, 200, FloorUse.Residential);
            var s = FloorAreaStats.Compute(m, 4, 4, ZoneKind.Residential, Density.High, 1, new ZoneParams(6, 1f, true), 0f);
            var max = (int)System.Math.Ceiling(t.HouseholdClampFactor * VanillaStats.Households(t.ReferenceHighDensityResidentialProperties, true, 4, 4, 1));
            Assert.True(s.HouseholdsClamped);
            Assert.InRange(s.Households, 1, max + 1);

            var o = FloorAreaStats.Compute(Box(32, 32, 500, FloorUse.Office), 4, 4, ZoneKind.Office, Density.High, 1, new ZoneParams(0, 1f, false), 1f);
            var maxJobs = t.JobClampFactor * t.ReferenceHighDensityWorkersPerCell * 16 * 1.5f;
            Assert.True(o.JobsClamped);
            Assert.InRange(o.Jobs, 1, (int)System.Math.Ceiling(maxJobs) + 1);
        }

        [Fact]
        public void ComputeLevels_HouseholdsNonDecreasing()
        {
            // Pathological design: the L3/L5 geometry has LESS residential floor area than L1.
            var l1 = Box(24, 24, 8, FloorUse.Residential);
            var l3 = Box(24, 24, 4, FloorUse.Residential, 2, FloorUse.Commercial);
            var l5 = Box(16, 16, 6, FloorUse.Residential);
            foreach (var scaled in new[] { true, false })
                foreach (var density in new[] { Density.Low, Density.Medium, Density.High })
                {
                    var zp = new ZoneParams(scaled ? 6 : 1, 1f, scaled);
                    var stats = FloorAreaStats.ComputeLevels(new[] { l1, l1, l3, l3, l5 }, 3, 3, ZoneKind.Residential, density, zp, 1f);
                    for (var i = 1; i < 5; i++)
                    {
                        Assert.True(stats[i].Households >= stats[i - 1].Households, $"scaled={scaled} {density}: L{i + 1} {stats[i].Households} < L{i} {stats[i - 1].Households}");
                        Assert.Equal(stats[i].Households, VanillaStats.Households(stats[i].ResidentialProperties, scaled, 3, 3, i + 1));
                    }
                }
        }

        [Fact]
        public void ComputeLevels_GrowingDesign_Grows()
        {
            var stats = FloorAreaStats.ComputeLevels(new[]
            {
                Box(24, 24, 6, FloorUse.Residential), Box(24, 24, 6, FloorUse.Residential),
                Box(24, 24, 12, FloorUse.Residential), Box(24, 24, 12, FloorUse.Residential),
                Box(24, 24, 20, FloorUse.Residential),
            }, 3, 3, ZoneKind.Residential, Density.High, new ZoneParams(6, 1f, true), 1f);
            Assert.True(stats[4].Households > stats[0].Households);
        }
    }
}
