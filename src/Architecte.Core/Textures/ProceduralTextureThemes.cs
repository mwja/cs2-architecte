using System;
using System.Collections.Generic;
using Architecte.Core.Generation;
using Architecte.Core.Math;

namespace Architecte.Core.Textures
{
    /// <summary>Fully procedural texture themes (no image files of any kind). Generates a
    /// <see cref="StandardAtlasLayout"/> atlas (4 x 4 tiles, tile index = (int)SurfaceKind) as three
    /// RGBA8 images. All images are top-row-first (PNG order).
    ///
    /// <para><b>Albedo</b>: RGB = base colour (sRGB, lighting-free apart from soft baked contact shadows),
    /// A = 255.</para>
    /// <para><b>Normal</b>: tangent-space normal, OpenGL / Unity convention: R = +X (right along the tile,
    /// i.e. increasing U), G = +Y (up the tile, increasing V), B = +Z (out of the surface). Encoded
    /// <c>byte = floor(n * 127.5 + 128)</c> clamped, so a flat texel is exactly (128, 128, 255). Derived from
    /// a per-tile metre-space height field with a Sobel filter. A = 255. NOT DXT5nm-swizzled: the game
    /// layer must import it as a normal map (or swizzle) itself.</para>
    /// <para><b>Mask</b> (HDRP-like): R = metallic (0..1), G = ambient occlusion (255 = unoccluded),
    /// B = window/emissive mask (255 on glass that may light up at night, partial at anti-aliased edges,
    /// 0 everywhere else; only texels fully covered by glass reach 255), A = smoothness (0..1, HDRP
    /// "smoothness", i.e. 1 - roughness). HDRP's own mask map has B = detail mask; the game integration
    /// may move our B into an emissive texture instead.</para>
    ///
    /// <para>Padding: each tile's <see cref="StandardAtlasLayout.PaddingPixels"/> border repeats the nearest
    /// inner texel (edge extension), in all three maps. Unused grid cells are flat neutral grey.</para>
    ///
    /// <para>Deterministic: same theme id + tile size gives byte-identical images on every runtime.</para></summary>
    public sealed class ProceduralTextureThemes : ITextureThemeGenerator
    {
        public const string Vanilla = "vanilla";
        public const string MetroPodium = "metro-podium";
        public const string MetroTerrace = "metro-terrace";
        public const string Brick = "brick";
        public const string BrickBrown = "brick-brown";
        public const string BrickDark = "brick-dark";
        public const string Glass = "glass";
        public const string Haussmann = "haussmann";
        public const string Altbau = "altbau";
        public const string Swiss = "swiss";
        public const string Georgian = "georgian";

        private static readonly string[] Ids = { Vanilla, MetroPodium, MetroTerrace, Brick, BrickBrown, BrickDark, Glass, Haussmann, Altbau, Swiss, Georgian };

        public IReadOnlyList<string> ThemeIds => Ids;

        internal static ThemePalette PaletteFor(string themeId)
        {
            switch (themeId)
            {
                case Vanilla: return ThemePalette.Vanilla();
                case MetroPodium: return ThemePalette.MetroPodium();
                case MetroTerrace: return ThemePalette.MetroTerrace();
                case Brick: return ThemePalette.Brick(ThemePalette.BrickTone.Red);
                case BrickBrown: return ThemePalette.Brick(ThemePalette.BrickTone.Brown);
                case BrickDark: return ThemePalette.Brick(ThemePalette.BrickTone.Dark);
                case Glass: return ThemePalette.Glass();
                case Haussmann: return ThemePalette.Haussmann();
                case Altbau: return ThemePalette.Altbau();
                case Swiss: return ThemePalette.Swiss();
                case Georgian: return ThemePalette.Georgian();
                default: throw new ArgumentException($"Unknown texture theme '{themeId}'", nameof(themeId));
            }
        }

        public TextureSet Generate(string themeId, int tileSize) => Generate(themeId, tileSize, false);

        /// <summary>colorVariation: also emit the control mask and default colours, and make Albedo the neutral albedo
        /// (see <see cref="ColorVariation"/>). Normal and Mask are the same either way; so is Albedo when false.</summary>
        public TextureSet Generate(string themeId, int tileSize, bool colorVariation)
        {
            var palette = PaletteFor(themeId);
            var layout = new StandardAtlasLayout(tileSize);
            int size = layout.AtlasSize;
            var set = new TextureSet
            {
                Albedo = new TextureImage(size, size),
                Normal = new TextureImage(size, size),
                Mask = new TextureImage(size, size),
                Atlas = layout,
            };
            FillNeutral(set);

            ulong h = DeterministicRandom.HashString(themeId);
            uint themeSeed = (uint)(h ^ (h >> 32));
            int inner = tileSize - 2 * StandardAtlasLayout.PaddingPixels;
            var weights = colorVariation ? new float[size * size * 3] : null;

            foreach (SurfaceKind kind in AllKinds)
            {
                Vec2 world = layout.TileWorldSize(kind);
                // Wall tiles share one seed so their wall material matches at shared edges.
                bool wallFamily = kind == SurfaceKind.WallPlain || kind == SurfaceKind.WallWindowed || kind == SurfaceKind.WallWindowedAlt;
                uint seed = wallFamily ? themeSeed : themeSeed ^ Noise.Mix((uint)kind * 0x9E3779B9u + 1u);
                var ctx = new TileContext(world.X, world.Y, inner, seed);
                var painter = new SurfacePainter(palette, ctx);
                var fn = painter.For(kind, out bool wrapY);
                TileRasterizer.Paint(set, layout, kind, ctx, fn, wrapY, weights);
            }
            if (weights != null) ColorVariation.Build(set, weights, palette);
            return set;
        }

        /// <summary>Every defined SurfaceKind, in value order (avoids Enum.GetValues ordering questions).</summary>
        internal static readonly SurfaceKind[] AllKinds =
        {
            SurfaceKind.WallPlain, SurfaceKind.WallWindowed, SurfaceKind.WallWindowedAlt, SurfaceKind.Shopfront,
            SurfaceKind.Entrance, SurfaceKind.CurtainWall, SurfaceKind.Roof, SurfaceKind.RoofPitched,
            SurfaceKind.Trim, SurfaceKind.Paving, SurfaceKind.Asphalt, SurfaceKind.Grass,
            SurfaceKind.Mechanical, SurfaceKind.FarFacade, SurfaceKind.Driveway, SurfaceKind.ParkingBay,
        };

        private static void FillNeutral(TextureSet set)
        {
            var a = set.Albedo.Pixels; var n = set.Normal.Pixels; var m = set.Mask.Pixels;
            for (int i = 0; i < a.Length; i += 4)
            {
                a[i] = 128; a[i + 1] = 128; a[i + 2] = 128; a[i + 3] = 255;
                n[i] = 128; n[i + 1] = 128; n[i + 2] = 255; n[i + 3] = 255;
                m[i] = 0; m[i + 1] = 255; m[i + 2] = 0; m[i + 3] = 64;
            }
        }
    }
}
