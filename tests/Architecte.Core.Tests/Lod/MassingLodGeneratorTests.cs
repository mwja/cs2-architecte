using System.Collections.Generic;
using Architecte.Core.Geometry;
using Architecte.Core.Lod;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;
using Xunit.Abstractions;

namespace Architecte.Core.Tests.Lod
{
    public class MassingLodGeneratorTests
    {
        private readonly ITestOutputHelper _out;
        private static readonly StandardAtlasLayout Atlas = new StandardAtlasLayout(256);
        public MassingLodGeneratorTests(ITestOutputHelper output) { _out = output; }

        public static IEnumerable<object[]> Fixtures() => LodFixtures.All();

        private static (MeshData lod0, IReadOnlyList<MeshData> lods, LodFixtures.Fixture f) Run(string id)
        {
            var f = LodFixtures.Get(id);
            var lod0 = LodFixtures.DetailedLod0(f, Atlas);
            var lods = new MassingLodGenerator().Generate(lod0, f.Massing, f.Layout, Atlas);
            return (lod0, lods, f);
        }

        private static List<LodBox> Boxes(BuildingMassing m)
        {
            var l = new List<LodBox>();
            foreach (var v in m.Volumes) l.Add(LodBox.FromVolume(v));
            return l;
        }

        private static IEnumerable<(Vec3 a, Vec3 b, Vec3 c, Vec3 n, Vec2 ua, Vec2 ub, Vec2 uc, int ia)> Tris(MeshData m)
        {
            foreach (var s in m.SubMeshes)
                for (var t = 0; t < s.Count; t += 3)
                    yield return (m.Positions[s[t]], m.Positions[s[t + 1]], m.Positions[s[t + 2]], m.Normals[s[t]], m.Uv0[s[t]], m.Uv0[s[t + 1]], m.Uv0[s[t + 2]], s[t]);
        }

        private static bool Inside(LodBox b, Vec3 p, bool strict)
        {
            if (strict) return p.X > b.MinX && p.X < b.MaxX && p.Y > b.MinY && p.Y < b.MaxY && p.Z > b.MinZ && p.Z < b.MaxZ;
            const float e = 1e-3f;
            return p.X >= b.MinX - e && p.X <= b.MaxX + e && p.Y >= b.MinY - e && p.Y <= b.MaxY + e && p.Z >= b.MinZ - e && p.Z <= b.MaxZ + e;
        }

        private static bool IsGround(Vec3 a, Vec3 b, Vec3 c) => a.Y < 0.1f && b.Y < 0.1f && c.Y < 0.1f;

        [Theory, MemberData(nameof(Fixtures))]
        public void ProducesThreeValidLods_WithDecreasingTriangles(string id)
        {
            var (lod0, lods, f) = Run(id);
            Assert.Equal(3, lods.Count);
            lod0.Validate();
            foreach (var l in lods) { l.Validate(); Assert.True(l.TriangleCount > 0); }
            _out.WriteLine($"{f.Name}: LOD0 {lod0.TriangleCount} / LOD1 {lods[0].TriangleCount} / LOD2 {lods[1].TriangleCount} / LOD3 {lods[2].TriangleCount}");
            Assert.True(lod0.TriangleCount > lods[0].TriangleCount);
            Assert.True(lods[0].TriangleCount > lods[1].TriangleCount);
            // A single box's LOD2 *is* its LOD3 box; everything with several volumes must strictly decrease.
            if (f.Massing.Volumes.Count > 1) Assert.True(lods[1].TriangleCount > lods[2].TriangleCount);
            else Assert.True(lods[1].TriangleCount >= lods[2].TriangleCount);
            Assert.True(lods[0].TriangleCount <= lod0.TriangleCount * 0.25f, $"LOD1 {lods[0].TriangleCount} > 25% of {lod0.TriangleCount}");
            Assert.True(lods[2].TriangleCount <= 12);
        }

        [Theory, MemberData(nameof(Fixtures))]
        public void BoundsInsideLod0_AndHeightsMatchSilhouette(string id)
        {
            var (lod0, lods, f) = Run(id);
            foreach (var l in lods) Assert.True(MeshOps.BoundsContain(lod0, l, 0.01f), MeshOps.Stats(l).ToString());
            var top = f.Massing.TotalHeight;
            foreach (var l in lods) Assert.InRange(l.Bounds().max.Y, top - 0.01f, top + 0.01f);
        }

