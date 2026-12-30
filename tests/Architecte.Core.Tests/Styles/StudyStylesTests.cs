using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Styles
{
    /// <summary>Styles study (Haussmann, Altbau, Swiss): determinism, the Haussmann balcony storeys and mansard, the
    /// historic height cap, union roofs.</summary>
    public class StudyStylesTests
    {
        private static BuildingConfig Cfg(string style, ZoneKind z, Density d, int w, int dp, ulong seed)
            => new BuildingConfig { Id = "t", StyleId = style, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed };

        [Theory]
        [InlineData("haussmann", ZoneKind.MixedUse, Density.High, 4, 4)]
        [InlineData("haussmann", ZoneKind.Residential, Density.Medium, 16, 12)]
        [InlineData("altbau", ZoneKind.Commercial, Density.Medium, 3, 5)]
        [InlineData("swiss", ZoneKind.Residential, Density.Medium, 5, 5)]
        public void Generation_IsDeterministic(string style, ZoneKind z, Density d, int w, int dp)
        {
            var a = new BuildingGenerator().Generate(Cfg(style, z, d, w, dp, 77));
            var b = new BuildingGenerator().Generate(Cfg(style, z, d, w, dp, 77));
            Assert.Equal(LegacyOutputGoldenTests.BuildingHash(a), LegacyOutputGoldenTests.BuildingHash(b));
            Assert.Equal(style, a.TextureThemeId);
        }

        [Theory]
        [InlineData(1, new int[0])]
        [InlineData(2, new[] { 1 })]
        [InlineData(4, new[] { 2 })]
        [InlineData(5, new[] { 2, 4 })]
        [InlineData(6, new[] { 2, 5 })]
        [InlineData(7, new[] { 2, 6 })]
        public void Haussmann_BalconiesOnTheSecondAndTopFloor(int floors, int[] expected)
            => Assert.Equal(expected.OrderBy(x => x), HaussmannStyle.BalconyStoreys(floors).OrderBy(x => x));

        [Fact]
        public void Haussmann_StacksContinuousBalconyStoreys_AndAMansardOnTop()
        {
            var layout = MakeLayout(4, 4);
            var env = LevelProgression.GetEnvelope(ZoneKind.MixedUse, Density.Medium, 5);
            var m = new HaussmannStyle().BuildMassing(MakeConfig("haussmann", ZoneKind.MixedUse, Density.Medium, 4, 4, 3), layout, env, new DeterministicRandom(3));
            var balcony = m.Volumes.Where(v => FacadeSpec.Parse(v.Facade).Pattern == FacadePattern.AltAll).ToList();
            Assert.NotEmpty(balcony);
            Assert.All(m.Volumes.Where(v => v.Roof == RoofIds.HipUnion), v => Assert.Equal(m.TotalHeight, v.TopY, 3));
            var mesh = new HaussmannStyle().BuildMesh(m, layout, new StandardAtlasLayout(256), new DeterministicRandom(3));
            // zinc slopes above the eaves (mansard), dormer windows (wall tiles above the eaves)
            float top = m.TotalHeight;
            int slopes = 0, dormers = 0;
            foreach (var sub in mesh.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var c = (mesh.Positions[sub[k]] + mesh.Positions[sub[k + 1]] + mesh.Positions[sub[k + 2]]) / 3f;
                    if (c.Y > top + 0.5f && System.Math.Abs(mesh.Normals[sub[k]].Y) < 0.6f && System.Math.Abs(mesh.Normals[sub[k]].Y) > 0.2f) slopes++;
                    if (c.Y > top + 0.5f && System.Math.Abs(mesh.Normals[sub[k]].Y) < 0.01f) dormers++;
                }
            Assert.True(slopes > 0, "no mansard slopes");
            Assert.True(dormers > 0, "no dormer fronts");
        }

        [Theory]
        [InlineData("haussmann", HaussmannStyle.MaxFloors)]
        [InlineData("altbau", 6)]
        [InlineData("swiss", 6)]
        [InlineData("georgian", 5)]
        public void HighDensity_StaysAtTheHistoricHeight_ButStillGrows(string style, int cap)
        {
            foreach (ZoneKind z in new[] { ZoneKind.Residential, ZoneKind.MixedUse, ZoneKind.Office })
            {
                var b = new BuildingGenerator().Generate(Cfg(style, z, Density.High, 4, 4, 5));
                Assert.InRange(b.ForLevel(5).Floors, 1, cap);
                Assert.True(b.ForLevel(5).Floors > b.ForLevel(1).Floors, $"{style} {z}: L1 {b.ForLevel(1).Floors} L5 {b.ForLevel(5).Floors}");
            }
        }

        [Fact]
        public void PitchedRoofs_MaximalRects_OfAnLShape()
        {
            var l = new[] { new RectXZ(0, 0, 20, 8), new RectXZ(0, 8, 8, 20) };
            var max = PitchedRoofs.MaximalRects(l);
            Assert.Equal(2, max.Count);
            Assert.Contains(new RectXZ(0, 0, 20, 8), max);
            Assert.Contains(new RectXZ(0, 0, 8, 20), max);
        }
    }
}
