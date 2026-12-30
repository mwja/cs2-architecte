using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Styles
{
    public class BrickGlassStyleTests
    {
        private static BuildingConfig Cfg(string style, ZoneKind z, Density d, int w, int dp, ulong seed)
            => new BuildingConfig { Id = "t", StyleId = style, Zone = z, Density = d, Width = w, Depth = dp, Seed = seed };

        [Theory]
        [InlineData("brick", ZoneKind.MixedUse, Density.Medium, 3, 4)]
        [InlineData("brick", ZoneKind.Commercial, Density.Low, 16, 12)]
        [InlineData("glass", ZoneKind.Office, Density.High, 6, 4)]
        [InlineData("glass", ZoneKind.Residential, Density.High, 16, 12)]
        public void Generation_IsDeterministic(string style, ZoneKind z, Density d, int w, int dp)
        {
            var a = new BuildingGenerator().Generate(Cfg(style, z, d, w, dp, 77));
            var b = new BuildingGenerator().Generate(Cfg(style, z, d, w, dp, 77));
            Assert.Equal(LegacyOutputGoldenTests.BuildingHash(a), LegacyOutputGoldenTests.BuildingHash(b));
        }

        [Fact]
        public void Brick_UsesTheVanillaMassing_WithShopfrontsInsteadOfCurtainWalls()
        {
            foreach (ZoneKind z in System.Enum.GetValues(typeof(ZoneKind)))
                foreach (var seed in Seeds)
                {
                    var layout = MakeLayout(6, 4);
                    var env = LevelProgression.GetEnvelope(z, Density.High, 5);
                    var v = new VanillaStyle().BuildMassing(MakeConfig("vanilla", z, Density.High, 6, 4, seed), layout, env, new DeterministicRandom(seed));
                    var b = new BrickStyle().BuildMassing(MakeConfig("brick", z, Density.High, 6, 4, seed), layout, env, new DeterministicRandom(seed));
                    Assert.Equal(v.Volumes.Select(x => (x.Footprint, x.BaseY, x.TopY, x.Roof)), b.Volumes.Select(x => (x.Footprint, x.BaseY, x.TopY, x.Roof)));
                    Assert.DoesNotContain(b.Volumes, x => FacadeSpec.Parse(x.Facade).Kind == FacadeKind.Office || FacadeSpec.Parse(x.Facade).Kind == FacadeKind.Curtain);
                }
        }

        [Fact]
        public void Glass_UsesThePodiumMassing_AndTheMassingToggle()
        {
            var style = new GlassStyle();
            Assert.True(style.SupportsMassingToggle);
            var layout = MakeLayout(8, 6);
            var env = LevelProgression.GetEnvelope(ZoneKind.Office, Density.High, 5);
            var p = new MetroPodiumStyle().BuildMassing(MakeConfig("metro-podium", ZoneKind.Office, Density.High, 8, 6, 42), layout, env, new DeterministicRandom(42));
            var g = style.BuildMassing(MakeConfig("glass", ZoneKind.Office, Density.High, 8, 6, 42), layout, env, new DeterministicRandom(42));
            Assert.Equal(p.Volumes.Select(x => (x.Footprint, x.TopY, x.Facade)), g.Volumes.Select(x => (x.Footprint, x.TopY, x.Facade)));
        }

        [Fact]
        public void BrickTone_ComesFromTheOption_OrFromTheSeed()
        {
            var c = Cfg("brick", ZoneKind.MixedUse, Density.Medium, 3, 4, 1);
            var gen = new BuildingGenerator();
            foreach (var (tone, theme) in new[] { ("red", "brick"), ("brown", "brick-brown"), ("dark", "brick-dark") })
            {
                c.StyleOptions[BrickStyle.ToneOptionKey] = tone;
                Assert.Equal(theme, gen.Generate(c, new GenerationOptions { IncludeMeshes = false }).TextureThemeId);
            }
            c.StyleOptions.Remove(BrickStyle.ToneOptionKey);
            var seen = Enumerable.Range(0, 60).Select(s => { c.Seed = (ulong)s; return BrickStyle.ToneOf(c); }).Distinct().ToList();
            Assert.Equal(3, seen.Count);
            Assert.Equal(new BrickStyle().TextureThemeFor(c), new BrickStyle().TextureThemeFor(c.Clone()));
            Assert.Equal("glass", gen.Generate(Cfg("glass", ZoneKind.Office, Density.High, 2, 2, 3), new GenerationOptions { IncludeMeshes = false }).TextureThemeId);
        }

        [Fact]
        public void ShareCode_RoundTripsStyleAndTone_AndGeneratesTheSameBuilding()
        {
            var c = Cfg("brick", ZoneKind.Commercial, Density.Medium, 4, 3, 99);
            c.StyleOptions[BrickStyle.ToneOptionKey] = "dark";
            var d = Architecte.Core.Config.ShareCode.Decode(Architecte.Core.Config.ShareCode.Encode(c));
            Assert.Equal("brick", d.StyleId);
            Assert.Equal("dark", d.StyleOptions[BrickStyle.ToneOptionKey]);
            var gen = new BuildingGenerator();
            Assert.Equal(LegacyOutputGoldenTests.BuildingHash(gen.Generate(c)), LegacyOutputGoldenTests.BuildingHash(gen.Generate(d)));
            Assert.Equal("brick-dark", gen.Generate(d, new GenerationOptions { IncludeMeshes = false }).TextureThemeId);
        }

        [Fact]
        public void Variants_AreOfferedOnlyByBrick()
        {
            foreach (var st in StyleRegistry.Default.Styles)
            {
                var sb = (StyleBase)st;
                if (st.Id == BrickStyle.StyleId) { Assert.Equal(BrickStyle.ToneOptionKey, sb.VariantOptionKey); Assert.Equal(BrickStyle.Tones, sb.Variants); }
                else { Assert.Null(sb.VariantOptionKey); Assert.Empty(sb.Variants); }
            }
        }

        [Fact]
        public void Openings_MatchTheNewPalettes()
        {
            var brick = FacadeOpenings.ForTheme("brick-dark");
            Assert.True(brick[SurfaceKind.WallWindowedAlt]!.Sill);
            Assert.Equal(OpeningExtra.None, brick[SurfaceKind.WallWindowedAlt]!.Extra);
            var glass = FacadeOpenings.ForTheme("glass");
            var alt = glass[SurfaceKind.WallWindowedAlt]!;
            Assert.Equal(OpeningExtra.Balcony, alt.Extra);
            Assert.Equal(1.1f, alt.ExtraDepth, 3);
            // floor-to-ceiling: the main window covers most of the 3 m x 3.2 m bay
            var r = glass[SurfaceKind.WallWindowed]!.Rect;
            Assert.True(r.Width * r.Height > 0.7f, $"{r}");
        }
    }
}
