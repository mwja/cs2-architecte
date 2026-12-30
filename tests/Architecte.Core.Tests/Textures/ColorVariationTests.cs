using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using Architecte.Core.Config;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using Xunit.Abstractions;

namespace Architecte.Core.Tests.Textures
{
    public class ColorVariationTests
    {
        private readonly ITestOutputHelper _out;
        public ColorVariationTests(ITestOutputHelper o) { _out = o; }

        private static readonly string[] Themes = { "vanilla", "metro-podium", "metro-terrace", "brick", "brick-brown", "brick-dark", "glass", "haussmann", "altbau", "swiss", "georgian" };
        public static IEnumerable<object[]> ThemeData() => Themes.Select(t => new object[] { t });

        private static readonly Dictionary<(string, int), TextureSet> Cache = new Dictionary<(string, int), TextureSet>();
        private static TextureSet Get(string theme, int size = 128)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue((theme, size), out var s)) Cache[(theme, size)] = s = new ProceduralTextureThemes().Generate(theme, size, true);
                return s;
            }
        }

        private static string Hash(TextureImage img) => Convert.ToHexString(SHA256.HashData(img.Pixels));

        [Theory, MemberData(nameof(ThemeData))]
        public void LegacyMaps_AreUnchanged(string theme)
        {
            var legacy = new ProceduralTextureThemes().Generate(theme, 64);
            var cv = Get(theme, 64);
            Assert.Equal(Hash(legacy.Albedo), Hash(cv.LegacyAlbedo!));
            Assert.Equal(Hash(legacy.Normal), Hash(cv.Normal));
            Assert.Equal(Hash(legacy.Mask), Hash(cv.Mask));
            Assert.Null(legacy.Control);
            Assert.Null(legacy.DefaultTints);
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Generation_IsDeterministic(string theme)
        {
            var a = new ProceduralTextureThemes().Generate(theme, 64, true);
            var b = new ProceduralTextureThemes().Generate(theme, 64, true);
            Assert.Equal(Hash(a.Albedo), Hash(b.Albedo));
            Assert.Equal(Hash(a.Control!), Hash(b.Control!));
            Assert.Equal(a.DefaultTints!.ToString(), b.DefaultTints!.ToString());
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Control_IsDownsampledAndOpaque(string theme)
        {
            var s = Get(theme);
            Assert.Equal(s.Albedo.Width / ColorVariation.ControlDownsample, s.Control!.Width);
            Assert.Equal(s.Albedo.Height / ColorVariation.ControlDownsample, s.Control.Height);
            var p = s.Control.Pixels;
            for (int i = 0; i < p.Length; i += 4)
            {
                Assert.Equal(255, p[i + 3]);
                Assert.True(p[i] + p[i + 1] + p[i + 2] <= 256, "channel weights add up to more than 1");
            }
        }

        /// <summary>The theme's default colours on the neutral albedo give back the old albedo.</summary>
        [Theory, MemberData(nameof(ThemeData))]
        public void DefaultTints_ReproduceLegacyAlbedo(string theme)
        {
            foreach (var size in new[] { 128, 256 })
            {
                var s = Get(theme, size);
                var shown = ColorVariation.Apply(s.Albedo, s.Control!, s.DefaultTints!);
                var sampled = ColorVariation.SampleControl(s.Control!, s.Albedo.Width, s.Albedo.Height);
                var a = s.LegacyAlbedo!.Pixels; var b = shown.Pixels;
                long tinted = 0, off3 = 0, off8 = 0, untintedOff = 0; double sum = 0;
                for (int i = 0, k = 0; i < a.Length; i += 4, k += 3)
                {
                    int d = 0;
                    for (int c = 0; c < 3; c++) d = System.Math.Max(d, System.Math.Abs(a[i + c] - b[i + c]));
                    float w = sampled[k] + sampled[k + 1] + sampled[k + 2];
                    if (w <= 0f) { if (d > 1) untintedOff++; continue; }
                    tinted++; sum += d;
                    if (d > 3) off3++;
                    if (d > 8) off8++;
                }
                _out.WriteLine($"{theme}@{size}: tints {s.DefaultTints}; tinted {tinted * 100.0 / (a.Length / 4):0.0}% of texels, mean |d| {sum / tinted:0.00}, >3: {off3 * 100.0 / tinted:0.00}%, >8: {off8 * 100.0 / tinted:0.000}%, untinted off by >1: {untintedOff}");
                Assert.Equal(0, untintedOff);
                Assert.True(sum / tinted < 1.0, $"{theme}@{size}: mean error {sum / tinted:0.00}");
                Assert.True(off3 < tinted * 0.03, $"{theme}@{size}: {off3 * 100.0 / tinted:0.00}% of tinted texels off by more than 3");
                Assert.True(off8 < tinted * 0.005, $"{theme}@{size}: {off8 * 100.0 / tinted:0.00}% of tinted texels off by more than 8");
            }
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void DefaultTints_ArePaletteColoursWithHeadroom(string theme)
        {
            var t = Get(theme).DefaultTints!;
            var p = ProceduralTextureThemes.PaletteFor(theme);
            Check(t.Wall, p.Wall); Check(t.Trim, p.TrimColor); Check(t.Roof, p.RoofColor);

            static void Check(TintColor tint, Col palette)
            {
                Assert.True(tint.Max <= 1f);
                float s = tint.R / palette.R;
                Assert.InRange(s, 1f, 1.6f);
                Assert.InRange(tint.G / palette.G, s - 0.01f, s + 0.01f);
                Assert.InRange(tint.B / palette.B, s - 0.01f, s + 0.01f);
            }
        }

        private static (int r, int g, int b, int n) Count(TextureSet s, SurfaceKind kind, Func<Rgba32, bool> pred)
        {
            var layout = (StandardAtlasLayout)s.Atlas;
            var (tx, ty, ts) = layout.TilePixels(kind);
            int f = ColorVariation.ControlDownsample, pad = StandardAtlasLayout.PaddingPixels / f + 1;
            int r = 0, g = 0, b = 0, n = 0;
            for (int y = ty / f + pad; y < (ty + ts) / f - pad; y++)
                for (int x = tx / f + pad; x < (tx + ts) / f - pad; x++)
                {
                    var c = s.Control!.Get(x, y);
                    if (!pred(c)) continue;
                    n++;
                    if (c.R > 0) r++;
                    if (c.G > 0) g++;
                    if (c.B > 0) b++;
                }
            return (r, g, b, n);
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void UntintedSurfaces_HaveZeroMask(string theme)
        {
            var s = Get(theme);
            foreach (var kind in new[] { SurfaceKind.Paving, SurfaceKind.Asphalt, SurfaceKind.Grass, SurfaceKind.Mechanical, SurfaceKind.Driveway, SurfaceKind.ParkingBay })
            {
                var c = Count(s, kind, _ => true);
                Assert.True(c.r == 0 && c.g == 0 && c.b == 0, $"{kind}: tinted texels {c}");
            }
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Glass_HasZeroMask(string theme)
        {
            // every control texel whose whole footprint is glass (window mask 255) must be untinted
            var s = Get(theme);
            int f = ColorVariation.ControlDownsample, glass = 0;
            for (int y = 1; y < s.Control!.Height - 1; y++)
                for (int x = 1; x < s.Control.Width - 1; x++)
                {
                    bool all = true;
                    // the bilinear footprint reaches one control texel further
                    for (int dy = -f; dy < 2 * f && all; dy++)
                        for (int dx = -f; dx < 2 * f && all; dx++)
                            all = s.Mask.Get(x * f + dx, y * f + dy).B == 255;
                    if (!all) continue;
                    glass++;
                    var c = s.Control.Get(x, y);
                    Assert.True(c.R == 0 && c.G == 0 && c.B == 0, $"glass control texel {x},{y} = {c}");
                }
            Assert.True(glass > 200, $"only {glass} glass control texels");
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Channels_CoverWallsTrimAndRoofs(string theme)
        {
            var s = Get(theme);
            var p = ProceduralTextureThemes.PaletteFor(theme);
            // plain wall: walls channel only, almost everywhere (brick mortar lowers it, never to zero at this scale)
            var wall = Count(s, SurfaceKind.WallPlain, _ => true);
            Assert.Equal(0, wall.g); Assert.Equal(0, wall.b);
            Assert.True(wall.r > wall.n * 0.97, $"plain wall: only {wall.r} of {wall.n} texels in the walls channel");
            // roofs: roof channel only
            foreach (var kind in new[] { SurfaceKind.Roof, SurfaceKind.RoofPitched })
            {
                var roof = Count(s, kind, _ => true);
                Assert.Equal(0, roof.r); Assert.Equal(0, roof.g);
                Assert.True(roof.b == roof.n, $"{kind}: {roof.b} of {roof.n}");
                Assert.True(Count(s, kind, c => c.B == 255).n > roof.n * 0.99);
            }
            // trim: trim channel, plus walls for brick corbels
            var trim = Count(s, SurfaceKind.Trim, _ => true);
            Assert.Equal(0, trim.b);
            Assert.True(trim.g > trim.n * 0.3, $"trim: only {trim.g} of {trim.n} in the trim channel");
            if (p.Trim != TrimKind.BrickCorbel) Assert.Equal(0, trim.r);
            // window frames: some trim texels on the windowed wall
            Assert.True(Count(s, SurfaceKind.WallWindowed, _ => true).g > 0);
            // a brick base under another material keeps its colour
            if (p.GroundWall != p.UpperWall) Assert.Equal(0, Count(s, SurfaceKind.Entrance, _ => true).r);
        }

        [Fact]
        public void Apply_PureChannelColours_PaintChannelsApart()
        {
            var s = Get("vanilla");
            var rgb = new TintSet(new TintColor(1, 0, 0), new TintColor(0, 1, 0), new TintColor(0, 0, 1));
            var shown = ColorVariation.Apply(s.Albedo, s.Control!, rgb);
            var layout = (StandardAtlasLayout)s.Atlas;
            var (rx, ry, ts) = layout.TilePixels(SurfaceKind.Roof);
            var roof = shown.Get(rx + ts / 2, ry + ts / 2);
            Assert.True(roof.R == 0 && roof.G == 0 && roof.B > 50, roof.ToString());
            var (wx, wy, _) = layout.TilePixels(SurfaceKind.WallPlain);
            var wall = shown.Get(wx + ts / 2, wy + ts / 2);
            Assert.True(wall.G == 0 && wall.B == 0 && wall.R > 50, wall.ToString());
            var (px, py, _) = layout.TilePixels(SurfaceKind.Paving);
            Assert.Equal(s.Albedo.Get(px + ts / 2, py + ts / 2), shown.Get(px + ts / 2, py + ts / 2));
        }

        [Fact]
        public void VariationSets_StartWithTheDesignColours()
        {
            var t = Get("glass").DefaultTints!;
            Assert.Single(ColorVariation.VariationSets(t, ColorVariety.Off, "glass"));
            var subtle = ColorVariation.VariationSets(t, ColorVariety.Subtle, "glass");
            var varied = ColorVariation.VariationSets(t, ColorVariety.Varied, "glass");
            Assert.Same(t, subtle[0]);
            Assert.Same(t, varied[0]);
            Assert.True(varied.Count > subtle.Count && subtle.Count > 1);
            foreach (var set in varied)
                for (int ch = 0; ch < 3; ch++) Assert.True(set[ch].Max <= 1f);
            Assert.Equal((0, 0, 0), ColorVariation.Ranges(ColorVariety.Off));
        }

        [Fact]
        public void TintColor_Hex_RoundTrips()
        {
            Assert.True(TintColor.TryParseHex("#93503d", out var c));
            Assert.Equal("#93503d", c.ToHex());
            Assert.True(TintColor.TryParseHex("A0B0C0", out c));
            Assert.Equal("#a0b0c0", c.ToHex());
            Assert.False(TintColor.TryParseHex("#12345", out _));
            Assert.False(TintColor.TryParseHex(null, out _));
        }
    
        [Fact]
        public void DesignColors_DefaultIsTheThemeColoursWithoutVariety()
        {
            var cfg = new BuildingConfig();
            var t = Get("vanilla").DefaultTints!;
            Assert.Equal(ColorVariety.Off, DesignColors.VarietyOf(cfg));
            Assert.Same(t, DesignColors.ForDesign(cfg, t));
            Assert.Single(DesignColors.VariationSets(cfg, "vanilla", t));
            Assert.Equal((0, 0, 0), DesignColors.Ranges(cfg));
        }

        [Fact]
        public void DesignColors_OverridesAndVariety_RoundTripThroughShareJson()
        {
            var cfg = new BuildingConfig();
            DesignColors.SetVariety(cfg, DesignColors.VarietySubtle);
            DesignColors.SetOverride(cfg, 0, "#336699");
            DesignColors.SetOverride(cfg, 2, "nope");
            var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(cfg));
            Assert.Equal(ColorVariety.Subtle, DesignColors.VarietyOf(back));
            var t = Get("vanilla").DefaultTints!;
            var set = DesignColors.ForDesign(back, t);
            Assert.Equal("#336699", set.Wall.ToHex());
            Assert.Equal(t.Trim, set.Trim);
            Assert.Equal(t.Roof, set.Roof);
            Assert.Equal(5, DesignColors.VariationSets(back, "vanilla", t).Count);
            DesignColors.SetVariety(back, DesignColors.VarietyOff);
            DesignColors.SetOverride(back, 0, null);
            Assert.False(back.StyleOptions.ContainsKey(DesignColors.VarietyOptionKey));
            Assert.False(back.StyleOptions.ContainsKey(DesignColors.WallOptionKey));
        }

        [Fact]
        public void DesignColors_DebugRgb_IsOneSetWithoutJitter()
        {
            var cfg = new BuildingConfig();
            cfg.StyleOptions[DesignColors.DebugOptionKey] = "rgb";
            cfg.StyleOptions[DesignColors.VarietyOptionKey] = DesignColors.VarietyVaried;
            var sets = DesignColors.VariationSets(cfg, "glass", Get("glass").DefaultTints!);
            Assert.Single(sets);
            Assert.Equal("#ff0000", sets[0].Wall.ToHex());
            Assert.Equal("#00ff00", sets[0].Trim.ToHex());
            Assert.Equal("#0000ff", sets[0].Roof.ToHex());
            Assert.Equal((0, 0, 0), DesignColors.Ranges(cfg));
        }
}
}
