using System;
using System.Linq;
using Game.Prefabs;

namespace Architecte.Mod.Prefabs
{
    /// <summary>The "Architecte plot" tile of the Zones menu's Architecte tab (lot-first Platter route,
    /// docs/PLATTER_PLAN.md). A shortcut tile, but not for the New building tool: only
    /// <see cref="Systems.Plots.PlotPickerToolSystem.TrySetPrefab"/> accepts it (BuildInCityToolSystem rejects it), and
    /// that tool only opens the size picker.</summary>
    public class ArchitectePlotTile : ArchitecteShortcutPrefab
    {
    }

    /// <summary>Registers the "Architecte" category (tab) in the vanilla Zones menu, holding the one plot tile. The Zones
    /// menu is found through any ZonePrefab's toolbar category (UIObject.m_Group → UIAssetCategoryPrefab.m_Menu), so it
    /// follows the game if the menu is renamed. Opening the tab selects its first unlocked item
    /// (ToolbarUISystem.SelectAssetCategory → GetFirstUnlockedItem), i.e. the tile, which opens the picker.</summary>
    public static class PlotTiles
    {
        public const string CategoryName = "ArchitectePlots";
        public const string TileName = "Architecte_PlotTile";
        public const int CategoryPriority = 1000000; // after the vanilla zone tabs
        public const string IconUrl = "coui://ui-mods/images/Architecte_ModIcon.svg";

        public static UIAssetCategoryPrefab Category { get; private set; }
        public static ArchitectePlotTile Tile { get; private set; }
        /// <summary>The vanilla Zones menu (null when not found).</summary>
        public static UIAssetMenuPrefab ZonesMenu { get; private set; }

        public static void Register(PrefabSystem prefabSystem)
        {
            if (Tile != null) return;
            try
            {
                ZonesMenu = FindZonesMenu();
                if (ZonesMenu == null) { Mod.Log.Warn("[Architecte] Plot tile: the Zones menu wasn't found (no ZonePrefab with a toolbar category); no Architecte tab"); return; }

                var cat = UnityEngine.ScriptableObject.CreateInstance<UIAssetCategoryPrefab>();
                cat.name = CategoryName;
                cat.m_Menu = ZonesMenu;
                var catUi = cat.AddComponent<UIObject>();
                catUi.m_Icon = IconUrl;
                catUi.m_Priority = CategoryPriority;
                if (!prefabSystem.AddPrefab(cat)) { Mod.Log.Warn("[Architecte] Plot tile: AddPrefab rejected the category"); return; }
                Category = cat;

                var tile = UnityEngine.ScriptableObject.CreateInstance<ArchitectePlotTile>();
                tile.name = TileName;
                tile.m_ServiceType = "";
                var ui = tile.AddComponent<UIObject>();
                ui.m_Group = cat;
                ui.m_Priority = 0;
                ui.m_Icon = IconUrl;
                if (!prefabSystem.AddPrefab(tile)) { Mod.Log.Warn("[Architecte] Plot tile: AddPrefab rejected the tile"); return; }
                Tile = tile;

                PrefabLocale.Set($"SubServices.NAME[{CategoryName}]", "Architecte");
                PrefabLocale.Set(PrefabLocale.NameKey(TileName), "Architecte plot");
                PrefabLocale.Set(PrefabLocale.DescriptionKey(TileName), "Reserve a lot of any size up to 16 × 12 cells along a road. Pick the size (drag across the grid), place the plot along a road, then design its building in the editor that opens.");
                Mod.Log.Info($"[Architecte] Plot tile: category '{CategoryName}' in menu '{ZonesMenu.name}', tile '{TileName}'");
            }
            catch (Exception e) { Mod.Log.Warn(e, "[Architecte] Plot tile registration failed; no Architecte tab in the Zones menu"); }
        }

        private static UIAssetMenuPrefab FindZonesMenu()
        {
            foreach (var z in VanillaPrefabIndex.OfType<ZonePrefab>())
            {
                var ui = z.GetComponent<UIObject>();
                if (ui?.m_Group is UIAssetCategoryPrefab c && c.m_Menu != null) return c.m_Menu;
            }
            return VanillaPrefabIndex.OfType<UIAssetMenuPrefab>().FirstOrDefault(m => m.name == "Zones");
        }
    }
}
