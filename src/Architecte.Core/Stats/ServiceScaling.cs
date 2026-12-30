using System;
using Architecte.Core.Generation;
using Architecte.Core.Layout;

namespace Architecte.Core.Stats
{
    /// <summary>How much of its vanilla template a service design is worth (docs/SERVICES_DESIGN.md §6).
    /// r = our size / the template's size. Civic buildings (floor-area basis) are clamped to
    /// [<see cref="MinRatio"/>, <see cref="MaxRatio"/>]: a small station still gets a useful fleet. Power plants
    /// (lot-area basis) are clamped to [<see cref="PlantMinRatio"/>, <see cref="MaxRatio"/>] only, so their output per
    /// lot cell stays the template's (a 6x6 solar plant is ~1.4 % of the 36x69 vanilla one, so ~1.4 % of its MW,
    /// cost, workers and upkeep) instead of half a vanilla plant on a few cells. Capacities, workers, upkeep,
    /// consumption, production, pollution and construction cost all scale by r, so value per cost stays the
    /// template's. Ranges, magnitudes, purposes and flags are never scaled.</summary>
    public static class ServiceScaling
    {
        public const float MinRatio = 0.5f;
        public const float MaxRatio = 2f;
        /// <summary>Floor of the lot-area ratio (power plants): keeps every figure above zero for absurdly small
        /// plants. Only reached by solar lots under 25 cells (a 1x1 solar plant: 2 MW, ~25x vanilla per cell) and gas
        /// lots under ~10 cells; the 6x6 / 8x6 plants the UI suggests keep the template's exact per-cell output.</summary>
        public const float PlantMinRatio = 0.01f;

        /// <summary>Estimated gross floor area of a civic template per m² of its lot: vanilla stations and clinics are
        /// about two storeys covering ~60 % of the lot.</summary>
        public const float TemplateFloorAreaPerLotArea = 1.2f;

        public const float CellArea = LotLayout.CellSize * LotLayout.CellSize;

        /// <summary>Unclamped size ratio for <paramref name="type"/>: floor area (civic) or lot area (plants).
        /// <paramref name="floorArea"/>: our gross floor area in m² (excluding parking).</summary>
        public static float RawRatio(ServiceType type, int lotWidth, int lotDepth, float floorArea, int templateLotWidth, int templateLotDepth)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            var templateCells = System.Math.Max(1, templateLotWidth) * System.Math.Max(1, templateLotDepth);
            if (type.Basis == ServiceScaleBasis.LotArea)
                return (float)(System.Math.Max(1, lotWidth) * System.Math.Max(1, lotDepth)) / templateCells;
            var templateFloor = templateCells * CellArea * TemplateFloorAreaPerLotArea;
            return System.Math.Max(0f, floorArea) / templateFloor;
        }

        /// <summary>Civic clamp, [<see cref="MinRatio"/>, <see cref="MaxRatio"/>].</summary>
        public static float Clamp(float r) => Clamp(r, MinRatio);

        /// <summary>Clamp for <paramref name="type"/>'s basis: lot area → [<see cref="PlantMinRatio"/>, max], floor
        /// area → [<see cref="MinRatio"/>, max].</summary>
        public static float Clamp(ServiceType type, float r) => Clamp(r, MinFor(type));

        /// <summary>The type's lower clamp (<see cref="ServiceType.MinRatio"/>): plants <see cref="PlantMinRatio"/>, civic
        /// <see cref="MinRatio"/>, schools <see cref="ServiceTypes.EducationMinRatio"/>.</summary>
        public static float MinFor(ServiceType type) => type != null ? type.MinRatio : MinRatio;

        private static float Clamp(float r, float min) => float.IsNaN(r) ? min : r < min ? min : r > MaxRatio ? MaxRatio : r;

        public static float Ratio(ServiceType type, int lotWidth, int lotDepth, float floorArea, int templateLotWidth, int templateLotDepth)
            => Clamp(type, RawRatio(type, lotWidth, lotDepth, floorArea, templateLotWidth, templateLotDepth));

        /// <summary>v × r rounded half away from zero; at least 1 when v was positive (a 6-car station never becomes 0).
        /// Zero and negative values are returned unchanged.</summary>
        public static int Scale(int v, float r)
        {
            if (v <= 0) return v;
            var s = System.Math.Round((double)v * r, MidpointRounding.AwayFromZero);
            if (s < 1) return 1;
            return s > int.MaxValue ? int.MaxValue : (int)s;
        }

        /// <summary>Vehicle capacity of a service design with service bays: one vehicle per usable bay slot, at least 1
        /// (a station without a vehicle is useless; the validator flags bays without a road) and at most
        /// <see cref="MaxRatio"/> × the template's capacity (bays are cheap to paint; workers, upkeep and cost still
        /// follow the floor area). <paramref name="templateCapacity"/> ≤ 0 (no such vehicles) → 0.</summary>
        public static int BayVehicleCount(int slots, int templateCapacity)
        {
            if (templateCapacity <= 0) return 0;
            var cap = Scale(templateCapacity, MaxRatio);
            return slots < 1 ? 1 : slots > cap ? cap : slots;
        }

        /// <summary>Float values (pollution, efficiencies that are amounts): v × r, unchanged when ≤ 0.</summary>
        public static float Scale(float v, float r) => v <= 0f ? v : v * r;
    }
}