        [Theory, MemberData(nameof(Fixtures))]
        public void WindingNormalsAndTangentsAreConsistent(string id)
        {
            var (_, lods, _) = Run(id);
            foreach (var l in lods)
            {
                foreach (var (a, b, c, n, _, _, _, ia) in Tris(l))
                {
                    var geo = Vec3.Cross(b - a, c - a).Normalized; // Unity clockwise: numerically along the outward normal
                    Assert.True(Vec3.Dot(geo, n) > 0.999f, $"winding/normal mismatch at {a}");
                    var t = l.Tangents[ia];
                    Assert.True(System.Math.Abs(Vec3.Dot(new Vec3(t.X, t.Y, t.Z), n)) < 1e-5f);
                    Assert.True(t.W == 1f || t.W == -1f);
                }
            }
        }

        /// <summary>Every face points outward and no face is hidden: just outside a face there is no volume,
        /// just inside there is one. Catches internal faces between touching volumes and covered roofs.</summary>
        [Theory, MemberData(nameof(Fixtures))]
        public void FacesPointOutward_AndNoHiddenFaces_Lod1(string id)
        {
            var (_, lods, f) = Run(id);
            var boxes = Boxes(f.Massing);
            foreach (var (a, b, c, n, _, _, _, _) in Tris(lods[0]))
            {
                if (IsGround(a, b, c)) continue;
                var centroid = (a + b + c) / 3f;
                var outside = centroid + n * 0.05f;
                var inside = centroid - n * 0.05f;
                foreach (var box in boxes) Assert.False(Inside(box, outside, true), $"hidden/inward face at {centroid} n={n}");
                Assert.Contains(boxes, box => Inside(box, inside, false));
            }
        }

        [Fact]
        public void LShape_HasNoInternalFaceOnSharedWall()
        {
            var (_, lods, _) = Run("lshape");
            foreach (var (a, b, c, n, _, _, _, _) in Tris(lods[0]))
            {
                var ce = (a + b + c) / 3f;
                bool onShared = System.Math.Abs(ce.Z - 12f) < 0.01f && ce.X > 0 && ce.X < 12f && System.Math.Abs(n.Z) > 0.9f;
                Assert.False(onShared, $"internal face at {ce}");
            }
            // The rest of A's back wall (x 12..32) must still be there.
            var area = 0f;
            foreach (var (a, b, c, n, _, _, _, _) in Tris(lods[0]))
                if (n.Z > 0.9f && System.Math.Abs(a.Z - 12f) < 0.01f) area += Vec3.Cross(b - a, c - a).Length * 0.5f;
            Assert.InRange(area, 20f * 12.8f - 0.1f, 20f * 12.8f + 0.1f);
        }

        [Fact]
        public void PodiumRoof_IsCutUnderTower()
        {
            var (_, lods, _) = Run("podium");
            float roofArea = 0;
            foreach (var (a, b, c, n, _, _, _, _) in Tris(lods[0]))
            {
                var ce = (a + b + c) / 3f;
                if (n.Y > 0.9f && System.Math.Abs(ce.Y - 10.5f) < 0.01f)
                {
                    Assert.False(ce.X > 12 && ce.X < 28 && ce.Z > 12 && ce.Z < 28, "podium roof under the tower");
                    roofArea += Vec3.Cross(b - a, c - a).Length * 0.5f;
                }
            }
            Assert.InRange(roofArea, 1600f - 256f - 0.5f, 1600f - 256f + 0.5f);
        }

        [Theory, MemberData(nameof(Fixtures))]
        public void UvsStayInsideOneAtlasTile(string id)
        {
            var (_, lods, _) = Run(id);
            for (var li = 0; li < lods.Count; li++)
                foreach (var (a, b, c, n, ua, ub, uc, _) in Tris(lods[li]))
                {
                    SurfaceKind[] allowed;
                    if (System.Math.Abs(n.Y) < 0.5f) allowed = new[] { SurfaceKind.FarFacade };
                    else if (IsGround(a, b, c)) { Assert.Equal(0, li); allowed = new[] { SurfaceKind.Paving, SurfaceKind.Asphalt, SurfaceKind.Grass }; }
                    else allowed = new[] { SurfaceKind.Roof };
                    Assert.Contains(allowed, k => In(Atlas[k], ua) && In(Atlas[k], ub) && In(Atlas[k], uc));
                }
        }

