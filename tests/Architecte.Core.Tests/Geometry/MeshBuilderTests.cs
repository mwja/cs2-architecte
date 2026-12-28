using Architecte.Core.Geometry;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Geometry
{
    public class MeshBuilderTests
    {
        private static readonly StandardAtlasLayout Atlas = new StandardAtlasLayout(256);

        [Fact]
        public void FrontWallQuad_FollowsUnityWindingAndTangentConvention()
        {
            // Wall facing the road (-Z): u along +X, v up.
            var mb = new MeshBuilder(Atlas);
            mb.AddQuad(new Vec3(0, 0, 0), new Vec3(3, 0, 0), new Vec3(3, 3, 0), new Vec3(0, 3, 0), SurfaceKind.WallWindowed);
            var m = mb.Mesh;
            Assert.Equal(2, m.TriangleCount);
            var tri = m.SubMeshes[0];
            var g = Vec3.Cross(m.Positions[tri[1]] - m.Positions[tri[0]], m.Positions[tri[2]] - m.Positions[tri[0]]).Normalized;
            Assert.Equal(new Vec3(0, 0, -1), g);                 // Cross(b-a, c-a) = outward normal
            Assert.Equal(new Vec3(0, 0, -1), m.Normals[0]);
            Assert.Equal(new Vec4(1, 0, 0, -1), m.Tangents[0]);  // u along the facade, w = -1 on walls
            MeshAssert.FrameAndWinding(m);
        }

        [Fact]
        public void TangentW_ReconstructsBitangentAlongV_ForAllFaceSides()
        {
            var r = new RectXZ(1, 2, 5, 9);
            for (var s = 0; s < 4; s++)
            {
                var mb = new MeshBuilder(Atlas);
                var f = WallFace.Of(r, (FaceSide)s);
                mb.AddQuad(f.Point(0, 0), f.Point(f.Length, 0), f.Point(f.Length, 3), f.Point(0, 3), SurfaceKind.WallPlain);
                var t = mb.Mesh.Tangents[0];
                var bit = Vec3.Cross(mb.Mesh.Normals[0], new Vec3(t.X, t.Y, t.Z)) * t.W;
                Assert.True(Vec3.Dot(bit, Vec3.Up) > 0.99f, $"side {(FaceSide)s}");
                Assert.Equal(-1f, t.W);
                Assert.Equal(f.Normal, mb.Mesh.Normals[0]);
            }
        }

        [Fact]
        public void Box_HasOutwardNormalsAndValidFrames()
        {
            var mb = new MeshBuilder(Atlas);
            var r = new RectXZ(2, 3, 11, 8);
            mb.AddBox(r, 0, 7, SurfaceKind.Mechanical, SurfaceKind.Roof, includeBottom: true);
            var m = mb.Mesh;
            MeshAssert.FrameAndWinding(m, "box");
            MeshAssert.UvsInTiles(m, Atlas, "box");
            var centre = new Vec3(6.5f, 3.5f, 5.5f);
            foreach (var sub in m.SubMeshes)
                for (var k = 0; k < sub.Count; k += 3)
                {
                    var c = (m.Positions[sub[k]] + m.Positions[sub[k + 1]] + m.Positions[sub[k + 2]]) / 3f;
                    Assert.True(Vec3.Dot(m.Normals[sub[k]], c - centre) > 0f, $"normal at {c} points inwards");
                }
        }

        [Fact]
        public void Horizontal_SplitsOnTileGridWithoutWrapping()
        {
            var mb = new MeshBuilder(Atlas);
            mb.AddHorizontal(new RectXZ(3, 0, 21, 8), 0.05f, SurfaceKind.Paving);
            // x pieces: 3-8, 8-16, 16-21
            Assert.Equal(3 * 2, mb.Mesh.TriangleCount);
            MeshAssert.UvsInTiles(mb.Mesh, Atlas);
            MeshAssert.FrameAndWinding(mb.Mesh);
            foreach (var n in mb.Mesh.Normals) Assert.Equal(Vec3.Up, n);
        }

        [Theory]
        [InlineData(15.4f, 3f, 5)]
        [InlineData(16f, 3f, 5)]
        [InlineData(8f, 3f, 3)]
        [InlineData(1f, 3f, 1)]
        public void TileCount_KeepsBaysNearTileSize(float len, float tile, int expected)
        {
            var n = MeshBuilder.TileCount(len, tile);
            Assert.Equal(expected, n);
            if (len >= tile) Assert.InRange(len / n, tile * 0.8f, tile * 1.2f);
        }

        [Fact]
        public void Facade_OneQuadPerBayAndStorey_FullTiles()
        {
            var mb = new MeshBuilder(Atlas);
            var face = WallFace.Of(new RectXZ(0, 0, 12, 6), FaceSide.Front);
            var storeys = new[] { new Storey(0, 3.2f, 0, 3f), new Storey(3.2f, 6.4f, 1, 3f) };
            var quads = FacadeBuilder.Build(mb, face, storeys, (s, b, n) => SurfaceKind.WallWindowed);
            Assert.Equal(8, quads);
            var r = Atlas[SurfaceKind.WallWindowed];
            foreach (var uv in mb.Mesh.Uv0)
            {
                Assert.True(System.Math.Abs(uv.X - r.U0) < 1e-5f || System.Math.Abs(uv.X - r.U1) < 1e-5f);
                Assert.True(System.Math.Abs(uv.Y - r.V0) < 1e-5f || System.Math.Abs(uv.Y - r.V1) < 1e-5f);
            }
        }

        [Fact]
        public void Facade_OccludedPartIsCutAndSplitAtOccluderTop()
        {
            var mb = new MeshBuilder(Atlas);
            var face = WallFace.Of(new RectXZ(0, 0, 12, 6), FaceSide.Front);
            var storeys = new[] { new Storey(0, 4f, 0, 3f) };
            // Lower neighbour hides u in [0, 6] up to y = 2.
            FacadeBuilder.Build(mb, face, storeys, (s, b, n) => SurfaceKind.WallPlain, new[] { new FaceOccluder(0, 6, 0, 2) });
            foreach (var p in mb.Mesh.Positions)
                if (p.Y < 2f - 1e-4f) Assert.True(p.X >= 6f - 1e-4f, $"vertex {p} in hidden region");
            // 4 bays: lower band 2 visible bays, upper band 4 bays.
            Assert.Equal(6 * 2, mb.Mesh.TriangleCount);
        }

        [Fact]
        public void GableAndHip_ValidAndInsideFootprint()
        {
            var r = new RectXZ(1, 1, 13, 9);
            foreach (var hip in new[] { false, true })
                foreach (var alongX in new[] { true, false })
                {
                    var mb = new MeshBuilder(Atlas);
                    if (hip) RoofBuilder.AddHip(mb, alongX ? r : new RectXZ(1, 1, 9, 13), 6f, 3f);
                    else RoofBuilder.AddGable(mb, r, 6f, 3f, alongX);
                    MeshAssert.FrameAndWinding(mb.Mesh, $"hip={hip} x={alongX}");
                    MeshAssert.UvsInTiles(mb.Mesh, Atlas);
                    MeshAssert.InsideLot(mb.Mesh, new RectXZ(1, 1, 13, 13), 9.001f);
                    // Every roof triangle faces up or sideways (gable ends), never down.
                    foreach (var n in mb.Mesh.Normals) Assert.True(n.Y >= -1e-4f);
                }
        }

        [Fact]
        public void RectSubtract_CoversExactlyTheRemainder()
        {
            var pieces = RectOps.Subtract(new RectXZ(0, 0, 10, 10), new[] { new RectXZ(2, 3, 5, 6), new RectXZ(8, -1, 12, 4) });
            var area = 0f;
            foreach (var p in pieces) area += p.Area;
            Assert.Equal(100f - 9f - 8f, area, 3);
            for (var i = 0; i < pieces.Count; i++)
                for (var j = i + 1; j < pieces.Count; j++) Assert.False(RectOps.Overlaps(pieces[i], pieces[j]));
        }
    }
}
