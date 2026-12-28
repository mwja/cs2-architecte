using System;
using Architecte.Core.Generation;
using Architecte.Core.Layout;

namespace Architecte.Core.Stats
{
    /// <summary>How much of its vanilla template a service design is worth (docs/SERVICES_DESIGN.md §6).
    /// r = our size / the template's size, clamped to [<see cref="MinRatio"/>, <see cref="MaxRatio"/>]. Capacities,
    /// workers, upkeep, consumption, production, pollution and construction cost all scale by r, so value per cost
    /// stays the template's. Ranges, magnitudes, purposes and flags are never scaled.</summary>
    public static class ServiceScaling
    {
        public const float MinRatio = 0.5f;
        public const float MaxRatio = 2f;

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

        public static float Clamp(float r) => float.IsNaN(r) ? MinRatio : r < MinRatio ? MinRatio : r > MaxRatio ? MaxRatio : r;

        public static float Ratio(ServiceType type, int lotWidth, int lotDepth, float floorArea, int templateLotWidth, int templateLotDepth)
            => Clamp(RawRatio(type, lotWidth, lotDepth, floorArea, templateLotWidth, templateLotDepth));

        /// <summary>v × r rounded half away from zero; at least 1 when v was positive (a 6-car station never becomes 0).
        /// Zero and negative values are returned unchanged.</summary>
        public static int Scale(int v, float r)
        {
            if (v <= 0) return v;
            var s = System.Math.Round((double)v * r, MidpointRounding.AwayFromZero);
            if (s < 1) return 1;
            return s > int.MaxValue ? int.MaxValue : (int)s;
        }

        /// <summary>Float values (pollution, efficiencies that are amounts): v × r, unchanged when ≤ 0.</summary>
        public static float Scale(float v, float r) => v <= 0f ? v : v * r;
    }
}
