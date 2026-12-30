using System;
using Architecte.Core.Math;

namespace Architecte.Core.Textures
{
    /// <summary>CPU RGBA8 image, row 0 = TOP row (PNG order). The game layer flips when uploading to a
    /// Texture2D if needed (Unity's row 0 is the bottom).</summary>
    public sealed class TextureImage
    {
        public int Width { get; }
        public int Height { get; }
        /// <summary>RGBA, 4 bytes per pixel, row-major, top row first.</summary>
        public byte[] Pixels { get; }

        public TextureImage(int width, int height)
        {
            if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException();
            Width = width; Height = height; Pixels = new byte[width * height * 4];
        }

        public Rgba32 Get(int x, int y)
        {
            var i = (y * Width + x) * 4;
            return new Rgba32(Pixels[i], Pixels[i + 1], Pixels[i + 2], Pixels[i + 3]);
        }

        public void Set(int x, int y, Rgba32 c)
        {
            var i = (y * Width + x) * 4;
            Pixels[i] = c.R; Pixels[i + 1] = c.G; Pixels[i + 2] = c.B; Pixels[i + 3] = c.A;
        }

        public void Fill(Rgba32 c) { for (var y = 0; y < Height; y++) for (var x = 0; x < Width; x++) Set(x, y, c); }
    }

    /// <summary>The kinds of surface the mesh kit can ask the texture atlas for. Each maps to a rectangular
    /// tile in the atlas. Values are persisted in nothing, but keep them append-only anyway.</summary>
    public enum SurfaceKind : byte
    {
        WallPlain = 0,       // solid wall, no openings
        WallWindowed = 1,    // one bay x one storey of wall with a window
        WallWindowedAlt = 2, // variant bay (balcony / different window)
        Shopfront = 3,       // ground-floor glazing bay
        Entrance = 4,        // door bay
        CurtainWall = 5,     // glass curtain wall bay (towers)
        Roof = 6,            // flat roof membrane / gravel
        RoofPitched = 7,     // tiles
        Trim = 8,            // cornice / parapet cap / slab edge
        Paving = 9,          // walkway / plaza
        Asphalt = 10,        // parking
        Grass = 11,          // garden / courtyard planting
        Mechanical = 12,     // rooftop plant, louvres
        FarFacade = 13,      // low-detail facade tile for LODs (many storeys/bays in one tile)
        Driveway = 14,       // road cell: asphalt, dashed centre line along tile t (x in [0, 3.2] m is unmarked)
        ParkingBay = 15,     // parking cell: two 4 m bays, aisle edge at t = 0, dividers along t
    }

    /// <summary>UV rectangle of one atlas tile, in [0,1] UV space (v = 0 at the bottom, Unity convention).</summary>
    public readonly struct AtlasRegion
    {
        public readonly float U0, V0, U1, V1;
        public AtlasRegion(float u0, float v0, float u1, float v1) { U0 = u0; V0 = v0; U1 = u1; V1 = v1; }
        /// <summary>Map a local tile coordinate (0..1, 0..1) into atlas UVs.</summary>
        public Vec2 Map(float s, float t) => new Vec2(U0 + (U1 - U0) * s, V0 + (V1 - V0) * t);
    }

    /// <summary>Lookup from surface kind to atlas tile. Produced by the texture module, consumed by the
    /// mesh kit (so UVs and textures always agree).</summary>
    public interface IAtlasLayout
    {
        AtlasRegion this[SurfaceKind kind] { get; }
        /// <summary>Real-world size in metres that one tile represents (e.g. a window bay is 3 m x 3.2 m),
        /// so the mesh kit can choose how many tiles to place across a facade.</summary>
        Vec2 TileWorldSize(SurfaceKind kind);
    }

    /// <summary>Full material texture set for one theme. All images are top row first (flip on upload to Unity).
    /// Albedo: sRGB RGB, A = 255.
    /// Normal: tangent space, OpenGL convention (green = +V/up), not swizzled, flat = (128,128,255).
    /// Mask: R = metallic, G = ambient occlusion (255 = unoccluded), B = window mask (255 on glass that may
    /// light up at night, 0 elsewhere, partial at AA edges), A = smoothness. The game layer remaps these to
    /// whatever channels the CS2 building shader expects (_MaskMap / _ControlMask).</summary>
    public sealed class TextureSet
    {
        public TextureImage Albedo { get; set; } = null!;
        public TextureImage Normal { get; set; } = null!;
        public TextureImage Mask { get; set; } = null!;
        public IAtlasLayout Atlas { get; set; } = null!;

        // Colour variation (only when generated with colorVariation: true; see ColorVariation). Then Albedo is the
        // neutral albedo the game tints.
        /// <summary>_ControlMask: RGB = weight of colour channel 0 (walls), 1 (trim, frames), 2 (roof), A = 255;
        /// 1/<see cref="ColorVariation.ControlDownsample"/> of the atlas resolution. Null without colour variation.</summary>
        public TextureImage? Control { get; set; }
        /// <summary>The colours that make the neutral albedo look like <see cref="LegacyAlbedo"/>.</summary>
        public TintSet? DefaultTints { get; set; }
        /// <summary>The untinted albedo as painted (what Albedo is without colour variation).</summary>
        public TextureImage? LegacyAlbedo { get; set; }
    }
}
