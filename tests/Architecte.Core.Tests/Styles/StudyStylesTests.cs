using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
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

        /// <summary>A street-row lot: building on every cell (the walls stand on both lot sides).</summary>
        private static BuildingConfig Row(string style, ZoneKind z, Density d, int w, int dp, ulong seed)
        {
            var c = Cfg(style, z, d, w, dp, seed);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = Enumerable.Repeat(CellFunction.Building, w * dp).ToArray();
            return c;
        }

        private static BuildingConfig Sides(BuildingConfig c, string? sides)
        {
            if (sides != null) c.StyleOptions[StyleBase.SidesOptionKey] = sides;
            return c;
        }

        [Theory]
        [InlineData("haussmann")]
        [InlineData("altbau")]
        [InlineData("georgian")]
        public void DecorateSides_NoneOrUnknown_IsTheDefault(string style)
        {
            var plain = LegacyOutputGoldenTests.BuildingHash(new BuildingGenerator().Generate(Row(style, ZoneKind.MixedUse, Density.Medium, 4, 4, 9)));
            Assert.Equal(plain, LegacyOutputGoldenTests.BuildingHash(new BuildingGenerator().Generate(Sides(Row(style, ZoneKind.MixedUse, Density.Medium, 4, 4, 9), StyleBase.SidesNone))));
            Assert.Equal(plain, LegacyOutputGoldenTests.BuildingHash(new BuildingGenerator().Generate(Sides(Row(style, ZoneKind.MixedUse, Density.Medium, 4, 4, 9), "sideways"))));
            Assert.NotEqual(plain, LegacyOutputGoldenTests.BuildingHash(new BuildingGenerator().Generate(Sides(Row(style, ZoneKind.MixedUse, Density.Medium, 4, 4, 9), StyleBase.SidesLeft))));
        }

        [Fact]
        public void FacadeSpec_SideStreetFlags_RoundTrip_AndOldIdsHaveNone()
        {
            var f = new FacadeSpec(FacadeKind.Shop, FacadePattern.AltAll, false, true) { StreetLeft = true };
            Assert.Equal("shop:altall+blankparty+streetl", f.ToId());
            var back = FacadeSpec.Parse("res+blankparty+streetl+streetr");
            Assert.True(back.StreetLeft && back.StreetRight && back.BlankParty);
            var old = FacadeSpec.Parse("shop:altcols2+wrap+blankparty");
            Assert.False(old.StreetLeft || old.StreetRight);
        }

        [Fact]
        public void DecorateSides_OnlyPartyWallStylesOfferIt()
        {
            var offering = StyleRegistry.Default.Styles.OfType<StyleBase>().Where(s => s.UsesPartyWalls).Select(s => s.Id).ToArray();
            Assert.Equal(new[] { "haussmann", "altbau", "georgian" }, offering);
        }

        /// <summary>Triangles facing -X (left) or +X (right) whose centre lies within the band [x0, x1] and above y.</summary>
        private static int SideTriangles(Architecte.Core.Geometry.MeshData mesh, bool left, float x0, float x1, float minY = 0.5f)
        {
            var n = 0;
            foreach (var sub in mesh.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var c = (mesh.Positions[sub[k]] + mesh.Positions[sub[k + 1]] + mesh.Positions[sub[k + 2]]) / 3f;
                    var nx = mesh.Normals[sub[k]].X;
                    if ((left ? nx < -0.9f : nx > 0.9f) && c.X >= x0 && c.X <= x1 && c.Y > minY) n++;
                }
            return n;
        }

        [Theory]
        [InlineData("haussmann", ZoneKind.MixedUse, Density.Medium)]
        [InlineData("altbau", ZoneKind.Residential, Density.Medium)]
        [InlineData("georgian", ZoneKind.Residential, Density.Low)]
        public void DecorateSides_LeftSideGetsTheFacade_RightStaysAPartyWall(string style, ZoneKind z, Density d)
        {
            var layout = MakeLayout(4, 4);
            var lot = layout.Bounds;
            var env = LevelProgression.GetEnvelope(z, d, 3);
            var st = (StyleBase)StyleRegistry.Default.Get(style);
            Architecte.Core.Geometry.MeshData Mesh(string? sides, out Architecte.Core.Massing.BuildingMassing m)
            {
                m = st.BuildMassing(Sides(MakeConfig(style, z, d, 4, 4, 3), sides), layout, env, new DeterministicRandom(3));
                return st.BuildMesh(m, layout, new StandardAtlasLayout(256), new DeterministicRandom(3));
            }
            var plain = Mesh(null, out var m0);
            var deco = Mesh(StyleBase.SidesLeft, out var m1);
            Assert.All(m0.Volumes, v => Assert.Equal(lot.MinX, v.Footprint.MinX, 3));
            Assert.All(m1.Volumes, v => Assert.Equal(lot.MinX + StyleBase.DecoratedSideInset, v.Footprint.MinX, 3));
            Assert.All(m1.Volumes, v => Assert.Equal(lot.MaxX, v.Footprint.MaxX, 3));
            // all geometry stays in the lot
            foreach (var p in deco.Positions) Assert.InRange(p.X, lot.MinX - 1e-3f, lot.MaxX + 1e-3f);
            // the left wall: relief (window reveals, glass, balconies) makes it far busier than the blank party wall
            int wallPlain = SideTriangles(plain, true, lot.MinX - 0.01f, lot.MinX + 0.01f);
            int wallDeco = SideTriangles(deco, true, lot.MinX + 0.01f, lot.MinX + StyleBase.DecoratedSideInset + 0.01f);
            Assert.True(wallDeco > wallPlain * 2 + 20, $"left wall: decorated {wallDeco} vs party {wallPlain} triangles");
            // cornice in front of the left wall just under the eaves
            float eave = m1.TotalHeight;
            int cornice = 0;
            foreach (var sub in deco.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var c = (deco.Positions[sub[k]] + deco.Positions[sub[k + 1]] + deco.Positions[sub[k + 2]]) / 3f;
                    if (deco.Normals[sub[k]].X < -0.9f && c.X < lot.MinX + StyleBase.DecoratedSideInset - 0.1f && c.Y > eave - 0.8f && c.Y < eave + 0.01f) cornice++;
                }
            Assert.True(cornice > 0, "no cornice on the decorated side");
            // the right side is unchanged: still the party wall
            Assert.Equal(SideTriangles(plain, false, lot.MaxX - 0.01f, lot.MaxX + 0.01f), SideTriangles(deco, false, lot.MaxX - 0.01f, lot.MaxX + 0.01f));
        }

        [Fact]
        public void DecorateSides_RoundTripsThroughDesignJson_AndOldDesignsReadAsNone()
        {
            var c = Sides(Cfg("haussmann", ZoneKind.MixedUse, Density.High, 4, 4, 1), StyleBase.SidesBoth);
            var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
            Assert.Equal((true, true), StyleBase.DecoratedSides(back));
            Assert.Equal((false, false), StyleBase.DecoratedSides(BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(Cfg("haussmann", ZoneKind.MixedUse, Density.High, 4, 4, 1)))));
            Assert.Equal((false, true), StyleBase.DecoratedSides(Sides(Cfg("altbau", ZoneKind.Residential, Density.Low, 2, 2, 1), StyleBase.SidesRight)));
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
