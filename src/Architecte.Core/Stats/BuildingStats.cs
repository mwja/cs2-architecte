using System;
using Architecte.Core.Config;
using Architecte.Core.Massing;

namespace Architecte.Core.Stats
{
    /// <summary>Zone values the game uses in its household / worker formulas (read from the ZonePrefab's
    /// ZoneProperties at runtime by the game layer). Our prefabs override ResidentialProperties and
    /// SpaceMultiplier through a BuildingProperties component.
    /// IMPORTANT (verified, decompiled BuildingProperties/ZoneProperties): when a prefab HAS BuildingProperties the game uses
    /// m_ResidentialProperties VERBATIM as the household count (no level/lot scaling) and also takes the allowed resources
    /// from it, so the game layer writes BuildingStats.Households (not ResidentialProperties) and copies the zone's resources.</summary>
    public struct ZoneParams
    {
        public int ResidentialProperties;
        public float SpaceMultiplier;
        public bool ScaleResidentials;

        public ZoneParams(int residentialProperties, float spaceMultiplier, bool scaleResidentials)
        {
            ResidentialProperties = residentialProperties;
            SpaceMultiplier = spaceMultiplier;
            ScaleResidentials = scaleResidentials;
        }
    }

    /// <summary>Exact reproduction of the vanilla CS2 formulas (decompiled ZoneProperties / CompanyUtils):
    /// <code>
    /// scale      = ScaleResidentials ? (1 + 0.25*(level-1)) * (lotW*lotD) : 1
    /// households = round(scale * ResidentialProperties)
    /// workers    = ceil(MaxWorkersPerCell * lotW*lotD * (1 + 0.5*level) * SpaceMultiplier)
    /// </code>
    /// Arithmetic is single-precision float, as in the game (Unity math). round() is assumed to be
    /// Mathf.RoundToInt, which rounds halves to even (System.Math.Round default); ceil is Mathf.CeilToInt.</summary>
    public static class VanillaStats
    {
        public static float ResidentialScale(bool scaleResidentials, int lotW, int lotD, int level)
            => scaleResidentials ? (1f + 0.25f * (level - 1)) * (lotW * lotD) : 1f;

        public static int Households(ZoneParams zone, int lotW, int lotD, int level)
            => Households(zone.ResidentialProperties, zone.ScaleResidentials, lotW, lotD, level);

        public static int Households(int residentialProperties, bool scaleResidentials, int lotW, int lotD, int level)
        {
            var scale = ResidentialScale(scaleResidentials, lotW, lotD, level);
            return (int)System.Math.Round((double)(scale * residentialProperties));
        }

        public static int Workers(float maxWorkersPerCell, int lotW, int lotD, int level, float spaceMultiplier)
        {
            float v = maxWorkersPerCell * (lotW * lotD) * (1f + 0.5f * level) * spaceMultiplier;
            return (int)System.Math.Ceiling((double)v);
        }

        public static int Workers(ZoneParams zone, float maxWorkersPerCell, int lotW, int lotD, int level)
            => Workers(maxWorkersPerCell, lotW, lotD, level, zone.SpaceMultiplier);
    }

    /// <summary>TUNABLE constants of the floor-area model. All areas are gross floor area (m²).
    /// Change the defaults here (or pass a custom instance) to rebalance.</summary>
    public sealed class StatsTuning
    {
        // ---- TUNABLE: m² of residential GFA per household, by density ----
        public float AreaPerHouseholdLow { get; set; } = 140f;
        public float AreaPerHouseholdMedium { get; set; } = 90f;
        public float AreaPerHouseholdHigh { get; set; } = 75f;

        // ---- TUNABLE: m² of GFA per worker, by floor use ----
        public float AreaPerWorkerCommercial { get; set; } = 35f;
        public float AreaPerWorkerOffice { get; set; } = 20f;
        public float AreaPerWorkerIndustrial { get; set; } = 60f;

