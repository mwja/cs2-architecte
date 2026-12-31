using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Export;
using Architecte.Core.Generation;
using Architecte.Core.Styles;
using Architecte.Core.Tests.Geometry;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Generation
{
    /// <summary>The per-design floor range (BuildingConfig.MinFloors / MaxFloors → L1..L5 floors).</summary>
    public class FloorRangeTests
    {
        private static readonly string[] Styles = { VanillaStyle.StyleId, MetroPodiumStyle.StyleId, MetroTerraceStyle.StyleId, BrickStyle.StyleId, GlassStyle.StyleId, HaussmannStyle.StyleId, AltbauStyle.StyleId, SwissStyle.StyleId, GeorgianStyle.StyleId };

        private static BuildingConfig Cfg(string style, ZoneKind zone, Density density, int w, int d, ulong seed, int min = 0, int max = 0) => new BuildingConfig
        {
            Id = "floors_" + seed, Name = "Floors", StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
            MinFloors = min, MaxFloors = max,
        };

        // ------------------------------------------------------------ interpolation

        [Theory]
        [InlineData(2, 6, new[] { 2, 3, 4, 5, 6 })]
        [InlineData(3, 4, new[] { 3, 3, 4, 4, 4 })]
        [InlineData(5, 5, new[] { 5, 5, 5, 5, 5 })]
        [InlineData(1, 2, new[] { 1, 1, 2, 2, 2 })]
        [InlineData(6, 30, new[] { 6, 12, 18, 24, 30 })]
        [InlineData(4, 11, new[] { 4, 6, 8, 9, 11 })]
        public void ForGeometryLevel_MinAtL1_MaxAtL5_RoundedHalfUp(int min, int max, int[] expected)
        {
            for (var gl = 1; gl <= 5; gl++) Assert.Equal(expected[gl - 1], FloorRange.ForGeometryLevel(min, max, gl));
        }

        [Fact]
        public void ForGeometryLevel_IsMonotonicAndInsideTheRange()
        {
            for (var min = 1; min <= 40; min++)
                for (var max = min; max <= 40; max++)
                {
                    var prev = 0;
                    for (var gl = 1; gl <= 5; gl++)
                    {
                        var f = FloorRange.ForGeometryLevel(min, max, gl);
                        Assert.InRange(f, min, max);
                        Assert.True(f >= prev, $"{min}-{max} GL{gl}");
                        prev = f;
                    }
                    Assert.Equal(min, FloorRange.ForGeometryLevel(min, max, 1));
                    Assert.Equal(max, FloorRange.ForGeometryLevel(min, max, 5));
                }
        }

        [Fact]
        public void PerLevel_FollowsGeometryLevels()
        {
            Assert.Equal(new[] { 2, 2, 4, 4, 6 }, FloorRange.PerLevel(2, 6)); // default 1,3,5: L2 = L1, L4 = L3
            Assert.Equal(new[] { 2, 3, 4, 5, 6 }, FloorRange.PerLevel(2, 6, new[] { 1, 2, 3, 4, 5 }));
            Assert.Equal(new[] { 2, 2, 2, 2, 2 }, FloorRange.PerLevel(2, 6, new[] { 1 }));
        }

        // ------------------------------------------------------------ validation

        [Fact]
        public void Validate_AcceptsAutoAndInRangeValues()
        {
            Assert.Empty(BuildingConfigSerializer.Validate(Cfg("vanilla", ZoneKind.Residential, Density.Medium, 4, 4, 1)));
            Assert.Empty(BuildingConfigSerializer.Validate(Cfg("vanilla", ZoneKind.Residential, Density.Medium, 4, 4, 1, 3, 8)));
            Assert.Empty(BuildingConfigSerializer.Validate(Cfg("vanilla", ZoneKind.Residential, Density.High, 4, 4, 1, 1, FloorRange.Cap(ZoneKind.Residential, Density.High))));
        }

        [Theory]
        [InlineData(ZoneKind.Residential, Density.Medium, 5, 3)]   // max < min
        [InlineData(ZoneKind.Residential, Density.Medium, 0, 5)]   // half set
        [InlineData(ZoneKind.Residential, Density.Medium, 3, 0)]
        [InlineData(ZoneKind.Residential, Density.Medium, -1, 4)]
        [InlineData(ZoneKind.Residential, Density.Low, 1, 6)]      // over the low-density cap
        [InlineData(ZoneKind.Office, Density.Medium, 2, 16)]
        [InlineData(ZoneKind.Residential, Density.High, 10, 41)]
        [InlineData(ZoneKind.Industrial, Density.High, 1, 4)]      // sheds stay at most 3 storeys
        public void Validate_RejectsBadRanges(ZoneKind zone, Density density, int min, int max)
        {
            var errors = BuildingConfigSerializer.Validate(Cfg("vanilla", zone, density, 4, 4, 1, min, max));
            Assert.Single(errors);
            Assert.Contains("loor", errors[0]);
        }

        [Fact]
        public void Caps_GrowWithDensity_AndCoverTheAutomaticTable()
        {
            foreach (ZoneKind z in System.Enum.GetValues(typeof(ZoneKind)))
            {
                Assert.True(FloorRange.Cap(z, Density.Low) <= FloorRange.Cap(z, Density.Medium));
                Assert.True(FloorRange.Cap(z, Density.Medium) <= FloorRange.Cap(z, Density.High));
                foreach (Density d in System.Enum.GetValues(typeof(Density)))
                {
                    // Every automatic pick must be reachable with the steppers (industrial: the styles cap at 3).
                    var auto = LevelProgression.GetEnvelope(z, d, 5).MaxFloors;
                    Assert.True(System.Math.Min(auto, z == ZoneKind.Industrial ? 3 : int.MaxValue) <= FloorRange.Cap(z, d), $"{z} {d}");
                }
            }
        }

        [Fact]
        public void Clamp_FitsTheRangeToANewDensity()
        {
            var c = Cfg("vanilla", ZoneKind.Residential, Density.High, 4, 4, 1, 12, 30);
            c.Density = Density.Low;
            FloorRange.Clamp(c);
            Assert.Equal(5, c.MaxFloors);
            Assert.Equal(5, c.MinFloors);
            Assert.Empty(BuildingConfigSerializer.Validate(c));
            c.MinFloors = 0;
            FloorRange.Clamp(c);
            Assert.Equal(0, c.MaxFloors); // half-set → automatic
        }

        // ------------------------------------------------------------ serialization

        [Fact]
        public void Json_AutoDesignsOmitTheRange_AndOldFilesLoadAsAuto()
        {
            var auto = Cfg("vanilla", ZoneKind.Residential, Density.Medium, 4, 4, 7);
            var json = BuildingConfigSerializer.ToJson(auto, pretty: false);
            Assert.DoesNotContain("minFloors", json);
            Assert.DoesNotContain("maxFloors", json);
            var back = BuildingConfigSerializer.FromJson(json);
            Assert.Equal(0, back.MinFloors);
            Assert.Equal(0, back.MaxFloors);
            Assert.False(FloorRange.IsSet(back));
        }

        [Fact]
        public void Json_AndShareCode_RoundTripTheRange()
        {
            var c = Cfg("metro-podium", ZoneKind.MixedUse, Density.High, 6, 5, 99, 4, 22);
            var json = BuildingConfigSerializer.ToJson(c);
            Assert.Contains("\"minFloors\": 4", json);
            Assert.Contains("\"maxFloors\": 22", json);
            var back = BuildingConfigSerializer.FromJson(json);
            Assert.Equal(4, back.MinFloors);
            Assert.Equal(22, back.MaxFloors);
            Assert.Equal(json, BuildingConfigSerializer.ToJson(back));

            var code = ShareCode.Encode(c);
            var decoded = ShareCode.Decode(code);
            Assert.Equal(4, decoded.MinFloors);
            Assert.Equal(22, decoded.MaxFloors);
            Assert.Equal(json, BuildingConfigSerializer.ToJson(decoded));

            var clone = c.Clone();
            Assert.Equal(4, clone.MinFloors);
            Assert.Equal(22, clone.MaxFloors);
        }

        [Fact]
        public void ShareCode_FromBeforeTheSetting_StillDecodes()
        {
            // An ARCH1 code as older versions wrote it (no floor members).
            var old = Cfg("vanilla", ZoneKind.Commercial, Density.Low, 3, 3, 5);
            var code = ShareCode.Encode(old);
            Assert.True(ShareCode.TryDecode(code, out var c, out var err), err);
            Assert.Equal(0, c!.MinFloors);
            Assert.Equal(0, c.MaxFloors);
        }

        [Fact]
        public void TryFromJson_RejectsAnOutOfRangeFile()
        {
            var json = "{\"id\":\"x\",\"width\":2,\"depth\":2,\"zone\":\"Residential\",\"density\":\"Low\",\"minFloors\":2,\"maxFloors\":9}";
            Assert.False(BuildingConfigSerializer.TryFromJson(json, out _, out var error));
            Assert.Contains("at most 5", error);
        }

        // ------------------------------------------------------------ generation

        [Fact]
        public void AutoDesigns_AreUnchangedByTheSetting()
        {
            // 0/0 must take exactly the old path: same OBJ as a config that never heard of the range.
            var gen = new BuildingGenerator();
            foreach (var style in Styles)
            {
                var a = gen.Generate(Cfg(style, ZoneKind.Residential, Density.High, 5, 4, 11), new GenerationOptions { IncludeLods = false });
                var json = BuildingConfigSerializer.ToJson(Cfg(style, ZoneKind.Residential, Density.High, 5, 4, 11));
                var b = gen.Generate(BuildingConfigSerializer.FromJson(json), new GenerationOptions { IncludeLods = false });
                foreach (var gl in a.Geometries.Keys)
                    Assert.Equal(ObjWriter.WriteObj(a.Geometries[gl].Lod0!, "b"), ObjWriter.WriteObj(b.Geometries[gl].Lod0!, "b"));
                Assert.All(a.Envelopes, e => Assert.False(e.FloorsPinned));
            }
        }

        public static IEnumerable<object[]> GrowableCases()
        {
            foreach (var s in Styles)
                foreach (ZoneKind z in System.Enum.GetValues(typeof(ZoneKind)))
                    foreach (Density d in System.Enum.GetValues(typeof(Density)))
                        yield return new object[] { s, z, d };
        }

        [Theory]
        [MemberData(nameof(GrowableCases))]
        public void Range_DrivesTheFloorsOfEveryLevel(string style, ZoneKind zone, Density density)
        {
            var gen = new BuildingGenerator();
            var cap = FloorRange.Cap(zone, density);
            var ranges = new[] { (1, 1), (1, cap), (System.Math.Max(1, cap / 2), cap), (cap, cap), (System.Math.Min(2, cap), System.Math.Min(4, cap)) };
            foreach (var (w, d) in new[] { (2, 2), (4, 3), (8, 6), (12, 10) })
                foreach (var (min, max) in ranges)
                {
                    var ctx = $"{style} {zone} {density} {w}x{d} {min}-{max}";
                    var cfg = Cfg(style, zone, density, w, d, 3, min, max);
                    Assert.Empty(BuildingConfigSerializer.Validate(cfg));
                    var b = gen.Generate(cfg, new GenerationOptions { IncludeLods = false });
                    var expected = FloorRange.PerLevel(min, max, cfg.GeometryLevels);
                    Assert.Equal(expected, b.TargetFloors);
                    float prevH = 0; var prevHh = 0;
                    for (var l = 1; l <= 5; l++)
                    {
                        var g = b.ForLevel(l);
                        Assert.True(b.Envelopes[l - 1].FloorsPinned, ctx);
                        // The tallest stack has exactly the asked floors (ground floor and podium included).
                        Assert.True(g.Floors == expected[l - 1], $"{ctx} L{l}: {g.Floors} floors, wanted {expected[l - 1]}");
                        // Occupied height (roof plant may move or drop out as upper tiers step back).
                        var h = g.Massing.Volumes.Where(v => v.Floors > 0).Max(v => v.TopY);
                        Assert.True(h >= prevH - 1e-3f, $"{ctx} L{l}: lower than the level before");
                        Assert.True(b.Stats[l - 1].Households >= prevHh, $"{ctx} L{l}: households drop");
                        prevH = h; prevHh = b.Stats[l - 1].Households;
                    }
                }
        }

        [Theory]
        [MemberData(nameof(GrowableCases))]
        public void MaxRange_StaysInsideTheTriangleBudget(string style, ZoneKind zone, Density density)
        {
            var gen = new BuildingGenerator();
            var cap = FloorRange.Cap(zone, density);
            foreach (var (w, d) in new[] { (2, 2), (4, 6), (8, 6), (13, 7), (16, 12) })
                foreach (var seed in new ulong[] { 1, 42 })
                {
                    var ctx = $"{style} {zone} {density} {w}x{d} seed={seed} 1-{cap}";
                    var b = gen.Generate(Cfg(style, zone, density, w, d, seed, 1, cap));
                    var budget = TriangleBudget(density, w, d);
                    foreach (var g in b.Geometries.Values)
                    {
                        var lod0 = g.Lod0!;
                        lod0.Validate();
                        MeshAssert.InsideLot(lod0, b.Layout.Bounds, 200f, ctx);
                        Assert.True(lod0.TriangleCount <= budget, $"{ctx} G{g.GeometryLevel}: {lod0.TriangleCount} > {budget} triangles");
                        var prev = lod0.TriangleCount;
                        foreach (var lod in g.Lods) { lod.Validate(); Assert.True(lod.TriangleCount <= prev, $"{ctx}: LOD grows"); prev = lod.TriangleCount; }
                    }
                }
        }

        [Fact]
        public void ServiceDesigns_IgnoreAGrowableRange()
        {
            // Services pin ONE floor count (min = max, ServiceFloorsAndFleetTests); a leftover range stays automatic.
            var c = Cfg("vanilla", ZoneKind.Residential, Density.High, 4, 4, 1, 10, 30);
            BuildingProfile.SetServiceType(c, ServiceTypes.ById("police")!);
            c.MinFloors = 10; c.MaxFloors = 30; // a range, out of range for the appearance zone: ignored, not an error
            Assert.Empty(BuildingConfigSerializer.Validate(c));
            var b = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
            Assert.All(b.Envelopes, e => Assert.False(e.FloorsPinned));
        }
    }
}
