using System;

namespace Architecte.Core.Placement
{
    /// <summary>Area type of a zoned building, as the game's levelling formulas see it.</summary>
    public enum LevelArea { None, Residential, Commercial, Industrial }

    /// <summary>How a protected building is doing, from its condition (vanilla BuildingUpkeepSystem thresholds).</summary>
    public enum LevelTrend
    {
        /// <summary>At the top level (and not struggling): nothing left to reach.</summary>
        MaxLevel,
        /// <summary>Condition ≥ 0: saving up for the next level.</summary>
        Improving,
        /// <summary>Condition below 0 but above the abandon threshold.</summary>
        Declining,
        /// <summary>Condition at or below −abandonCost: a vanilla growable would have been abandoned; a protected
        /// one just keeps sinking.</summary>
        Struggling,
        /// <summary>No households or companies have moved in yet (or all left): nothing is earning rent, so neither
        /// "improving" nor "declining" would be true. Appended last: the UI keys its label on the number.</summary>
        Empty,
    }

    /// <summary>Pure rules for Architecte's protected designs (prefab tag PlaceableZonedBuildingData on every
    /// level, docs/PLATTER_PLAN.md P0/P1). The mod reads the real game data; these are the decisions and the
    /// arithmetic copied from the game so they can be unit-tested.</summary>
    public static class ProtectedLevelling
    {
        public const int TopLevel = 5;

        /// <summary>The game's "never" leveling cost for level 5 (BuildingUtils.GetLevelingCost).</summary>
        public const int NoLevelingCost = 1073741823;

        /// <summary>Spawn group zone a level prefab must carry. The game's BuildingInitializeSystem leaves tagged
        /// prefabs at ZoneType.None, and level-up (BuildingUpkeepSystem.LevelupJob.SelectSpawnableBuilding) only
        /// considers prefabs whose spawn group is the building's zone. So L2–L5 must get the real zone back (or
        /// level-ups silently stop). L1 keeps None for place-only designs, so the zone spawner never picks it; a
        /// "grow naturally" design gets the real zone on L1 too.</summary>
        public static bool SpawnGroupUsesRealZone(int level, bool natural) => natural || level > 1;

        /// <summary>Max level shown by the level bar: the highest level the design has (vanilla: the highest level
        /// among same-zone same-lot prefabs), never below the current level.</summary>
        public static int MaxLevel(int level, int highestDesignLevel) => System.Math.Max(level, System.Math.Min(TopLevel, highestDesignLevel));

        /// <summary>Vanilla LevelSection progress in percent: condition / leveling cost × 100, 0 at the top level,
        /// 100 if the cost is 0. Clamped to 0..100 for the bar (a protected building's condition can go far below
        /// zero, where vanilla would have abandoned it).</summary>
        public static float Progress(int level, int maxLevel, int condition, int levelingCost)
        {
            if (level >= maxLevel) return 0f;
            var p = levelingCost > 0 ? (float)condition / levelingCost * 100f : 100f;
            return System.Math.Max(0f, System.Math.Min(100f, p));
        }

        /// <summary>Construction progress of a building under first construction (UnderConstruction with no new
        /// prefab): vanilla shows min(progress, 100).</summary>
        public static float ConstructionProgress(int rawProgress) => System.Math.Min(System.Math.Max(rawProgress, 0), 100);

        /// <summary>BuildingUtils.GetLevelingCost without city modifiers: properties × round(4^level × 40) for
        /// residential, × round(4^level × 160) for commercial/industrial (× 4 again for storage).</summary>
        public static int BaseLevelingCost(LevelArea area, int properties, int level, bool storage)
        {
            if (level >= TopLevel) return NoLevelingCost;
            var step = (int)System.Math.Round(System.Math.Pow(2, 2 * level) * (area == LevelArea.Residential ? 40 : 160), MidpointRounding.AwayFromZero);
            switch (area)
            {
                case LevelArea.Residential: return properties * step;
                case LevelArea.Commercial:
                case LevelArea.Industrial: return properties * step * (storage ? 4 : 1);
                default: return NoLevelingCost;
            }
        }

        /// <summary>BuildingUtils.GetAbandonCost: the leveling cost (of level 4 at level 5), scaled for residential
        /// buildings with several households by (6 − level) / √households.</summary>
        public static int AbandonCost(LevelArea area, int residentialProperties, int level, int levelingCost, int level4Cost)
        {
            var c = level == TopLevel ? level4Cost : levelingCost;
            if (area == LevelArea.Residential && residentialProperties > 1)
                c = (int)System.Math.Round(c * (6 - level) / System.Math.Sqrt(residentialProperties), MidpointRounding.ToEven);
            return c;
        }

        /// <summary>Trend row of the protected-design info. <paramref name="renters"/> = households/companies
        /// living or working in the building. Struggling and top level win over an empty building; otherwise an
        /// empty building is <see cref="LevelTrend.Empty"/> (it earns no rent, so its condition isn't moving).</summary>
        public static LevelTrend Trend(int level, int maxLevel, int condition, int abandonCost, int renters)
        {
            if (abandonCost > 0 && condition <= -abandonCost) return LevelTrend.Struggling;
            if (level >= maxLevel) return LevelTrend.MaxLevel;
            if (renters <= 0) return LevelTrend.Empty;
            return condition >= 0 ? LevelTrend.Improving : LevelTrend.Declining;
        }
    }
}
