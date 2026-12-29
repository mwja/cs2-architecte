using System;
using Game.Prefabs;

namespace Architecte.Mod.Prefabs
{
    /// <summary>Keeps Architecte's internal prefabs out of asset browsers (Find It), which list every building /
    /// prop prefab by its ECS data, not by toolbar membership.
    ///
    /// Why they showed up: Find It (github.com/JadHajjar/FindIt-CSII) indexes every prefab with BuildingData +
    /// SpawnableBuildingData (ZonedBuildingPrefabCategoryProcessor), every BuildingData prefab without
    /// SpawnableBuildingData / ServiceObjectData (MiscBuildingPrefabCategoryProcessor: our plots) and every
    /// StaticObjectData prop (PropPrefabCategoryProcessor: our Architecte_Deco_* copies). A UIObject is not needed.
    /// A zoned design registers 5 levels for EVERY zone prefab of its kind/density (EU + NA themes and each region
    /// pack's zones: 3 to 15 zones, so 15 to 75 prefabs), all titled with the design name, so Find It numbered the
    /// duplicates ("Building 15 08" = 8th of 15) and showed each zone's theme flag and pack badge: it reads
    /// ThemeObject / AssetPackItem from SpawnableBuildingData.m_ZonePrefab, not from our prefab (our prefabs carry
    /// no pack, DLC or theme component of their own).
    ///
    /// Find It skips any prefab whose vanilla <see cref="EditorAssetCategoryOverride"/> has an exclude category
    /// starting with "FindIt" (PrefabIndexingSystem, "m_ExcludeCategories?.Any(x => x.StartsWith(\"FindIt\"))").
    /// The game itself only uses that component to build the editor's asset categories
    /// (Game.UI.Editor.EditorAssetCategorySystem; an unknown exclude path is ignored), and it adds only the empty
    /// EditorAssetCategoryOverrideData tag to the prefab entity: no simulation, placement or save effect.
    ///
    /// Zoned designs are placed through Architecte's panel, which picks the zone variant and level, zones the lot
    /// and adds the site nets; a Find It placement would bypass all of that, so no level prefab is listed. Service
    /// designs stay listed (one prefab per design, also in the vanilla service toolbar).</summary>
    public static class AssetBrowserVisibility
    {
        public const string FindItExclude = "FindIt/Architecte";

        /// <summary>Idempotent; keeps any categories the prefab already has (cloned vanilla props).</summary>
        public static void Hide(PrefabBase prefab)
        {
            if (prefab == null) return;
            if (!prefab.TryGet<EditorAssetCategoryOverride>(out var o)) o = prefab.AddComponent<EditorAssetCategoryOverride>();
            var ex = o.m_ExcludeCategories ?? Array.Empty<string>();
            if (Array.IndexOf(ex, FindItExclude) >= 0) return;
            var n = new string[ex.Length + 1];
            Array.Copy(ex, n, ex.Length);
            n[ex.Length] = FindItExclude;
            o.m_ExcludeCategories = n;
        }
    }
}
