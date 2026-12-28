using System.Linq;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Massing;
using Architecte.Core.Styles;

namespace Architecte.Core.Tests.Styles
{
    public class MassingToggleTests
    {
        private static BuildingConfig Cfg(string style, bool vertical) => new BuildingConfig
        {
            Id = "mt", Name = "T", StyleId = style, Zone = ZoneKind.Residential, Density = Density.High, Width = 6, Depth = 4, Seed = 42,
            StyleOptions = vertical ? new() { [StyleBase.MassingOptionKey] = StyleBase.MassingVertical } : new(),
        };

        [Theory, InlineData("metro-podium"), InlineData("metro-terrace")]
        public void Vertical_HasNoTowersOrSetbacks_AndGrowsByFloors(string style)
        {
            var b = new BuildingGenerator().Generate(Cfg(style, true), new GenerationOptions { IncludeMeshes = false });
            var prevFloors = 0;
            foreach (var lvl in new[] { 1, 3, 5 })
            {
                var m = b.ForLevel(lvl).Massing;
                Assert.DoesNotContain(m.Volumes, v => v.Role == VolumeRole.Tower || v.Role == VolumeRole.Setback); // Crown = rooftop plant boxes, allowed
                Assert.True(b.ForLevel(lvl).Floors >= prevFloors);
                prevFloors = b.ForLevel(lvl).Floors;
            }
            Assert.True(b.ForLevel(5).Floors > b.ForLevel(1).Floors);
        }

        [Theory, InlineData("metro-podium"), InlineData("metro-terrace")]
        public void Stepped_IsTheDefault_AndKeepsSetbacks(string style)
        {
            var b = new BuildingGenerator().Generate(Cfg(style, false), new GenerationOptions { IncludeMeshes = false });
            Assert.Contains(b.ForLevel(5).Massing.Volumes, v => v.Role == VolumeRole.Tower || v.Role == VolumeRole.Setback);
        }

        [Fact]
        public void OptionRoundTripsThroughJson()
        {
            var json = BuildingConfigSerializer.ToJson(Cfg("metro-podium", true));
            Assert.True(StyleBase.IsVertical(BuildingConfigSerializer.FromJson(json)));
        }
    }
}
