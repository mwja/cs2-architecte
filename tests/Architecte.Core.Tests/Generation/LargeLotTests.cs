using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Placement;
using Architecte.Core.Props;
using Architecte.Core.Stats;
using Architecte.Core.Styles;
using Architecte.Core.Tests.Geometry;
using Xunit.Abstractions;
using static Architecte.Core.Tests.Styles.StyleTestKit;

namespace Architecte.Core.Tests.Generation
{
    /// <summary>Lots beyond the vanilla 8x6, up to 16x12 (plopped designs): the whole pipeline at large and odd sizes.</summary>
    public class LargeLotTests
    {
        private readonly ITestOutputHelper _out;
        public LargeLotTests(ITestOutputHelper output) => _out = output;

        public static readonly (int w, int d)[] LargeSizes = { (16, 12), (13, 7), (16, 1), (1, 12), (9, 6), (8, 12) };
        private static readonly ulong[] LargeSeeds = { 1, 42 };

        /// <summary>Generous per-building ceiling (full pipeline incl. LODs and props); typical is 5-60 ms.</summary>
        private const long MaxMillisPerBuilding = 3000;

        private static BuildingConfig Cfg(string style, ZoneKind zone, Density density, int w, int d, ulong seed) => new BuildingConfig
        {
            Id = "big_" + seed, Name = "Big", StyleId = style, Zone = zone, Density = density, Width = w, Depth = d, Seed = seed,
        };

        public static IEnumerable<object[]> Cases()
        {
            foreach (var s in new[] { VanillaStyle.StyleId, MetroPodiumStyle.StyleId, MetroTerraceStyle.StyleId, BrickStyle.StyleId, GlassStyle.StyleId, HaussmannStyle.StyleId, AltbauStyle.StyleId, SwissStyle.StyleId, GeorgianStyle.StyleId })
                foreach (ZoneKind z in System.Enum.GetValues(typeof(ZoneKind)))
                    foreach (Density d in System.Enum.GetValues(typeof(Density)))
                        yield return new object[] { s, z, d };
        }

        [Theory]
        [MemberData(nameof(Cases))]
        public void LargeAndOddSizes_GenerateValidBudgetedBuildings(string style, ZoneKind zone, Density density)
        {
            var gen = new BuildingGenerator();
            long worst = 0, total = 0; var count = 0; var worstTris = 0;
            foreach (var (w, d) in LargeSizes)
                foreach (var seed in LargeSeeds)
                {
                    var ctx = $"{style} {zone} {density} {w}x{d} seed={seed}";
                    var cfg = Cfg(style, zone, density, w, d, seed);
                    Assert.Empty(BuildingConfigSerializer.Validate(cfg));
                    var sw = Stopwatch.StartNew();
                    var b = gen.Generate(cfg);
                    var props = PropPlanner.Plan(b);
                    var massing = Enumerable.Range(1, 5).Select(l => b.ForLevel(l).Massing).ToArray();
                    var basement = BasementParking.PlanFromStats(b.Config, b.Layout, b.Site, b.Stats);
                    var ms = sw.ElapsedMilliseconds;
                    total += ms; count++; if (ms > worst) worst = ms;
                    Assert.True(ms < MaxMillisPerBuilding, $"{ctx}: {ms} ms");

                    // Pure auto layouts pass the validator with no errors and no warnings.
                    Assert.True(b.LayoutIssues.Count == 0, $"{ctx}: {string.Join("; ", b.LayoutIssues.Select(i => i.Message))}");
                    Assert.Equal(w, b.Layout.Width);
                    Assert.Equal(d, b.Layout.Depth);

                    var budget = TriangleBudget(density, w, d);
                    foreach (var g in b.Geometries.Values)
                    {
                        var lod0 = g.Lod0!;
                        lod0.Validate();
                        MeshAssert.InsideLot(lod0, b.Layout.Bounds, MaxHeight(density), ctx);
                        Assert.True(lod0.TriangleCount <= budget, $"{ctx} G{g.GeometryLevel}: {lod0.TriangleCount} > {budget} triangles");
                        if (lod0.TriangleCount > worstTris) worstTris = lod0.TriangleCount;
                        Assert.Equal(3, g.Lods.Count);
                        var prev = lod0.TriangleCount;
                        foreach (var lod in g.Lods)
                        {
                            lod.Validate();
                            Assert.True(lod.TriangleCount <= prev, $"{ctx}: LOD grows");
                            prev = lod.TriangleCount;
                        }
                        Assert.True(g.Lods[2].TriangleCount <= 12, $"{ctx}: LOD3 is one box");
                    }

                    for (var l = 1; l <= 5; l++)
                    {
                        Assert.True(props.ForLevel(l).Count <= PropOptions.Scaled(new PropOptions().MaxPerLot, w, d), ctx);
                        foreach (var p in props.ForLevel(l))
                            Assert.True(p.Position.X >= -0.01f && p.Position.X <= w * 8 + 0.01f && p.Position.Z >= -0.01f && p.Position.Z <= d * 8 + 0.01f,
                                $"{ctx}: prop {p} outside the lot");
                    }
                    Assert.True(props.SegmentsForLevel(5).Count <= BoundaryPlanner.MaxSegmentsFor(w, d), ctx);
                    Assert.Equal(5, basement.Length);
                    foreach (var lvl in basement)
                        foreach (var m in lvl.Markers)
                            Assert.True(m.X > 0 && m.X < w * 8 && m.Z > 0 && m.Z < d * 8, $"{ctx}: basement marker outside the lot");
                    for (var l = 2; l <= 5; l++)
                        Assert.True(b.Stats[l - 1].Households >= b.Stats[l - 2].Households, $"{ctx}: households drop on level-up");
                    Assert.NotNull(massing[4]);
                }
            _out.WriteLine($"{style} {zone} {density}: {count} buildings, mean {total / (double)count:0.0} ms, worst {worst} ms, most LOD0 triangles {worstTris}");
        }

