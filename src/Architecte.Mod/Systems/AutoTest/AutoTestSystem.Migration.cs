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

        private void TickMigration()
        {
            var issued = DesignMigrationSystem.Issued;
            var settled = issued > 0 && DesignMigrationSystem.Spawned + DesignMigrationSystem.Failed >= issued;
            if (!settled && !TimedOut(60f)) return;
            if (m_PhaseFrames < 120) return; // let the rebuilt construction site and its sub-objects appear

            var prefabs = new HashSet<Entity>();
            foreach (var v in PrefabRegistry.ForConfig(m_Options.MigrationDesign))
                for (var level = 1; level <= 5; level++)
                {
                    var p = PrefabRegistry.GetLevelEntity(m_PrefabSystem, v, level);
                    if (p != Entity.Null) prefabs.Add(p);
                }
            var lines = new List<string>();
            var placeholders = new List<string>();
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
            foreach (var b in m_MigBuildings.Take(3)) AddBuildingShots("migrated", b);
            m_AfterShots = () => Enter(Phase.Finish);
            Enter(Phase.Shots);
        }
    }
}
