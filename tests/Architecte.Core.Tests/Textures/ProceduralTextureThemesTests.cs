using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Textures
{
    public class ProceduralTextureThemesTests
    {
        private const int Small = 64;
        private static readonly string[] Themes = { "vanilla", "metro-podium", "metro-terrace", "brick", "brick-brown", "brick-dark", "glass", "haussmann", "altbau", "swiss", "georgian" };

        // Generation is pure, so share results between tests.
        private static readonly Dictionary<(string, int), TextureSet> Cache = new Dictionary<(string, int), TextureSet>();
        private static TextureSet Get(string theme, int size = Small)
        {
            lock (Cache)
            {
                if (!Cache.TryGetValue((theme, size), out var s)) Cache[(theme, size)] = s = new ProceduralTextureThemes().Generate(theme, size);
                return s;
            }
        }

        private static string Hash(TextureImage img) => Convert.ToHexString(SHA256.HashData(img.Pixels));

        private static IEnumerable<TextureImage> Maps(TextureSet s) { yield return s.Albedo; yield return s.Normal; yield return s.Mask; }

        public static IEnumerable<object[]> ThemeData() => Themes.Select(t => new object[] { t });

        [Fact]
        public void ThemeIds_AreExactlyTheStyleIds()
        {
            Assert.Equal(Themes, new ProceduralTextureThemes().ThemeIds.ToArray());
        }

        [Fact]
        public void UnknownTheme_Throws()
        {
            Assert.Throws<ArgumentException>(() => new ProceduralTextureThemes().Generate("nope", 64));
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Output_HasAtlasSizedMapsAndStandardLayout(string theme)
        {
            var s = Get(theme);
            var layout = Assert.IsType<StandardAtlasLayout>(s.Atlas);
            Assert.Equal(Small, layout.TileSize);
            foreach (var m in Maps(s)) { Assert.Equal(Small * 4, m.Width); Assert.Equal(Small * 4, m.Height); }
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Generation_IsDeterministic(string theme)
        {
            var a = new ProceduralTextureThemes().Generate(theme, Small);
            var b = new ProceduralTextureThemes().Generate(theme, Small);
            Assert.Equal(Hash(a.Albedo), Hash(b.Albedo));
            Assert.Equal(Hash(a.Normal), Hash(b.Normal));
            Assert.Equal(Hash(a.Mask), Hash(b.Mask));
        }

        [Fact]
        public void Themes_AreDistinct()
        {
            var hashes = Themes.Select(t => Hash(Get(t).Albedo)).ToArray();
            Assert.Equal(hashes.Length, hashes.Distinct().Count());
            var mean = Themes.Select(t => MeanColor(Get(t).Albedo, SurfaceKind.WallPlain, (StandardAtlasLayout)Get(t).Atlas)).ToArray();
            for (int i = 0; i < mean.Length; i++)
                for (int j = i + 1; j < mean.Length; j++)
                    Assert.True(Distance(mean[i], mean[j]) > 6, $"{Themes[i]} vs {Themes[j]} plain walls look alike");
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Padding_IsEdgeBleed_InEveryMap(string theme)
        {
            var s = Get(theme);
            var layout = (StandardAtlasLayout)s.Atlas;
            int pad = StandardAtlasLayout.PaddingPixels, ts = layout.TileSize;
            foreach (SurfaceKind kind in Enum.GetValues(typeof(SurfaceKind)))
            {
                var (tx, ty, _) = layout.TilePixels(kind);
                foreach (var m in Maps(s))
                {
                    for (int y = 0; y < ts; y++)
                        for (int x = 0; x < ts; x++)
                        {
                            bool inPad = x < pad || y < pad || x >= ts - pad || y >= ts - pad;
                            if (!inPad) continue;
                            int sx = System.Math.Clamp(x, pad, ts - pad - 1), sy = System.Math.Clamp(y, pad, ts - pad - 1);
                            Assert.Equal(m.Get(tx + sx, ty + sy), m.Get(tx + x, ty + y));
                        }
                }
            }
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Albedo_IsOpaque(string theme)
        {
            var p = Get(theme).Albedo.Pixels;
            for (int i = 3; i < p.Length; i += 4) Assert.Equal(255, p[i]);
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void Normals_AreUnitAndPointOutwards(string theme)
        {
            var n = Get(theme).Normal;
            int bent = 0;
            for (int y = 0; y < n.Height; y++)
                for (int x = 0; x < n.Width; x++)
                {
                    var c = n.Get(x, y);
                    double nx = (c.R - 128) / 127.5, ny = (c.G - 128) / 127.5, nz = (c.B - 128) / 127.5;
                    double len = System.Math.Sqrt(nx * nx + ny * ny + nz * nz);
                    Assert.InRange(len, 0.95, 1.05);
                    Assert.True(nz > 0.2, $"normal at {x},{y} too steep/inverted: {c}");
                    Assert.Equal(255, c.A);
                    if (c.R != 128 || c.G != 128) bent++;
                }
            Assert.True(bent > 1000, "normal map has almost no relief");
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void FlatGlass_HasExactlyFlatNormals(string theme)
        {
            var s = Get(theme, 128);
            var layout = (StandardAtlasLayout)s.Atlas;
            int flatGlass = 0;
            foreach (var kind in new[] { SurfaceKind.WallWindowed, SurfaceKind.CurtainWall, SurfaceKind.FarFacade, SurfaceKind.Shopfront })
            {
                var (tx, ty, ts) = layout.TilePixels(kind);
                int pad = StandardAtlasLayout.PaddingPixels;
                for (int y = pad + 1; y < ts - pad - 1; y++)
                    for (int x = pad + 1; x < ts - pad - 1; x++)
                    {
                        bool allGlass = true;
                        for (int dy = -1; dy <= 1 && allGlass; dy++)
                            for (int dx = -1; dx <= 1 && allGlass; dx++)
                                allGlass = s.Mask.Get(tx + x + dx, ty + y + dy).B == 255;
                        if (!allGlass) continue;
                        flatGlass++;
                        var c = s.Normal.Get(tx + x, ty + y);
                        Assert.True(c.R == 128 && c.G == 128 && c.B == 255, $"{kind} glass at {x},{y} not flat: {c}");
                    }
            }
            Assert.True(flatGlass > 500, $"only {flatGlass} interior glass texels found");
        }

        private static readonly SurfaceKind[] WindowKinds =
        {
            SurfaceKind.WallWindowed, SurfaceKind.WallWindowedAlt, SurfaceKind.Shopfront, SurfaceKind.Entrance,
            SurfaceKind.CurtainWall, SurfaceKind.FarFacade,
        };

        private static readonly SurfaceKind[] OpaqueKinds =
        {
            SurfaceKind.WallPlain, SurfaceKind.Roof, SurfaceKind.RoofPitched, SurfaceKind.Trim, SurfaceKind.Paving,
            SurfaceKind.Asphalt, SurfaceKind.Grass, SurfaceKind.Mechanical,
        };

        [Theory, MemberData(nameof(ThemeData))]
        public void EmissiveMask_OnlyOnWindowTiles(string theme)
        {
            var s = Get(theme);
            var layout = (StandardAtlasLayout)s.Atlas;
            foreach (var kind in WindowKinds)
            {
                int full = CountMask(s.Mask, layout, kind, b => b == 255);
                Assert.True(full > 20, $"{kind} has only {full} fully emissive texels");
            }
            foreach (var kind in OpaqueKinds)
                Assert.Equal(0, CountMask(s.Mask, layout, kind, b => b != 0));
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void WallTiles_ShareIdenticalEdgeColumns(string theme)
        {
            // WallPlain / WallWindowed / WallWindowedAlt sit side by side on a facade: their outer columns
            // must match so the wall material doesn't seam between them.
            var s = Get(theme, 128);
            var layout = (StandardAtlasLayout)s.Atlas;
            int pad = StandardAtlasLayout.PaddingPixels, ts = layout.TileSize;
            // Themes with continuous (whole-bay) balconies: the alternate tile's slab and railing run across its edges
            // (it is laid out in whole storeys of its own, FacadePattern.AltAll); the wall must still match above and below.
            var palette = ProceduralTextureThemes.PaletteFor(theme);
            var continuous = palette.BalconyFullBay;
            var th = layout.TileWorldSize(SurfaceKind.WallWindowedAlt).Y;
            bool InBalconyBand(int y)
            {
                if (!continuous) return false;
                var m = (1f - (y - pad + 0.5f) / (ts - 2 * pad)) * th; // metres up the tile (rows are top-first)
                return m > palette.Alt.Sill - 0.4f && m < palette.Alt.Sill + 1.1f;
            }
            foreach (var other in new[] { SurfaceKind.WallWindowed, SurfaceKind.WallWindowedAlt })
            {
                var (ax, ay, _) = layout.TilePixels(SurfaceKind.WallPlain);
                var (bx, by, _) = layout.TilePixels(other);
                foreach (int col in new[] { pad, ts - pad - 1 })
                    for (int y = pad; y < ts - pad; y++)
                        if (other != SurfaceKind.WallWindowedAlt || !InBalconyBand(y))
                            Assert.Equal(s.Albedo.Get(ax + col, ay + y), s.Albedo.Get(bx + col, by + y));
            }
        }

        [Theory, MemberData(nameof(ThemeData))]
        public void RepeatingTiles_HaveNoHardSeam(string theme)
        {
            // Opposite edges of a periodic tile should differ about as much as neighbouring columns do.
            var s = Get(theme, 128);
            var layout = (StandardAtlasLayout)s.Atlas;
            int pad = StandardAtlasLayout.PaddingPixels, ts = layout.TileSize;
            foreach (var kind in new[] { SurfaceKind.WallPlain, SurfaceKind.Roof, SurfaceKind.Paving, SurfaceKind.Grass, SurfaceKind.Asphalt })
            {
                var (tx, ty, _) = layout.TilePixels(kind);
                double seam = 0, inner = 0;
                for (int y = pad; y < ts - pad; y++)
                {
                    seam += Distance(s.Albedo.Get(tx + pad, ty + y), s.Albedo.Get(tx + ts - pad - 1, ty + y));
                    double rowSum = 0;
                    for (int x = pad; x < ts - pad - 1; x++) rowSum += Distance(s.Albedo.Get(tx + x, ty + y), s.Albedo.Get(tx + x + 1, ty + y));
                    inner += rowSum / (ts - 2 * pad - 1); // mean neighbouring-column difference
                }
                Assert.True(seam < inner * 2.5 + 2 * (ts - 2 * pad), $"{kind}: seam {seam:0} vs inner {inner:0}");
            }
        }

        [Fact]
        public void GenerationTime_At128_IsWithinBudget()
        {
            var g = new ProceduralTextureThemes();
            g.Generate("vanilla", 64); // JIT warm-up
            var sw = Stopwatch.StartNew();
            g.Generate("vanilla", 128);
            sw.Stop();
            // Real budget is ~0.2 s at 128 (1.5 s at 256); generous to stay robust on slow CI.
            Assert.True(sw.ElapsedMilliseconds < 4000, $"took {sw.ElapsedMilliseconds} ms");
        }

        private static int CountMask(TextureImage mask, StandardAtlasLayout layout, SurfaceKind kind, Func<byte, bool> pred)
        {
            var (tx, ty, ts) = layout.TilePixels(kind);
            int n = 0;
            for (int y = 0; y < ts; y++) for (int x = 0; x < ts; x++) if (pred(mask.Get(tx + x, ty + y).B)) n++;
            return n;
        }

        private static (double r, double g, double b) MeanColor(TextureImage img, SurfaceKind kind, StandardAtlasLayout layout)
        {
            var (tx, ty, ts) = layout.TilePixels(kind);
            double r = 0, g = 0, b = 0;
            for (int y = 0; y < ts; y++) for (int x = 0; x < ts; x++) { var c = img.Get(tx + x, ty + y); r += c.R; g += c.G; b += c.B; }
            double n = ts * ts;
            return (r / n, g / n, b / n);
        }

        private static double Distance((double r, double g, double b) a, (double r, double g, double b) b)
            => System.Math.Sqrt((a.r - b.r) * (a.r - b.r) + (a.g - b.g) * (a.g - b.g) + (a.b - b.b) * (a.b - b.b));

        private static double Distance(Architecte.Core.Math.Rgba32 a, Architecte.Core.Math.Rgba32 b)
            => System.Math.Abs(a.R - b.R) + System.Math.Abs(a.G - b.G) + System.Math.Abs(a.B - b.B);
    }
}
