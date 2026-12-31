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

        /// <summary>Most vehicles service bays can give, as a multiple of the template's fleet: police 24 (template 6),
        /// fire 16 (4), clinic 12 (3). A vanilla station plus its garage extension doubles its fleet (PoliceStation01
        /// 6 + 6, FireHouse01 4 + 4, MedicalClinic01 5 + 5); our size ratio r already reaches 2×, so bays may double that
        /// again, paid for vehicle by vehicle (<see cref="FleetExtras"/>). Police HQ has 20 + 10.</summary>
        public const float MaxBayFleetRatio = 4f;

        /// <summary>Vehicle capacity of a service design with service bays: one vehicle per usable bay slot, at least 1
        /// (a station without a vehicle is useless; the validator flags bays without a road) and at most
        /// <see cref="MaxBayFleetRatio"/> × the template's capacity. <paramref name="templateCapacity"/> ≤ 0 (no such
        /// vehicles) → 0.</summary>
        public static int BayVehicleCount(int slots, int templateCapacity)
        {
            if (templateCapacity <= 0) return 0;
            var cap = BayFleetCap(templateCapacity);
            return slots < 1 ? 1 : slots > cap ? cap : slots;
        }

        /// <summary>The bay fleet cap for a template capacity (<see cref="MaxBayFleetRatio"/> × it; 0 without vehicles).</summary>
        public static int BayFleetCap(int templateCapacity) => templateCapacity <= 0 ? 0 : Scale(templateCapacity, MaxBayFleetRatio);

        /// <summary>The fleet of a service design with <paramref name="slots"/> bay slots: the size-scaled fleet
        /// (template × r, what the design gets without bays), the bay count, the cap, and the extra vehicles beyond the
        /// size-scaled fleet that the bays add (these cost upkeep, workers and construction like a garage extension).</summary>
        public static BayFleet Fleet(int slots, int templateCapacity, float r)
        {
            if (templateCapacity <= 0) return new BayFleet(slots, 0, 0, 0);
            var baseFleet = Scale(templateCapacity, r);
            return new BayFleet(slots, baseFleet, BayFleetCap(templateCapacity), BayVehicleCount(slots, templateCapacity));
        }

        /// <summary>Upkeep per month, workplaces and construction cost added for the fleet's extra vehicles (vanilla
        /// garage extension prices per vehicle, <see cref="ServiceType.ExtraVehicle"/>). A fleet at or below the
        /// size-scaled one adds nothing (and saves nothing: the building's size sets its budget).</summary>
        public static (int upkeep, int workers, int cost) FleetExtras(ServiceType type, BayFleet fleet)
        {
            if (type == null) throw new ArgumentNullException(nameof(type));
            var n = fleet.Extra;
            if (n <= 0) return (0, 0, 0);
            var c = type.ExtraVehicle;
            return (c.Upkeep * n, (int)System.Math.Round(c.Workers * n, MidpointRounding.AwayFromZero), c.Cost * n);
        }

        /// <summary>Float values (pollution, efficiencies that are amounts): v × r, unchanged when ≤ 0.</summary>
        public static float Scale(float v, float r) => v <= 0f ? v : v * r;
    }

    /// <summary>A service bay fleet (<see cref="ServiceScaling.Fleet"/>).</summary>
    public readonly struct BayFleet
    {
        /// <summary>Usable bay slots.</summary>
        public readonly int Slots;
        /// <summary>The size-scaled fleet, template × r (the fleet without bays).</summary>
        public readonly int Base;
        /// <summary>Most vehicles bays can give (<see cref="ServiceScaling.MaxBayFleetRatio"/> × template).</summary>
        public readonly int Cap;
        /// <summary>The fleet: slots clamped to [1, cap].</summary>
        public readonly int Vehicles;

        public BayFleet(int slots, int baseFleet, int cap, int vehicles) { Slots = slots; Base = baseFleet; Cap = cap; Vehicles = vehicles; }

        /// <summary>Vehicles beyond the size-scaled fleet (paid like a garage extension).</summary>
        public int Extra => System.Math.Max(0, Vehicles - Base);
        /// <summary>Bay slots that stay empty because the fleet is capped.</summary>
        public int EmptySlots => System.Math.Max(0, Slots - Vehicles);
        public bool Capped => Cap > 0 && Slots > Cap;

        /// <summary>A line for the editor's warning list, or null: bays beyond the cap, or fewer bays than the
        /// building's size would give it vehicles.</summary>
        public string? Hint()
        {
            if (Cap <= 0 || Slots <= 0) return null;
            if (Capped) return $"Warning: {Slots} bay slots, but the fleet is capped at {Cap} vehicles; {EmptySlots} slots stay empty.";
            if (Vehicles < Base) return $"Info: {Slots} bay slot{(Slots == 1 ? "" : "s")} give {Vehicles} vehicle{(Vehicles == 1 ? "" : "s")}; without bays this building would get {Base}. Add bays (up to {Cap} vehicles).";
            return null;
        }

        public override string ToString() => $"{Vehicles} vehicles ({Slots} slots, size-scaled {Base}, cap {Cap}, extra {Extra})";
    }
}
