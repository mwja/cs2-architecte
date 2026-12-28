using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Geometry;

namespace Architecte.Core.Tests.Generation
{
    public class BuildingGeneratorTests
    {
        private static BuildingConfig Cfg(string style, ZoneKind zone, Density density, int w, int d, ulong seed) => new BuildingConfig
        {
            Id = "t_" + seed, Name = "T", StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
        };

        public static readonly object[][] Cases =
        {
            new object[] { "vanilla", ZoneKind.Residential, Density.Low, 2, 3, 7UL },
            new object[] { "vanilla", ZoneKind.MixedUse, Density.Medium, 5, 3, 42UL },
            new object[] { "metro-podium", ZoneKind.Office, Density.High, 6, 4, 42UL },
            new object[] { "metro-terrace", ZoneKind.Residential, Density.High, 6, 4, 31UL },
        };

        [Theory, MemberData(nameof(Cases))]
        public void Generate_ProducesFiveLevelsWithLods(string style, ZoneKind zone, Density density, int w, int d, ulong seed)
        {
            var b = new BuildingGenerator().Generate(Cfg(style, zone, density, w, d, seed));
            Assert.Equal(3, b.Geometries.Count);                     // default geometry levels 1,3,5
            Assert.Equal(5, b.Stats.Length);
            for (var lvl = 1; lvl <= 5; lvl++)
            {
                var g = b.ForLevel(lvl);
                Assert.NotNull(g.Lod0);
                Assert.Equal(3, g.Lods.Count);
                var prev = g.Lod0!.TriangleCount;
                foreach (var lod in g.Lods) { lod.Validate(); Assert.True(lod.TriangleCount <= prev); prev = lod.TriangleCount; }
                if (lvl > 1)
                {
                    Assert.True(b.Stats[lvl - 1].Households >= b.Stats[lvl - 2].Households, "households must not drop on level-up");
                    Assert.True(b.ForLevel(lvl).HeightMeters >= b.ForLevel(lvl - 1).HeightMeters - 0.01f);
                }
            }
            Assert.Same(b.ForLevel(1), b.ForLevel(2));               // L2 shares L1 geometry
            Assert.Same(b.ForLevel(3), b.ForLevel(4));
        }

        [Theory, MemberData(nameof(Cases))]
        public void Generate_IsDeterministic(string style, ZoneKind zone, Density density, int w, int d, ulong seed)
        {
            Assert.Equal(Hash(Cfg(style, zone, density, w, d, seed)), Hash(Cfg(style, zone, density, w, d, seed)));
        }

        [Fact]
        public void PreviewPath_SkipsMeshes()
        {
            var b = new BuildingGenerator().Generate(Cfg("metro-podium", ZoneKind.Office, Density.High, 6, 4, 1), new GenerationOptions { IncludeMeshes = false });
            Assert.All(b.Geometries.Values, g => Assert.Null(g.Lod0));
            Assert.True(b.ForLevel(5).HeightMeters > 0);
        }

        [Fact]
        public void InvalidConfig_Throws()
        {
            var c = Cfg("vanilla", ZoneKind.Residential, Density.Low, 2, 2, 1);
            c.Id = "../evil";
            Assert.Throws<ArgumentException>(() => new BuildingGenerator().Generate(c));
        }

        [Fact]
        public void ConfigRoundTripsThroughShareCode_AndRegeneratesIdentically()
        {
            var c = Cfg("metro-terrace", ZoneKind.MixedUse, Density.Medium, 4, 6, 123456789012345UL);
            var back = ShareCode.Decode(ShareCode.Encode(c));
            Assert.Equal(Hash(c), Hash(back));
        }

        /// <summary>SHA-256 over every LOD of every geometry level, as OBJ text (stable formatting).</summary>
        internal static string Hash(BuildingConfig c)
        {
            var b = new BuildingGenerator().Generate(c);
            var sb = new StringBuilder();
            foreach (var g in b.Geometries.Values)
            {
                sb.Append(ObjWriter.WriteObj(g.Lod0!, "g", null, false));
                foreach (var l in g.Lods) sb.Append(ObjWriter.WriteObj(l, "l", null, false));
            }
            foreach (var s in b.Stats) sb.Append(s.Households).Append(',').Append(s.Jobs).Append(';');
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
        }
    }
}
