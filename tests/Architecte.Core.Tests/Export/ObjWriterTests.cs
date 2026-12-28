using System.Linq;
using Architecte.Core.Export;
using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Export
{
    public class ObjWriterTests
    {
        [Fact]
        public void FrontWall_IsCounterClockwiseInObjSpace_AndFacesPlusZ()
        {
            var mb = new MeshBuilder(new StandardAtlasLayout(256));
            mb.AddQuad(new Vec3(0, 0, 0), new Vec3(3, 0, 0), new Vec3(3, 3, 0), new Vec3(0, 3, 0), SurfaceKind.WallWindowed);
            var obj = ObjWriter.WriteObj(mb.Mesh, "wall");
            var lines = obj.Split('\n');
            var v = lines.Where(l => l.StartsWith("v ")).Select(l => l.Split(' ').Skip(1).Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray();
            var vn = lines.Where(l => l.StartsWith("vn ")).Select(l => l.Split(' ').Skip(1).Select(s => float.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray()).ToArray();
            var f = lines.First(l => l.StartsWith("f ")).Split(' ').Skip(1).Select(s => int.Parse(s.Split('/')[0]) - 1).ToArray();
            Assert.Equal(new[] { 0f, 0f, 1f }, vn[0]);  // street front faces +Z (towards a default viewer)
            // Right-handed CCW: Cross(b-a, c-a) points along the normal.
            float[] a = v[f[0]], b = v[f[1]], c = v[f[2]];
            float ux = b[0] - a[0], uy = b[1] - a[1], uz = b[2] - a[2], wx = c[0] - a[0], wy = c[1] - a[1], wz = c[2] - a[2];
            var nz = ux * wy - uy * wx;
            Assert.True(nz > 0f);
            Assert.Contains("mtllib wall.mtl", obj);
            Assert.Contains("usemtl wall", obj);
        }

        [Fact]
        public void Mtl_ReferencesTextureFiles()
        {
            var mtl = ObjWriter.WriteMtl("bldg", ObjTextureNames.ForName("vanilla"));
            Assert.Contains("newmtl bldg", mtl);
            Assert.Contains("map_Kd vanilla_albedo.png", mtl);
            Assert.Contains("map_Bump vanilla_normal.png", mtl);
            Assert.Contains("vanilla_mask.png", mtl);
        }

        [Fact]
        public void Output_IsCultureInvariant_AndHasNoNegativeZero()
        {
            var prev = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("fr-FR");
                var mb = new MeshBuilder(new StandardAtlasLayout(256));
                mb.AddHorizontal(new RectXZ(0, 0, 1.5f, 1.5f), 0.05f, SurfaceKind.Paving);
                var obj = ObjWriter.WriteObj(mb.Mesh, "g", includeVertexColors: true);
                foreach (var line in obj.Split('\n'))
                    if (!line.StartsWith("#")) Assert.DoesNotContain(",", line);
                Assert.DoesNotContain(" -0 ", obj + " ");
                Assert.Contains("v 1.5 0.05 -1.5 1 1 1", obj);
            }
            finally { System.Globalization.CultureInfo.CurrentCulture = prev; }
        }
    }
}