        [Theory]
        [InlineData(ZoneKind.Residential, Density.Medium)]
        [InlineData(ZoneKind.Residential, Density.High)]
        [InlineData(ZoneKind.MixedUse, Density.Low)]
        [InlineData(ZoneKind.MixedUse, Density.High)]
        [InlineData(ZoneKind.Office, Density.Medium)]
        [InlineData(ZoneKind.Office, Density.High)]
        public void LargeAutoLayouts_ArePerimeterBlocksNotSlabs(ZoneKind zone, Density density)
        {
            var wing = zone == ZoneKind.Office ? AutoLayoutGenerator.LargeLotWingDepth + 1 : AutoLayoutGenerator.LargeLotWingDepth;
            foreach (var (w, d) in new[] { (16, 12), (13, 7), (12, 12), (16, 9), (10, 10) })
                for (ulong seed = 1; seed <= 12; seed++)
                {
                    var ctx = $"{zone} {density} {w}x{d} seed={seed}";
                    var layout = AutoLayoutGenerator.GenerateFor(Cfg("vanilla", zone, density, w, d, seed));
                    Assert.Empty(LayoutValidator.Validate(layout));
                    var depth = AutoLayoutGenerator.BuildingDepth(layout);
                    Assert.True(depth.Max() <= wing, $"{ctx}: building cell {depth.Max()} cells from open air");
                    foreach (var g in LayoutGrid.Components(layout, c => c == CellFunction.Courtyard))
                    {
                        var xs = g.Select(i => i % w).ToList(); var zs = g.Select(i => i / w).ToList();
                        Assert.True(xs.Max() - xs.Min() + 1 <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan, $"{ctx}: courtyard too wide");
                        Assert.True(zs.Max() - zs.Min() + 1 <= AutoLayoutGenerator.LargeLotMaxCourtyardSpan, $"{ctx}: courtyard too deep");
                    }
                }
        }

        [Fact]
        public void LargeIndustrialAndCommercial_KeepDeepHalls()
        {
            // Sheds and shops are not hollowed: some seed gives a building cell more than 3 cells from open air.
            foreach (var zone in new[] { ZoneKind.Industrial, ZoneKind.Commercial })
            {
                var deepest = 0;
                for (ulong seed = 1; seed <= 12; seed++)
                    deepest = System.Math.Max(deepest, AutoLayoutGenerator.BuildingDepth(AutoLayoutGenerator.GenerateFor(Cfg("vanilla", zone, Density.Medium, 16, 12, seed))).Max());
                Assert.True(deepest > 3, $"{zone}: deepest {deepest}");
            }
        }

        [Fact]
        public void LargeHouseLot_IsHomesInGardens()
        {
            // v3: a big low-density lot is a row / court of houses or a villa with wings (one connected building),
            // still mostly garden (was: one house of at most 8x4 cells)
            for (ulong seed = 1; seed <= 12; seed++)
            {
                var layout = AutoLayoutGenerator.GenerateFor(Cfg("vanilla", ZoneKind.Residential, Density.Low, 16, 12, seed));
                Assert.Empty(LayoutValidator.Validate(layout));
                var built = layout.Count(CellFunction.Building);
                Assert.InRange(built, 12, 16 * 12 * 35 / 100);
                Assert.Equal(0, layout.Count(CellFunction.Courtyard));
            }
        }

