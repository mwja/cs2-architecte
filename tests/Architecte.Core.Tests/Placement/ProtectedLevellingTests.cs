using Architecte.Core.Placement;

namespace Architecte.Core.Tests.Placement
{
    public class ProtectedLevellingTests
    {
        [Theory]
        [InlineData(1, false, false)] // place-only L1: hidden from the zone spawner
        [InlineData(1, true, true)]   // grow naturally: L1 spawns
        [InlineData(2, false, true)]  // L2..L5 always carry the zone, or level-ups find no candidate
        [InlineData(3, false, true)]
        [InlineData(5, false, true)]
        [InlineData(5, true, true)]
        public void SpawnGroup_RealZoneOnL2ToL5_AndNaturalL1(int level, bool natural, bool real)
            => Assert.Equal(real, ProtectedLevelling.SpawnGroupUsesRealZone(level, natural));

        [Fact]
        public void MaxLevel_IsDesignTop_NeverBelowCurrent()
        {
            Assert.Equal(5, ProtectedLevelling.MaxLevel(1, 5));
            Assert.Equal(3, ProtectedLevelling.MaxLevel(3, 2));
            Assert.Equal(5, ProtectedLevelling.MaxLevel(2, 9));
        }

        [Fact]
        public void Progress_IsConditionOverCost_LikeVanilla()
        {
            Assert.Equal(25f, ProtectedLevelling.Progress(1, 5, 160, 640), 3);
            Assert.Equal(100f, ProtectedLevelling.Progress(1, 5, 5, 0));   // free level-up
            Assert.Equal(0f, ProtectedLevelling.Progress(5, 5, 9999, 640)); // top level
            Assert.Equal(0f, ProtectedLevelling.Progress(2, 5, -300, 640)); // sinking: clamped
            Assert.Equal(100f, ProtectedLevelling.Progress(2, 5, 9000, 640)); // waiting for deliveries
        }

        [Fact]
        public void ConstructionProgress_CappedAt100()
        {
            Assert.Equal(40f, ProtectedLevelling.ConstructionProgress(40));
            Assert.Equal(100f, ProtectedLevelling.ConstructionProgress(255));
        }

        [Fact]
        public void BaseLevelingCost_MatchesBuildingUtils()
        {
            // Residential: properties x 4^level x 40
            Assert.Equal(10 * 160, ProtectedLevelling.BaseLevelingCost(LevelArea.Residential, 10, 1, false));
            Assert.Equal(10 * 640, ProtectedLevelling.BaseLevelingCost(LevelArea.Residential, 10, 2, false));
            // Commercial / industrial: x 160, storage x 4
            Assert.Equal(2 * 640, ProtectedLevelling.BaseLevelingCost(LevelArea.Commercial, 2, 1, false));
            Assert.Equal(2 * 640 * 4, ProtectedLevelling.BaseLevelingCost(LevelArea.Industrial, 2, 1, true));
            Assert.Equal(ProtectedLevelling.NoLevelingCost, ProtectedLevelling.BaseLevelingCost(LevelArea.Residential, 10, 5, false));
            Assert.Equal(ProtectedLevelling.NoLevelingCost, ProtectedLevelling.BaseLevelingCost(LevelArea.None, 10, 1, false));
        }

        [Fact]
        public void AbandonCost_ScalesResidentialByHouseholds()
        {
            Assert.Equal(640, ProtectedLevelling.AbandonCost(LevelArea.Commercial, 0, 1, 640, 9999));
            Assert.Equal(1600, ProtectedLevelling.AbandonCost(LevelArea.Residential, 1, 1, 1600, 9999));
            // 16 households, level 1: 1600 * 5 / 4
            Assert.Equal(2000, ProtectedLevelling.AbandonCost(LevelArea.Residential, 16, 1, 1600, 9999));
            // level 5 uses the level-4 cost: 4096 * 1 / 4
            Assert.Equal(1024, ProtectedLevelling.AbandonCost(LevelArea.Residential, 16, 5, ProtectedLevelling.NoLevelingCost, 4096));
        }

        [Fact]
        public void Trend_FromCondition()
        {
            Assert.Equal(LevelTrend.Improving, ProtectedLevelling.Trend(1, 5, 10, 500, 3));
            Assert.Equal(LevelTrend.Declining, ProtectedLevelling.Trend(1, 5, -10, 500, 3));
            Assert.Equal(LevelTrend.Struggling, ProtectedLevelling.Trend(1, 5, -500, 500, 3));
            Assert.Equal(LevelTrend.MaxLevel, ProtectedLevelling.Trend(5, 5, 100, 500, 3));
            Assert.Equal(LevelTrend.Struggling, ProtectedLevelling.Trend(5, 5, -600, 500, 3));
        }

        [Fact]
        public void Trend_EmptyBuildingIsNeitherImprovingNorDeclining()
        {
            // A freshly built design with no renters has condition 0: it used to read "Improving".
            Assert.Equal(LevelTrend.Empty, ProtectedLevelling.Trend(1, 5, 0, 500, 0));
            Assert.Equal(LevelTrend.Empty, ProtectedLevelling.Trend(2, 5, 40, 500, 0));
            Assert.Equal(LevelTrend.Empty, ProtectedLevelling.Trend(2, 5, -40, 500, 0));
            // Top level and struggling still win: they say something true about an empty building too.
            Assert.Equal(LevelTrend.MaxLevel, ProtectedLevelling.Trend(5, 5, 0, 500, 0));
            Assert.Equal(LevelTrend.Struggling, ProtectedLevelling.Trend(3, 5, -900, 500, 0));
            // The UI keys its label on the number: existing values must not move.
            Assert.Equal(1, (int)LevelTrend.Improving);
            Assert.Equal(3, (int)LevelTrend.Struggling);
            Assert.Equal(4, (int)LevelTrend.Empty);
        }
    }
}
