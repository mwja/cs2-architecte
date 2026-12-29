using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>"Protected design" marker (docs/PLATTER_PLAN.md P0). Every zoned level prefab (L1–L5) of every
    /// Architecte design gets it. It adds only vanilla's empty prefab tag <see cref="PlaceableZonedBuildingData"/>,
    /// the marker of the game's plopped growables:
    /// - never condemned: Game.Buildings.ZoneCheckSystem skips tagged prefabs;
    /// - never abandoned: BuildingUpkeepSystem skips the level-down for them;
    /// - the cells under the building get its zone as an override (CellOccupyJobs) and the building is an obstacle
    ///   for roads instead of being auto-deleted (OverrideZone instead of DeleteOverridden);
    /// - vanilla's LevelSection hides itself, so ArchitecteInfoSection shows the levelling instead (P1).
    ///
    /// Not the vanilla PlaceableZonedBuilding component: that one forces level 5, adds the PlaceableZoned instance
    /// component and signature behaviour. No instance component is added, so saves don't change.
    ///
    /// Side effects of the tag that we repair in <see cref="Systems.Placement.ArchitecteSpawnGateSystem"/>:
    /// BuildingInitializeSystem doesn't write the spawn group (level-ups would find no candidate) and computes the
    /// upkeep as if the building were level 2.
    ///
    /// Never take the tag away from a design while buildings of it exist: for lots that don't sit on matching zone
    /// cells (deeper than a zone block, plopped off-grid: later phases) the next zone check condemns them and they
    /// are demolished within ~22 in-game minutes. Today's lots (≤ 8×6, zoned by the tool) survive losing it as long
    /// as their cells still carry their zone. There is deliberately no setting to switch it off.</summary>
    public class ArchitecteProtectedGrowable : ComponentBase
    {
        public override void GetPrefabComponents(HashSet<ComponentType> components)
        {
            components.Add(ComponentType.ReadWrite<PlaceableZonedBuildingData>());
        }

        public override void GetArchetypeComponents(HashSet<ComponentType> components)
        {
        }
    }
}
