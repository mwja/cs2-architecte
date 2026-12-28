using System;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Mod.Spike
{
    /// <summary>Phase-1 spike content, independent of the unfinished core generators: a box building on a
    /// lot, in CORE lot space (z = 0 at the road), with UVs into a 2x2-tile test atlas.
    /// The front facade (facing the road) has a RED door bay on the ground floor and a red band, so the
    /// in-game test can tell at a glance whether the orientation transform is right.</summary>
    public static class TestBuilding
    {
        public const float StoreyHeight = 3.2f;
        public const float Inset = 1.0f;     // footprint inset from the lot edges (m)
        public const float TargetBay = 3.5f; // ~bay width (m)

        // Atlas tiles (UV, v = 0 at the bottom). Image row 0 is the TOP, so the top half of the image is v in [0.5, 1].
        private static readonly AtlasRegion WindowTile = Tile(0, 1);
        private static readonly AtlasRegion DoorTile = Tile(1, 1);
        private static readonly AtlasRegion PlainTile = Tile(0, 0);
        private static readonly AtlasRegion RoofTile = Tile(1, 0);

        private static AtlasRegion Tile(int col, int row)
        {
            const float pad = 2f / 256f;
            return new AtlasRegion(col * 0.5f + pad, row * 0.5f + pad, col * 0.5f + 0.5f - pad, row * 0.5f + 0.5f - pad);
        }

        public static MeshData BuildMesh(int lotWidth, int lotDepth, int storeys)
        {
            var m = new MeshData();
            float x0 = Inset, x1 = lotWidth * 8f - Inset;
            float z0 = Inset, z1 = lotDepth * 8f - Inset;
            float h = storeys * StoreyHeight;

            // Outward normals in core space: front (road) is -Z, back +Z, left (x=0 side) -X, right +X.
            Wall(m, new Vec3(x0, 0, z0), new Vec3(x1, 0, z0), new Vec3(0, 0, -1), storeys, front: true);
            Wall(m, new Vec3(x1, 0, z0), new Vec3(x1, 0, z1), new Vec3(1, 0, 0), storeys, front: false);
            Wall(m, new Vec3(x1, 0, z1), new Vec3(x0, 0, z1), new Vec3(0, 0, 1), storeys, front: false);
            Wall(m, new Vec3(x0, 0, z1), new Vec3(x0, 0, z0), new Vec3(-1, 0, 0), storeys, front: false);

            // Roof: one quad, tile stretched (test only).
            Quad(m, new Vec3(x0, h, z0), new Vec3(x1 - x0, 0, 0), new Vec3(0, 0, z1 - z0), Vec3.Up, RoofTile);
            m.Validate();
            return m;
        }

        /// <summary>Wall from a to b (left to right as seen from outside), split into bays x storeys.</summary>
        private static void Wall(MeshData m, Vec3 a, Vec3 b, Vec3 normal, int storeys, bool front)
        {
            var span = b - a;
            var len = span.Length;
            var bays = Math.Max(1, (int)Math.Round(len / TargetBay));
            var step = span / bays;
            var up = new Vec3(0, StoreyHeight, 0);
            for (var s = 0; s < storeys; s++)
                for (var i = 0; i < bays; i++)
                {
                    AtlasRegion tile;
                    if (front && s == 0) tile = i == bays / 2 ? DoorTile : PlainTile;
                    else if (s == 0) tile = PlainTile;
                    else tile = WindowTile;
                    Quad(m, a + step * i + up * s, step, up, normal, tile);
                }
        }

        /// <summary>Quad p0, p0+v, p0+u+v, p0+u with UV (0,0)..(1,1) mapped into the tile; u = tile s axis,
        /// v = tile t axis. Winding is fixed up so the face is front-facing along 'normal' (Unity: clockwise =
        /// front, i.e. Cross(b-a, c-a) points along the normal).</summary>
        private static void Quad(MeshData m, Vec3 p0, Vec3 u, Vec3 v, Vec3 normal, AtlasRegion tile)
        {
            var t = u.Normalized;
            var bit = v.Normalized;
            var w = Vec3.Dot(Vec3.Cross(normal, t), bit) >= 0 ? 1f : -1f;
            var tan = new Vec4(t.X, t.Y, t.Z, w);
            var white = Rgba32.White;
            var i0 = m.AddVertex(p0, normal, tan, tile.Map(0, 0), white);
            var i1 = m.AddVertex(p0 + v, normal, tan, tile.Map(0, 1), white);
            var i2 = m.AddVertex(p0 + u + v, normal, tan, tile.Map(1, 1), white);
            var i3 = m.AddVertex(p0 + u, normal, tan, tile.Map(1, 0), white);
            var faceNormal = Vec3.Cross(v, u + v); // Cross(p1-p0, p2-p0)
            if (Vec3.Dot(faceNormal, normal) >= 0) { m.AddTriangle(i0, i1, i2); m.AddTriangle(i0, i2, i3); }
            else { m.AddTriangle(i0, i2, i1); m.AddTriangle(i0, i3, i2); }
        }

        // ---------------------------------------------------------------- textures

        /// <summary>256x256 albedo, 2x2 tiles of 128 px: TL window bay, TR red door bay, BL brick, BR roof gravel.</summary>
        public static TextureImage BuildAlbedo()
        {
            const int size = 256, half = 128;
            var img = new TextureImage(size, size);
            var brick = new Rgba32(150, 92, 70);
            var brickAlt = new Rgba32(138, 84, 64);
            var mortar = new Rgba32(200, 195, 185);
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    int lx = x % half, ly = y % half;
                    var right = x >= half; var top = y < half;
                    Rgba32 c;
                    if (!top && right)
                    {
                        // roof: grey gravel checker
                        c = ((lx / 8 + ly / 8) & 1) == 0 ? new Rgba32(105, 105, 108) : new Rgba32(118, 117, 120);
                    }
                    else
                    {
                        // brick everywhere on walls (rows 8 px, bricks 16 px, half-offset every other row)
                        var row = ly / 8;
                        var off = (row & 1) * 8;
                        var mortarLine = ly % 8 == 0 || (lx + off) % 16 == 0;
                        c = mortarLine ? mortar : (((lx + off) / 16 + row) % 3 == 0 ? brickAlt : brick);
                        if (top && !right && lx >= 30 && lx < 98 && ly >= 24 && ly < 104)
                        {
                            // window: light frame + dark blue glass with a mullion
                            var frame = lx < 34 || lx >= 94 || ly < 28 || ly >= 100 || (lx >= 62 && lx < 66);
                            c = frame ? new Rgba32(225, 225, 220) : new Rgba32(40, 60, 90);
                        }
                        if (top && right)
                        {
                            // front ground floor: red band + red door
                            if (ly < 12) c = new Rgba32(200, 30, 30);
                            if (lx >= 40 && lx < 88 && ly >= 30) c = (lx < 44 || lx >= 84 || ly < 34) ? new Rgba32(240, 240, 235) : new Rgba32(190, 25, 25);
                        }
                    }
                    img.Set(x, y, c);
                }
            return img;
        }

        public static TextureImage Solid(int size, Rgba32 c)
        {
            var img = new TextureImage(size, size);
            img.Fill(c);
            return img;
        }
    }
}
