using System;
using System.Collections.Generic;
using System.Text;
using Game.Prefabs;
using Game.Zones;
using Unity.Collections;
using Unity.Entities;

namespace Architecte.Mod.Prefabs
{
    public sealed class ZoneInfo
    {
        public ZonePrefab Prefab;
        public Entity Entity;
        public string Name;
        public string Theme;
        public AreaType Area;
        public bool Office;
        public bool HasProps;
        public ZonePropertiesData Props;
        public bool HasZoneData;
        public ZoneData Data;

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"'{Name}' theme='{Theme}' area={Area} office={Office} entity={Entity.Index}");
            if (HasZoneData) sb.Append($" maxHeight={Data.m_MaxHeight} flags={Data.m_ZoneFlags}");
            if (HasProps) sb.Append($" residentialProps={Props.m_ResidentialProperties} spaceMult={Props.m_SpaceMultiplier} scaleResidentials={Props.m_ScaleResidentials} ignoreLandValue={Props.m_IgnoreLandValue}");
            return sb.ToString();
        }
    }

    /// <summary>Reads all ZonePrefabs (names are only known at runtime: see INGAME_TEST_1 open questions).</summary>
    public static class ZoneCatalog
    {
        public static List<ZoneInfo> Read(EntityManager em, PrefabSystem prefabSystem, EntityQuery zoneQuery)
        {
            var list = new List<ZoneInfo>();
            using (var entities = zoneQuery.ToEntityArray(Allocator.Temp))
            {
                foreach (var e in entities)
                {
                    if (!prefabSystem.TryGetPrefab<ZonePrefab>(e, out var zone) || zone == null) continue;
                    var info = new ZoneInfo
                    {
                        Prefab = zone, Entity = e, Name = zone.name, Area = zone.m_AreaType, Office = zone.m_Office,
                        Theme = zone.TryGet<ThemeObject>(out var theme) && theme.m_Theme != null ? theme.m_Theme.name : "",
                    };
                    if (em.HasComponent<ZonePropertiesData>(e)) { info.HasProps = true; info.Props = em.GetComponentData<ZonePropertiesData>(e); }
                    if (em.HasComponent<ZoneData>(e)) { info.HasZoneData = true; info.Data = em.GetComponentData<ZoneData>(e); }
                    list.Add(info);
                }
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        /// <summary>Residential medium zones (by name; one or more per theme incl. "Row" variants). Spike choice.</summary>
        public static List<ZoneInfo> ResidentialMedium(List<ZoneInfo> all)
        {
            var result = new List<ZoneInfo>();
            foreach (var z in all)
                if (z.Area == AreaType.Residential && !z.Office && z.Name.IndexOf("Medium", StringComparison.OrdinalIgnoreCase) >= 0)
                    result.Add(z);
            return result;
        }

        public static string Slug(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s) sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
            return sb.ToString();
        }
    }
}
