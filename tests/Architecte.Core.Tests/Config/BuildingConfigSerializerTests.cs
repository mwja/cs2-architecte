using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Layout;

namespace Architecte.Core.Tests.Config
{
    public class BuildingConfigSerializerTests
    {
        internal static BuildingConfig Sample() => new BuildingConfig
        {
            Id = "block_01-A",
            Name = "Immeuble « Hausmann » 日本 🏢 \"quoted\"\n2nd line",
            GeneratorVersion = 1,
            Width = 4,
            Depth = 3,
            Zone = ZoneKind.MixedUse,
            Density = Density.High,
            StyleId = "metropolis",
            Seed = ulong.MaxValue,
            LayoutMode = LayoutMode.Manual,
            Cells = new[]
            {
                CellFunction.Building, CellFunction.Building, CellFunction.Building, CellFunction.Building,
                CellFunction.Building, CellFunction.Courtyard, CellFunction.Courtyard, CellFunction.Building,
                CellFunction.Building, CellFunction.Building, CellFunction.Building, CellFunction.Building,
            },
            GeometryLevels = new[] { 1, 2, 5 },
            StyleOptions = new Dictionary<string, string> { { "z", "1" }, { "podium", "true" }, { "maxFloors", "24" } },
        };

        private static void AssertSame(BuildingConfig a, BuildingConfig b)
        {
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(a.Name, b.Name);
            Assert.Equal(a.GeneratorVersion, b.GeneratorVersion);
            Assert.Equal(a.Width, b.Width);
            Assert.Equal(a.Depth, b.Depth);
            Assert.Equal(a.Zone, b.Zone);
            Assert.Equal(a.Density, b.Density);
            Assert.Equal(a.StyleId, b.StyleId);
            Assert.Equal(a.Seed, b.Seed);
            Assert.Equal(a.LayoutMode, b.LayoutMode);
            Assert.Equal(a.Cells, b.Cells);
            Assert.Equal(a.GeometryLevels, b.GeometryLevels);
            Assert.Equal(a.StyleOptions, b.StyleOptions);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void RoundTrip_AllFields(bool pretty)
        {
            var c = Sample();
            var json = BuildingConfigSerializer.ToJson(c, pretty);
            var back = BuildingConfigSerializer.FromJson(json);
            AssertSame(c, back);
            Assert.Empty(BuildingConfigSerializer.Validate(back));
            Assert.Equal(json, BuildingConfigSerializer.ToJson(back, pretty));
        }

        [Fact]
        public void Format_IsReadable()
        {
            var json = BuildingConfigSerializer.ToJson(Sample(), false);
            Assert.Contains("\"seed\":\"18446744073709551615\"", json);
            Assert.Contains("\"zone\":\"MixedUse\"", json);
            Assert.Contains("\"cells\":\"1111/1441/1111\"", json);
            Assert.Contains("\"geometryLevels\":[1,2,5]", json);
            Assert.Contains("\"styleOptions\":{\"maxFloors\":\"24\",\"podium\":\"true\",\"z\":\"1\"}", json); // sorted keys
            Assert.StartsWith("{\"formatVersion\":1,", json);
        }

        [Fact]
        public void RoundTrip_SeedEdgeValues_AndAutoWithoutCells()
        {
            foreach (var seed in new[] { 0UL, 1UL, 9007199254740993UL, ulong.MaxValue })
            {
                var c = new BuildingConfig { Id = "x", Seed = seed };
                var back = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
                Assert.Equal(seed, back.Seed);
                Assert.Null(back.Cells);
                Assert.DoesNotContain("cells", BuildingConfigSerializer.ToJson(c));
            }
        }

        [Fact]
        public void MissingFields_GetDefaults_UnknownIgnored()
        {
            var c = BuildingConfigSerializer.FromJson("{\"id\":\"abc\",\"futureThing\":{\"x\":[1,2]},\"extra\":null}");
            var d = new BuildingConfig();
            Assert.Equal("abc", c.Id);
            Assert.Equal(d.Width, c.Width);
            Assert.Equal(d.Depth, c.Depth);
            Assert.Equal(d.Zone, c.Zone);
            Assert.Equal(d.Density, c.Density);
            Assert.Equal(d.StyleId, c.StyleId);
            Assert.Equal(d.GeometryLevels, c.GeometryLevels);
            Assert.Equal(LayoutMode.Auto, c.LayoutMode);
            Assert.Equal(0UL, c.Seed);
            Assert.Empty(BuildingConfigSerializer.Validate(c));
        }

        [Fact]
        public void Read_Leniencies()
        {
            var c = BuildingConfigSerializer.FromJson(
                "{\"id\":\"a\",\"seed\":12345678901234567890,\"zone\":\"office\",\"density\":2,\"width\":2,\"depth\":2," +
                "\"layoutMode\":\"manual\",\"cells\":[\"Building\",1,\"garden\",5],\"styleOptions\":{\"n\":3,\"b\":true}}");
            Assert.Equal(12345678901234567890UL, c.Seed);
            Assert.Equal(ZoneKind.Office, c.Zone);
            Assert.Equal(Density.High, c.Density);
            Assert.Equal(new[] { CellFunction.Building, CellFunction.Building, CellFunction.Garden, CellFunction.Garden }, c.Cells);
            Assert.Equal("3", c.StyleOptions["n"]);
            Assert.Equal("true", c.StyleOptions["b"]);
            var d = BuildingConfigSerializer.FromJson("{\"cells\":\"11 / 55\"}");
            Assert.Equal(new[] { CellFunction.Building, CellFunction.Building, CellFunction.Garden, CellFunction.Garden }, d.Cells);
        }

        [Theory]
        [InlineData("[]", "JSON object")]
        [InlineData("{\"zone\":\"Farm\"}", "unknown value")]
        [InlineData("{\"zone\":\"1\"}", "unknown value")]
        [InlineData("{\"zone\":42}", "invalid value")]
        [InlineData("{\"width\":\"4\"}", "integer")]
        [InlineData("{\"width\":4.5}", "integer")]
        [InlineData("{\"seed\":-1}", "seed")]
        [InlineData("{\"seed\":\"abc\"}", "seed")]
        [InlineData("{\"seed\":\"18446744073709551616\"}", "seed")]
        [InlineData("{\"cells\":\"1#\"}", "Invalid character")]
        [InlineData("{\"formatVersion\":99}", "newer")]
        [InlineData("{\"geometryLevels\":\"1,3\"}", "array")]
        [InlineData("{\"styleOptions\":{\"a\":[1]}}", "string")]
        public void Read_Errors(string json, string fragment)
        {
            var e = Assert.ThrowsAny<System.FormatException>(() => BuildingConfigSerializer.FromJson(json));
            Assert.Contains(fragment, e.Message);
            Assert.False(BuildingConfigSerializer.TryFromJson(json, out var c, out var err));
            Assert.Null(c);
            Assert.NotEmpty(err);
        }

        [Fact]
        public void TryFromJson_SyntaxError()
        {
            Assert.False(BuildingConfigSerializer.TryFromJson("{\"id\":", out var c, out var err));
            Assert.Contains("line 1", err);
        }

        [Theory]
        [InlineData("a", true)]
        [InlineData("A-z_09", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("has space", false)]
        [InlineData("dot.name", false)]
        [InlineData("../etc", false)]
        [InlineData("é", false)]
        public void SafeId(string? id, bool ok) => Assert.Equal(ok, BuildingConfigSerializer.IsSafeId(id));

        [Fact]
        public void SafeId_Length()
        {
            Assert.True(BuildingConfigSerializer.IsSafeId(new string('a', 64)));
            Assert.False(BuildingConfigSerializer.IsSafeId(new string('a', 65)));
        }

        [Fact]
        public void Validate_CatchesProblems()
        {
            string Errors(System.Action<BuildingConfig> mutate)
            {
                var c = Sample();
                mutate(c);
                return string.Join(";", BuildingConfigSerializer.Validate(c));
            }
            Assert.Equal("", Errors(_ => { }));
            Assert.Contains("Id", Errors(c => c.Id = "bad id"));
            Assert.Contains("Width", Errors(c => c.Width = 17));
            Assert.Contains("Width", Errors(c => c.Width = 0));
            Assert.Contains("Depth", Errors(c => c.Depth = 13));
            Assert.Contains("cells", Errors(c => c.Cells = new CellFunction[5]));
            Assert.Contains("requires cells", Errors(c => c.Cells = null));
            Assert.Contains("Unknown cell", Errors(c => c.Cells![0] = (CellFunction)77));
            Assert.Contains("Geometry levels", Errors(c => c.GeometryLevels = new[] { 3, 5 }));
            Assert.Contains("Geometry levels", Errors(c => c.GeometryLevels = new[] { 1, 3, 3 }));
            Assert.Contains("Geometry levels", Errors(c => c.GeometryLevels = new[] { 1, 6 }));
            Assert.Contains("Geometry levels", Errors(c => c.GeometryLevels = new[] { 1, 5, 3 }));
            Assert.Contains("Geometry levels", Errors(c => c.GeometryLevels = new int[0]));
            Assert.Contains("Generator version", Errors(c => c.GeneratorVersion = 999));
            Assert.Contains("Name", Errors(c => c.Name = new string('n', 200)));
            Assert.Contains("Unknown zone", Errors(c => c.Zone = (ZoneKind)9));
            Assert.Contains("Style id", Errors(c => c.StyleId = ""));
        }

        [Fact]
        public void CellsString_SupportsFutureValues()
        {
            var cells = new[] { (CellFunction)10, (CellFunction)35, CellFunction.Plaza };
            var s = BuildingConfigSerializer.CellsToString(cells, 3);
            Assert.Equal("az6", s);
            Assert.Equal(cells, BuildingConfigSerializer.CellsFromString(s));
        }

        [Fact]
        public void Upgrade_CurrentVersion_IsIdentity()
        {
            var v = Json.Parse("{\"id\":\"a\"}");
            Assert.Same(v, BuildingConfigSerializer.Upgrade(v, BuildingConfig.CurrentFormatVersion));
        }
    }
}
