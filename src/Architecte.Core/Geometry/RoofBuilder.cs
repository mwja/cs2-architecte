using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>Pitched roof shapes standing on a rectangle at eaves height y. No overhang (roofs stay
    /// inside the footprint, hence inside the lot).</summary>
    public static class RoofBuilder
    {
        /// <summary>Default ridge height for a span: ~35 degree pitch, capped.</summary>
        public static float RidgeHeight(float span, float maxHeight = 6f)
        {
            var h = span * 0.35f;
            return h > maxHeight ? maxHeight : h;
        }

        /// <summary>Gable roof. ridgeAlongX: ridge parallel to X (slopes face front and back, gable ends on
        /// the left/right sides). Slopes are tiled with whole RoofPitched tiles; gable ends use endKind.</summary>
        public static void AddGable(MeshBuilder mb, RectXZ r, float y, float height, bool ridgeAlongX, SurfaceKind slopeKind = SurfaceKind.RoofPitched, SurfaceKind endKind = SurfaceKind.WallPlain)
        {
            var tile = mb.Atlas.TileWorldSize(slopeKind);
            var yr = y + height;
            if (ridgeAlongX)
            {
                var zm = (r.MinZ + r.MaxZ) * 0.5f;
                var slope = (float)System.Math.Sqrt(height * height + (zm - r.MinZ) * (zm - r.MinZ));
                int nu = MeshBuilder.TileCount(r.Width, tile.X), nv = MeshBuilder.TileCount(slope, tile.Y);
                // Front slope (faces -Z and up).
                mb.AddQuadGrid(new Vec3(r.MinX, y, r.MinZ), new Vec3(r.MaxX, y, r.MinZ), new Vec3(r.MaxX, yr, zm), new Vec3(r.MinX, yr, zm), slopeKind, nu, nv);
                // Back slope.
                mb.AddQuadGrid(new Vec3(r.MaxX, y, r.MaxZ), new Vec3(r.MinX, y, r.MaxZ), new Vec3(r.MinX, yr, zm), new Vec3(r.MaxX, yr, zm), slopeKind, nu, nv);
                // Gable ends: left (faces -X) and right (faces +X).
                AddGableEnd(mb, new Vec3(r.MinX, y, r.MaxZ), new Vec3(r.MinX, yr, zm), new Vec3(r.MinX, y, r.MinZ), endKind, height);
                AddGableEnd(mb, new Vec3(r.MaxX, y, r.MinZ), new Vec3(r.MaxX, yr, zm), new Vec3(r.MaxX, y, r.MaxZ), endKind, height);
            }
            else
            {
                var xm = (r.MinX + r.MaxX) * 0.5f;
                var slope = (float)System.Math.Sqrt(height * height + (xm - r.MinX) * (xm - r.MinX));
                int nu = MeshBuilder.TileCount(r.Depth, tile.X), nv = MeshBuilder.TileCount(slope, tile.Y);
                // Left slope (faces -X): seen from the left, u runs -Z.
                mb.AddQuadGrid(new Vec3(r.MinX, y, r.MaxZ), new Vec3(r.MinX, y, r.MinZ), new Vec3(xm, yr, r.MinZ), new Vec3(xm, yr, r.MaxZ), slopeKind, nu, nv);
                // Right slope (faces +X): u runs +Z.
                mb.AddQuadGrid(new Vec3(r.MaxX, y, r.MinZ), new Vec3(r.MaxX, y, r.MaxZ), new Vec3(xm, yr, r.MaxZ), new Vec3(xm, yr, r.MinZ), slopeKind, nu, nv);
                // Gable ends: front (faces -Z) and back (faces +Z).
                AddGableEnd(mb, new Vec3(r.MinX, y, r.MinZ), new Vec3(xm, yr, r.MinZ), new Vec3(r.MaxX, y, r.MinZ), endKind, height);
                AddGableEnd(mb, new Vec3(r.MaxX, y, r.MaxZ), new Vec3(xm, yr, r.MaxZ), new Vec3(r.MinX, y, r.MaxZ), endKind, height);
            }
        }

        /// <summary>Triangular gable wall: bottom-left, apex, bottom-right as seen from outside (clockwise).</summary>
        private static void AddGableEnd(MeshBuilder mb, Vec3 bl, Vec3 apex, Vec3 br, SurfaceKind kind, float height)
        {
            var tileH = mb.Atlas.TileWorldSize(kind).Y;
            var t = tileH > 0 ? System.Math.Min(1f, height / tileH) : 1f;
            mb.AddTriangle(bl, apex, br, kind, new Vec2(0f, 0f), new Vec2(0.5f, t), new Vec2(1f, 0f));
        }

        /// <summary>Hip roof (pyramid when square): four slopes. Each face maps one stretched tile, so use it
        /// on small footprints (houses) only.</summary>
        public static void AddHip(MeshBuilder mb, RectXZ r, float y, float height, SurfaceKind kind = SurfaceKind.RoofPitched)
        {
            var yr = y + height;
            var c = new Vec3((r.MinX + r.MaxX) * 0.5f, yr, (r.MinZ + r.MaxZ) * 0.5f);
            Vec3 fl = new Vec3(r.MinX, y, r.MinZ), fr = new Vec3(r.MaxX, y, r.MinZ), br = new Vec3(r.MaxX, y, r.MaxZ), bl = new Vec3(r.MinX, y, r.MaxZ);
            if (r.Width >= r.Depth)
            {
                var half = r.Depth * 0.5f;
                var ridgeHalf = (r.Width - r.Depth) * 0.5f;
                Vec3 ra = new Vec3(c.X - ridgeHalf, yr, c.Z), rb = new Vec3(c.X + ridgeHalf, yr, c.Z);
                var s = r.Width > 0 ? half / r.Width : 0.5f;
                AddSlope(mb, fl, fr, rb, ra, kind, s, ridgeHalf > 1e-3f);   // front
                AddSlope(mb, br, bl, ra, rb, kind, s, ridgeHalf > 1e-3f);   // back
                mb.AddTriangle(bl, ra, fl, kind, new Vec2(0, 0), new Vec2(0.5f, 1), new Vec2(1, 0)); // left
                mb.AddTriangle(fr, rb, br, kind, new Vec2(0, 0), new Vec2(0.5f, 1), new Vec2(1, 0)); // right
            }
            else
            {
                var half = r.Width * 0.5f;
                var ridgeHalf = (r.Depth - r.Width) * 0.5f;
                Vec3 ra = new Vec3(c.X, yr, c.Z - ridgeHalf), rb = new Vec3(c.X, yr, c.Z + ridgeHalf);
                var s = r.Depth > 0 ? half / r.Depth : 0.5f;
                AddSlope(mb, fr, br, rb, ra, kind, s, ridgeHalf > 1e-3f);   // right (u +Z)
                AddSlope(mb, bl, fl, ra, rb, kind, s, ridgeHalf > 1e-3f);   // left (u -Z)
                mb.AddTriangle(fl, ra, fr, kind, new Vec2(0, 0), new Vec2(0.5f, 1), new Vec2(1, 0)); // front
                mb.AddTriangle(br, rb, bl, kind, new Vec2(0, 0), new Vec2(0.5f, 1), new Vec2(1, 0)); // back
            }
        }

        private static void AddSlope(MeshBuilder mb, Vec3 e0, Vec3 e1, Vec3 r1, Vec3 r0, SurfaceKind kind, float s, bool hasRidge)
        {
            if (hasRidge)
                mb.AddQuad(e0, e1, r1, r0, kind, new Vec2(0, 0), new Vec2(1, 0), new Vec2(1 - s, 1), new Vec2(s, 1));
            else
                mb.AddTriangle(e0, r0, e1, kind, new Vec2(0, 0), new Vec2(0.5f, 1), new Vec2(1, 0));
        }
    }
}
