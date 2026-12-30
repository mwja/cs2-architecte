using System.Collections.Generic;
using System.Linq;
using Architecte.Mod.Prefabs;
using Game.Buildings;
using Game.Common;
using Game.Objects;
using Game.Prefabs;
using Game.Tools;
using Unity.Collections;
using Unity.Entities;
using Transform = Game.Objects.Transform;

namespace Architecte.Mod.Systems.AutoTest
{
    /// <summary>autotest.json "loadSave" + "migrationDesign": "configId": after the save is loaded, wait for
    /// DesignMigrationSystem's load scan to rebuild missing-prefab placeholders, then report every building of that
    /// design (prefab, level, construction state), any Architecte placeholders left, and take shots of each.
    /// Nothing is placed and, unless "saveAs" is set, nothing is saved.</summary>
    public partial class AutoTestSystem
    {
        private readonly List<Entity> m_MigBuildings = new List<Entity>();

        private void StartMigrationCheck()
        {
            ApplyEnvironment(m_Options.TimeOfDay);
            Enter(Phase.Migration);
        }

        private bool m_MigReloading;
        private int m_MigDialogsBefore, m_MigPlaceholdersBefore, m_MigBuildingsBefore;
        private string m_MigBefore = "";

        private void TickMigration()
        {
            if (m_Options.MigrationReload) { TickMigrationReload(); return; }
            var issued = DesignMigrationSystem.Issued;
            var settled = issued > 0 && DesignMigrationSystem.Spawned + DesignMigrationSystem.Failed >= issued;
            if (!settled && !TimedOut(60f)) return;
            if (m_PhaseFrames < 120) return; // let the rebuilt construction site and its sub-objects appear

            // "migrationDesign" may list several config ids separated by commas (shots of each design's first copies).
            var prefabs = new Dictionary<Entity, string>();
            foreach (var id in MigrationDesignIds())
                foreach (var v in PrefabRegistry.ForConfig(id))
                    for (var level = 1; level <= 5; level++)
                    {
                        var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                        if (p != Entity.Null) prefabs[p] = id;
                    }
            var shotsPerDesign = new Dictionary<string, int>();
            var shotBuildings = new List<Entity>();
            var lines = new List<string>();
            var placeholders = new List<string>();
            m_MigBuildings.Clear();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++)
                {
                    var prefab = refs[i].m_Prefab;
                    if (prefabs.TryGetValue(prefab, out var designId))
                    {
                        m_MigBuildings.Add(es[i]);
                        shotsPerDesign.TryGetValue(designId, out var taken);
                        if (taken < 3) { shotBuildings.Add(es[i]); shotsPerDesign[designId] = taken + 1; }
                        var t = EntityManager.GetComponentData<Transform>(es[i]).m_Position;
                        lines.Add($"{es[i].Index}:{es[i].Version} '{PrefabName(es[i])}' L{Level(es[i])} underConstruction={EntityManager.HasComponent<UnderConstruction>(es[i])} " +
                                  $"condemned={EntityManager.HasComponent<Condemned>(es[i])} at ({t.x:0.0},{t.z:0.0})");
                        continue;
                    }
                    if (!EntityManager.HasComponent<PrefabData>(prefab) || EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0) continue;
                    string name;
                    try { name = m_PrefabSystem.GetObsoleteID(prefab).GetName(); }
                    catch { continue; }
                    if (name != null && name.StartsWith("arch_")) placeholders.Add($"{es[i].Index}:{es[i].Version} '{name}'");
                }
            m_Result.Step("migration.rebuilt", issued > 0 && DesignMigrationSystem.Failed == 0 && m_MigBuildings.Count > 0,
                $"migration orders issued {issued}, spawned {DesignMigrationSystem.Spawned}, failed {DesignMigrationSystem.Failed}; buildings of '{m_Options.MigrationDesign}': {m_MigBuildings.Count}: {string.Join("; ", lines)}");
            m_Result.Step("migration.noPlaceholders", placeholders.Count == 0, $"{placeholders.Count} Architecte placeholder building(s) left: {string.Join("; ", placeholders.Take(20))}");
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "migrationShots";
            foreach (var b in shotBuildings) AddBuildingShots("migrated", b);
            if (m_Options.ColorPanel && shotBuildings.Count > 0) QueueColorPanelShots(shotBuildings[0]);
            foreach (var b in shotBuildings) AutoTestResult.Info($"{PrefabName(b)} {b.Index}:{b.Version} {AutoTestColors.Describe(EntityManager, m_PrefabSystem, b)}");
            m_AfterShots = () => Enter(Phase.Finish);
            Enter(Phase.Shots);
        }

