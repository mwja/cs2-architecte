using System.Collections.Generic;
using Game.Prefabs;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    /// <summary>One registered design variant: five BuildingPrefabs "{DesignId}_L1".."_L5" (same lot, same zone).</summary>
    public sealed class RegisteredDesign
    {
        /// <summary>Variant id = prefab base name: "{configId}_{zoneSlug}" (test design: "Architecte_Test_{zoneSlug}").</summary>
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

        public static string ServicePrefabName(string configId) => $"{configId}_Service";

        public static string PrefabName(string designId, int level) => $"{designId}_L{level}";
    }

    /// <summary>Main-thread registry of everything Architecte added to the PrefabSystem, with an Entity lookup
    /// for the level-up steering system. Prefab entities live for the whole session (they survive city loads),
    /// but the entity map is rebuilt lazily after each load anyway.</summary>
    public static class PrefabRegistry
    {
        private static readonly Dictionary<string, RegisteredDesign> s_Designs = new Dictionary<string, RegisteredDesign>();
        private static readonly Dictionary<Entity, (RegisteredDesign design, int level)> s_ByEntity = new Dictionary<Entity, (RegisteredDesign, int)>();
        private static bool s_MapDirty = true;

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
            s_MapDirty = true;
        }

        public static bool TryGet(string designId, out RegisteredDesign d) => s_Designs.TryGetValue(designId, out d);

        public static List<RegisteredDesign> ForConfig(string configId)
        {
            var list = new List<RegisteredDesign>();
            foreach (var d in s_Designs.Values) if (d.ConfigId == configId) list.Add(d);
            return list;
        }

        public static void InvalidateEntityMap() => s_MapDirty = true;

        public static void EnsureEntityMap(PrefabSystem prefabSystem)
        {
            if (!s_MapDirty) return;
            s_ByEntity.Clear();
            foreach (var d in s_Designs.Values)
                for (var i = 0; i < 5; i++)
                    if (d.Levels[i] != null && prefabSystem.TryGetEntity(d.Levels[i], out var e))
                        s_ByEntity[e] = (d, i + 1);
            s_MapDirty = false;
        }

        public static bool TryGetByEntity(Entity prefabEntity, out RegisteredDesign design, out int level)
        {
            if (s_ByEntity.TryGetValue(prefabEntity, out var v)) { design = v.design; level = v.level; return true; }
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
