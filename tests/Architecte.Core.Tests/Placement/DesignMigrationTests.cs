using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Placement;

namespace Architecte.Core.Tests.Placement
{
    public class DesignMigrationTests
    {
        [Theory]
        [InlineData(ZoneKind.Commercial, Density.High, ZoneKind.Residential, Density.Medium, true)] // the in-game report
        [InlineData(ZoneKind.Residential, Density.Low, ZoneKind.Residential, Density.Medium, true)]
        [InlineData(ZoneKind.Residential, Density.Medium, ZoneKind.MixedUse, Density.Medium, true)]
        [InlineData(ZoneKind.Commercial, Density.Medium, ZoneKind.Commercial, Density.High, false)] // same zones
        [InlineData(ZoneKind.Commercial, Density.Low, ZoneKind.Commercial, Density.Medium, true)]
        [InlineData(ZoneKind.Office, Density.Low, ZoneKind.Commercial, Density.Low, true)]
        [InlineData(ZoneKind.MixedUse, Density.Low, ZoneKind.MixedUse, Density.High, false)] // every mixed zone
        [InlineData(ZoneKind.Industrial, Density.Low, ZoneKind.Industrial, Density.High, false)]
        public void ChangesVariants_follows_the_zone_matching(ZoneKind fk, Density fd, ZoneKind tk, Density td, bool changes)
        {
            Assert.Equal(changes, DesignMigration.ChangesVariants(fk, fd, tk, td));
        }

        [Fact]
        public void Parses_the_name_from_the_in_game_report()
        {
            var ids = new[] { "arch_24b72f878569", "arch_0e963a48f2be" };
            Assert.True(DesignMigration.TryParseLevelPrefabName("arch_24b72f878569_NA_Commercial_High_L1", ids, out var id, out var variant, out var level));
            Assert.Equal("arch_24b72f878569", id);
            Assert.Equal("arch_24b72f878569_NA_Commercial_High", variant);
            Assert.Equal(1, level);
        }

        [Fact]
        public void Longest_config_id_wins()
        {
            var ids = new[] { "sample", "sample_vanilla_Residential_Low_2x3" };
            Assert.True(DesignMigration.TryParseLevelPrefabName("sample_vanilla_Residential_Low_2x3_EU_Residential_Low_L4", ids, out var id, out _, out var level));
            Assert.Equal("sample_vanilla_Residential_Low_2x3", id);
            Assert.Equal(4, level);
        }

        [Theory]
        [InlineData("arch_24b72f878569_Service")]
        [InlineData("arch_24b72f878569_L1")] // no zone slug
        [InlineData("arch_24b72f878569_EU_Residential_Medium_L6")]
        [InlineData("arch_24b72f878569_EU_Residential_Medium_L")]
        [InlineData("Architecte_Plot_4x5")]
        [InlineData("EU_ResidentialMedium01_L1_2x4")]
        [InlineData("")]
        [InlineData(null)]
        public void Rejects_other_names(string? name)
        {
            Assert.False(DesignMigration.TryParseLevelPrefabName(name, new[] { "arch_24b72f878569" }, out _, out _, out _));
        }

        [Fact]
        public void Unknown_design_is_not_parsed()
        {
            Assert.False(DesignMigration.TryParseLevelPrefabName("arch_ffffffffffff_NA_Commercial_High_L1", new[] { "arch_24b72f878569" }, out _, out _, out _));
        }

        [Theory]
        [InlineData(6, 6, 0f)]
        [InlineData(6, 4, 8f)]   // shallower: centre moves 2 cells' half towards the road
        [InlineData(4, 6, -8f)]
        [InlineData(0, 6, 0f)]
        public void Front_edge_stays(int oldDepth, int newDepth, float expected)
        {
            Assert.Equal(expected, DesignMigration.FrontKeepingOffset(oldDepth, newDepth));
            if (oldDepth > 0) Assert.Equal(oldDepth * 4f, DesignMigration.FrontKeepingOffset(oldDepth, newDepth) + newDepth * 4f); // front = centre + depth*4
        }

        [Fact]
        public void RebuildLot_prefers_the_design_size()
        {
            Assert.Null(DesignMigration.RebuildLot(6, 6, new List<(int, int)>()));
            Assert.Equal((6, 6), DesignMigration.RebuildLot(6, 6, new List<(int, int)> { (4, 4), (6, 6) }));
            Assert.Equal((4, 4), DesignMigration.RebuildLot(6, 6, new List<(int, int)> { (4, 4) }));
        }

        // ---- placed-variant fate (DesignMigrationSystem) ----

        [Fact]
        public void Fate_missing_pack_zone_is_left_alone_never_rebuilt()
        {
            // Heartland Historic Commercial / American Townhomes / AK Industrial with the pack not loaded: the zone
            // doesn't exist in this session, so it can't be judged; the in-game report rebuilt these at L1.
            Assert.Equal(VariantFate.LeaveAlone, DesignMigration.Fate(registered: false, retired: false, zoneMatches: null, newDesignFromSave: false));
        }

        [Fact]
        public void Fate_unregistered_matching_variant_is_registered_with_a_reload()
        {
            // pack / DLC / mod zone loaded, or a base variant the one-variant rule doesn't register (other theme)
            Assert.Equal(VariantFate.Register, DesignMigration.Fate(false, false, true, false));
        }

        [Fact]
        public void Fate_rebuilds_only_when_the_zone_is_known_and_no_longer_matches()
        {
            Assert.Equal(VariantFate.Rebuild, DesignMigration.Fate(false, false, false, false)); // after a restart
            Assert.Equal(VariantFate.Rebuild, DesignMigration.Fate(true, true, false, false));   // retired this session
        }

        [Fact]
        public void Fate_live_variants_are_kept_even_when_marked_retired_but_still_matching()
        {
            Assert.Equal(VariantFate.Keep, DesignMigration.Fate(true, false, true, false));
            Assert.Equal(VariantFate.Keep, DesignMigration.Fate(true, false, false, false)); // live: the registrar decides
            Assert.Equal(VariantFate.Keep, DesignMigration.Fate(true, true, true, false));
            Assert.Equal(VariantFate.Keep, DesignMigration.Fate(true, true, null, false));
        }

        [Fact]
        public void Fate_designs_added_from_the_save_register_their_variant()
        {
            Assert.Equal(VariantFate.Register, DesignMigration.Fate(false, false, null, true));
            Assert.Equal(VariantFate.Register, DesignMigration.Fate(false, false, false, true));
        }

        [Fact]
        public void Fate_never_rebuilds_without_a_known_non_matching_zone()
        {
            foreach (var registered in new[] { false, true })
            foreach (var retired in new[] { false, true })
            foreach (var matches in new bool?[] { null, true })
            foreach (var fromSave in new[] { false, true })
                Assert.NotEqual(VariantFate.Rebuild, DesignMigration.Fate(registered, retired, matches, fromSave));
        }
    }
}
