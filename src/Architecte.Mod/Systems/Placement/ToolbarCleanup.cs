using System;
using System.Collections.Generic;
using System.Reflection;
using Architecte.Mod.Prefabs;
using Game.Prefabs;
using Game.UI.InGame;
using Unity.Entities;

namespace Architecte.Mod.Systems.Placement
{
    /// <summary>ToolbarUISystem remembers the last asset picked per category (m_LastSelectedAssets) and re-activates
    /// it when that menu is opened again (SelectAssetMenu). After a shortcut tile that would reopen Architecte every
    /// time the player opens e.g. the Police menu, so the tile is forgotten right after it was used. Best effort
    /// (private field, by reflection): if a game update renames it, the only effect is that reopening the menu
    /// reopens Architecte.</summary>
    public static class ToolbarCleanup
    {
        private static FieldInfo s_Field;
        private static bool s_Warned;

        private static FieldInfo s_CategoryField;

        /// <summary>The Zones menu's Architecte tab: forget the plot tile as the tab's last asset and the tab as the
        /// menu's last category, so reopening the Zones menu neither reopens the size picker nor lands on our tab.</summary>
        public static void ForgetPlotSelection(World world)
        {
            try
            {
                var toolbar = world.GetExistingSystemManaged<ToolbarUISystem>();
                var prefabs = world.GetExistingSystemManaged<PrefabSystem>();
                if (toolbar == null || prefabs == null || PlotTiles.Tile == null) return;
                s_Field ??= typeof(ToolbarUISystem).GetField("m_LastSelectedAssets", BindingFlags.NonPublic | BindingFlags.Instance);
                s_CategoryField ??= typeof(ToolbarUISystem).GetField("m_LastSelectedCategories", BindingFlags.NonPublic | BindingFlags.Instance);
                prefabs.TryGetEntity(PlotTiles.Tile, out var tile);
                var category = Entity.Null;
                if (PlotTiles.Category != null) prefabs.TryGetEntity(PlotTiles.Category, out category);
                if (s_Field?.GetValue(toolbar) is Dictionary<Entity, Entity> last) RemoveValue(last, tile);
                if (s_CategoryField?.GetValue(toolbar) is Dictionary<Entity, Entity> cats) RemoveValue(cats, category);
                else if (!s_Warned) { s_Warned = true; Mod.Log.Warn("[Architecte] ToolbarUISystem.m_LastSelectedCategories not found; the Zones menu may reopen on the Architecte tab"); }
            }
            catch (Exception e)
            {
                if (!s_Warned) { s_Warned = true; Mod.Log.Warn(e, "[Architecte] Forgetting the plot tile selection failed"); }
            }
        }

        private static void RemoveValue(Dictionary<Entity, Entity> map, Entity value)
        {
            if (value == Entity.Null) return;
            List<Entity> remove = null;
            foreach (var kv in map) if (kv.Value == value) (remove ??= new List<Entity>()).Add(kv.Key);
            if (remove != null) foreach (var k in remove) map.Remove(k);
        }

        public static void ForgetShortcutSelection(World world)
        {
            try
            {
                var toolbar = world.GetExistingSystemManaged<ToolbarUISystem>();
                var prefabs = world.GetExistingSystemManaged<PrefabSystem>();
                if (toolbar == null || prefabs == null) return;
                s_Field ??= typeof(ToolbarUISystem).GetField("m_LastSelectedAssets", BindingFlags.NonPublic | BindingFlags.Instance);
                if (!(s_Field?.GetValue(toolbar) is Dictionary<Entity, Entity> last))
                {
                    if (!s_Warned) { s_Warned = true; Mod.Log.Warn("[Architecte] ToolbarUISystem.m_LastSelectedAssets not found; shortcut tiles stay remembered by their menus"); }
                    return;
                }
                var tiles = new HashSet<Entity>();
                foreach (var t in ShortcutTiles.Tiles)
                    if (prefabs.TryGetEntity(t, out var e)) tiles.Add(e);
                var remove = new List<Entity>();
                foreach (var kv in last) if (tiles.Contains(kv.Value)) remove.Add(kv.Key);
                foreach (var k in remove) last.Remove(k);
            }
            catch (Exception e)
            {
                if (!s_Warned) { s_Warned = true; Mod.Log.Warn(e, "[Architecte] Forgetting the shortcut tile selection failed"); }
            }
        }
    }
}
