using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Tests.Geometry;
using Architecte.Core.Textures;
using Xunit;

namespace Architecte.Core.Tests.Styles
{
    /// <summary>Vanilla style, v3 houses: long house rows on big low-density lots are drawn as separate homes.</summary>
    public class HouseRowTests
    {
        private static readonly StandardAtlasLayout Atlas = new StandardAtlasLayout(256);

        private static BuildingConfig Cfg(int w, int d, ulong seed, int version) => new BuildingConfig
        {
            Id = "rows", StyleId = VanillaStyle.StyleId, Zone = ZoneKind.Residential, Density = Density.Low,
            Width = w, Depth = d, Seed = seed, GeneratorVersion = version,
        };

        [Fact]
        public void BigLotHouses_V3_AreSeveralHomes_WithValidMeshes()
        {
            var style = StyleRegistry.Default.Get(VanillaStyle.StyleId);
            var split = 0;
            foreach (var (w, d) in new[] { (16, 12), (12, 8), (10, 7) })
                for (ulong seed = 1; seed <= 10; seed++)
                {
                    var cfg = Cfg(w, d, seed, AutoLayoutGenerator.PlotGrowthVersion);
                    var layout = AutoLayoutGenerator.GenerateFor(cfg);
                    foreach (var level in new[] { 1, 3, 5 })
                    {
                        var ctx = $"{w}x{d} seed={seed} L{level}";
                        var massing = style.BuildMassing(cfg, layout, LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Low, level), new DeterministicRandom(seed));
                        var mesh = style.BuildMesh(massing, layout, Atlas, new DeterministicRandom(seed).Fork(7));
                        MeshAssert.FrameAndWinding(mesh, ctx);
                        MeshAssert.InsideLot(mesh, layout.Bounds, 25f, ctx);
                        MeshAssert.FacesPointOutOfVolumes(mesh, massing, ctx);
                        if (level == 3 && massing.Volumes.Count >= 3) split++;
                    }
                }
            Assert.True(split >= 20, $"only {split}/30 big house lots drawn as several homes");
        }

        [Fact]
        public void OlderGeneratorVersions_KeepOneRoofPerFootprintRectangle()
        {
            // the same layout under a v2 config: one volume per footprint rectangle, as before house rows existed
            var style = StyleRegistry.Default.Get(VanillaStyle.StyleId);
            var layout = AutoLayoutGenerator.GenerateFor(Cfg(16, 12, 3, AutoLayoutGenerator.PlotGrowthVersion));
            var v2 = Cfg(16, 12, 3, 2);
            var m = style.BuildMassing(v2, layout, LevelProgression.GetEnvelope(ZoneKind.Residential, Density.Low, 3), new DeterministicRandom(3));
            Assert.Equal(RectangleDecomposer.Decompose(layout).Count, m.Volumes.Count);
        }
    }
}