        private static bool In(AtlasRegion r, Vec2 uv) =>
            uv.X >= r.U0 - 1e-5f && uv.X <= r.U1 + 1e-5f && uv.Y >= r.V0 - 1e-5f && uv.Y <= r.V1 + 1e-5f;

        [Fact]
        public void Lod1_FacadeTilesFollowStoreysAndBays()
        {
            // 30-storey tower: 24 m faces = 8 bays = 2 whole tiles; 96 m = 30 storeys = 7 whole tiles + half a tile.
            // (Skip the lowest tile row: the entrance canopy touching the facade cuts it into fragments.)
            var (_, lods, _) = Run("tower30");
            var far = Atlas[SurfaceKind.FarFacade];
            float tileH = far.V1 - far.V0;
            var vSpans = new SortedSet<float>();
            foreach (var (a, b, c, n, ua, ub, uc, _) in Tris(lods[0]))
                if (n.Z < -0.9f && System.Math.Abs(a.Z - 4f) < 0.01f && System.Math.Min(a.Y, System.Math.Min(b.Y, c.Y)) >= 12.7f && System.Math.Max(a.Y, System.Math.Max(b.Y, c.Y)) <= 96.01f) vSpans.Add((float)System.Math.Round((System.Math.Max(ua.Y, System.Math.Max(ub.Y, uc.Y)) - System.Math.Min(ua.Y, System.Math.Min(ub.Y, uc.Y))) / tileH, 3));
            Assert.Equal(new[] { 0.5f, 1f }, vSpans);
        }

        /// <summary>LOD2 keeps window size roughly real: no wall quad stretches its FarFacade tile by more than
        /// 1.35x (vertically or horizontally), and no face uses more than 8 x 8 tiles.</summary>
        [Theory, MemberData(nameof(Fixtures))]
        public void Lod2_TilesStretchAtMost135Percent(string id)
        {
            var (_, lods, _) = Run(id);
            var far = Atlas[SurfaceKind.FarFacade];
            var size = Atlas.TileWorldSize(SurfaceKind.FarFacade);
            int wallTris = 0;
            foreach (var (a, b, c, n, ua, ub, uc, _) in Tris(lods[1]))
            {
                if (System.Math.Abs(n.Y) > 0.5f) continue;
                wallTris++;
                float worldH = System.Math.Max(a.Y, System.Math.Max(b.Y, c.Y)) - System.Math.Min(a.Y, System.Math.Min(b.Y, c.Y));
                float vFrac = (System.Math.Max(ua.Y, System.Math.Max(ub.Y, uc.Y)) - System.Math.Min(ua.Y, System.Math.Min(ub.Y, uc.Y))) / (far.V1 - far.V0);
                Assert.True(worldH <= vFrac * size.Y * 1.35f + 1e-3f, $"{id}: vertical stretch {worldH / (vFrac * size.Y):0.###}");
                var horiz = new Vec3(n.Z, 0, -n.X); // along the wall
                float d0 = Vec3.Dot(a, horiz), d1 = Vec3.Dot(b, horiz), d2 = Vec3.Dot(c, horiz);
                float worldW = System.Math.Max(d0, System.Math.Max(d1, d2)) - System.Math.Min(d0, System.Math.Min(d1, d2));
                float uFrac = (System.Math.Max(ua.X, System.Math.Max(ub.X, uc.X)) - System.Math.Min(ua.X, System.Math.Min(ub.X, uc.X))) / (far.U1 - far.U0);
                Assert.True(worldW <= uFrac * size.X * 1.35f + 1e-3f, $"{id}: horizontal stretch {worldW / (uFrac * size.X):0.###}");
            }
            Assert.True(wallTris > 0);
        }

        [Fact]
        public void Lod2_DivideFit_UsesFewestTilesWithinTolerance()
        {
            var tall = LodFaceEmitter.DivideFit(96f, 12.8f, 0.35f, 8);
            Assert.Equal(6, tall.Count); // 96 / 6 = 16 m per 12.8 m tile = 1.25x
            Assert.All(tall, s => Assert.Equal(1f, s.S1));
            var small = LodFaceEmitter.DivideFit(6f, 12.8f, 0.35f, 8);
            Assert.Single(small);
            Assert.Equal(6f / 12.8f, small[0].S1, 4); // partial tile at true scale, not squeezed
            Assert.Equal(8, LodFaceEmitter.DivideFit(500f, 12.8f, 0.35f, 8).Count);
        }

