using System;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests.Layout
{
    /// <summary>Generator v1/v2 auto layouts must never change (saved designs regenerate from their seed). The hash covers
    /// every lot size up to 8x6, zone, density, a few seeds, and both parking modes; it was computed with the v2-era
    /// code before the v3 planner existed.</summary>
    public class LegacyLayoutGoldenTests
    {
        internal static ulong LegacyHash(int version)
        {
            var h = 1469598103934665603UL;
            var sb = new StringBuilder();
            for (var w = 1; w <= 8; w++)
                for (var d = 1; d <= 6; d++)
                    foreach (ZoneKind z in Enum.GetValues(typeof(ZoneKind)))
                        foreach (Density den in Enum.GetValues(typeof(Density)))
                            for (ulong s = 0; s < 4; s++)
                                for (var mode = 0; mode < 3; mode++)
                                {
                                    var c = new BuildingConfig { Id = "g", Width = w, Depth = d, Zone = z, Density = den, Seed = DeterministicRandom.Mix(s + 11), GeneratorVersion = version };
                                    if (mode == 1) ParkingModes.Set(c, ParkingMode.Surface);
                                    if (mode == 2) ParkingModes.Set(c, ParkingMode.Underground);
                                    foreach (var f in BuildingGenerator.LayoutFor(c).ToArray())
                                    {
                                        h ^= (byte)f;
                                        h *= 1099511628211UL;
                                    }
                                }
            return h;
        }

        [Theory]
        [InlineData(1, 2130632686993572346UL)]
        [InlineData(2, 6338723263055242066UL)]
        public void LegacyAutoLayouts_Unchanged(int version, ulong expected)
        {
            Assert.Equal(expected, LegacyHash(version));
        }
    }
}
