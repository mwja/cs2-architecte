using System;
using Architecte.Core.Config;
using Architecte.Core.Generation;

namespace Architecte.Core.Tests.Levels
{
    public class LevelProgressionTests
    {
        private static readonly ZoneKind[] Zones = (ZoneKind[])Enum.GetValues(typeof(ZoneKind));
        private static readonly Density[] Densities = (Density[])Enum.GetValues(typeof(Density));
        private static readonly int[][] LevelSets = { new[] { 1, 3, 5 }, new[] { 1 }, new[] { 1, 2, 3, 4, 5 }, new[] { 1, 4 }, new[] { 1, 2, 5 } };

        [Theory]
        [InlineData(1, 1)] [InlineData(2, 1)] [InlineData(3, 3)] [InlineData(4, 3)] [InlineData(5, 5)]
        public void GeometryLevel_Default(int level, int expected)
        {
            Assert.Equal(expected, LevelProgression.GetGeometryLevel(level, null));
            Assert.Equal(expected, LevelProgression.GetGeometryLevel(level, new[] { 1, 3, 5 }));
        }

        [Fact]
        public void GeometryLevel_CustomAndFallbacks()
        {
            Assert.Equal(1, LevelProgression.GetGeometryLevel(5, new[] { 1 }));
            Assert.Equal(4, LevelProgression.GetGeometryLevel(5, new[] { 1, 4 }));
            Assert.Equal(2, LevelProgression.GetGeometryLevel(1, new[] { 2, 4 })); // invalid list: smallest
            Assert.Equal(3, LevelProgression.GetGeometryLevel(4, new int[0])); // empty → default
            Assert.Throws<ArgumentOutOfRangeException>(() => LevelProgression.GetGeometryLevel(0, null));
            Assert.Throws<ArgumentOutOfRangeException>(() => LevelProgression.GetGeometryLevel(6, null));
        }

        [Fact]
        public void Envelopes_AreMonotonic_AndSane()
        {
            foreach (var z in Zones)
                foreach (var d in Densities)
                    foreach (var set in LevelSets)
                    {
                        var e = LevelProgression.GetAllEnvelopes(z, d, set);
                        for (var i = 0; i < 5; i++)
                        {
                            Assert.Equal(i + 1, e[i].Level);
                            Assert.InRange(e[i].MinFloors, 1, e[i].MaxFloors);
                            Assert.InRange(e[i].Coverage, 0.1f, 1f);
                            if (i == 0) continue;
                            Assert.True(e[i].MaxFloors >= e[i - 1].MaxFloors, $"{z}/{d} MaxFloors drops at L{i + 1}");
                            Assert.True(e[i].MinFloors >= e[i - 1].MinFloors, $"{z}/{d} MinFloors drops at L{i + 1}");
                            Assert.True(e[i].Coverage >= e[i - 1].Coverage, $"{z}/{d} Coverage drops at L{i + 1}");
                        }
                    }
        }

        [Fact]
        public void LevelsSharingGeometry_HaveIdenticalEnvelopes()
        {
            foreach (var z in Zones)
                foreach (var d in Densities)
                    foreach (var set in LevelSets)
                    {
                        var e = LevelProgression.GetAllEnvelopes(z, d, set);
                        for (var i = 0; i < 5; i++)
                            for (var j = 0; j < 5; j++)
                            {
                                if (e[i].GeometryLevel != e[j].GeometryLevel) continue;
                                Assert.Equal(e[i].MinFloors, e[j].MinFloors);
                                Assert.Equal(e[i].MaxFloors, e[j].MaxFloors);
                                Assert.Equal(e[i].Coverage, e[j].Coverage);
                                Assert.Equal(e[i].AllowTower, e[j].AllowTower);
                                Assert.Equal(e[i].AllowPodium, e[j].AllowPodium);
                            }
                    }
        }

        [Fact]
        public void Calibration_MatchesVanillaFeel()
        {
            var lowRes = LevelProgression.GetAllEnvelopes(ZoneKind.Residential, Density.Low);
            Assert.Equal(1, lowRes[0].MinFloors);
            Assert.InRange(lowRes[4].MaxFloors, 2, 3);
            var med = LevelProgression.GetAllEnvelopes(ZoneKind.Residential, Density.Medium);
            Assert.InRange(med[0].MinFloors, 3, 6);
            Assert.InRange(med[4].MaxFloors, 3, 6);
            var high = LevelProgression.GetAllEnvelopes(ZoneKind.Residential, Density.High);
            Assert.True(high[0].MinFloors >= 6);
            Assert.InRange(high[4].MaxFloors, 25, 35);
            Assert.False(high[1].AllowTower);
            Assert.True(high[2].AllowTower);
            Assert.True(high[0].AllowPodium);
            Assert.InRange(LevelProgression.GetEnvelope(ZoneKind.Commercial, Density.Low, 5).MaxFloors, 1, 2);
            Assert.InRange(LevelProgression.GetEnvelope(ZoneKind.Commercial, Density.High, 5).MaxFloors, 3, 12);
            Assert.InRange(LevelProgression.GetEnvelope(ZoneKind.Office, Density.Low, 1).MinFloors, 2, 5);
            Assert.InRange(LevelProgression.GetEnvelope(ZoneKind.Office, Density.High, 5).MaxFloors, 8, 30);
            foreach (var d in Densities)
                for (var l = 1; l <= 5; l++)
                {
                    var ind = LevelProgression.GetEnvelope(ZoneKind.Industrial, d, l);
                    Assert.InRange(ind.MaxFloors, 1, 2);
                    Assert.False(ind.AllowTower);
                    Assert.False(ind.AllowPodium);
                }
            Assert.False(LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Low, 5).AllowPodium);
            Assert.True(LevelProgression.GetEnvelope(ZoneKind.MixedUse, Density.Medium, 1).AllowPodium);
            Assert.False(LevelProgression.GetEnvelope(ZoneKind.Office, Density.Medium, 5).AllowTower);
        }

        [Fact]
        public void LevelField_IsTheRequestedLevel()
        {
            var e = LevelProgression.GetEnvelope(ZoneKind.Office, Density.High, 4, new[] { 1, 3, 5 });
            Assert.Equal(4, e.Level);
            Assert.Equal(3, e.GeometryLevel);
        }
    }
}
