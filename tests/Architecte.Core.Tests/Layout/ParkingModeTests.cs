using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;
using Architecte.Core.Stats;

namespace Architecte.Core.Tests.Layout
{
    public class ParkingModeTests
    {
        private static readonly ZoneKind[] Zones = { ZoneKind.Residential, ZoneKind.Commercial, ZoneKind.Office, ZoneKind.Industrial, ZoneKind.MixedUse };
        private static readonly Density[] Densities = { Density.Low, Density.Medium, Density.High };
        private static readonly int[] Per1 = { 1, 1, 1, 1, 1 };

        private static LotLayout L(string s) => LayoutValidatorTests.L(s);
        private static string Show(LotLayout l) => AutoLayoutGeneratorTests.Show(l);

        private static BuildingConfig Manual(ZoneKind zone, Density density, string cells, int? legacySetting = null)
        {
            var l = L(cells);
            var c = new BuildingConfig { Id = "t", Name = "t", Zone = zone, Density = density, Width = l.Width, Depth = l.Depth, LayoutMode = LayoutMode.Manual, Cells = l.ToArray() };
            if (legacySetting.HasValue) BasementParking.SetSetting(c, legacySetting.Value);
            return c;
        }

        private static BuildingConfig Auto(int w, int d, ZoneKind z, Density den, ulong seed)
            => new BuildingConfig { Id = "t", Name = "t", Width = w, Depth = d, Zone = z, Density = den, Seed = seed };

        private static BuildingStats[] Stats(int hh, int jobs)
            => Enumerable.Range(1, 5).Select(i => new BuildingStats { Level = i, Households = hh * i, Jobs = jobs * i, SpaceMultiplier = 1f }).ToArray();

        /// <summary>The basement level count before the Surface/Underground choice existed (copied rule).</summary>
        private static int OldLevels(BuildingConfig c, LotLayout layout, SitePlan site, BuildingStats[] st)
        {
            var s = BasementParking.GetSetting(c);
            var per = BasementParking.SpacesPerLevel(layout);
            if (s == BasementParking.Off || per <= 0) return 0;
            if (s > 0) return s;
            var maxNeed = st.Max(x => BasementParking.TargetSpaces(c.Zone, c.Density, x.Households, x.Jobs) - site.ParkingSpotCount);
            if (!BasementParking.AutoEnabled(c) || maxNeed <= 0) return 0;
            return System.Math.Min(BasementParking.MaxLevels, System.Math.Max(1, (maxNeed + per - 1) / per));
        }

        // ------------------------------------------------------------------ legacy mapping

