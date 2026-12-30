using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Generation;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>A toolbar tile in a vanilla service menu ("Architecte police station" in Police &amp; Administration,
    /// ...) that opens Architecte's plot size picker for that service type, like the shortcut tiles of the "Placemaker
    /// Parks" mod (docs/SERVICES_DESIGN.md §4): the plots placed from it start as a design of that type. Not an
    /// ObjectPrefab, so every vanilla tool's TrySetPrefab rejects it; ToolbarUISystem.SelectAsset →
    /// ToolSystem.ActivatePrefabTool reaches <see cref="Systems.Plots.PlotPickerToolSystem.TrySetPrefab"/>, which accepts it. No meshes, no unlock
    /// requirements (never Locked), no ThemeObject (shown for every theme).</summary>
    public class ArchitecteShortcutPrefab : PrefabBase
    {
        /// <summary>Core ServiceType id ("police", "power-solar", ...).</summary>
        public string m_ServiceType;
    }

    /// <summary>Registers one shortcut tile per service type whose template exists, in the template's toolbar
    /// category, after every vanilla tile (a category's first tile is auto-selected when the category is opened, so
    /// it must stay a vanilla one: ToolbarUISystem.SelectAssetCategory → GetFirstUnlockedItem).</summary>
    public static class ShortcutTiles
    {
        public const string Prefix = "Architecte_Shortcut_";
        public const int Priority = 1000000;
        public const string IconUrl = "coui://ui-mods/images/Architecte_Shortcut.svg";

        private static readonly List<ArchitecteShortcutPrefab> s_Tiles = new List<ArchitecteShortcutPrefab>();
        public static IReadOnlyList<ArchitecteShortcutPrefab> Tiles => s_Tiles;

        public static string PrefabName(ServiceType t) => Prefix + t.Id;

        public static ArchitecteShortcutPrefab For(string serviceTypeId) => s_Tiles.FirstOrDefault(t => t.m_ServiceType == serviceTypeId);

        public static void Register(PrefabSystem prefabSystem)
        {
            if (s_Tiles.Count > 0) return;
            var lines = new List<string>();
            foreach (var type in ServiceTypes.All)
            {
                try
                {
                    var template = ServicePrefabBuilder.Template(type.DefaultTemplate, type);
                    UIGroupPrefab group = template?.Group;
                    if (group == null) group = VanillaPrefabIndex.Find<UIAssetCategoryPrefab>(type.ToolbarCategory);
                    if (template == null || group == null) { lines.Add($"{type.Id}: skipped (template {(template == null ? "missing" : "ok")}, category '{type.ToolbarCategory}' {(group == null ? "missing" : "ok")})"); continue; }
                    var p = UnityEngine.ScriptableObject.CreateInstance<ArchitecteShortcutPrefab>();
                    p.name = PrefabName(type);
                    p.m_ServiceType = type.Id;
                    var ui = p.AddComponent<UIObject>();
                    ui.m_Group = group;
                    ui.m_Priority = type.ShortcutPriority ?? Priority; // schools: after their level's vanilla tiles
                    ui.m_Icon = IconUrl;
                    if (!prefabSystem.AddPrefab(p)) { lines.Add($"{type.Id}: AddPrefab rejected"); continue; }
                    s_Tiles.Add(p);
                    var what = PrefabLocale.TypeName(type);
                    PrefabLocale.Set(PrefabLocale.NameKey(p.name), $"Architecte {what}");
                    PrefabLocale.Set(PrefabLocale.DescriptionKey(p.name), $"Design your own {what} with Architecte: pick a plot size, place the plot along a road, then shape the building in the editor that opens and Build.");
                    lines.Add($"{type.Id}: '{p.name}' in '{group.name}' prio {ui.m_Priority}");
                }
                catch (Exception e) { lines.Add($"{type.Id}: FAILED {e.Message}"); }
            }
            Mod.LogVerbose($"[Architecte] Shortcut tiles ({s_Tiles.Count}): {string.Join("; ", lines)}");
        }

        /// <summary>Toolbar mods can move vanilla buildings into other categories at runtime (e.g. one Education tab
        /// per school level). After a load, each tile follows its template into the category the template is now in
        /// (UIObjectData.m_Group + the categories' UIGroupElement buffers), so it stays next to it.</summary>
        public static void FollowTemplateGroups(EntityManager em, PrefabSystem prefabSystem)
        {
            var moved = new List<string>();
            foreach (var tile in s_Tiles)
            {
                try
                {
                    var type = ServiceTypes.ById(tile.m_ServiceType);
                    var template = type != null ? ServicePrefabBuilder.Template(type.DefaultTemplate, type) : null;
                    if (template?.Prefab == null || !prefabSystem.TryGetEntity(template.Prefab, out var te) || !prefabSystem.TryGetEntity(tile, out var e)) continue;
                    if (!em.HasComponent<UIObjectData>(te) || !em.HasComponent<UIObjectData>(e)) continue;
                    var want = em.GetComponentData<UIObjectData>(te).m_Group;
                    var ui = em.GetComponentData<UIObjectData>(e);
                    if (want == Entity.Null || want == ui.m_Group || !em.HasBuffer<UIGroupElement>(want)) continue;
                    if (ui.m_Group != Entity.Null && em.HasBuffer<UIGroupElement>(ui.m_Group))
                    {
                        var old = em.GetBuffer<UIGroupElement>(ui.m_Group);
                        for (var i = old.Length - 1; i >= 0; i--) if (old[i].m_Prefab == e) old.RemoveAt(i);
                    }
                    var buf = em.GetBuffer<UIGroupElement>(want);
                    var listed = false;
                    for (var i = 0; i < buf.Length; i++) if (buf[i].m_Prefab == e) listed = true;
                    if (!listed) buf.Add(new UIGroupElement(e));
                    moved.Add($"{tile.m_ServiceType}: '{(ui.m_Group != Entity.Null ? prefabSystem.GetPrefabName(ui.m_Group) : "-")}' -> '{prefabSystem.GetPrefabName(want)}'");
                    ui.m_Group = want;
                    em.SetComponentData(e, ui);
                }
                catch (Exception ex) { moved.Add($"{tile.m_ServiceType}: FAILED {ex.Message}"); }
            }
            if (moved.Count > 0) Mod.Log.Info($"[Architecte] Shortcut tiles moved with their templates' toolbar categories: {string.Join("; ", moved)}");
        }
    }
}
