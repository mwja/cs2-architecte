using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Math;
using Architecte.Core.Styles;
using Architecte.Core.Textures;
using Xunit.Abstractions;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Styles
{
    public class RepresentativeCountsTests
    {
        private readonly ITestOutputHelper _out;
        public RepresentativeCountsTests(ITestOutputHelper output) { _out = output; }

        /// <summary>Logs triangle counts / heights for a few typical buildings (and writes OBJs when
        /// ARCHITECTE_OBJ_DIR is set, for eyeballing in Blender).</summary>
        [Fact]
        public void LogRepresentativeBuildings()
        {
            var atlas = new StandardAtlasLayout(256);
            var dir = System.Environment.GetEnvironmentVariable("ARCHITECTE_OBJ_DIR");
            var cases = new (string style, ZoneKind zone, Density density, int w, int d, bool tall)[]
            {
                ("vanilla", ZoneKind.Residential, Density.Low, 2, 3, false),
                ("vanilla", ZoneKind.MixedUse, Density.Medium, 3, 4, false),
                ("vanilla", ZoneKind.Commercial, Density.High, 4, 4, false),
                ("metro-podium", ZoneKind.Office, Density.High, 6, 4, false),
                ("metro-podium", ZoneKind.Residential, Density.High, 8, 6, true),
                ("metro-podium", ZoneKind.Office, Density.High, 2, 2, true),
                ("metro-terrace", ZoneKind.MixedUse, Density.Medium, 4, 6, false),
                ("metro-terrace", ZoneKind.Residential, Density.High, 6, 4, true),
            };
            foreach (var c in cases)
            {
                var style = StyleRegistry.Default.Get(c.style);
                var layout = MakeLayout(c.w, c.d);
                var cfg = MakeConfig(c.style, c.zone, c.density, c.w, c.d, 42);
                foreach (var level in TestLevels)
                {
                    var env = c.tall ? TallEnvelope(level) : LevelProgression.GetEnvelope(c.zone, c.density, level);
                    var m = style.BuildMassing(cfg, layout, env, new DeterministicRandom(42));
                    var mesh = style.BuildMesh(m, layout, atlas, new DeterministicRandom(42));
                    var name = $"{c.style}_{c.zone}_{c.density}_{c.w}x{c.d}{(c.tall ? "_tall" : "")}_L{level}";
                    _out.WriteLine($"{name}: {mesh.TriangleCount} tris, {m.Volumes.Count} volumes, height {m.TotalHeight:0.0} m, GFA {TotalGfa(m):0}");
                    if (!string.IsNullOrEmpty(dir)) ObjWriter.WriteFiles(dir!, name, mesh, ObjTextureNames.ForName(style.TextureThemeId));
                }
            }
        }
    }
}
