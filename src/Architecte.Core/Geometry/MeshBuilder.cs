using System;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>Appends textured primitives to a <see cref="MeshData"/>, taking UVs only from the shared atlas.
    ///
    /// Conventions (Unity / CS2): Y up, left-handed. A quad is given as its corners seen from its FRONT
    /// (outside): bottom-left, bottom-right, top-right, top-left. It is emitted as two triangles that are
    /// clockwise seen from the front: (bl, tl, tr) and (bl, tr, br). For a clockwise triangle (a, b, c) the
    /// front normal is Cross(b - a, c - a). The tangent follows +s (tile u) and w is the bitangent sign so that
    /// Cross(normal, tangent.xyz) * w points along +t (tile v), as Unity's shaders reconstruct it.
    ///
    /// Tile coordinates (s, t) are 0..1 inside one atlas tile and mapped through <see cref="AtlasRegion.Map"/>,
    /// so no UV ever leaves its tile (no wrapping).</summary>
    public sealed class MeshBuilder
    {
        public MeshData Mesh { get; }
        public IAtlasLayout Atlas { get; }
        /// <summary>Vertex colour for new vertices. White = untinted (reserved for tinting).</summary>
        public Rgba32 Color { get; set; } = Rgba32.White;
        public int SubMesh { get; set; }

        public MeshBuilder(IAtlasLayout atlas, MeshData? mesh = null)
        {
            Atlas = atlas ?? throw new ArgumentNullException(nameof(atlas));
            Mesh = mesh ?? new MeshData();
        }

        public static Vec3 FaceNormal(Vec3 bl, Vec3 br, Vec3 tl) => Vec3.Cross(tl - bl, br - bl).Normalized;

        /// <summary>Unity tangent for a surface with normal n whose tile s axis runs along sDir and t axis along tDir.</summary>
        public static Vec4 Tangent(Vec3 n, Vec3 sDir, Vec3 tDir)
        {
            // Gram-Schmidt so the tangent is exactly perpendicular to the normal.
            var t = (sDir - n * Vec3.Dot(n, sDir)).Normalized;
            if (t.Length < 0.5f) t = AnyPerpendicular(n);
            var w = Vec3.Dot(Vec3.Cross(n, t), tDir) >= 0f ? 1f : -1f;
            return new Vec4(t.X, t.Y, t.Z, w);
        }

        private static Vec3 AnyPerpendicular(Vec3 n)
        {
            var a = System.Math.Abs(n.Y) < 0.9f ? Vec3.Up : new Vec3(1, 0, 0);
            return Vec3.Cross(a, n).Normalized;
        }

        /// <summary>Quad mapped to the tile sub-rectangle [s0,s1] x [t0,t1] (bl = (s0,t0), tr = (s1,t1)).</summary>
        public void AddQuad(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, SurfaceKind kind, float s0 = 0f, float t0 = 0f, float s1 = 1f, float t1 = 1f)
            => AddQuad(bl, br, tr, tl, kind, new Vec2(s0, t0), new Vec2(s1, t0), new Vec2(s1, t1), new Vec2(s0, t1));

        /// <summary>Quad with explicit tile coordinates per corner (for trapezoids such as hip roof faces).</summary>
        public void AddQuad(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, SurfaceKind kind, Vec2 stBl, Vec2 stBr, Vec2 stTr, Vec2 stTl)
        {
            var n = FaceNormal(bl, br, tl);
            if (n.Length < 0.5f) n = FaceNormal(bl, br, tr); // degenerate left edge
            var tan = Tangent(n, br - bl, tl - bl);
            var region = Atlas[kind];
            var m = Mesh;
            var i0 = m.AddVertex(bl, n, tan, Map(region, stBl), Color);
            var i1 = m.AddVertex(br, n, tan, Map(region, stBr), Color);
            var i2 = m.AddVertex(tr, n, tan, Map(region, stTr), Color);
            var i3 = m.AddVertex(tl, n, tan, Map(region, stTl), Color);
            m.AddTriangle(i0, i3, i2, SubMesh);
            m.AddTriangle(i0, i2, i1, SubMesh);
        }

        /// <summary>Triangle (a, b, c) clockwise seen from its front, with tile coordinates per corner.</summary>
        public void AddTriangle(Vec3 a, Vec3 b, Vec3 c, SurfaceKind kind, Vec2 stA, Vec2 stB, Vec2 stC)
        {
            var n = Vec3.Cross(b - a, c - a).Normalized;
            // Tangent from the UV gradient.
            Vec3 e1 = b - a, e2 = c - a;
            float du1 = stB.X - stA.X, dv1 = stB.Y - stA.Y, du2 = stC.X - stA.X, dv2 = stC.Y - stA.Y;
            var det = du1 * dv2 - du2 * dv1;
            Vec3 sDir, tDir;
            if (System.Math.Abs(det) > 1e-8f)
            {
                var r = 1f / det;
                sDir = (e1 * dv2 - e2 * dv1) * r;
                tDir = (e2 * du1 - e1 * du2) * r;
            }
            else { sDir = e1; tDir = Vec3.Cross(sDir, n); }
            var tan = Tangent(n, sDir, tDir);
            var region = Atlas[kind];
            var m = Mesh;
            var i0 = m.AddVertex(a, n, tan, Map(region, stA), Color);
            var i1 = m.AddVertex(b, n, tan, Map(region, stB), Color);
            var i2 = m.AddVertex(c, n, tan, Map(region, stC), Color);
            m.AddTriangle(i0, i1, i2, SubMesh);
        }

        private static Vec2 Map(AtlasRegion r, Vec2 st)
            => r.Map(Clamp01(st.X), Clamp01(st.Y));

        private static float Clamp01(float v) => v < 0f ? 0f : (v > 1f ? 1f : v);

        /// <summary>Quad subdivided into nu x nv cells, each mapped to the full tile (stretched, never wrapped).
        /// Works for any planar parallelogram/trapezoid (bilinear subdivision).</summary>
        public void AddQuadGrid(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, SurfaceKind kind, int nu, int nv)
        {
            nu = System.Math.Max(1, nu); nv = System.Math.Max(1, nv);
            for (var j = 0; j < nv; j++)
            {
                float v0 = j / (float)nv, v1 = (j + 1) / (float)nv;
                for (var i = 0; i < nu; i++)
                {
                    float u0 = i / (float)nu, u1 = (i + 1) / (float)nu;
                    AddQuad(Bilerp(bl, br, tr, tl, u0, v0), Bilerp(bl, br, tr, tl, u1, v0),
                            Bilerp(bl, br, tr, tl, u1, v1), Bilerp(bl, br, tr, tl, u0, v1), kind);
                }
            }
        }

        public static Vec3 Bilerp(Vec3 bl, Vec3 br, Vec3 tr, Vec3 tl, float u, float v)
            => Vec3.Lerp(Vec3.Lerp(bl, br, u), Vec3.Lerp(tl, tr, u), v);

        /// <summary>Number of whole tiles to place along a length so each is within ~±20 % of the tile size
        /// (bays are stretched slightly so they divide the length evenly).</summary>
        public static int TileCount(float length, float tileSize)
        {
            if (tileSize <= 0f) return 1;
            var n = (int)System.Math.Round(length / tileSize, MidpointRounding.AwayFromZero);
            return n < 1 ? 1 : n;
        }

        /// <summary>Horizontal rectangle at height y, split on the world 8 m grid (or the tile's world size) so
        /// each piece maps a partial tile in world scale: adjacent pieces line up and nothing wraps.
        /// facingUp = false gives a downward-facing surface (soffits).</summary>
        public void AddHorizontal(RectXZ r, float y, SurfaceKind kind, bool facingUp = true)
        {
            var size = Atlas.TileWorldSize(kind);
            float gx = size.X > 0 ? size.X : 8f, gz = size.Y > 0 ? size.Y : 8f;
            const float eps = 1e-4f;
            var x = r.MinX;
            while (x < r.MaxX - eps)
            {
                var cellX = (float)System.Math.Floor((x + eps) / gx) * gx;
                var x1 = System.Math.Min(r.MaxX, cellX + gx);
                var z = r.MinZ;
                while (z < r.MaxZ - eps)
                {
                    var cellZ = (float)System.Math.Floor((z + eps) / gz) * gz;
                    var z1 = System.Math.Min(r.MaxZ, cellZ + gz);
                    float s0 = (x - cellX) / gx, s1 = (x1 - cellX) / gx, t0 = (z - cellZ) / gz, t1 = (z1 - cellZ) / gz;
                    if (facingUp)
                        AddQuad(new Vec3(x, y, z), new Vec3(x1, y, z), new Vec3(x1, y, z1), new Vec3(x, y, z1), kind, s0, t0, s1, t1);
                    else
                        AddQuad(new Vec3(x1, y, z), new Vec3(x, y, z), new Vec3(x, y, z1), new Vec3(x1, y, z1), kind, 1f - s1, t0, 1f - s0, t1);
                    z = z1;
                }
                x = x1;
            }
        }

        /// <summary>Vertical wall strip on a face from u0 to u1 and y0 to y1, tiled along u with whole stretched
        /// tiles (count from the tile's world width) and mapped to t in [0, min(1, height / tileHeight)].</summary>
        public void AddWallStrip(WallFace face, float u0, float u1, float y0, float y1, SurfaceKind kind, float outset = 0f, bool stretchV = false)
        {
            var len = u1 - u0;
            if (len <= 1e-4f || y1 - y0 <= 1e-4f) return;
            var size = Atlas.TileWorldSize(kind);
            var n = TileCount(len, size.X);
            var tTop = stretchV ? 1f : System.Math.Min(1f, (y1 - y0) / size.Y);
            var bw = len / n;
            for (var i = 0; i < n; i++)
            {
                float a = u0 + i * bw, b = i == n - 1 ? u1 : u0 + (i + 1) * bw;
                AddQuad(face.Point(a, y0, outset), face.Point(b, y0, outset), face.Point(b, y1, outset), face.Point(a, y1, outset), kind, 0f, 0f, 1f, tTop);
            }
        }

        /// <summary>Closed box (four sides + top, optional bottom), outward normals. Sides are tiled by the
        /// tile's world width; the top uses world-scaled roof mapping.</summary>
        public void AddBox(RectXZ r, float y0, float y1, SurfaceKind sides, SurfaceKind top, bool includeBottom = false)
        {
            for (var s = 0; s < 4; s++)
            {
                var face = WallFace.Of(r, (FaceSide)s);
                AddWallStrip(face, 0f, face.Length, y0, y1, sides, 0f, stretchV: true);
            }
            AddHorizontal(r, y1, top, true);
            if (includeBottom) AddHorizontal(r, y0, top, false);
        }
    }
}