        private IEnumerable<string> MigrationDesignIds() =>
            m_Options.MigrationDesign.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0);

        /// <summary>"migrationReload": the save uses a variant of the design that isn't registered but still fits it. Load 1:
        /// one dialog, no rebuild, the buildings are placeholders. Then the save is loaded again: the buildings are back
        /// with their level and renters, no placeholders, no further dialog.</summary>
        private void TickMigrationReload()
        {
            if (!m_Reloaded)
            {
                var shown = ReloadPrompt.ShownCount > m_MigDialogsBefore;
                if (!shown && !TimedOut(90f)) return;
                if (m_PhaseFrames < 240) return; // a second dialog would come right after the first
                Survey(out var lines, out var placeholders);
                m_MigPlaceholdersBefore = placeholders.Count;
                m_MigBuildingsBefore = m_MigBuildings.Count;
                m_MigBefore = string.Join("; ", placeholders.Take(10));
                m_Result.Step("reload.dialog", ReloadPrompt.ShownCount - m_MigDialogsBefore == 1 && DesignMigrationSystem.Issued == 0 && placeholders.Count > 0,
                    $"dialogs shown {ReloadPrompt.ShownCount - m_MigDialogsBefore}, rebuild orders {DesignMigrationSystem.Issued}; buildings of '{m_Options.MigrationDesign}' bound now: {m_MigBuildings.Count}; " +
                    $"placeholders {placeholders.Count}: {m_MigBefore}; variants of the design now [{string.Join(", ", PrefabRegistry.ForConfig(m_Options.MigrationDesign).Select(v => v.DesignId))}]");
                m_MigDialogsBefore = ReloadPrompt.ShownCount;
                m_MigReloading = true;
                SaveName = m_Options.LoadSave;
                m_SaveDoneFrame = 0; // TickSaving's reload half: find the save by name and load it
                Enter(Phase.Saving);
                return;
            }
            if (m_PhaseFrames < 600 && !TimedOut(30f)) return; // a dialog after the reload would show within a few seconds
            Survey(out var after, out var left);
            var renters = 0; var levels = new List<int>();
            foreach (var b in m_MigBuildings)
            {
                if (EntityManager.HasBuffer<Renter>(b)) renters += EntityManager.GetBuffer<Renter>(b, true).Length;
                levels.Add(Level(b));
            }
            m_Result.Step("reload.intact", left.Count == 0 && m_MigBuildings.Count >= m_MigPlaceholdersBefore && ReloadPrompt.ShownCount == m_MigDialogsBefore && DesignMigrationSystem.Issued == 0 && renters > 0,
                $"after the reload: {m_MigBuildings.Count} building(s) of '{m_Options.MigrationDesign}' (placeholders before {m_MigPlaceholdersBefore}), levels [{string.Join(",", levels)}], renters {renters}; placeholders left {left.Count}; " +
                $"further dialogs {ReloadPrompt.ShownCount - m_MigDialogsBefore}; rebuild orders {DesignMigrationSystem.Issued}: {string.Join("; ", after)}");
            m_Shots.Clear(); m_ShotFiles.Clear(); m_ShotFailures = 0; m_ShotSetName = "reloadShots";
            foreach (var b in m_MigBuildings.Take(2)) AddBuildingShots("reloaded", b);
            m_AfterShots = () => Enter(Phase.Finish);
            Enter(Phase.Shots);
        }

        /// <summary>Buildings of the migration design (into m_MigBuildings) and Architecte placeholders.</summary>
        private void Survey(out List<string> lines, out List<string> placeholders)
        {
            var prefabs = new HashSet<Entity>();
            foreach (var v in PrefabRegistry.ForConfig(m_Options.MigrationDesign))
                for (var level = 1; level <= 5; level++)
                {
                    var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                    if (p != Entity.Null) prefabs.Add(p);
                }
            lines = new List<string>();
            placeholders = new List<string>();
            m_MigBuildings.Clear();
            using (var q = EntityManager.CreateEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() } }))
            using (var es = q.ToEntityArray(Allocator.Temp))
            using (var refs = q.ToComponentDataArray<PrefabRef>(Allocator.Temp))
                for (var i = 0; i < es.Length; i++)
                {
                    var prefab = refs[i].m_Prefab;
                    if (prefabs.Contains(prefab))
                    {
                        m_MigBuildings.Add(es[i]);
                        var renters = EntityManager.HasBuffer<Renter>(es[i]) ? EntityManager.GetBuffer<Renter>(es[i], true).Length : 0;
                        lines.Add($"{es[i].Index}:{es[i].Version} '{PrefabName(es[i])}' L{Level(es[i])} renters={renters} underConstruction={EntityManager.HasComponent<UnderConstruction>(es[i])}");
                        continue;
                    }
                    if (!EntityManager.HasComponent<PrefabData>(prefab) || EntityManager.GetComponentData<PrefabData>(prefab).m_Index >= 0) continue;
                    string name;
                    try { name = m_PrefabSystem.GetObsoleteID(prefab).GetName(); }
                    catch { continue; }
                    if (name != null && name.StartsWith("arch_")) placeholders.Add($"{es[i].Index}:{es[i].Version} '{name}'");
                }
        }
    }
}
