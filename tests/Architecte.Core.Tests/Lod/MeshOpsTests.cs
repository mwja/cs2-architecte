using Architecte.Core.Geometry;
using Architecte.Core.Lod;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Lod
{
    public class MeshOpsTests
    {
        private static MeshData Soup()
        {
            // Two triangles of one quad with unshared corners (6 verts), plus a degenerate triangle.
            var m = new MeshData();
            var n = new Vec3(0, 0, -1); var t = new Vec4(1, 0, 0, -1);
            Vec3[] p = { new Vec3(0, 0, 0), new Vec3(0, 1, 0), new Vec3(1, 1, 0), new Vec3(0, 0, 0), new Vec3(1, 1, 0.00001f), new Vec3(1, 0, 0) };
            Vec2[] uv = { new Vec2(0, 0), new Vec2(0, 1), new Vec2(1, 1), new Vec2(0, 0), new Vec2(1, 1), new Vec2(1, 0) };
            for (var i = 0; i < 6; i++) m.AddVertex(p[i], n, t, uv[i], Rgba32.White);
            m.AddTriangle(0, 1, 2); m.AddTriangle(3, 4, 5); m.AddTriangle(0, 3, 5);
            return m;
        }

        [Fact]
        public void Weld_MergesEqualVertices()
        {
            var w = MeshOps.Weld(Soup());
            Assert.Equal(4, w.VertexCount);
            Assert.Equal(3, w.TriangleCount);
            w.Validate();
        }

        [Fact]
        public void Weld_KeepsVerticesWithDifferentUvs()
        {
            var m = Soup();
            m.Uv0[3] = new Vec2(0.5f, 0.5f);
            Assert.Equal(5, MeshOps.Weld(m).VertexCount);
        }

        [Fact]
        public void Optimize_RemovesDegeneratesAndUnused()
        {
            var o = MeshOps.Optimize(Soup());
            Assert.Equal(2, o.TriangleCount);
            Assert.Equal(4, o.VertexCount);
            var m = Soup();
            Assert.Equal(1, MeshOps.RemoveDegenerateTriangles(m)); // (0,3,5) has zero area
        }

        [Fact]
        public void RemoveDegenerate_DropsZeroArea()
        {
            var m = Soup();
            m.SubMeshes[0][4] = 3; // triangle 1 now repeats index 3
            Assert.Equal(2, MeshOps.RemoveDegenerateTriangles(m));
            Assert.Equal(1, m.TriangleCount);
        }

        [Fact]
        public void RecomputeFlatNormals_FollowsWinding()
        {
            var m = Soup();
            for (var i = 0; i < m.VertexCount; i++) m.Normals[i] = Vec3.Up;
            var f = MeshOps.RecomputeFlatNormals(m);
            f.Validate();
            Assert.Equal(m.TriangleCount * 3, f.VertexCount);
            Assert.Equal(-1f, f.Normals[0].Z, 4); // clockwise seen from -Z => faces -Z
            Assert.Equal(0f, f.Tangents[0].Z, 4);
        }

        [Fact]
        public void Stats_ReportsCountsAndBounds()
        {
            var s = MeshOps.Stats(Soup());
            Assert.Equal(6, s.Vertices);
            Assert.Equal(3, s.Triangles);
            Assert.Equal(1f, s.Max.X);
            Assert.Contains("LOD0: 3 tris", MeshOps.Report(new[] { Soup() }));
        }
    }

    public class LodSettingsTests
    {
        [Fact]
        public void SwitchDistancesIncrease_AndSelectionMatches()
        {
            var s = LodSettings.Default;
            float prev = 0;
            for (var lod = 1; lod <= 4; lod++)
            {
                var d = s.SwitchDistance(lod, 30f);
                Assert.True(d > prev);
                prev = d;
            }
            Assert.Equal(0, s.SelectLod(0.5f));
            Assert.Equal(1, s.SelectLod(0.1f));
            Assert.Equal(2, s.SelectLod(0.05f));
            Assert.Equal(3, s.SelectLod(0.01f));
            Assert.Equal(4, s.SelectLod(0.001f));
            Assert.InRange(s.SwitchDistance(1, 30f), 100f, 110f);
        }
    }
}
