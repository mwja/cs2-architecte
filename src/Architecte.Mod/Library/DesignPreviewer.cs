using System;
using System.Collections.Generic;
using System.Linq;
using Architecte.Core.Config;
using Architecte.Mod.Prefabs;
using Architecte.Mod.Services;

namespace Architecte.Mod.Library
{
    /// <summary>IDesignPreviewer: runs the core generator (LOD0 only, no LODs, no prefabs or assets touched) with
    /// the first matching zone's real parameters when known.</summary>
    public sealed class DesignPreviewer : IDesignPreviewer
    {
        public DesignPreview Preview(BuildingConfig config)
        {
            var p = new DesignPreview();
            if (config == null) { p.Warnings.Add("No design."); return p; }
            p.Width = config.Width;
            p.Depth = config.Depth;
            try
            {
                var cfg = DesignLibrary.Clone(config);
                if (string.IsNullOrEmpty(cfg.Id)) cfg.Id = "preview";
                if (string.IsNullOrWhiteSpace(cfg.Name)) cfg.Name = "Preview";
                var errors = BuildingConfigSerializer.Validate(cfg);
                if (errors.Count > 0) { p.Warnings.AddRange(errors); return p; }

                var service = Architecte.Core.Generation.BuildingProfile.ServiceTypeOf(cfg);
                var zones = service != null ? ZoneCatalog.For(ZoneCatalog.Snapshot, service.AppearanceZone, service.AppearanceDensity) : ZoneCatalog.For(ZoneCatalog.Snapshot, cfg.Zone, cfg.Density);
                if (ZoneCatalog.Snapshot.Count > 0 && zones.Count == 0 && service == null)
                    p.Warnings.Add($"No zone in this game matches {cfg.Zone} / {cfg.Density}: the design would not be registered.");
                var zone = zones.FirstOrDefault();

                var gen = DesignRegistrar.Generator.Generate(cfg, DesignRegistrar.Options(cfg, zone, meshes: true, lods: false));
                p.Cells = gen.Layout.ToArray().Select(c => (byte)c).ToArray();
                p.ParkingSpots = gen.ParkingSpots;
                p.RearParkingSpots = gen.Site.RearAccessSpotCount;
                p.FloorsMin = gen.TargetFloors[0];
                p.FloorsMax = gen.TargetFloors[4];
                p.FloorsCap = service != null ? Architecte.Core.Generation.FloorRange.ServiceCap(cfg) : Architecte.Core.Generation.FloorRange.Cap(cfg.Zone, cfg.Density);
                var per = new int[5];
                for (var i = 0; i < 5; i++) per[i] = Architecte.Core.Layout.BasementParking.PerMarker(BasementParkingBuilder.SpaceMultiplierFor(zone, gen.Stats[i]));
                var basement = Architecte.Core.Layout.BasementParking.Plan(cfg, gen.Layout, SiteLaneBuilder.Enabled ? gen.Site : Architecte.Core.Layout.SitePlan.Empty, gen.Stats, per);
                p.BasementLevels = basement[0].BasementLevels;
                for (var level = 1; level <= 5; level++)
                {
                    var g = gen.ForLevel(level);
                    var st = gen.Stats[level - 1];
                    p.Levels.Add(new LevelPreview
                    {
                        Level = level,
                        HeightMeters = g.HeightMeters,
                        Floors = g.Floors,
                        Households = st.Households,
                        Jobs = st.Jobs,
                        Triangles = g.Lod0?.TriangleCount ?? 0,
                        BasementParking = basement[level - 1].Capacity,
                        Boxes = Boxes(g.Massing),
                    });
                    if (zone != null && zone.HasZoneData && zone.Data.m_MaxHeight > 0 && g.HeightMeters > zone.Data.m_MaxHeight)
                        p.Warnings.Add($"Level {level} is {g.HeightMeters:0.#} m tall, above the zone's height limit ({zone.Data.m_MaxHeight} m).");
                }
                if (service != null)
                {
                    var template = ServicePrefabBuilder.TemplateFor(cfg);
                    if (template == null) p.Warnings.Add($"Service template '{Architecte.Core.Generation.BuildingProfile.TemplateName(cfg)}' is not in this game: the design would not be registered.");
                    else
                    {
                        var f = ServicePrefabBuilder.Figures(cfg, gen, template);
                        p.ServiceTemplate = template.Name;
                        p.ServiceRatio = f.Ratio;
                        foreach (var st in f.Stats) p.ServiceStats.Add(new KeyValuePair<string, string>(st.Key, st.Text));
                        var fleetHint = f.Fleet.Hint(); // bays beyond the cap, or fewer bays than the size would give
                        if (fleetHint != null) p.Warnings.Add(fleetHint);
                    }
                }
                foreach (var issue in gen.LayoutIssues) p.Warnings.Add($"{issue.Severity}: {issue.Message}");
            }
            catch (Exception e)
            {
                p.Warnings.Add("Generation failed: " + e.Message);
                Mod.Log.Warn(e, "[Architecte] Preview failed");
            }
            return p;
        }

        private static List<MassBox> Boxes(Architecte.Core.Massing.BuildingMassing? m)
        {
            var list = new List<MassBox>();
            if (m == null) return list;
            foreach (var v in m.Volumes)
            {
                if (v.TopY <= 0f || v.Footprint.Area <= 0f) continue;
                list.Add(new MassBox
                {
                    X0 = v.Footprint.MinX, Z0 = v.Footprint.MinZ, X1 = v.Footprint.MaxX, Z1 = v.Footprint.MaxZ,
                    Base = Math.Max(0f, v.BaseY), Top = v.TopY, Floors = v.Floors,
                });
            }
            return list;
        }
    }
}
