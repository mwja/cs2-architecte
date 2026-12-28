using System;
using Architecte.Core.Math;

namespace Architecte.Core.Textures
{
    /// <summary>CONTRACT (lead-owned): the fixed atlas grid every theme paints into and every style maps UVs
    /// from. 4 x 4 tiles; tile index = (int)SurfaceKind; column = index % 4, row = index / 4 with row 0 at
    /// the TOP of the image (PNG order). UV v runs bottom-up, so row r spans v in [1-(r+1)/4, 1-r/4].
    /// Each tile is inset by <see cref="PaddingPixels"/> on all sides in UV space; texture generators must
    /// fill that border by edge-extending the tile (bleed) so mipmaps don't sample neighbours.</summary>
    public sealed class StandardAtlasLayout : IAtlasLayout
    {
        public const int Columns = 4;
        public const int Rows = 4;
        public const int PaddingPixels = 4;

        public int TileSize { get; }
        public int AtlasSize => TileSize * Columns;

        public StandardAtlasLayout(int tileSize)
        {
            if (tileSize < 16 || (tileSize & (tileSize - 1)) != 0) throw new ArgumentException("tileSize must be a power of two >= 16");
            TileSize = tileSize;
        }

        public static int TileIndex(SurfaceKind kind) => (int)kind;
        public static int Column(SurfaceKind kind) => TileIndex(kind) % Columns;
        public static int Row(SurfaceKind kind) => TileIndex(kind) / Columns;

        /// <summary>Pixel rectangle of the whole tile (including padding), top-left origin.</summary>
        public (int x, int y, int size) TilePixels(SurfaceKind kind) => (Column(kind) * TileSize, Row(kind) * TileSize, TileSize);

        public AtlasRegion this[SurfaceKind kind]
        {
            get
            {
                float pad = PaddingPixels / (float)AtlasSize;
                float u0 = Column(kind) / (float)Columns + pad;
                float u1 = (Column(kind) + 1) / (float)Columns - pad;
                float vTop = 1f - Row(kind) / (float)Rows - pad;
                float vBottom = 1f - (Row(kind) + 1) / (float)Rows + pad;
                return new AtlasRegion(u0, vBottom, u1, vTop);
            }
        }

        /// <summary>Real-world metres covered by one tile (width along the surface, height up / depth).</summary>
        public Vec2 TileWorldSize(SurfaceKind kind)
        {
            switch (kind)
            {
                case SurfaceKind.WallPlain: return new Vec2(3.0f, 3.2f);
                case SurfaceKind.WallWindowed: return new Vec2(3.0f, 3.2f);
                case SurfaceKind.WallWindowedAlt: return new Vec2(3.0f, 3.2f);
                case SurfaceKind.Shopfront: return new Vec2(4.0f, 4.5f);
                case SurfaceKind.Entrance: return new Vec2(4.0f, 4.5f);
                case SurfaceKind.CurtainWall: return new Vec2(3.0f, 3.6f);
                case SurfaceKind.Roof: return new Vec2(8.0f, 8.0f);
                case SurfaceKind.RoofPitched: return new Vec2(4.0f, 4.0f);
                case SurfaceKind.Trim: return new Vec2(4.0f, 0.6f);
                case SurfaceKind.Paving: return new Vec2(8.0f, 8.0f);
                case SurfaceKind.Asphalt: return new Vec2(8.0f, 8.0f);
                case SurfaceKind.Grass: return new Vec2(8.0f, 8.0f);
                case SurfaceKind.Mechanical: return new Vec2(4.0f, 3.0f);
                case SurfaceKind.FarFacade: return new Vec2(12.0f, 12.8f); // 4 bays x 4 storeys
                case SurfaceKind.Driveway: return new Vec2(8.0f, 8.0f);    // one road cell
                case SurfaceKind.ParkingBay: return new Vec2(8.0f, 8.0f);  // one parking cell (2 bays)
                default: return new Vec2(4f, 4f);
            }
        }
    }
}