        [Fact]
        public void PaintedCells_OnLargeLots_AreKept()
        {
            // Partial manual 16x12: a painted ring stays as painted; the rest is filled and the result is valid.
            var c = Cfg("vanilla", ZoneKind.Residential, Density.High, 16, 12, 9);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = new CellFunction[16 * 12];
            for (var x = 0; x < 16; x++) c.Cells[x] = CellFunction.Building;
            c.Cells[5 * 16 + 5] = CellFunction.Garden;
            var layout = AutoLayoutGenerator.GenerateFor(c);
            for (var x = 0; x < 16; x++) Assert.Equal(CellFunction.Building, layout[x, 0]);
            Assert.Equal(CellFunction.Garden, layout[5, 5]);
            Assert.False(LayoutValidator.HasErrors(LayoutValidator.Validate(layout)));
        }

        [Fact]
        public void ShareCode_RoundTripsA16x12ManualDesign()
        {
            var c = Cfg("metro-podium", ZoneKind.MixedUse, Density.High, 16, 12, 1234);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = new CellFunction[16 * 12];
            for (var i = 0; i < c.Cells.Length; i++)
                c.Cells[i] = i / 16 < 3 || i % 16 == 0 || i % 16 == 15 || i / 16 == 11 ? CellFunction.Building : (i % 3 == 0 ? CellFunction.Courtyard : CellFunction.Empty);
            var code = ShareCode.Encode(c);
            Assert.StartsWith(ShareCode.Prefix, code);
            var back = ShareCode.Decode(code);
            Assert.Equal(16, back.Width);
            Assert.Equal(12, back.Depth);
            Assert.Equal(c.Cells, back.Cells);
            Assert.Equal(BuildingGeneratorTests.Hash(c), BuildingGeneratorTests.Hash(back));
        }

        [Fact]
        public void Services_At16x12_GenerateWithClampedScaling()
        {
            foreach (var t in ServiceTypes.All)
            {
                var c = new BuildingConfig { Id = "svc_" + t.Id, Name = "Svc", Width = 16, Depth = 12, Seed = 5 };
                BuildingProfile.SetServiceType(c, t);
                Assert.Empty(BuildingConfigSerializer.Validate(c));
                var b = new BuildingGenerator().Generate(c);
                Assert.False(LayoutValidator.HasErrors(b.LayoutIssues), t.Id);
                var r = ServiceScaling.Ratio(t, 16, 12, b.FloorArea, t.TemplateLotWidth, t.TemplateLotDepth);
                Assert.InRange(r, ServiceScaling.MinFor(t), ServiceScaling.MaxRatio);
            }
        }

        [Fact]
        public void Limits()
        {
            Assert.Equal(16, LotLayout.MaxWidth);
            Assert.Equal(12, LotLayout.MaxDepth);
            Assert.False(LotLayout.IsLarge(8, 6));
            Assert.True(LotLayout.IsLarge(9, 1));
            Assert.True(LotLayout.IsLarge(1, 7));
            Assert.Equal(16, LotPicker.MaxLotWidth);
            Assert.Equal(6, LotPicker.MaxLotDepth); // zone blocks stay at most 6 deep
            Assert.Equal(1f, PropOptions.LargeLotScale(8, 6));
            Assert.Equal(1f, PropOptions.LargeLotScale(16, 1));
            Assert.Equal(2f, PropOptions.LargeLotScale(16, 12));
            Assert.Equal(64, BoundaryPlanner.MaxSegmentsFor(8, 6));
            Assert.Equal(128, BoundaryPlanner.MaxSegmentsFor(16, 12));
        }

        [Fact]
        public void WidePodiums_GetARowOfTowers()
        {
            var most = 0;
            var style = StyleRegistry.Default.Get(MetroPodiumStyle.StyleId);
            for (ulong seed = 1; seed <= 16; seed++)
            {
                var cfg = Cfg(MetroPodiumStyle.StyleId, ZoneKind.Office, Density.High, 16, 4, seed);
                var layout = new LotLayout(16, 4);
                for (var i = 0; i < 64; i++) layout[i % 16, i / 16] = CellFunction.Building;
                var m = style.BuildMassing(cfg, layout, LevelProgression.GetEnvelope(ZoneKind.Office, Density.High, 5), new Math.DeterministicRandom(seed));
                most = System.Math.Max(most, m.Volumes.Count(v => v.Role == VolumeRole.Tower));
            }
            Assert.Equal(3, most);
        }
    }
}
