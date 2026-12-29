using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    public class AutoLayoutGeneratorTests
    {
        private static readonly ZoneKind[] Zones = (ZoneKind[])Enum.GetValues(typeof(ZoneKind));
        private static readonly Density[] Densities = (Density[])Enum.GetValues(typeof(Density));

        internal static BuildingConfig Cfg(int w, int d, ZoneKind z, Density den, ulong seed)
            => new BuildingConfig { Id = "t", Width = w, Depth = d, Zone = z, Density = den, Seed = seed };

        internal static string Show(LotLayout l)
        {
            var rows = new List<string>();
            for (var z = 0; z < l.Depth; z++)
                rows.Add(string.Concat(Enumerable.Range(0, l.Width).Select(x => ((int)l[x, z]).ToString())));
            return string.Join("/", rows);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(3)]
        public void AllSizesZonesDensitiesAndSeeds_AreValidWithNoIssues(int version)
        {
            var gen = new AutoLayoutGenerator();
            var failures = new List<string>();
            for (var w = 1; w <= 8; w++)
                for (var d = 1; d <= 6; d++)
                    foreach (var z in Zones)
                        foreach (var den in Densities)
                            for (ulong s = 0; s < 20; s++)
                            {
                                var seed = DeterministicRandom.Mix(s * 7919 + 1);
                                var cfg = Cfg(w, d, z, den, seed);
                                cfg.GeneratorVersion = version;
                                var layout = gen.Generate(cfg, new DeterministicRandom(seed));
                                Assert.Equal(w, layout.Width);
                                Assert.Equal(d, layout.Depth);
                                var issues = LayoutValidator.Validate(layout);
                                if (issues.Count > 0 && failures.Count < 10)
                                    failures.Add($"{w}x{d} {z}/{den} seed {seed}: {Show(layout)} -> {string.Join(" | ", issues)}");
                            }
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }

        [Fact]
        public void SameConfig_SameLayout()
        {
            var gen = new AutoLayoutGenerator();
            foreach (var z in Zones)
                foreach (var den in Densities)
                {
                    var a = gen.Generate(Cfg(5, 4, z, den, 12345), new DeterministicRandom(12345));
                    var b = gen.Generate(Cfg(5, 4, z, den, 12345), new DeterministicRandom(12345));
                    Assert.Equal(a.ToArray(), b.ToArray());
                    Assert.Equal(a.ToArray(), AutoLayoutGenerator.GenerateFor(Cfg(5, 4, z, den, 12345)).ToArray());
                }
        }

        [Fact]
        public void Generate_DoesNotAdvanceCallerRng()
        {
            var rng = new DeterministicRandom(99);
            new AutoLayoutGenerator().Generate(Cfg(4, 4, ZoneKind.Office, Density.High, 99), rng);
            Assert.Equal(new DeterministicRandom(99).NextULong(), rng.NextULong());
        }

        [Fact]
        public void GoldenLayout_IsStable()
        {
            // If this changes, every saved Auto building regenerates differently: bump GeneratorVersion.
            // Generator v1 (configs saved before road cells) must keep their layouts forever.
            Assert.Equal("11111/14441/14441/11111", Show(AutoLayoutGenerator.GenerateFor(V1(Cfg(5, 4, ZoneKind.Residential, Density.High, 42)))));
            Assert.Equal("1113/1113/1113/3333", Show(AutoLayoutGenerator.GenerateFor(V1(Cfg(4, 4, ZoneKind.Industrial, Density.Low, 0)))));
            Assert.Equal("6166/3113/3113/3333", Show(AutoLayoutGenerator.GenerateFor(V1(Cfg(4, 4, ZoneKind.Office, Density.Low, 2)))));
        }

        private static BuildingConfig V1(BuildingConfig c) { c.GeneratorVersion = 1; return c; }
        private static BuildingConfig V2(BuildingConfig c) { c.GeneratorVersion = 2; return c; }

        [Fact]
        public void GoldenLayout_V2_IsStable()
        {
            // v2: parking is served by road cells (7). Same plans as v1 otherwise.
            Assert.Equal("11111/14441/14441/11111", Show(AutoLayoutGenerator.GenerateFor(V2(Cfg(5, 4, ZoneKind.Residential, Density.High, 42)))));
            Assert.Equal("1117/1113/1112/2222", Show(AutoLayoutGenerator.GenerateFor(V2(Cfg(4, 4, ZoneKind.Industrial, Density.Low, 0)))));
        }

        [Fact]
        public void V2_AutoParking_AlwaysTouchesARoadThatReachesTheStreet()
        {
            var gen = new AutoLayoutGenerator();
            int withRoads = 0, spots = 0;
            for (var w = 1; w <= 8; w++)
                for (var d = 1; d <= 6; d++)
                    foreach (var z in Zones)
                        foreach (var den in Densities)
                            for (ulong s = 0; s < 6; s++)
                            {
                                var l = gen.Generate(Cfg(w, d, z, den, s), new DeterministicRandom(s));
                                if (l.Count(CellFunction.Parking) > 0) Assert.True(l.Count(CellFunction.Road) > 0, Show(l));
                                var plan = SiteLanes.Plan(l);
                                Assert.Equal(2 * l.Count(CellFunction.Parking), plan.ParkingSpotCount);
                                if (plan.HasLanes) withRoads++;
                                spots += plan.ParkingSpotCount;
                            }
            Assert.True(withRoads > 50, $"only {withRoads} auto layouts got driveways");
            Assert.True(spots > 200, $"only {spots} spots");
        }

        [Fact]
        public void V2_PartialManual_ConnectsPaintedRoadToTheStreet()
        {
            // painted: a road cell in the back row with parking beside it; the rest is auto.
            var c = Cfg(4, 4, ZoneKind.Commercial, Density.Low, 5);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = new CellFunction[16];
            c.Cells[3 * 4 + 0] = CellFunction.Road;
            c.Cells[3 * 4 + 1] = CellFunction.Parking;
            var l = new AutoLayoutGenerator().Generate(c, new DeterministicRandom(5));
            var issues = LayoutValidator.Validate(l);
            Assert.False(LayoutValidator.HasErrors(issues), Show(l) + ": " + string.Join(" | ", issues));
            Assert.Equal(CellFunction.Road, l[0, 3]);
            Assert.True(SiteLanes.Plan(l).ParkingSpotCount >= 2);
        }

        [Theory]
        [InlineData(4, 4)]
        [InlineData(6, 5)]
        [InlineData(3, 3)]
        [InlineData(8, 6)]
        public void DifferentSeeds_GiveVariety(int w, int d)
        {
            var gen = new AutoLayoutGenerator();
            foreach (var z in Zones)
                foreach (var den in Densities)
                {
                    var distinct = new HashSet<string>();
                    for (ulong s = 1; s <= 30; s++)
                        distinct.Add(Show(gen.Generate(Cfg(w, d, z, den, s), new DeterministicRandom(s * 1000003))));
                    Assert.True(distinct.Count >= 3, $"{w}x{d} {z}/{den}: only {distinct.Count} distinct layouts");
                }
        }

        [Fact]
        public void LowResidential_IsHouseAtFrontWithGardenBehind()
        {
            for (ulong s = 0; s < 30; s++)
            {
                var l = AutoLayoutGenerator.GenerateFor(Cfg(3, 5, ZoneKind.Residential, Density.Low, s));
                Assert.True(l.Count(CellFunction.Garden) > 0);
                Assert.True(l.Count(CellFunction.Building) <= 9);
                for (var x = 0; x < 3; x++) Assert.NotEqual(CellFunction.Building, l[x, 4]);
            }
        }

        [Fact]
        public void HighResidential_DeepWideLots_SometimesHaveEnclosedCourtyard()
        {
            var found = false;
            for (ulong s = 0; s < 40 && !found; s++)
            {
                var l = AutoLayoutGenerator.GenerateFor(Cfg(6, 6, ZoneKind.Residential, Density.High, s));
                if (l.Count(CellFunction.Courtyard) > 0) found = true;
            }
            Assert.True(found);
        }

        [Fact]
        public void Commercial_HasParkingReachableFromStreet()
        {
            var withParking = 0;
            for (ulong s = 0; s < 30; s++)
            {
                var l = AutoLayoutGenerator.GenerateFor(Cfg(4, 5, ZoneKind.Commercial, Density.Low, s));
                if (l.Count(CellFunction.Parking) > 0) withParking++;
                Assert.DoesNotContain(LayoutValidator.Validate(l), i => i.Kind == LayoutIssueKind.ParkingUnreachable);
            }
            Assert.True(withParking > 20);
        }

        [Fact]
        public void Office_UsuallyHasFrontPlaza()
        {
            var plaza = 0;
            for (ulong s = 0; s < 30; s++)
            {
                var l = AutoLayoutGenerator.GenerateFor(Cfg(4, 4, ZoneKind.Office, Density.High, s));
                for (var x = 0; x < 4; x++) if (l[x, 0] == CellFunction.Plaza) { plaza++; break; }
            }
            Assert.True(plaza >= 25, $"{plaza}");
        }

        [Fact]
        public void Manual_FullyPainted_ReturnedAsIs()
        {
            var cells = new[]
            {
                CellFunction.Garden, CellFunction.Garden,     // invalid on purpose: no building at front
                CellFunction.Building, CellFunction.Parking,
            };
            var c = Cfg(2, 2, ZoneKind.Residential, Density.Low, 1);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = cells;
            var l = new AutoLayoutGenerator().Generate(c, new DeterministicRandom(1));
            Assert.Equal(cells, l.ToArray());
            Assert.True(LayoutValidator.HasErrors(LayoutValidator.Validate(l)));
        }

        [Fact]
        public void Manual_WrongCellCount_Throws()
        {
            var c = Cfg(2, 2, ZoneKind.Residential, Density.Low, 1);
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = new CellFunction[3];
            Assert.Throws<ArgumentException>(() => new AutoLayoutGenerator().Generate(c, new DeterministicRandom(1)));
        }

        [Fact]
        public void Auto_IgnoresCells()
        {
            var c = Cfg(2, 2, ZoneKind.Residential, Density.Low, 5);
            var plain = AutoLayoutGenerator.GenerateFor(c).ToArray();
            c.Cells = new[] { CellFunction.Plaza, CellFunction.Plaza, CellFunction.Plaza, CellFunction.Plaza };
            Assert.Equal(plain, AutoLayoutGenerator.GenerateFor(c).ToArray());
        }

        [Fact]
        public void PartialManual_KeepsPaintedCells_FillsEmpty_AndIsValid()
        {
            var gen = new AutoLayoutGenerator();
            var rngSeeds = 300;
            for (var s = 0; s < rngSeeds; s++)
            {
                var r = new DeterministicRandom((ulong)s + 777);
                int w = r.Range(1, 9), d = r.Range(1, 7);
                var cells = new CellFunction[w * d];
                // Paint random open cells in the back half only. (Painted cells can make the rules impossible,
                // e.g. a ring of painted gardens around the only free front cell; that is reported, not fixed.)
                for (var i = (d + 1) / 2 * w; i < cells.Length; i++)
                    if (r.Chance(0.3f))
                    {
                        cells[i] = (CellFunction)r.Range(2, 7); // Walkway..Plaza
                        // On a 1-wide lot the front building blocks the only column: rear parking is impossible.
                        if (w == 1 && cells[i] == CellFunction.Parking) cells[i] = CellFunction.Garden;
                    }
                foreach (var z in Zones)
                {
                    var c = Cfg(w, d, z, Density.High, (ulong)s);
                    c.LayoutMode = LayoutMode.Manual;
                    c.Cells = cells;
                    var l = gen.Generate(c, new DeterministicRandom((ulong)s));
                    for (var i = 0; i < cells.Length; i++)
                        if (cells[i] != CellFunction.Empty) Assert.Equal(cells[i], l.ToArray()[i]);
                    Assert.Equal(0, l.Count(CellFunction.Empty));
                    var issues = LayoutValidator.Validate(l);
                    Assert.False(LayoutValidator.HasErrors(issues), $"{w}x{d} {z} painted {Show(new LotLayout(w, d, cells))} -> {Show(l)}: {string.Join(" | ", issues)}");
                }
            }
        }

        [Fact]
        public void PartialManual_ConnectsPaintedBuildingToFront()
        {
            // Painted building at the back only; Empty cells elsewhere.
            var l = new LotLayout(3, 4);
            l[1, 3] = CellFunction.Building;
            var filled = new AutoLayoutGenerator().Fill(l, ZoneKind.Residential, Density.Low, new DeterministicRandom(3));
            Assert.False(LayoutValidator.HasErrors(LayoutValidator.Validate(filled)), Show(filled));
            Assert.Equal(CellFunction.Building, filled[1, 3]);
        }

        [Fact]
        public void PartialManual_NullCells_TreatedAsAuto()
        {
            var c = Cfg(3, 3, ZoneKind.Office, Density.Medium, 8);
            var auto = AutoLayoutGenerator.GenerateFor(c).ToArray();
            c.LayoutMode = LayoutMode.Manual;
            c.Cells = null;
            Assert.Equal(auto, AutoLayoutGenerator.GenerateFor(c).ToArray());
        }
    }
}