        // ---- TUNABLE: clamps (so a giant tower on a small lot stays sane) ----
        /// <summary>Reference vanilla high-density ResidentialProperties (per cell, before level scaling).
        /// PROVISIONAL until confirmed from the ZonePrefab values.</summary>
        public int ReferenceHighDensityResidentialProperties { get; set; } = 8;
        /// <summary>Max households = ceil(factor × vanilla high-density scaled households for this lot and level).</summary>
        public float HouseholdClampFactor { get; set; } = 1.5f;
        /// <summary>Reference vanilla high-density jobs per cell before the level factor, i.e.
        /// MaxWorkersPerCell × SpaceMultiplier of a typical dense company/zone. PROVISIONAL until confirmed.</summary>
        public float ReferenceHighDensityWorkersPerCell { get; set; } = 8f;
        /// <summary>Max jobs = factor × ReferenceHighDensityWorkersPerCell × lot cells × (1 + 0.5·level).</summary>
        public float JobClampFactor { get; set; } = 1.5f;
        /// <summary>Lower bound for a non-zero SpaceMultiplier, so a building with jobs never gets 0 workers.</summary>
        public float MinSpaceMultiplier { get; set; } = 0.05f;

        public static StatsTuning Default { get; } = new StatsTuning();

        public float AreaPerHousehold(Density d) => d == Density.Low ? AreaPerHouseholdLow : d == Density.Medium ? AreaPerHouseholdMedium : AreaPerHouseholdHigh;
    }

    /// <summary>Gross floor area by use, summed from a massing.</summary>
    public struct FloorAreas
    {
        public float Residential, Commercial, Office, Industrial, Parking, Service;
        public float Total => Residential + Commercial + Office + Industrial + Parking + Service;

        public static FloorAreas From(BuildingMassing massing)
        {
            if (massing == null) throw new ArgumentNullException(nameof(massing));
            var a = new FloorAreas();
            foreach (var v in massing.Volumes)
            {
                var g = v.GrossFloorArea;
                if (g <= 0 || float.IsNaN(g)) continue;
                switch (v.Use)
                {
                    case FloorUse.Residential: a.Residential += g; break;
                    case FloorUse.Commercial: a.Commercial += g; break;
                    case FloorUse.Office: a.Office += g; break;
                    case FloorUse.Industrial: a.Industrial += g; break;
                    case FloorUse.Parking: a.Parking += g; break;
                    default: a.Service += g; break;
                }
            }
            return a;
        }
    }

    /// <summary>Result of the floor-area model for one building level: the BuildingProperties values to write
    /// on the prefab, plus what the game is expected to show.</summary>
    public sealed class BuildingStats
    {
        public int Level { get; set; }
        public FloorAreas Areas { get; set; }
        /// <summary>BuildingProperties.m_ResidentialProperties to write (≥ 1 for residential / mixed-use zones).</summary>
        public int ResidentialProperties { get; set; }
        /// <summary>BuildingProperties.m_SpaceMultiplier to write.</summary>
        public float SpaceMultiplier { get; set; }
        /// <summary>Households the game will compute from ResidentialProperties (vanilla formula).</summary>
        public int Households { get; set; }
        /// <summary>Workplaces the game will compute for a company with the typical MaxWorkersPerCell.</summary>
        public int Jobs { get; set; }
        /// <summary>Unclamped floor-area targets, for diagnostics.</summary>
        public float TargetHouseholds { get; set; }
        public float TargetJobs { get; set; }
        public bool HouseholdsClamped { get; set; }
        public bool JobsClamped { get; set; }
    }

