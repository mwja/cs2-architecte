using System.Collections.Generic;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>Ground of Road and served Parking cells, with per-cell rotated UVs so markings follow the
    /// driveway (atlas tiles <see cref="SurfaceKind.Driveway"/> and <see cref="SurfaceKind.ParkingBay"/>).
    /// Cells it doesn't handle (no road plan, other functions, parking with no road) return false and keep the
    /// caller's plain ground. Pure; called by the ground pass of the mesher.</summary>
    public static class SiteGround
    {
        /// <summary>Junction / corner road cells map only this unmarked strip of the Driveway tile (s in [0, Plain]),
        /// mirrored about the cell centre.</summary>
        public const float PlainStrip = 0.4f;

        /// <summary>Emit the pieces of cell (x, z) at height y. Returns false if the cell is not a site cell.</summary>
        public static bool TryEmit(MeshBuilder mb, LotLayout layout, SitePlan plan, int x, int z, IReadOnlyList<RectXZ> pieces, float y)
        {
            if (plan == null || !plan.HasLanes) return false;
            var i = z * layout.Width + x;
            var cell = LotLayout.CellRect(x, z);
            var f = layout[x, z];
            if (f == CellFunction.Road)
            {
                var m = plan.RoadConnections[i];
                if (m == 0) return false; // road cut off from the street: plain ground
                bool alongZ = (m & ~(4 | 8)) == 0, alongX = (m & ~(1 | 2)) == 0;
                foreach (var p in pieces)
                {
                    if (alongZ) Emit(mb, cell, p, y, SurfaceKind.Driveway, 0);
                    else if (alongX) Emit(mb, cell, p, y, SurfaceKind.Driveway, 1);
                    else EmitPlain(mb, cell, p, y);
                }
                return true;
            }
            if (f == CellFunction.Parking || f == CellFunction.ServiceBay)
            {
                var k = f == CellFunction.Parking ? plan.ParkingFacing[i] : plan.BayFacingAt(i);
                if (k < 0) return false;
                // rotation so that tile t = 0 lies on the aisle edge: -z -> 0, +x -> 1, +z -> 2, -x -> 3
                int rot = k == 2 ? 0 : k == 1 ? 1 : k == 3 ? 2 : 3;
                foreach (var p in pieces) Emit(mb, cell, p, y, SurfaceKind.ParkingBay, rot);
                return true;
            }
            return false;
        }

        /// <summary>Cell-local (lx, lz) in [0, 1] -> tile (s, t) for a proper rotation by rot quarter turns.
        /// 0: (lx, lz); 1: aisle / lane on +x; 2: 180 degrees; 3: aisle on -x.</summary>
        public static Vec2 TileCoord(float lx, float lz, int rot)
        {
            switch (rot & 3)
            {
                case 1: return new Vec2(lz, 1f - lx);
                case 2: return new Vec2(1f - lx, 1f - lz);
                case 3: return new Vec2(1f - lz, lx);
                default: return new Vec2(lx, lz);
            }
        }

        private static void Emit(MeshBuilder mb, RectXZ cell, RectXZ p, float y, SurfaceKind kind, int rot)
        {
            Vec2 St(float px, float pz) => TileCoord((px - cell.MinX) / cell.Width, (pz - cell.MinZ) / cell.Depth, rot);
            Quad(mb, p, y, kind, St(p.MinX, p.MinZ), St(p.MaxX, p.MinZ), St(p.MaxX, p.MaxZ), St(p.MinX, p.MaxZ));
        }

        private static void EmitPlain(MeshBuilder mb, RectXZ cell, RectXZ p, float y)
        {
            var midX = (cell.MinX + cell.MaxX) * 0.5f;
            Vec2 St(float px, float pz)
            {
                var lx = (px - cell.MinX) / cell.Width;
                var s = lx <= 0.5f ? lx * 2f * PlainStrip : (1f - lx) * 2f * PlainStrip;
                return new Vec2(s, (pz - cell.MinZ) / cell.Depth);
            }
            // split at the cell centre so the mirrored mapping stays linear on each triangle
            if (p.MinX < midX && p.MaxX > midX)
            {
                var l = new RectXZ(p.MinX, p.MinZ, midX, p.MaxZ);
                var r = new RectXZ(midX, p.MinZ, p.MaxX, p.MaxZ);
                Quad(mb, l, y, SurfaceKind.Driveway, St(l.MinX, l.MinZ), St(l.MaxX, l.MinZ), St(l.MaxX, l.MaxZ), St(l.MinX, l.MaxZ));
                Quad(mb, r, y, SurfaceKind.Driveway, St(r.MinX, r.MinZ), St(r.MaxX, r.MinZ), St(r.MaxX, r.MaxZ), St(r.MinX, r.MaxZ));
                return;
            }
            Quad(mb, p, y, SurfaceKind.Driveway, St(p.MinX, p.MinZ), St(p.MaxX, p.MinZ), St(p.MaxX, p.MaxZ), St(p.MinX, p.MaxZ));
        }

        /// <summary>Upward-facing quad (same corner order as MeshBuilder.AddHorizontal); tangents from the UV
        /// gradient so rotated mappings keep a correct normal-map frame.</summary>
        private static void Quad(MeshBuilder mb, RectXZ r, float y, SurfaceKind kind, Vec2 stBl, Vec2 stBr, Vec2 stTr, Vec2 stTl)
        {
            var bl = new Vec3(r.MinX, y, r.MinZ);
            var br = new Vec3(r.MaxX, y, r.MinZ);
            var tr = new Vec3(r.MaxX, y, r.MaxZ);
            var tl = new Vec3(r.MinX, y, r.MaxZ);
            mb.AddTriangle(bl, tl, tr, kind, stBl, stTl, stTr);
            mb.AddTriangle(bl, tr, br, kind, stBl, stTr, stBr);
        }
    }
}