        [Fact]
        public void Lod2_HasAtMostTwelveBoxes_ForManyVolumes()
        {
            var vols = new List<LodBox>();
            for (var i = 0; i < 25; i++)
            {
                float x = (i % 5) * 9f, z = (i / 5) * 9f;
                vols.Add(new LodBox(x, 0, z, x + 6, 6 + (i * 7 % 11), z + 6));
            }
            var merged = MassingLodGenerator.MergeBoxes(vols, new MassingLodOptions());
            Assert.InRange(merged.Count, 1, 12);
            foreach (var id in new[] { "single", "podium", "terraced", "lshape", "courtyard", "tower30" })
            {
                var f = LodFixtures.Get(id);
                var m = MassingLodGenerator.MergeBoxes(Boxes(f.Massing), new MassingLodOptions());
                Assert.InRange(m.Count, 1, 12);
            }
        }

        [Fact]
        public void Lod2_FusesStackedAndSideBySideVolumes()
        {
            var o = new MassingLodOptions();
            var stacked = MassingLodGenerator.MergeBoxes(new[] { new LodBox(0, 0, 0, 10, 10, 10), new LodBox(0, 10, 0, 10, 30, 10) }, o);
            Assert.Single(stacked);
            Assert.Equal(30f, stacked[0].MaxY);
            var side = MassingLodGenerator.MergeBoxes(new[] { new LodBox(0, 0, 0, 10, 12, 10), new LodBox(10, 0, 0, 25, 12, 10) }, o);
            Assert.Single(side);
            var lshape = MassingLodGenerator.MergeBoxes(Boxes(LodFixtures.LShape().Massing), o);
            Assert.Equal(2, lshape.Count); // must not fill the L's corner
        }

        [Fact]
        public void Lod3_TowerOnPodium_IsTowerish_AndCourtyardIsFullBlock()
        {
            var gen = new MassingLodGenerator();
            var t = gen.BuildLod3Box(Boxes(LodFixtures.PodiumTower().Massing));
            Assert.True(t.Width > 16 && t.Width < 30, t.ToString());
            Assert.Equal(90.5f, t.MaxY, 3);
            var c = gen.BuildLod3Box(Boxes(LodFixtures.Courtyard().Massing));
            Assert.Equal(48f, c.Width, 3);
            Assert.Equal(48f, c.Depth, 3);
        }

        [Theory, MemberData(nameof(Fixtures))]
        public void IsDeterministic(string id)
        {
            var (_, a, _) = Run(id);
            var (_, b, _) = Run(id);
            for (var i = 0; i < a.Count; i++)
            {
                Assert.Equal(a[i].Positions, b[i].Positions);
                Assert.Equal(a[i].Normals, b[i].Normals);
                Assert.Equal(a[i].Tangents, b[i].Tangents);
                Assert.Equal(a[i].Uv0, b[i].Uv0);
                Assert.Equal(a[i].SubMeshes[0], b[i].SubMeshes[0]);
            }
        }

        [Fact]
        public void TinyLod0_LodsNeverExceedIt_AndEmptyMassingGivesEmptyLods()
        {
            var f = LodFixtures.SingleBox();
            var tiny = new MassingLodGenerator().Generate(new MeshData(), f.Massing, f.Layout, Atlas); // no LOD0 info
            foreach (var l in tiny) l.Validate();
            // A LOD0 that is just the 10-triangle box: LOD1 must not exceed it.
            var box = new MassingLodGenerator().Generate(LodFixtures.DetailedLod0(new LodFixtures.Fixture { Massing = f.Massing, Layout = f.Layout }, Atlas), f.Massing, f.Layout, Atlas);
            var lod0 = new MeshData();
            lod0.Append(box[2]);
            var lods = new MassingLodGenerator().Generate(lod0, f.Massing, null!, Atlas);
            Assert.True(lods[0].TriangleCount <= lod0.TriangleCount);
            Assert.True(lods[1].TriangleCount <= lods[0].TriangleCount);
            var empty = new MassingLodGenerator().Generate(lod0, new BuildingMassing(), f.Layout, Atlas);
            Assert.All(empty, m => Assert.Equal(0, m.TriangleCount));
        }
    }
}
