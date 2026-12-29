using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    /// <summary>Generator v3: <see cref="PlotGrowthPlanner"/> behind <see cref="AutoLayoutGenerator"/>.</summary>
    public class PlotGrowthPlannerTests
    {
        private static readonly ZoneKind[] Zones = (ZoneKind[])Enum.GetValues(typeof(ZoneKind));
        private static readonly Density[] Densities = (Density[])Enum.GetValues(typeof(Density));
        private static string Show(LotLayout l) => AutoLayoutGeneratorTests.Show(l);

        private static BuildingConfig V3(int w, int d, ZoneKind z, Density den, ulong seed, ParkingMode? mode = null)
        {
            var c = new BuildingConfig { Id = "t", Width = w, Depth = d, Zone = z, Density = den, Seed = seed, GeneratorVersion = AutoLayoutGenerator.PlotGrowthVersion };
            if (mode.HasValue) ParkingModes.Set(c, mode.Value);
            return c;
        }

        [Fact]
        public void NewDesigns_UseThePlotGrowthPlanner()
        {
            Assert.Equal(AutoLayoutGenerator.PlotGrowthVersion, BuildingConfig.CurrentGeneratorVersion);
            Assert.Equal(AutoLayoutGenerator.PlotGrowthVersion, new BuildingConfig().GeneratorVersion);
        }

        [Theory]
        [InlineData(ParkingMode.Surface)]
        [InlineData(ParkingMode.Underground)]
        public void EverySize_1x1_To_16x12_ZoneDensity_IsValidWithNoIssues(ParkingMode mode)
        {
            var failures = new List<string>();
            for (var w = 1; w <= LotLayout.MaxWidth; w++)
                for (var d = 1; d <= LotLayout.MaxDepth; d++)
                    foreach (var z in Zones)
                        foreach (var den in Densities)
                            for (ulong s = 0; s < 2; s++)
                            {
                                var seed = DeterministicRandom.Mix(s * 104729 + (ulong)(w * 31 + d));
                                var l = BuildingGenerator.LayoutFor(V3(w, d, z, den, seed, mode));
                                Assert.Equal(w, l.Width);
                                Assert.Equal(d, l.Depth);
                                var issues = LayoutValidator.Validate(l);
                                if (issues.Count > 0 && failures.Count < 10)
                                    failures.Add($"{w}x{d} {z}/{den} {mode} seed {seed}: {Show(l)} -> {string.Join(" | ", issues)}");
                            }
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }

        [Fact]
        public void Deterministic_SameConfigSameLayout_CallerRngUntouched()
        {
            foreach (var z in Zones)
                foreach (var den in Densities)
                    foreach (var (w, d) in new[] { (5, 4), (16, 12), (11, 7) })
                    {
                        var a = AutoLayoutGenerator.GenerateFor(V3(w, d, z, den, 777));
                        var b = AutoLayoutGenerator.GenerateFor(V3(w, d, z, den, 777));
                        Assert.Equal(a.ToArray(), b.ToArray());
                    }
            var rng = new DeterministicRandom(5);
            new AutoLayoutGenerator().Generate(V3(16, 12, ZoneKind.Office, Density.High, 5), rng);
            Assert.Equal(new DeterministicRandom(5).NextULong(), rng.NextULong());
        }

        [Fact]
        public void GoldenLayout_V3_IsStable()
        {
            // If this changes, every saved v3 Auto building regenerates differently: bump GeneratorVersion instead.
            var a = Show(AutoLayoutGenerator.GenerateFor(V3(6, 5, ZoneKind.Residential, Density.High, 42)));
            Assert.True(a == Golden1, a);
            var b = Show(AutoLayoutGenerator.GenerateFor(V3(16, 12, ZoneKind.Commercial, Density.Low, 7, ParkingMode.Surface)));
            Assert.True(b == Golden2, b);
        }

        internal const string Golden1 = "711111/711111/711111/775555/335555";
        internal const string Golden2 = "1111111111111627/1111111111111257/1111111111111257/1111111111111257/1111111111111257/1112222222222557/1112555555555557/7777777777777777/3333333333333337/3333333333333337/7777777777777777/3333333333333333"; // 2026-12-29: big-lot block archetypes (v3 unreleased, golden updated deliberately)

        [Fact]
        public void Underground_PlansNoParkingAndNoDriveways()
        {
            foreach (var z in Zones)
                foreach (var den in Densities)
                    foreach (var (w, d) in new[] { (4, 3), (8, 6), (16, 12), (13, 9) })
                        for (ulong s = 0; s < 4; s++)
                        {
                            var l = BuildingGenerator.LayoutFor(V3(w, d, z, den, s, ParkingMode.Underground));
                            Assert.Equal(0, l.Count(CellFunction.Parking));
                            Assert.Equal(0, l.Count(CellFunction.Road));
                            Assert.Empty(LayoutValidator.Validate(l, ParkingMode.Underground, z));
                        }
        }

        [Fact]
        public void Surface_BigLots_GetParkingServedByDriveways()
        {
            foreach (var z in new[] { ZoneKind.Commercial, ZoneKind.Industrial, ZoneKind.Office })
                foreach (var den in Densities)
                {
                    var withParking = 0;
                    for (ulong s = 0; s < 8; s++)
                    {
                        var l = BuildingGenerator.LayoutFor(V3(16, 12, z, den, s, ParkingMode.Surface));
                        var plan = SiteLanes.Plan(l);
                        Assert.Equal(2 * l.Count(CellFunction.Parking), plan.ParkingSpotCount);
                        if (l.Count(CellFunction.Parking) >= 6) withParking++;
                    }
                    Assert.True(withParking >= 6, $"{z}/{den}: only {withParking}/8 big lots with a parking area");
                }
        }

        [Theory]
        [InlineData(16, 12)]
        [InlineData(12, 8)]
        [InlineData(4, 4)]
        [InlineData(3, 3)]
        public void DifferentSeeds_GiveVariety(int w, int d)
        {
            foreach (var z in Zones)
                foreach (var den in Densities)
                {
                    var distinct = new HashSet<string>();
                    for (ulong s = 1; s <= 20; s++) distinct.Add(Show(AutoLayoutGenerator.GenerateFor(V3(w, d, z, den, s * 1000003))));
                    Assert.True(distinct.Count >= (w * d >= 48 ? 15 : 3), $"{w}x{d} {z}/{den}: only {distinct.Count} distinct layouts");
                }
        }

        [Fact]
        public void BigLots_AreNotOneRectangle_AndKeepOpenSpace()
        {
            // the point of v3: on big lots the building is shaped (wings / several masses), not one slab
            foreach (var z in Zones)
                foreach (var den in Densities)
                {
                    if (z == ZoneKind.Residential && den == Density.Low) continue; // a house may well be a box
                    var shaped = 0;
                    for (ulong s = 0; s < 10; s++)
                    {
                        var l = AutoLayoutGenerator.GenerateFor(V3(16, 12, z, den, s));
                        var built = l.Count(CellFunction.Building);
                        Assert.InRange(built, 4, 16 * 12 * 3 / 4);
                        if (RectangleDecomposer.Decompose(l).Count >= 2) shaped++;
                    }
                    Assert.True(shaped >= 7, $"{z}/{den}: only {shaped}/10 shaped footprints");
                }
        }

        [Fact]
        public void WingZones_HaveNoDarkInteriors()
        {
            foreach (var z in new[] { ZoneKind.Residential, ZoneKind.MixedUse, ZoneKind.Office })
                foreach (var den in new[] { Density.Medium, Density.High })
                    foreach (var (w, d) in new[] { (16, 12), (8, 6), (12, 12), (16, 5) })
                        for (ulong s = 0; s < 6; s++)
                        {
                            var l = AutoLayoutGenerator.GenerateFor(V3(w, d, z, den, s));
                            var max = z == ZoneKind.Office ? AutoLayoutGenerator.LargeLotWingDepth + 1 : AutoLayoutGenerator.LargeLotWingDepth;
                            Assert.True(AutoLayoutGenerator.BuildingDepth(l).Max() <= max, $"{z}/{den} {w}x{d} s{s}: {Show(l)}");
                        }
        }

        [Fact]
        public void PartialManual_V3_KeepsPaintedCells_OnBigLots()
        {
            for (var s = 0; s < 60; s++)
            {
                var r = new DeterministicRandom((ulong)s + 4242);
                int w = r.Range(6, 17), d = r.Range(4, 13);
                var cells = new CellFunction[w * d];
                for (var i = (d + 1) / 2 * w; i < cells.Length; i++)
                    if (r.Chance(0.2f)) cells[i] = (CellFunction)r.Range(2, 7);
                foreach (var z in Zones)
                {
                    var c = V3(w, d, z, Density.Medium, (ulong)s, s % 2 == 0 ? ParkingMode.Surface : ParkingMode.Underground);
                    c.LayoutMode = LayoutMode.Manual;
                    c.Cells = (CellFunction[])cells.Clone();
                    var l = AutoLayoutGenerator.GenerateFor(c);
                    var underground = s % 2 == 1;
                    for (var i = 0; i < cells.Length; i++)
                        if (cells[i] != CellFunction.Empty)
                            Assert.Equal(underground && cells[i] == CellFunction.Parking ? ParkingModes.ReplacementFor(z, i / w) : cells[i], l.ToArray()[i]);
                    Assert.Equal(0, l.Count(CellFunction.Empty));
                    var issues = LayoutValidator.Validate(l);
                    Assert.False(LayoutValidator.HasErrors(issues), $"{w}x{d} {z} painted {Show(new LotLayout(w, d, cells))} -> {Show(l)}: {string.Join(" | ", issues)}");
                }
            }
        }

        [Fact]
        public void BigLots_Housing_EnclosedSpaceIsCourtyards_NotWalledInGardens()
        {
            foreach (var z in new[] { ZoneKind.Residential, ZoneKind.MixedUse, ZoneKind.Office })
                foreach (var den in new[] { Density.Medium, Density.High })
                    foreach (var (w, d) in new[] { (16, 12), (12, 8), (13, 9) })
                        foreach (var mode in new[] { ParkingMode.Surface, ParkingMode.Underground })
                            for (ulong s = 0; s < 6; s++)
                            {
                                var l = BuildingGenerator.LayoutFor(V3(w, d, z, den, s, mode));
                                foreach (var comp in LayoutGrid.Components(l, c => c != CellFunction.Building))
                                {
                                    var edge = comp.Any(i => i < w || i % w == 0 || i % w == w - 1 || i / w == d - 1);
                                    if (edge) continue;
                                    Assert.True(comp.All(i => l.ToArray()[i] == CellFunction.Courtyard), $"{z}/{den} {w}x{d} {mode} s{s}: walled-in garden {Show(l)}");
                                }
                            }
        }

        [Fact]
        public void BigLots_Commercial_HaveLittleEmptyPaving()
        {
            foreach (var den in Densities)
                foreach (var mode in new[] { ParkingMode.Surface, ParkingMode.Underground })
                    for (ulong s = 0; s < 10; s++)
                    {
                        var l = BuildingGenerator.LayoutFor(V3(16, 12, ZoneKind.Commercial, den, s, mode));
                        var n = 16 * 12;
                        Assert.True(l.Count(CellFunction.Walkway) <= n * 15 / 100, $"{den} {mode} s{s}: {l.Count(CellFunction.Walkway)} walkway cells {Show(l)}");
                        Assert.True(l.Count(CellFunction.Plaza) <= 4, $"{den} {mode} s{s}: plaza {Show(l)}");
                        if (mode == ParkingMode.Surface)
                            Assert.True(l.Count(CellFunction.Parking) >= n * (den == Density.High ? 10 : 15) / 100, $"{den} s{s}: only {l.Count(CellFunction.Parking)} bays {Show(l)}");
                    }
        }

        [Fact]
        public void OldVersions_KeepTheTemplatePlanner()
        {
            // same config, v2 vs v3: v2 is the template output (golden in AutoLayoutGeneratorTests / LegacyLayoutGoldenTests)
            var c = V3(5, 4, ZoneKind.Residential, Density.High, 42);
            c.GeneratorVersion = 2;
            Assert.Equal("11111/14441/14441/11111", Show(AutoLayoutGenerator.GenerateFor(c)));
        }
    }
}
