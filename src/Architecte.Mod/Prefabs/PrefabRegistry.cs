using System.Collections.Generic;
using Architecte.Core.Placement;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>One registered design variant: five BuildingPrefabs "{DesignId}_L1".."_L5" (same lot, same zone).</summary>
    public sealed class RegisteredDesign
    {
        /// <summary>Variant id = prefab base name: "{configId}_{zoneSlug}".</summary>
        public string DesignId;
        /// <summary>BuildingConfig.Id, or null for the phase-1 test design.</summary>
        public string ConfigId;
        public string ZoneName;
        public int LotWidth, LotDepth;
        /// <summary>Index 0..4 = level 1..5. Service designs: only Levels[0] (one prefab, no growth).</summary>
        public readonly BuildingPrefab[] Levels = new BuildingPrefab[5];
        /// <summary>A city service building (one non-spawnable prefab cloned from a vanilla template), not a growable.</summary>
        public bool IsService;
        /// <summary>Service designs: core ServiceType id ("police", "power-solar", ...).</summary>
        public string ServiceTypeId;
        /// <summary>Service designs: template, ratio and scaled figures at the last registration.</summary>
        public ServiceFigures Figures;
        /// <summary>The design was saved with another zone/density this session, so this zone variant is no longer
        /// generated: its prefabs stay registered (prefabs can't be removed and buildings may still use them) but it is
        /// never offered for new buildings or natural growth, and Systems.DesignMigrationSystem rebuilds its placed
        /// copies on a live variant. Cleared when the design is saved back to a zone that matches it.</summary>
        public bool Retired;

        public static string ServicePrefabName(string configId) => $"{configId}_Service";

        public static string PrefabName(string designId, int level) => $"{designId}_L{level}";
    }

    /// <summary>Main-thread registry of everything Architecte added to the PrefabSystem, with an Entity lookup
    /// for the level-up steering system. Prefab entities live for the whole session (they survive city loads),
    /// but the entity map is rebuilt lazily after each load anyway.</summary>
    public static class PrefabRegistry
    {
        private static readonly Dictionary<string, RegisteredDesign> s_Designs = new Dictionary<string, RegisteredDesign>();
        /// <summary>Prefab entity → (design, level), robust against PrefabSystem.UpdatePrefab giving a prefab a new
        /// entity (Core Placement/PrefabEntityIndex: a stale miss falls back to the prefab object).</summary>
        private static readonly PrefabEntityIndex<Entity, PrefabBase, (RegisteredDesign design, int level)> s_Index =
            new PrefabEntityIndex<Entity, PrefabBase, (RegisteredDesign, int)>();
        private static PrefabSystem s_PrefabSystem;
        private static PrefabEntityIndex<Entity, PrefabBase, (RegisteredDesign design, int level)>.PrefabOf s_PrefabOf;
        private static PrefabEntityIndex<Entity, PrefabBase, (RegisteredDesign design, int level)>.EntityOf s_EntityOf;

        public static IEnumerable<RegisteredDesign> Designs => s_Designs.Values;
        /// <summary>Growable variants only (what the zone spawner, level-up and growable tests deal with).</summary>
        public static IEnumerable<RegisteredDesign> Growables { get { foreach (var d in s_Designs.Values) if (!d.IsService) yield return d; } }
        public static bool HasServices { get { foreach (var d in s_Designs.Values) if (d.IsService) return true; return false; } }

        /// <summary>The service registration of a config (null when it isn't a registered service design).</summary>
        public static RegisteredDesign ServiceFor(string configId)
        {
            foreach (var d in s_Designs.Values) if (d.IsService && d.ConfigId == configId) return d;
            return null;
        }
        public static int Count => s_Designs.Count;

        public static void Add(RegisteredDesign d)
        {
            s_Designs[d.DesignId] = d;
            s_Index.Invalidate();
        }

        /// <summary>Call after PrefabSystem.UpdatePrefab was requested for one of our prefabs (its entity changes when
        /// the PrefabSystem processes it, the next PrefabSystem update).</summary>
        public static void PrefabEntityChanging() => s_Index.Invalidate();

        /// <summary>Lookups the prefab fallback answered because the entity map was stale (diagnostics, autotest).</summary>
        public static int StaleRepairs => s_Index.Repairs;

        public static bool TryGet(string designId, out RegisteredDesign d) => s_Designs.TryGetValue(designId, out d);

        /// <summary>Live variants of a config (retired zone variants left out: never build new copies on those).</summary>
        public static List<RegisteredDesign> ForConfig(string configId)
        {
            var list = new List<RegisteredDesign>();
            foreach (var d in s_Designs.Values) if (d.ConfigId == configId && !d.Retired) list.Add(d);
            return list;
        }

        /// <summary>Every variant ever registered for a config this session, retired ones included.</summary>
        public static List<RegisteredDesign> ForConfigAll(string configId)
        {
            var list = new List<RegisteredDesign>();
            foreach (var d in s_Designs.Values) if (d.ConfigId == configId) list.Add(d);
            return list;
        }

        public static void InvalidateEntityMap() => s_Index.Invalidate();

        public static void EnsureEntityMap(PrefabSystem prefabSystem)
        {
            if (prefabSystem != null && prefabSystem != s_PrefabSystem)
            {
                s_PrefabSystem = prefabSystem;
                s_PrefabOf = (Entity e, out PrefabBase p) => { p = null; return e != Entity.Null && prefabSystem.TryGetPrefab(e, out p); };
                s_EntityOf = (PrefabBase p, out Entity e) => prefabSystem.TryGetEntity(p, out e);
                s_Index.Invalidate();
            }
            if (!s_Index.IsDirty) return;
            s_Index.Rebuild(Entries(), s_EntityOf);
        }

        private static IEnumerable<KeyValuePair<PrefabBase, (RegisteredDesign, int)>> Entries()
        {
            foreach (var d in s_Designs.Values)
                for (var i = 0; i < 5; i++)
                    if (d.Levels[i] != null) yield return new KeyValuePair<PrefabBase, (RegisteredDesign, int)>(d.Levels[i], (d, i + 1));
        }

        /// <summary>The design and level of a prefab entity. A miss in the entity map falls back to the prefab object
        /// behind the entity and repairs the map (see <see cref="PrefabEntityIndex{TEntity,TPrefab,TValue}"/>): after
        /// PrefabSystem.UpdatePrefab the prefab has a new entity, and nothing guarantees the map was rebuilt after that
        /// happened (the "Edit design" button vanished after editing a placed service building).</summary>
        public static bool TryGetByEntity(Entity prefabEntity, out RegisteredDesign design, out int level)
        {
            if (s_Index.TryGet(prefabEntity, s_PrefabOf, s_EntityOf, out var v)) { design = v.design; level = v.level; return true; }
            design = null; level = 0; return false;
        }

        /// <summary>Entity of the same design's prefab at the given level (1..5), or Entity.Null.</summary>
        public static Entity GetLevelEntity(PrefabSystem prefabSystem, RegisteredDesign d, int level)
        {
            if (level < 1 || level > 5 || d.Levels[level - 1] == null) return Entity.Null;
            return prefabSystem.TryGetEntity(d.Levels[level - 1], out var e) ? e : Entity.Null;
        }
    }
}