        [Fact]
        public void Legacy_Off_IsSurface()
        {
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Residential, Density.High, "111/111", BasementParking.Off)));
        }

        [Fact]
        public void Legacy_ParkingCells_AreSurface_WhateverTheBasementSetting()
        {
            // Auto basement + surface lot: Surface, so copies in the city keep their lots.
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Residential, Density.High, "171/131/111")));
            // Explicit levels + surface lot: also Surface (the visible lot wins over the invisible garage).
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Office, Density.High, "171/131/111", 2)));
        }

        [Fact]
        public void Legacy_ExplicitLevels_NoParkingCells_IsUndergroundWithThatCount()
        {
            var c = Manual(ZoneKind.Industrial, Density.Low, "111/555", 2); // explicit beats the old Auto zone rule
            Assert.Equal(ParkingMode.Underground, ParkingModes.Resolve(c));
            Assert.Equal(2, ParkingModes.LevelsSetting(c, ParkingMode.Underground));
            var plan = BasementParking.Plan(c, L("111/555"), SitePlan.Empty, Stats(0, 40), Per1);
            Assert.Equal(2, plan[0].BasementLevels);
        }

        [Fact]
        public void Legacy_Auto_NoParkingCells_FollowsOldAutoRule()
        {
            Assert.Equal(ParkingMode.Underground, ParkingModes.Resolve(Manual(ZoneKind.Residential, Density.High, "111/111/555")));
            Assert.Equal(ParkingMode.Underground, ParkingModes.Resolve(Manual(ZoneKind.Commercial, Density.Low, "11/55")));
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Residential, Density.Low, "111/555")));
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Industrial, Density.High, "111/222")));
            Assert.Equal(ParkingMode.Surface, ParkingModes.Resolve(Manual(ZoneKind.Residential, Density.High, "1/5/5"))); // 1 wide lot
        }

        [Fact]
        public void UnknownStoredValue_FallsBackToLegacy()
        {
            var c = Manual(ZoneKind.Residential, Density.High, "111/111/555");
            c.StyleOptions[ParkingModes.OptionKey] = "rooftop";
            Assert.Null(ParkingModes.GetExplicit(c));
            Assert.Equal(ParkingMode.Underground, ParkingModes.Resolve(c));
        }

        [Fact]
        public void Legacy_AutoLayout_ResolvedFromTheGeneratedLayout_AndRegeneratesAsBefore()
        {
            // For every legacy auto-layout design: the layout is unchanged by the mapping, the resolved mode is Underground
            // only without Parking cells, and the basement level count is the old one unless the design had both.
            var gen = new BuildingGenerator();
            var underground = 0;
            var surface = 0;
            foreach (var z in Zones)
                foreach (var den in Densities)
                    foreach (var (w, d) in new[] { (1, 2), (2, 2), (3, 3), (4, 4), (6, 4) })
                        for (ulong s = 0; s < 6; s++)
                            foreach (var setting in new[] { BasementParking.Auto, BasementParking.Off, 2 })
                            {
                                var c = Auto(w, d, z, den, DeterministicRandom.Mix(s + 101));
                                BasementParking.SetSetting(c, setting);
                                var g = gen.Generate(c, new GenerationOptions { IncludeMeshes = false });
                                var mode = ParkingModes.Resolve(c);
                                Assert.Equal(mode, ParkingModes.Resolve(c, g.Layout));
                                var hasP = g.Layout.Count(CellFunction.Parking) > 0;
                                if (mode == ParkingMode.Underground) { Assert.False(hasP); underground++; } else surface++;

                                // Materialise the mapping (what saving the design in the editor does): same layout, same plan.
                                var m = BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c));
                                ParkingModes.Set(m, mode, ParkingModes.LevelsSetting(c, mode));
                                var g2 = gen.Generate(m, new GenerationOptions { IncludeMeshes = false });
                                Assert.Equal(Show(g.Layout), Show(g2.Layout));

                                var plan = BasementParking.PlanFromStats(c, g.Layout, g.Site, g.Stats);
                                var plan2 = BasementParking.PlanFromStats(m, g2.Layout, g2.Site, g2.Stats);
                                Assert.Equal(plan[0].BasementLevels, plan2[0].BasementLevels);
                                for (var i = 0; i < 5; i++) Assert.Equal(plan[i].Capacity, plan2[i].Capacity);
                                var old = OldLevels(c, g.Layout, g.Site, g.Stats);
                                if (!hasP || old == 0) Assert.Equal(old, plan[0].BasementLevels);
                                else Assert.Equal(0, plan[0].BasementLevels); // had both: now Surface (documented)
                            }
            Assert.True(underground > 0 && surface > 0);
        }

        // ------------------------------------------------------------------ defaults and storage

        [Fact]
        public void Defaults_ByZoneAndDensity()
        {
            Assert.Equal(ParkingMode.Underground, ParkingModes.DefaultFor(ZoneKind.Residential, Density.Medium));
            Assert.Equal(ParkingMode.Underground, ParkingModes.DefaultFor(ZoneKind.Residential, Density.High));
            Assert.Equal(ParkingMode.Underground, ParkingModes.DefaultFor(ZoneKind.MixedUse, Density.Medium));
            Assert.Equal(ParkingMode.Underground, ParkingModes.DefaultFor(ZoneKind.Office, Density.High));
            Assert.Equal(ParkingMode.Surface, ParkingModes.DefaultFor(ZoneKind.Residential, Density.Low));
            Assert.Equal(ParkingMode.Surface, ParkingModes.DefaultFor(ZoneKind.Office, Density.Low));
            Assert.Equal(ParkingMode.Surface, ParkingModes.DefaultFor(ZoneKind.Commercial, Density.High));
            Assert.Equal(ParkingMode.Surface, ParkingModes.DefaultFor(ZoneKind.Industrial, Density.Medium));
        }

        [Fact]
        public void Set_WritesBothKeys_AndRoundTripsThroughJsonAndShareCode()
        {
            var c = Manual(ZoneKind.Residential, Density.High, "111/555");
            ParkingModes.Set(c, ParkingMode.Surface);
            Assert.Equal("surface", c.StyleOptions[ParkingModes.OptionKey]);
            Assert.Equal("off", c.StyleOptions[BasementParking.OptionKey]); // older mod versions: no basement either

            foreach (var (mode, levels) in new[] { (ParkingMode.Surface, 0), (ParkingMode.Underground, BasementParking.Auto), (ParkingMode.Underground, 1), (ParkingMode.Underground, 3) })
            {
                ParkingModes.Set(c, mode, levels);
                foreach (var back in new[] { BuildingConfigSerializer.FromJson(BuildingConfigSerializer.ToJson(c)), ShareCode.Decode(ShareCode.Encode(c)) })
                {
                    Assert.Equal(mode, ParkingModes.GetExplicit(back));
                    Assert.Equal(mode, ParkingModes.Resolve(back));
                    Assert.Equal(mode == ParkingMode.Surface ? BasementParking.Off : levels, ParkingModes.LevelsSetting(back, mode));
                }
            }
            ParkingModes.Set(c, ParkingMode.Underground, BasementParking.Off); // Off is not a level count: Auto
            Assert.False(c.StyleOptions.ContainsKey(BasementParking.OptionKey));
        }

        // ------------------------------------------------------------------ conversion

        [Fact]
        public void ConvertForUnderground_ParkingAndDeepRoads_BecomeOpenSpace_FrontRoadStays()
        {
            // Rows from the street (z = 0) back.
            var cells = L("1371/1373/1335").ToArray();
            Assert.Equal("1271/1555/1555", Show(new LotLayout(4, 3, ParkingModes.ConvertForUnderground(cells, 4, ZoneKind.Residential))));
            Assert.Equal("1271/1222/1225", Show(new LotLayout(4, 3, ParkingModes.ConvertForUnderground(cells, 4, ZoneKind.Commercial))));
            Assert.Equal("1271/1222/1225", Show(new LotLayout(4, 3, ParkingModes.ConvertForUnderground(cells, 4, ZoneKind.Industrial))));
            var withAuto = L("1300/1700").ToArray(); // auto cells untouched
            Assert.Equal("1200/1500", Show(new LotLayout(4, 2, ParkingModes.ConvertForUnderground(withAuto, 4, ZoneKind.Residential))));
        }

        [Fact]
        public void ConvertedDraft_IsValid_AndHasNoParkingIssues()
        {
            var cells = ParkingModes.ConvertForUnderground(L("1373/1333/1111").ToArray(), 4, ZoneKind.Office);
            var issues = LayoutValidator.Validate(4, 3, cells);
            Assert.Empty(issues);
        }

        // ------------------------------------------------------------------ auto layout

        [Fact]
        public void AutoLayout_Underground_NoParking_SameBuilding_ValidWithNoIssues()
        {
            // Generator v2: the underground plan is the surface plan minus its parking (same building).
            // (v3 plans the lot without parking from the start: PlotGrowthPlannerTests.Underground_*.)
            var failures = new List<string>();
            var sawParking = 0;
            for (var w = 1; w <= 8; w++)
                for (var d = 1; d <= 6; d++)
                    foreach (var z in Zones)
                        foreach (var den in Densities)
                            for (ulong s = 0; s < 8; s++)
                            {
                                var seed = DeterministicRandom.Mix(s * 7919 + 3);
                                var legacy = Auto(w, d, z, den, seed);
                                legacy.GeneratorVersion = 2;
                                var surface = Auto(w, d, z, den, seed);
                                surface.GeneratorVersion = 2;
                                ParkingModes.Set(surface, ParkingMode.Surface);
                                var under = Auto(w, d, z, den, seed);
                                under.GeneratorVersion = 2;
                                ParkingModes.Set(under, ParkingMode.Underground);
                                var lLegacy = BuildingGenerator.LayoutFor(legacy);
                                var lSurface = BuildingGenerator.LayoutFor(surface);
                                var lUnder = BuildingGenerator.LayoutFor(under);
                                Assert.Equal(Show(lLegacy), Show(lSurface)); // Surface = today's behaviour
                                if (lSurface.Count(CellFunction.Parking) > 0) sawParking++;
                                Assert.Equal(0, lUnder.Count(CellFunction.Parking));
                                for (var i = 0; i < w * d; i++)
                                    Assert.Equal(lSurface[i % w, i / w] == CellFunction.Building, lUnder[i % w, i / w] == CellFunction.Building);
                                var issues = LayoutValidator.Validate(lUnder);
                                if (issues.Count > 0 && failures.Count < 10)
                                    failures.Add($"{w}x{d} {z}/{den} seed {seed}: {Show(lUnder)} -> {string.Join(" | ", issues)}");
                            }
            Assert.True(sawParking > 50);
            Assert.True(failures.Count == 0, string.Join("\n", failures));
        }

        [Fact]
        public void AutoLayout_UndergroundPartialManual_PaintedParkingTreatedAsOpenSpace()
        {
            var c = Manual(ZoneKind.Commercial, Density.Low, "0000/0033/0000");
            ParkingModes.Set(c, ParkingMode.Underground);
            var l = BuildingGenerator.LayoutFor(c);
            Assert.Equal(0, l.Count(CellFunction.Parking));
            Assert.Equal(0, l.Count(CellFunction.Road)); // no parking, so no driveway either
            Assert.False(LayoutValidator.HasErrors(LayoutValidator.Validate(l)), Show(l));
        }

        // ------------------------------------------------------------------ validator / generator

        [Fact]
        public void Validator_Underground_NoSurfaceParkingRules_OneWarningForParkingCells()
        {
            // Parking without a road behind the building: Surface errors / warns about it, Underground only says it's ignored.
            var layout = L("111/131/111");
            Assert.Contains(LayoutValidator.Validate(layout, ParkingMode.Surface, ZoneKind.Residential), i => i.Kind == LayoutIssueKind.ParkingUnreachable);
            var under = LayoutValidator.Validate(layout, ParkingMode.Underground, ZoneKind.Residential);
            Assert.Equal(new[] { LayoutIssueKind.ParkingIgnoredUnderground }, under.Select(i => i.Kind).ToArray());
            Assert.Equal(LayoutIssueSeverity.Warning, under[0].Severity);
            Assert.Equal((1, 1), (under[0].CellX, under[0].CellZ));

            Assert.Contains(LayoutValidator.Validate(L("13/55"), ParkingMode.Surface, ZoneKind.Office), i => i.Kind == LayoutIssueKind.ParkingWithoutRoad);
            Assert.Empty(LayoutValidator.Validate(L("15/55"), ParkingMode.Underground, ZoneKind.Office)); // nothing about missing parking
        }

        [Fact]
        public void Generator_UndergroundWithPaintedParking_BuildsOpenSpace_WarnsAndHasBasement()
        {
            var c = Manual(ZoneKind.Residential, Density.High, "1711/1311/1111");
            ParkingModes.Set(c, ParkingMode.Underground);
            var g = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
            Assert.Equal("1711/1511/1111", Show(g.Layout)); // the front Road cell stays (garage ramp)
            Assert.Equal(0, g.ParkingSpots);
            Assert.Contains(g.LayoutIssues, i => i.Kind == LayoutIssueKind.ParkingIgnoredUnderground && i.Severity == LayoutIssueSeverity.Warning);
            var plan = BasementParking.PlanFromStats(c, g.Layout, g.Site, g.Stats);
            Assert.True(plan[0].BasementLevels > 0);
            Assert.True(plan[4].Capacity > 0);

            ParkingModes.Set(c, ParkingMode.Surface);
            var s = new BuildingGenerator().Generate(c, new GenerationOptions { IncludeMeshes = false });
            Assert.Equal("1711/1311/1111", Show(s.Layout));
            Assert.True(s.ParkingSpots > 0);
            Assert.DoesNotContain(s.LayoutIssues, i => i.Kind == LayoutIssueKind.ParkingIgnoredUnderground);
            Assert.All(BasementParking.PlanFromStats(c, s.Layout, s.Site, s.Stats), p => Assert.Equal(0, p.MarkerCount));
        }
    }
}
