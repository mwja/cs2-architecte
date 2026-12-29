using Architecte.Core.Styles;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Styles
{
    /// <summary>Windows on every exterior wall: front, lot sides / back (side or rear streets) and courtyard faces.</summary>
    public class FacadeSpecTests
    {
        private static readonly FacadeKind[] Windowed = { FacadeKind.Residential, FacadeKind.Shop, FacadeKind.Office, FacadeKind.Curtain };

        [Fact]
        public void UpperStoreys_HaveWindowsOnEverySide()
        {
            foreach (var k in Windowed)
                foreach (var (front, party) in new[] { (true, false), (false, true), (false, false) })
                    for (var bay = 0; bay < 5; bay++)
                    {
                        var t = new FacadeSpec(k).Tile(2, bay, 5, false, front, party);
                        Assert.True(t != SurfaceKind.WallPlain, $"{k} front={front} party={party} bay={bay}: {t}");
                    }
        }

        [Fact]
        public void IndustrialSides_KeepSparseWindows()
        {
            var s = new FacadeSpec(FacadeKind.Industrial);
            Assert.Equal(SurfaceKind.WallWindowed, s.Tile(1, 0, 4, false, false, true));
            Assert.Equal(SurfaceKind.WallPlain, s.Tile(1, 1, 4, false, false, true));
        }

        [Fact]
        public void ShopGround_HasShopfrontsAndEntrance_OnLotEdgeFaces_WindowsOnCourtyards()
        {
            var s = new FacadeSpec(FacadeKind.Shop);
            Assert.Equal(SurfaceKind.Entrance, s.Tile(0, 2, 5, true, false, true));   // side / rear street: entrance
            Assert.Equal(SurfaceKind.Shopfront, s.Tile(0, 0, 5, true, false, true));  // and shopfronts
            Assert.Equal(SurfaceKind.WallWindowed, s.Tile(0, 0, 5, true, false, false)); // courtyard: windows
            Assert.Equal(SurfaceKind.Shopfront, new FacadeSpec(FacadeKind.Shop, wrap: true).Tile(0, 0, 5, true, false, false));
        }

        [Fact]
        public void ResidentialGround_HasWindowsOnSides_EntranceOnFrontOnly()
        {
            var s = new FacadeSpec(FacadeKind.Residential);
            Assert.Equal(SurfaceKind.Entrance, s.Tile(0, 2, 5, true, true, false));
            Assert.Equal(SurfaceKind.WallWindowed, s.Tile(0, 2, 5, true, false, true));
            Assert.Equal(SurfaceKind.WallWindowed, s.Tile(0, 2, 5, true, false, false));
        }

        [Fact]
        public void BlankParty_IsOptIn_AndPartywinIsAcceptedAsDefault()
        {
            Assert.Equal(SurfaceKind.WallPlain, FacadeSpec.Parse("res+blankparty").Tile(2, 1, 5, false, false, true));
            Assert.Equal("res+blankparty", FacadeSpec.Parse("res+blankparty").ToId());
            var legacy = FacadeSpec.Parse("res+partywin");
            Assert.Equal("res", legacy.ToId());
            Assert.NotEqual(SurfaceKind.WallPlain, legacy.Tile(2, 1, 5, false, false, true));
        }
    }
}
