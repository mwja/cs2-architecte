using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Tests.Geometry;
using Architecte.Core.Textures;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Styles
{
    public class StyleMatrixTests
    {
        private static readonly StandardAtlasLayout Atlas = new StandardAtlasLayout(256);

        public static IEnumerable<object[]> Cases()
        {
            foreach (var s in new[] { VanillaStyle.StyleId, MetroPodiumStyle.StyleId, MetroTerraceStyle.StyleId, BrickStyle.StyleId, GlassStyle.StyleId, HaussmannStyle.StyleId, AltbauStyle.StyleId, SwissStyle.StyleId, GeorgianStyle.StyleId })
                foreach (ZoneKind z in System.Enum.GetValues(typeof(ZoneKind)))
                    foreach (Density d in System.Enum.GetValues(typeof(Density)))
                        yield return new object[] { s, z, d };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void AllSizesLevelsSeeds_ProduceValidStableGrowingMeshes(string styleId, ZoneKind zone, Density density)
        {
            var style = StyleRegistry.Default.Get(styleId);
            foreach (var (w, d) in Sizes)
                foreach (var seed in Seeds)
                {
                    var layout = MakeLayout(w, d);
                    var cfg = MakeConfig(styleId, zone, density, w, d, seed);
                    List<RectXZ>? baseFp = null;
                    float prevH = 0f, prevGfa = 0f;
                    foreach (var level in TestLevels)
                    {
                        var ctx = $"{styleId} {zone} {density} {w}x{d} seed={seed} L{level}";
                        var env = LevelProgression.GetEnvelope(zone, density, level);
                        var massing = style.BuildMassing(cfg, layout, env, new DeterministicRandom(seed));
                        Assert.NotEmpty(massing.Volumes);
                        var mesh = style.BuildMesh(massing, layout, Atlas, new DeterministicRandom(seed).Fork(7));

                        MeshAssert.FrameAndWinding(mesh, ctx);
                        MeshAssert.UvsInTiles(mesh, Atlas, ctx);
                        MeshAssert.InsideLot(mesh, layout.Bounds, MaxHeight(density), ctx);
                        MeshAssert.FacesPointOutOfVolumes(mesh, massing, ctx);
                        Assert.True(mesh.TriangleCount <= TriangleBudget(density, w, d), $"{ctx}: {mesh.TriangleCount} triangles");
                        foreach (var v in massing.Volumes)
                        {
                            Assert.True(v.BaseY >= 0f && v.TopY > v.BaseY, ctx);
                            Assert.True(v.Footprint.MinX >= -1e-4f && v.Footprint.MaxX <= w * 8 + 1e-4f && v.Footprint.MinZ >= -1e-4f && v.Footprint.MaxZ <= d * 8 + 1e-4f, ctx);
                        }

                        // Floors within the envelope (industrial and podium stubs may stay below Min; never above Max).
                        var maxStack = MaxFloorStack(massing);
                        Assert.True(maxStack <= System.Math.Max(env.MaxFloors, 1) + 1, $"{ctx}: {maxStack} floors > max {env.MaxFloors}");

                        var fp = BaseFootprints(massing);
                        if (baseFp == null) baseFp = fp;
                        else Assert.Equal(baseFp, fp);

                        var h = massing.TotalHeight;
                        var gfa = TotalGfa(massing);
                        Assert.True(h >= prevH - 1e-3f, $"{ctx}: height {h} < previous {prevH}");
                        Assert.True(gfa >= prevGfa - 1e-2f, $"{ctx}: GFA {gfa} < previous {prevGfa}");
                        prevH = h; prevGfa = gfa;
                    }
                }
        }

        /// <summary>Largest number of storeys stacked over any point (corner bays may add one).</summary>
        private static int MaxFloorStack(BuildingMassing m)
        {
            var best = 0;
            foreach (var v in m.Volumes)
            {
                if (v.Floors <= 0) continue;
                var cx = (v.Footprint.MinX + v.Footprint.MaxX) * 0.5f; var cz = (v.Footprint.MinZ + v.Footprint.MaxZ) * 0.5f;
                var n = 0;
                foreach (var o in m.Volumes)
                    if (o.Floors > 0 && o.BaseY <= v.BaseY + 1e-3f && RectOps.ContainsPoint(o.Footprint, cx, cz)) n += o.Floors;
                if (n > best) best = n;
            }
            return best;
        }

        [Theory]
        [InlineData("vanilla")]
        [InlineData("metro-podium")]
        [InlineData("metro-terrace")]
        public void SameInputs_GiveByteIdenticalObj(string styleId)
        {
            var style = StyleRegistry.Default.Get(styleId);
            var layout = MakeLayout(6, 4);
            string Make()
            {
                var cfg = MakeConfig(styleId, ZoneKind.MixedUse, Density.High, 6, 4, 99);
                var m = style.BuildMassing(cfg, layout, LevelProgression.GetEnvelope(ZoneKind.MixedUse, Density.High, 5), new DeterministicRandom(99));
                return ObjWriter.WriteObj(style.BuildMesh(m, layout, Atlas, new DeterministicRandom(5)), "b");
            }
            Assert.Equal(Make(), Make());
        }

        [Theory]
        [InlineData("vanilla")]
        [InlineData("metro-podium")]
        [InlineData("metro-terrace")]
        public void TallEnvelopes_StayWithinTowerBudget(string styleId)
        {
            var style = StyleRegistry.Default.Get(styleId);
            foreach (var zone in new[] { ZoneKind.Residential, ZoneKind.Office, ZoneKind.MixedUse })
                foreach (var (w, d) in new[] { (2, 2), (4, 6), (8, 6), (16, 12), (13, 7) })
                    foreach (var seed in Seeds)
                    {
                        var layout = MakeLayout(w, d);
                        var cfg = MakeConfig(styleId, zone, Density.High, w, d, seed);
                        List<RectXZ>? baseFp = null;
                        float prevH = 0, prevGfa = 0;
                        foreach (var level in TestLevels)
                        {
                            var ctx = $"{styleId} {zone} {w}x{d} seed={seed} L{level} tall";
                            var m = style.BuildMassing(cfg, layout, TallEnvelope(level), new DeterministicRandom(seed));
                            var mesh = style.BuildMesh(m, layout, Atlas, new DeterministicRandom(seed));
                            MeshAssert.FrameAndWinding(mesh, ctx);
                            MeshAssert.UvsInTiles(mesh, Atlas, ctx);
                            MeshAssert.InsideLot(mesh, layout.Bounds, 200f, ctx);
                            MeshAssert.FacesPointOutOfVolumes(mesh, m, ctx);
                            Assert.True(mesh.TriangleCount <= TriangleBudget(Density.High, w, d), $"{ctx}: {mesh.TriangleCount} triangles");
                            var fp = BaseFootprints(m);
                            if (baseFp == null) baseFp = fp; else Assert.Equal(baseFp, fp);
                            Assert.True(m.TotalHeight >= prevH - 1e-3f, ctx);
                            Assert.True(TotalGfa(m) >= prevGfa - 1e-2f, ctx);
                            prevH = m.TotalHeight; prevGfa = TotalGfa(m);
                        }
                    }
        }

        [Fact]
        public void MetroPodium_GrowsTowersOnlyWhenAllowed()
        {
            var style = new MetroPodiumStyle();
            var layout = MakeLayout(6, 4);
            var cfg = MakeConfig(style.Id, ZoneKind.Office, Density.High, 6, 4, 3);
            var l1 = style.BuildMassing(cfg, layout, TallEnvelope(1), new DeterministicRandom(3));
            var l5 = style.BuildMassing(cfg, layout, TallEnvelope(5), new DeterministicRandom(3));
            Assert.DoesNotContain(l1.Volumes, v => v.Role == VolumeRole.Tower);
            Assert.Contains(l5.Volumes, v => v.Role == VolumeRole.Tower);
            foreach (var t in l5.Volumes)
            {
                if (t.Role != VolumeRole.Tower) continue;
                Assert.True(t.Footprint.MinZ >= 8f + 2.5f - 1e-3f, "tower must be set back from the street edge of the podium");
                Assert.True(t.BaseY > 0f);
            }
            Assert.Contains(l5.Volumes, v => v.Role == VolumeRole.Crown);
        }

        [Fact]
        public void MetroTerrace_StepsBackAndPavesTerraces()
        {
            var style = new MetroTerraceStyle();
            var layout = MakeLayout(4, 6);
            var cfg = MakeConfig(style.Id, ZoneKind.Residential, Density.High, 4, 6, 11);
            var m = style.BuildMassing(cfg, layout, TallEnvelope(5), new DeterministicRandom(11));
            Assert.Contains(m.Volumes, v => v.Roof == RoofIds.Terrace);
            var tiers = m.Volumes.FindAll(v => v.Role == VolumeRole.Setback && v.Footprint.MinX <= 1e-3f);
            Assert.NotEmpty(tiers);
            var baseFront = BaseFootprints(m)[0].MinZ;
            Assert.Contains(m.Volumes, v => v.Role == VolumeRole.Setback && v.Footprint.MinZ > baseFront + 2.9f);
        }

        [Fact]
        public void Vanilla_LowDensityHousesHavePitchedRoofs_MediumHasParapets()
        {
            var style = new VanillaStyle();
            var layout = MakeLayout(2, 2);
            var low = style.BuildMassing(MakeConfig("vanilla", ZoneKind.Residential, Density.Low, 2, 2, 5), layout,
                LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Low, 3), new DeterministicRandom(5));
            Assert.All(low.Volumes, v => Assert.Contains(v.Roof, new[] { RoofIds.GableX, RoofIds.GableZ, RoofIds.Hip }));
            var med = style.BuildMassing(MakeConfig("vanilla", ZoneKind.Residential, Density.Medium, 2, 2, 5), layout,
                LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Medium, 3), new DeterministicRandom(5));
            Assert.Contains(med.Volumes, v => v.Roof == RoofIds.Parapet);
            Assert.Contains(med.Volumes, v => v.Role == VolumeRole.Crown);
        }

        [Fact]
        public void GroundSurfaces_FollowCellFunctions()
        {
            var style = new VanillaStyle();
            var layout = MakeLayout(4, 6);
            var m = style.BuildMassing(MakeConfig("vanilla", ZoneKind.Residential, Density.Medium, 4, 6, 1), layout,
                LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Medium, 1), new DeterministicRandom(1));
            var mesh = style.BuildMesh(m, layout, Atlas, new DeterministicRandom(1));
            bool HasGroundIn(SurfaceKind kind, float x, float z)
            {
                var r = Atlas[kind];
                for (var i = 0; i < mesh.VertexCount; i++)
                {
                    var p = mesh.Positions[i]; var uv = mesh.Uv0[i];
                    if (System.Math.Abs(p.Y - 0.05f) < 1e-4f && System.Math.Abs(p.X - x) < 4.01f && System.Math.Abs(p.Z - z) < 4.01f
                        && uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f) return true;
                }
                return false;
            }
            Assert.True(HasGroundIn(SurfaceKind.Paving, 4, 4));     // walkway, front row
            Assert.True(HasGroundIn(SurfaceKind.Grass, 4, 44));     // garden, back row left
            Assert.True(HasGroundIn(SurfaceKind.Asphalt, 28, 44));  // parking, back row right
            Assert.True(HasGroundIn(SurfaceKind.Grass, 28, 36));    // courtyard
        }

        [Fact]
        public void Registry_ListsStylesInOrder_AndFallsBackToVanilla()
        {
            var r = StyleRegistry.CreateDefault();
            Assert.Equal(new[] { "vanilla", "metro-podium", "metro-terrace", "brick", "glass", "haussmann", "altbau", "georgian" }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(r.Styles, s => s.Id)));
            Assert.Equal(new[] { "vanilla", "metro-podium", "metro-terrace", "brick", "glass", "haussmann", "altbau", "georgian", "swiss" }, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Select(r.AllStyles, s => s.Id)));
            Assert.True(r.TryGet("swiss", out _)); // unlisted, still resolves
            foreach (var s in r.Styles) Assert.Equal(s.Id, s.TextureThemeId);
            Assert.Equal("vanilla", r.GetOrDefault("nope").Id);
            Assert.Throws<System.ArgumentException>(() => r.Register(new VanillaStyle()));
        }

        [Fact]
        public void FacadeSpec_RoundTrips()
        {
            foreach (FacadeKind k in System.Enum.GetValues(typeof(FacadeKind)))
                foreach (FacadePattern p in System.Enum.GetValues(typeof(FacadePattern)))
                {
                    var s = new FacadeSpec(k, p, true, false);
                    var back = FacadeSpec.Parse(s.ToId());
                    Assert.Equal(s.ToId(), back.ToId());
                }
        }
    }
}
