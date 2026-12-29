using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Geometry;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Tests.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Geometry
{
    public class FacadeReliefTests
    {
        private static readonly StandardAtlasLayout Atlas = new StandardAtlasLayout(256);
        private static readonly string[] Themes = { ProceduralTextureThemes.Vanilla, ProceduralTextureThemes.MetroPodium, ProceduralTextureThemes.MetroTerrace };
        private static readonly SurfaceKind[] OpeningKinds = { SurfaceKind.WallWindowed, SurfaceKind.WallWindowedAlt, SurfaceKind.Shopfront, SurfaceKind.Entrance, SurfaceKind.CurtainWall };

        [Theory]
        [InlineData(ProceduralTextureThemes.Vanilla)]
        [InlineData(ProceduralTextureThemes.MetroPodium)]
        [InlineData(ProceduralTextureThemes.MetroTerrace)]
        public void Openings_MatchThePaintedGlass(string theme)
        {
            var o = FacadeOpenings.ForTheme(theme);
            var set = new ProceduralTextureThemes().Generate(theme, 128);
            var layout = (StandardAtlasLayout)set.Atlas;
            foreach (var kind in OpeningKinds)
            {
                var op = o[kind];
                Assert.NotNull(op);
                Assert.NotEmpty(op!.Panes);
                var r = op.Rect;
                Assert.True(r.S0 >= 0f && r.S1 <= 1f && r.T0 >= 0f && r.T1 <= 1f && r.Width > 0f && r.Height > 0f, $"{theme} {kind} rect {r}");
                for (var i = 0; i < op.Panes.Count; i++)
                {
                    var p = op.Panes[i];
                    Assert.True(p.S0 >= r.S0 - 1e-4f && p.S1 <= r.S1 + 1e-4f && p.T0 >= r.T0 - 1e-4f && p.T1 <= r.T1 + 1e-4f, $"{theme} {kind} pane {p} outside {r}");
                    for (var j = 0; j < i; j++)
                    {
                        var q = op.Panes[j];
                        Assert.False(p.S0 < q.S1 - 1e-4f && q.S0 < p.S1 - 1e-4f && p.T0 < q.T1 - 1e-4f && q.T0 < p.T1 - 1e-4f, $"{theme} {kind} panes overlap");
                    }
                    // The painter marks glass with mask B = 255: the pane centre must be glass in the texture.
                    var (tx, ty, ts) = layout.TilePixels(kind);
                    int pad = StandardAtlasLayout.PaddingPixels, inner = ts - 2 * pad;
                    float cs = (p.S0 + p.S1) * 0.5f, ct = (p.T0 + p.T1) * 0.5f;
                    int px = tx + pad + (int)(cs * inner), py = ty + pad + (int)((1f - ct) * inner);
                    Assert.True(set.Mask.Get(px, py).B == 255, $"{theme} {kind} pane {i} centre ({cs:0.00},{ct:0.00}) is not painted glass");
                }
            }
        }

        private static BuildingMassing Tower(int floors, string facade)
        {
            var m = new BuildingMassing();
            m.Volumes.Add(StyleBase.Volume(new RectXZ(0.3f, 0.3f, 23.7f, 15.7f), 0f, floors, 3.4f, 3.1f, VolumeRole.Base, FloorUse.Residential, facade, RoofIds.Parapet));
            return m;
        }

        private static MeshData Mesh(BuildingMassing m, int w, int d, string theme, bool relief)
        {
            var o = new MesherOptions { Openings = relief ? FacadeOpenings.ForTheme(theme) : null };
            return MassingMesher.Build(m, StyleTestKit.MakeLayout(w, d), Atlas, o);
        }

        [Fact]
        public void Relief_AddsAtMostTheCap_AndKeepsMeshesValid()
        {
            foreach (var theme in Themes)
                foreach (var facade in new[] { "res:altfloors", "shop:altcols2+wrap", "office", "curtain", "res+blankparty" })
                    foreach (var floors in new[] { 1, 6, 40 })
                    {
                        var ctx = $"{theme} {facade} {floors}f";
                        var m = Tower(floors, facade);
                        var flat = Mesh(m, 3, 3, theme, false);
                        var relief = Mesh(m, 3, 3, theme, true);
                        Assert.True(relief.TriangleCount - flat.TriangleCount <= StyleTestKit.ReliefCap, $"{ctx}: relief adds {relief.TriangleCount - flat.TriangleCount}");
                        Assert.True(relief.TriangleCount >= flat.TriangleCount, ctx);
                        MeshAssert.FrameAndWinding(relief, ctx);
                        MeshAssert.UvsInTiles(relief, Atlas, ctx);
                        MeshAssert.InsideLot(relief, new RectXZ(0, 0, 24, 24), 200f, ctx);
                        MeshAssert.FacesPointOutOfVolumes(relief, m, ctx);
                        // Flat meshes have no glass and no window data.
                        Assert.True(flat.SubMeshes.Count == 1 && flat.Windows == null, ctx);
                    }
        }

        [Fact]
        public void Glass_IsOnTheWindowSubmesh_WithInteriorData()
        {
            var m = Tower(4, "res:altcols2");
            var mesh = Mesh(m, 3, 3, ProceduralTextureThemes.Vanilla, true);
            Assert.True(mesh.SubMeshes.Count == 2 && mesh.SubMeshes[MeshData.WindowSubMesh].Count > 0);
            Assert.NotNull(mesh.Windows);
            var glassVerts = new HashSet<int>(mesh.SubMeshes[MeshData.WindowSubMesh]);
            foreach (var i in mesh.SubMeshes[0]) Assert.DoesNotContain(i, glassVerts); // no shared vertices
            var rooms = new HashSet<int>();
            foreach (var i in glassVerts)
            {
                var w = mesh.Windows![i];
                Assert.InRange(w.Interior.X, 0f, 1f);
                Assert.InRange(w.Interior.Y, 0f, 1f);
                Assert.InRange(w.Interior.Z, -0.1f, 1.1f);
                Assert.Equal(1f, w.Interior.W);
                Assert.InRange(w.RoomId, 0, 24);
                rooms.Add(w.WindowIndex);
            }
            Assert.True(rooms.Count > 10, $"only {rooms.Count} rooms");
            // Glass sits behind the wall face (recessed), never in front of the footprint.
            var f = m.Volumes[0].Footprint;
            foreach (var i in glassVerts)
            {
                var p = mesh.Positions[i];
                Assert.True(p.X >= f.MinX - 0.02f && p.X <= f.MaxX + 0.02f && p.Z >= f.MinZ - 0.02f && p.Z <= f.MaxZ + 0.02f, $"glass vertex {p} outside the footprint");
            }
        }

        [Fact]
        public void Budget_FallsBackToGlassThenFlat()
        {
            var m = Tower(60, "res");
            var o = new MesherOptions { Openings = FacadeOpenings.ForTheme(ProceduralTextureThemes.Vanilla) };
            o.Relief.MaxReliefTriangles = 500;
            o.Relief.MaxGlassTriangles = 300;
            var flat = MassingMesher.Build(m, StyleTestKit.MakeLayout(3, 3), Atlas, new MesherOptions());
            var mesh = MassingMesher.Build(m, StyleTestKit.MakeLayout(3, 3), Atlas, o);
            Assert.InRange(mesh.TriangleCount - flat.TriangleCount, 500, 500 + 300 + 200);
        }

        [Fact]
        public void MeshData_WindowData_SurvivesAppend()
        {
            var a = new MeshData();
            a.AddVertex(Vec3.Zero, Vec3.Up, new Vec4(1, 0, 0, 1), new Vec2(0, 0), Rgba32.White);
            var b = new MeshData();
            b.AddVertex(Vec3.Zero, Vec3.Up, new Vec4(1, 0, 0, 1), new Vec2(0, 0), Rgba32.White);
            b.SetWindow(0, new MeshData.WindowVertex { RoomId = 7, WindowIndex = 3, Interior = new Vec4(0.5f, 0.5f, 0.5f, 1f) });
            a.Append(b);
            a.Validate();
            Assert.Equal(2, a.Windows!.Count);
            Assert.Equal(0, a.Windows[0].RoomId);
            Assert.Equal(7, a.Windows[1].RoomId);
            a.AddVertex(Vec3.Zero, Vec3.Up, new Vec4(1, 0, 0, 1), new Vec2(0, 0), Rgba32.White);
            a.Validate();
        }

        [Fact]
        public void GameMask_HasNoCoat_AndMatteSurfacesAreLessSmooth()
        {
            var set = new ProceduralTextureThemes().Generate(ProceduralTextureThemes.Vanilla, 64);
            var g = GameMaterial.ShaderMask(set.Mask);
            int matteLower = 0;
            for (var i = 0; i < g.Pixels.Length; i += 4)
            {
                Assert.Equal(0, g.Pixels[i + 1]);
                Assert.Equal(0, g.Pixels[i + 2]);
                Assert.Equal(set.Mask.Pixels[i], g.Pixels[i]);
                int core = set.Mask.Pixels[i + 3], game = g.Pixels[i + 3];
                Assert.True(game <= core);
                if (set.Mask.Pixels[i + 2] == 255) Assert.Equal(core, game); // glass keeps its gloss
                if (game < core) matteLower++;
            }
            Assert.True(matteLower > g.Pixels.Length / 8, "matte surfaces should be toned down");
            var a = GameMaterial.ScaledAlbedo(set.Albedo);
            Assert.Equal((int)(set.Albedo.Pixels[0] * GameMaterial.AlbedoScale + 0.5f), a.Pixels[0]);
            Assert.Equal(255, a.Pixels[3]);
        }
    }
}
