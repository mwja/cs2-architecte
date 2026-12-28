using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Geometry
{
    /// <summary>Ground-mounted solar panel rows on Garden cells (solar power service designs). Each 8 m cell gets
    /// two east–west rows of tilted panels (tilted up towards the back of the lot), on two legs each, drawn with
    /// the curtain-wall tile (dark glass grid) on the main sub-mesh so no interior mapping applies.</summary>
    public static class SolarArray
    {
        public const float RowDepth = 2.6f;     // panel depth along z (sloped)
        public const float LowEdge = 0.6f;      // front edge height
        public const float HighEdge = 1.8f;     // back edge height
        public const float Inset = 0.5f;        // from the cell sides
        public const float Thickness = 0.08f;

        /// <summary>Appends the panels to <paramref name="mesh"/>; returns the number of panel rows.</summary>
        public static int Append(MeshData mesh, LotLayout layout, IAtlasLayout atlas)
        {
            var b = new MeshBuilder(atlas, mesh) { SubMesh = 0 };
            var rows = 0;
            for (var z = 0; z < layout.Depth; z++)
                for (var x = 0; x < layout.Width; x++)
                {
                    if (layout[x, z] != CellFunction.Garden) continue;
                    var r = LotLayout.CellRect(x, z);
                    for (var k = 0; k < 2; k++)
                    {
                        var z0 = r.MinZ + 0.7f + k * 3.9f;
                        Row(b, r.MinX + Inset, r.MaxX - Inset, z0, z0 + RowDepth);
                        rows++;
                    }
                }
            return rows;
        }

        private static void Row(MeshBuilder b, float x0, float x1, float z0, float z1)
        {
            // Top face (sloped, normal up/towards the road), then the underside and the edges.
            var fl = new Vec3(x0, LowEdge, z0); var fr = new Vec3(x1, LowEdge, z0);
            var bl = new Vec3(x0, HighEdge, z1); var br = new Vec3(x1, HighEdge, z1);
            var d = new Vec3(0, -Thickness, 0);
            var u = (int)System.Math.Max(1, System.Math.Round((x1 - x0) / 2f));
            b.AddQuadGrid(fl, fr, br, bl, SurfaceKind.CurtainWall, u, 1);   // top, facing up (AddHorizontal's winding)
            b.AddQuad(fr + d, fl + d, bl + d, br + d, SurfaceKind.Trim);      // underside, facing down
            // Thin edges: both windings (8 cm strips; cheaper to emit twice than to get every orientation right).
            Edge(b, fl, fr, d); Edge(b, br, bl, d); Edge(b, bl, fl, d); Edge(b, fr, br, d);
            // Legs: thin posts under the back edge (the front edge sits on short feet).
            foreach (var lx in new[] { x0 + 0.4f, x1 - 0.4f })
            {
                Post(b, lx, z1 - 0.2f, HighEdge - Thickness);
                Post(b, lx, z0 + 0.2f, LowEdge - Thickness);
            }
        }

        private static void Edge(MeshBuilder b, Vec3 p, Vec3 q, Vec3 d)
        {
            b.AddQuad(p + d, q + d, q, p, SurfaceKind.Trim);
            b.AddQuad(q + d, p + d, p, q, SurfaceKind.Trim);
        }

        private static void Post(MeshBuilder b, float x, float z, float h)
        {
            const float w = 0.06f;
            b.AddBox(new RectXZ(x - w, z - w, x + w, z + w), 0f, h, SurfaceKind.Trim, SurfaceKind.Trim);
        }
    }
}
