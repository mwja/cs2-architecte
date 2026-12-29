using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Placement;

namespace Architecte.Core.Tests.Placement
{
    public class ZoneVariantsTests
    {
        private static ZoneCandidate Z(string name, string theme = "") => new ZoneCandidate(name, theme, VariantPlan.IsBaseZoneName(name));

        // What the game offers for commercial high with the region packs installed (from a real log).
        private static readonly List<ZoneCandidate> CommercialHigh = new List<ZoneCandidate>
        {
            Z("Commercial High"), Z("EU Commercial High", VariantPlan.European), Z("NA Commercial High", VariantPlan.NorthAmerican),
        };

        private static readonly List<ZoneCandidate> ResidentialMedium = new List<ZoneCandidate>
        {
            Z("CCP5 Residential Medium"), Z("EU Residential Medium", VariantPlan.European), Z("EU Residential Medium Row", VariantPlan.European),
            Z("NA Residential Medium", VariantPlan.NorthAmerican), Z("NA Residential Medium Row", VariantPlan.NorthAmerican), Z("Residential Medium"),
        };

        private static readonly List<ZoneCandidate> OfficeHigh = new List<ZoneCandidate> { Z("Office High"), Z("Pack9-OfficeHighZone") };

        [Fact]
        public void PlaceOnly_OneVariantForTheCityTheme()
        {
            Assert.Equal(new[] { "NA Commercial High" }, VariantPlan.Select(CommercialHigh, natural: false, themes: new[] { VariantPlan.NorthAmerican }));
            Assert.Equal(new[] { "EU Residential Medium" }, VariantPlan.Select(ResidentialMedium, natural: false, themes: new[] { VariantPlan.European }));
        }

        [Fact]
        public void PlaceOnly_ThemeUnknown_BothBaseThemes()
        {
            Assert.Equal(new[] { "EU Commercial High", "NA Commercial High" }, VariantPlan.Select(CommercialHigh, natural: false, themes: null));
        }

        [Fact]
        public void PlaceOnly_ThemelessTypes_TheOneBaseZone()
        {
            Assert.Equal(new[] { "Office High" }, VariantPlan.Select(OfficeHigh, natural: false, themes: new[] { VariantPlan.European }));
            Assert.Equal(new[] { "Office High" }, VariantPlan.Select(OfficeHigh, natural: false, themes: null));
        }

        [Fact]
        public void Natural_AllBaseZones_NeverPacksOrMods()
        {
            var r = VariantPlan.Select(ResidentialMedium, natural: true, themes: new[] { VariantPlan.European });
            Assert.Equal(new[] { "EU Residential Medium", "NA Residential Medium", "EU Residential Medium Row", "NA Residential Medium Row" }, r);
            Assert.Equal(new[] { "Office High" }, VariantPlan.Select(OfficeHigh, natural: true, themes: null));
        }

        [Fact]
        public void UsedVariantsAreKept_EvenPackZones()
        {
            var r = VariantPlan.Select(CommercialHigh, natural: false, themes: new[] { VariantPlan.European }, usedZones: new[] { "Commercial High", "NA Commercial High" });
            Assert.Equal(new[] { "EU Commercial High", "NA Commercial High", "Commercial High" }, r);
        }

        [Fact]
        public void PlaceOnly_ExistingDesign_GetsOnlyTheRule_PlusUsed()
        {
            // No first-run window: an existing design gets the rule's variant and what the index recorded, nothing else.
            var r = VariantPlan.Select(CommercialHigh, natural: false, themes: new[] { VariantPlan.European });
            Assert.Equal(new[] { "EU Commercial High" }, r);
        }

        [Fact]
        public void NoBaseZone_StillOneVariant()
        {
            var mod = new List<ZoneCandidate> { Z("Modded Zone B"), Z("Modded Zone A") };
            Assert.Equal(new[] { "Modded Zone A" }, VariantPlan.Select(mod, natural: true, themes: null));
            Assert.Equal(new[] { "Modded Zone A" }, VariantPlan.Select(mod, natural: false, themes: null));
            Assert.Empty(VariantPlan.Select(new List<ZoneCandidate>(), natural: false, themes: null));
        }

        [Fact]
        public void PickForTheme_FallsBack()
        {
            Assert.Equal("EU Commercial High", VariantPlan.PickForTheme(CommercialHigh, "Some Other Theme"));
            Assert.Equal("Office High", VariantPlan.PickForTheme(OfficeHigh, VariantPlan.NorthAmerican));
            Assert.Null(VariantPlan.PickForTheme(null, VariantPlan.European));
        }

        [Fact]
        public void Index_RoundTripsAndTracksChanges()
        {
            var i = new VariantIndex();
            Assert.False(i.Dirty);
            i.AddTheme(VariantPlan.NorthAmerican);
            Assert.True(i.Dirty);
            Assert.True(i.Add("arch_a_NA_Commercial_High"));
            Assert.False(i.Add("arch_a_NA_Commercial_High"));
            i.Add("arch_ab_EU_Commercial_Low");
            var back = VariantIndex.Parse(i.ToText());
            Assert.False(back.Dirty);
            Assert.Equal(new[] { VariantPlan.NorthAmerican }, back.Themes.ToArray());
            Assert.Equal(new[] { "NA_Commercial_High" }, back.UsedZoneSlugs("arch_a"));
            Assert.Equal(new[] { "EU_Commercial_Low" }, back.UsedZoneSlugs("arch_ab"));
            Assert.Empty(back.UsedZoneSlugs("arch_b"));
            Assert.False(back.Add("arch_a_NA_Commercial_High"));
            Assert.False(back.Dirty);
        }

        [Fact]
        public void Index_OlderBuildLines_AreIgnoredAndRewritten()
        {
            // Pre-release builds wrote "legacy-generation=" / "legacy=" lines: ignored, and the index asks to be rewritten.
            var i = VariantIndex.Parse("legacy-generation=1\nlegacy=arch_a\ntheme=European\n# comment\narch_a_EU_Office_High # trailing\n");
            Assert.True(i.Dirty);
            Assert.True(i.Contains("arch_a_EU_Office_High"));
            Assert.Equal(new[] { "arch_a_EU_Office_High" }, i.Variants.ToArray());
            Assert.Equal(new[] { VariantPlan.European }, i.Themes.ToArray());
            var text = i.ToText();
            Assert.DoesNotContain("legacy", text);
            Assert.False(VariantIndex.Parse(text).Dirty);
        }
    }
}
