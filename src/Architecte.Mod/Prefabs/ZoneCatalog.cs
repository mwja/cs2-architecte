using System;
using System.Collections.Generic;
using System.Text;
using Architecte.Core.Config;
using Architecte.Core.Stats;
using Game.Buildings;
using Game.Economy;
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
        public string Slug;
        public string Theme;
        public AreaType Area;
        public bool Office;
        public bool HasProps;
        public ZonePropertiesData Props;
        public bool HasZoneData;
        public ZoneData Data;
        public ZoneDensity GameDensity;
        /// <summary>A base-game zone (Core VariantPlan.BaseZoneNames, and the prefab carries no DLC / asset pack
        /// component): the only zones new variants are registered for. Region packs, DLC and mod zones are not.</summary>
        public bool IsBase;
        /// <summary>Our classification (null = not a zone Architecte builds for).</summary>
        public ZoneKind? Kind;
        public string ClassifyNote = "";

        public ZoneParams Params => HasProps
            ? new ZoneParams(Math.Max(0, (int)Math.Round(Props.m_ResidentialProperties)), Props.m_SpaceMultiplier, Props.m_ScaleResidentials)
            : new ZoneParams(1, 1f, false);

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"'{Name}' theme='{Theme}' area={Area} office={Office} entity={Entity.Index}");
            if (HasZoneData) sb.Append($" maxHeight={Data.m_MaxHeight} flags={Data.m_ZoneFlags}");
            if (HasProps) sb.Append($" residentialProps={Props.m_ResidentialProperties} spaceMult={Props.m_SpaceMultiplier} scaleResidentials={Props.m_ScaleResidentials} ignoreLandValue={Props.m_IgnoreLandValue} sold={Props.m_AllowedSold}");
            sb.Append($" gameDensity={GameDensity} -> architecte={(Kind.HasValue ? Kind.Value.ToString() : "none")}{(IsBase ? " base" : "")} {ClassifyNote}");
            return sb.ToString();
        }
    }

    /// <summary>Reads all ZonePrefabs and maps BuildingConfig (ZoneKind, Density) to the matching zones of
    /// every theme. Classification uses the zone's own data where the game does (PropertyUtils.GetZoneDensity:
    /// residential density from ZonePropertiesData, office from ZoneFlags, commercial from space multiplier),
    /// plus name heuristics for the cases data can't tell apart (LowRent, Mixed).</summary>
    public static class ZoneCatalog
    {
        /// <summary>Snapshot taken at registration (main thread), used by the previewer and the registrar.</summary>
        public static List<ZoneInfo> Snapshot { get; set; } = new List<ZoneInfo>();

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
                        Prefab = zone, Entity = e, Name = zone.name, Slug = Slug(zone.name), Area = zone.m_AreaType, Office = zone.m_Office,
                        Theme = zone.TryGet<ThemeObject>(out var theme) && theme.m_Theme != null ? theme.m_Theme.name : "",
                    };
                    // We run BEFORE PrefabInitializeSystem, so the zones' ECS data (ZonePropertiesData) is still all
                    // zeros at boot (seen in-game 2026-12-28). Build it from the managed ZoneProperties component
                    // exactly like ZoneProperties.Initialize does; fall back to ECS data if it's already filled.
                    if (zone.TryGet<ZoneProperties>(out var zp))
                    {
                        info.HasProps = true;
                        info.Props = new ZonePropertiesData
                        {
                            m_ScaleResidentials = zp.m_ScaleResidentials,
                            m_ResidentialProperties = zp.m_ResidentialProperties,
                            m_SpaceMultiplier = zp.m_SpaceMultiplier,
                            m_FireHazardMultiplier = zp.m_FireHazardMultiplier,
                            m_IgnoreLandValue = zp.m_IgnoreLandValue,
                            m_AllowedSold = EconomyUtils.GetResources(zp.m_AllowedSold, Resource.NoResource),
                            m_AllowedManufactured = EconomyUtils.GetResources(zp.m_AllowedManufactured, Resource.NoResource),
                            m_AllowedStored = EconomyUtils.GetResources(zp.m_AllowedStored, Resource.NoResource),
                        };
                    }
                    else if (em.HasComponent<ZonePropertiesData>(e)) { info.HasProps = true; info.Props = em.GetComponentData<ZonePropertiesData>(e); }
                    if (em.HasComponent<ZoneData>(e)) { info.HasZoneData = true; info.Data = em.GetComponentData<ZoneData>(e); }
                    Classify(info);
                    // Base game: the known base zone names (a name list is the reliable part: region packs and
                    // DLC ship zones from the game's own database too), minus anything tagged as DLC / pack content.
                    info.IsBase = Architecte.Core.Placement.VariantPlan.IsBaseZoneName(info.Name) && !zone.Has<ContentPrerequisite>() && !zone.Has<AssetPackItem>();
                    list.Add(info);
                }
            }
            list.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
            return list;
        }

        private static bool NameHas(ZoneInfo z, string s) => z.Name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0;

        private static void Classify(ZoneInfo z)
        {
            if (!z.HasProps || z.Area == AreaType.None) { z.ClassifyNote = "(no zone data)"; return; }
            z.GameDensity = GameDensityOf(z.Area, z.Office, z.Props);

            if (z.Area == AreaType.Residential)
            {
                if (NameHas(z, "LowRent")) { z.ClassifyNote = "(low-rent housing: skipped)"; return; }
                if (z.Props.m_AllowedSold != Resource.NoResource || NameHas(z, "Mixed")) { z.Kind = ZoneKind.MixedUse; return; }
                z.Kind = ZoneKind.Residential;
            }
            else if (z.Area == AreaType.Commercial) z.Kind = ZoneKind.Commercial;
            else if (z.Area == AreaType.Industrial) z.Kind = z.Office ? ZoneKind.Office : ZoneKind.Industrial;
        }

        /// <summary>Copy of PropertyUtils.GetZoneDensity (Game.Buildings) using the managed prefab fields, because
        /// ZoneData/ZonePropertiesData aren't initialised yet when we register.</summary>
        internal static ZoneDensity GameDensityOf(AreaType area, bool office, ZonePropertiesData p)
        {
            switch (area)
            {
                case AreaType.Residential:
                    if (!p.m_ScaleResidentials) return ZoneDensity.Low;
                    return p.m_ResidentialProperties < p.m_SpaceMultiplier ? ZoneDensity.Medium : ZoneDensity.High;
                case AreaType.Commercial:
                    return p.m_SpaceMultiplier > 1f ? ZoneDensity.High : ZoneDensity.Low;
                case AreaType.Industrial:
                    if (office) return p.m_SpaceMultiplier < 10f ? ZoneDensity.Low : ZoneDensity.High;
                    return ZoneDensity.Low;
                default:
                    return ZoneDensity.Low;
            }
        }

        /// <summary>Does this zone accept a design of the given kind/density?
        /// Residential: exact density. Mixed use: any mixed zone. Commercial/office: Low -> low zones,
        /// Medium/High -> high zones. Industrial: any (the game has one industrial density).</summary>
        public static bool Matches(ZoneInfo z, ZoneKind kind, Density density)
        {
            if (z.Kind != kind) return false;
            switch (kind)
            {
                case ZoneKind.Residential:
                    return (int)z.GameDensity == (int)density; // ZoneDensity and Density are both Low/Medium/High
                case ZoneKind.Commercial:
                case ZoneKind.Office:
                    return density == Density.Low ? z.GameDensity == ZoneDensity.Low : z.GameDensity == ZoneDensity.High;
                default:
                    return true;
            }
        }

        /// <summary>Core view of zones for VariantPlan.</summary>
        public static List<Architecte.Core.Placement.ZoneCandidate> Candidates(IEnumerable<ZoneInfo> zones)
        {
            var list = new List<Architecte.Core.Placement.ZoneCandidate>();
            foreach (var z in zones) list.Add(new Architecte.Core.Placement.ZoneCandidate(z.Name, z.Theme, z.IsBase));
            return list;
        }

        public static List<ZoneInfo> For(IEnumerable<ZoneInfo> all, ZoneKind kind, Density density)
        {
            var result = new List<ZoneInfo>();
            foreach (var z in all) if (Matches(z, kind, density)) result.Add(z);
            return result;
        }

        /// <summary>Residential medium zones (spike test building).</summary>
        public static List<ZoneInfo> ResidentialMedium(List<ZoneInfo> all)
        {
            var result = For(all, ZoneKind.Residential, Density.Medium);
            if (result.Count > 0) return result;
            // Fallback to the phase-1 name heuristic.
            foreach (var z in all)
                if (z.Area == AreaType.Residential && !z.Office && NameHas(z, "Medium")) result.Add(z);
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