    /// <summary>Floor-area based stats: picks BuildingProperties values so that the game's own formulas
    /// (<see cref="VanillaStats"/>) yield households ≈ residential GFA / area-per-household and
    /// jobs ≈ Σ non-residential GFA / area-per-worker.</summary>
    public static class FloorAreaStats
    {
        /// <param name="massing">The building massing at this level.</param>
        /// <param name="lotW">Lot width in cells (needed by the game formulas).</param>
        /// <param name="lotD">Lot depth in cells.</param>
        /// <param name="zoneParams">The zone's vanilla parameters (ScaleResidentials is used as-is; its
        /// SpaceMultiplier is kept for buildings without job floor area).</param>
        /// <param name="typicalMaxWorkersPerCell">A typical company MaxWorkersPerCell for this zone.</param>
        /// <param name="minHouseholds">Lower bound for the expected households (used to enforce monotonicity
        /// across levels; see <see cref="ComputeLevels"/>).</param>
        public static BuildingStats Compute(BuildingMassing massing, int lotW, int lotD, ZoneKind zone, Density density, int level,
            ZoneParams zoneParams, float typicalMaxWorkersPerCell, StatsTuning? tuning = null, int minHouseholds = 0)
        {
            if (level < 1 || level > 5) throw new ArgumentOutOfRangeException(nameof(level), level, "Level must be 1..5");
            if (lotW < 1 || lotD < 1) throw new ArgumentOutOfRangeException(nameof(lotW), "Lot size must be positive");
            var t = tuning ?? StatsTuning.Default;
            var areas = FloorAreas.From(massing);
            var result = new BuildingStats { Level = level, Areas = areas };

            // ---------------- households ----------------
            var residentialZone = zone == ZoneKind.Residential || zone == ZoneKind.MixedUse;
            var targetH = areas.Residential / t.AreaPerHousehold(density);
            result.TargetHouseholds = targetH;
            var scale = VanillaStats.ResidentialScale(zoneParams.ScaleResidentials, lotW, lotD, level);
            var maxH = (int)System.Math.Ceiling(t.HouseholdClampFactor *
                VanillaStats.Households(t.ReferenceHighDensityResidentialProperties, true, lotW, lotD, level));
            var wantH = (int)System.Math.Round(targetH);
            if (areas.Residential > 0 || residentialZone) wantH = System.Math.Max(1, wantH);
            if (wantH > maxH) { wantH = maxH; result.HouseholdsClamped = true; }
            wantH = System.Math.Max(wantH, minHouseholds);
            var rp = 0;
            if (wantH > 0)
            {
                rp = System.Math.Max(1, (int)System.Math.Round(wantH / (double)scale));
                // Never fall below the wanted count (keeps level-up monotonic); step up if rounding lost some.
                while (VanillaStats.Households(rp, zoneParams.ScaleResidentials, lotW, lotD, level) < wantH) rp++;
            }
            result.ResidentialProperties = rp;
            result.Households = rp == 0 ? 0 : VanillaStats.Households(rp, zoneParams.ScaleResidentials, lotW, lotD, level);

            // ---------------- jobs ----------------
            var targetJ = areas.Commercial / t.AreaPerWorkerCommercial
                        + areas.Office / t.AreaPerWorkerOffice
                        + areas.Industrial / t.AreaPerWorkerIndustrial;
            result.TargetJobs = targetJ;
            var levelCells = (lotW * lotD) * (1f + 0.5f * level);
            var denom = typicalMaxWorkersPerCell * levelCells;
            if (targetJ > 0 && denom > 0)
            {
                var maxJ = t.JobClampFactor * t.ReferenceHighDensityWorkersPerCell * levelCells;
                var wantJ = targetJ;
                if (wantJ > maxJ) { wantJ = maxJ; result.JobsClamped = true; }
                var sm = (float)(wantJ / denom);
                if (sm < t.MinSpaceMultiplier) sm = t.MinSpaceMultiplier;
                result.SpaceMultiplier = sm;
            }
            else result.SpaceMultiplier = zoneParams.SpaceMultiplier;
            result.Jobs = targetJ > 0 ? VanillaStats.Workers(typicalMaxWorkersPerCell, lotW, lotD, level, result.SpaceMultiplier) : 0;
            return result;
        }

        /// <summary>Stats for levels 1..5 of one design. massingByLevel[i] is the massing used by level i+1
        /// (levels sharing a geometry level pass the same massing). Households are made non-decreasing with
        /// level, as the game's level-up requires the new prefab's residential count to be ≥ the current one.</summary>
        public static BuildingStats[] ComputeLevels(BuildingMassing[] massingByLevel, int lotW, int lotD, ZoneKind zone, Density density,
            ZoneParams zoneParams, float typicalMaxWorkersPerCell, StatsTuning? tuning = null)
        {
            if (massingByLevel == null || massingByLevel.Length != 5) throw new ArgumentException("Need exactly 5 massings (levels 1..5)", nameof(massingByLevel));
            var result = new BuildingStats[5];
            var prev = 0;
            for (var i = 0; i < 5; i++)
            {
                result[i] = Compute(massingByLevel[i], lotW, lotD, zone, density, i + 1, zoneParams, typicalMaxWorkersPerCell, tuning, prev);
                prev = result[i].Households;
            }
            return result;
        }
    }
}
