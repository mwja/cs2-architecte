using System;
using System.Collections.Generic;
using Architecte.Core.Math;

namespace Architecte.Core.Layout
{
    /// <summary>Which kind of vehicle a service type parks in its <see cref="CellFunction.ServiceBay"/> cells. Picks
    /// the default <see cref="BayFootprint"/>; the game layer replaces it with the slot of the vanilla special-vehicle
    /// parking lane that fits the service's real vehicles.</summary>
    public enum ServiceVehicleClass : byte
    {
        /// <summary>No ground vehicles (power plants, schools): bays are plain asphalt.</summary>
        None = 0,
        /// <summary>Patrol cars: "Invisible SpecialParking Lane - Perpendicular 2.9x5.9".</summary>
        Car = 1,
        /// <summary>Ambulances: the 3 x 7.7 m service slot.</summary>
        Van = 2,
        /// <summary>Fire engines: the 4 x 10.5 m service slot (two cells deep).</summary>
        Truck = 3,
    }

    /// <summary>One parking slot of a vehicle bay, perpendicular to the aisle: <see cref="Width"/> along the aisle
    /// edge, <see cref="Depth"/> away from it (metres; vanilla ParkingLane m_SlotSize).</summary>
    public readonly struct BayFootprint : IEquatable<BayFootprint>
    {
        public readonly float Width;
        public readonly float Depth;
        public BayFootprint(float width, float depth) { Width = width; Depth = depth; }
        public bool IsValid => Width > 0.5f && Depth > 0.5f;

        /// <summary>The vanilla service parking slot sizes (ParkingLotServiceDecal01 / 05 / LongServiceDecal02).</summary>
        public static BayFootprint Default(ServiceVehicleClass c)
        {
            switch (c)
            {
                case ServiceVehicleClass.Car: return new BayFootprint(2.9f, 5.9f);
                case ServiceVehicleClass.Van: return new BayFootprint(3f, 7.7f);
                case ServiceVehicleClass.Truck: return new BayFootprint(4f, 10.5f);
                default: return default;
            }
        }

        public bool Equals(BayFootprint o) => Width.Equals(o.Width) && Depth.Equals(o.Depth);
        public override bool Equals(object? obj) => obj is BayFootprint o && Equals(o);
        public override int GetHashCode() => Width.GetHashCode() * 397 ^ Depth.GetHashCode();
        public override string ToString() => $"{Width:0.##}x{Depth:0.##}";
    }

    /// <summary>One service vehicle parking slot, in lot space (X along the frontage, Z from the street, metres).</summary>
    public readonly struct ServiceBaySlot
    {
        /// <summary>The bay cell on the aisle (row-major index) and the road cell it faces.</summary>
        public readonly int Cell, RoadCell;
        /// <summary>Direction index (0 -x, 1 +x, 2 -z, 3 +z) from the bay cell to its road.</summary>
        public readonly int Facing;
        /// <summary>Slot number within the bay cell (0 or 1).</summary>
        public readonly int Index;
        /// <summary>Bay cells the slot covers away from the aisle (1, or 2 for long vehicles).</summary>
        public readonly int CellsDeep;
        /// <summary>Middle of the parked vehicle.</summary>
        public readonly Vec3 Center;
        /// <summary>The slot's edge on the aisle, ordered so the slot lies to the RIGHT of AisleA → AisleB (the side
        /// vanilla parking lanes put their slots on).</summary>
        public readonly Vec3 AisleA, AisleB;

        public ServiceBaySlot(int cell, int roadCell, int facing, int index, int cellsDeep, Vec3 center, Vec3 aisleA, Vec3 aisleB)
        {
            Cell = cell; RoadCell = roadCell; Facing = facing; Index = index; CellsDeep = cellsDeep; Center = center; AisleA = aisleA; AisleB = aisleB;
        }

        public override string ToString() => $"bay {Cell}#{Index} facing {Facing} ({CellsDeep} deep) at {Center}";
    }

    public sealed class ServiceBayPlan
    {
        public static readonly ServiceBayPlan Empty = new ServiceBayPlan(Array.Empty<ServiceBaySlot>(), 0, 0, default);

        public IReadOnlyList<ServiceBaySlot> Slots { get; }
        /// <summary>Service bay cells in the layout.</summary>
        public int BayCells { get; }
        /// <summary>Bay cells that hold no slot: no road next to them, or a long-vehicle bay without a second bay
        /// cell behind it.</summary>
        public int UnusedCells { get; }
        public BayFootprint Footprint { get; }
        public int Count => Slots.Count;
        public bool HasBays => BayCells > 0;

        internal ServiceBayPlan(IReadOnlyList<ServiceBaySlot> slots, int bayCells, int unused, BayFootprint fp)
        {
            Slots = slots; BayCells = bayCells; UnusedCells = unused; Footprint = fp;
        }
    }

    /// <summary>Service vehicle bays (Jacob's "service bay" cell): every <see cref="CellFunction.ServiceBay"/> cell that
    /// faces a used road cell (<see cref="SitePlan.BayFacing"/>) holds up to <see cref="MaxSlotsPerCell"/> slots side by
    /// side along the aisle edge, each <see cref="BayFootprint.Width"/> wide and perpendicular to the aisle. A slot
    /// deeper than a cell (fire engines) also takes the bay cell(s) behind it, away from the road; without them the
    /// cell stays unused. Cells are visited in row-major order and a cell is used once. Pure and deterministic.
    /// On a service building the slot count is its vehicle count (<see cref="Stats.ServiceScaling.BayVehicleCount"/>).</summary>
    public static class ServiceBays
    {
        public const int MaxSlotsPerCell = 2;
        /// <summary>Width of one bay stripe along the aisle (two per 8 m cell edge, like car parking).</summary>
        public const float BayWidth = LotLayout.CellSize / MaxSlotsPerCell;

        /// <summary>Slots side by side along one 8 m cell edge for this footprint (0..2).</summary>
        public static int SlotsPerCell(BayFootprint fp)
        {
            if (!fp.IsValid) return 0;
            var n = (int)System.Math.Floor((LotLayout.CellSize + 0.01f) / fp.Width);
            return n < 0 ? 0 : n > MaxSlotsPerCell ? MaxSlotsPerCell : n;
        }

        /// <summary>Bay cells a slot covers away from the aisle (≥ 1).</summary>
        public static int CellsDeep(BayFootprint fp)
        {
            if (!fp.IsValid) return 1;
            var n = (int)System.Math.Ceiling((fp.Depth - 0.01f) / LotLayout.CellSize);
            return n < 1 ? 1 : n;
        }

        public static ServiceBayPlan Plan(LotLayout layout, SitePlan site, BayFootprint fp)
        {
            if (layout == null) throw new ArgumentNullException(nameof(layout));
            var bayCells = layout.Count(CellFunction.ServiceBay);
            if (bayCells == 0) return new ServiceBayPlan(Array.Empty<ServiceBaySlot>(), 0, 0, fp);
            var perCell = SlotsPerCell(fp);
            if (site == null || perCell == 0) return new ServiceBayPlan(Array.Empty<ServiceBaySlot>(), bayCells, bayCells, fp);
            int w = layout.Width, n = w * layout.Depth;
            var deep = CellsDeep(fp);
            var claimed = new bool[n];
            var slots = new List<ServiceBaySlot>();
            for (var i = 0; i < n; i++)
            {
                if (claimed[i] || layout[i % w, i / w] != CellFunction.ServiceBay) continue;
                var k = site.BayFacingAt(i);
                if (k < 0) continue;
                int x = i % w, z = i / w;
                var back = k ^ 1; // opposite LayoutGrid direction (0 <-> 1, 2 <-> 3)
                var ok = true;
                for (var t = 1; t < deep && ok; t++)
                {
                    int bx = x + LayoutGrid.Dx[back] * t, bz = z + LayoutGrid.Dz[back] * t;
                    ok = layout.InBounds(bx, bz) && layout[bx, bz] == CellFunction.ServiceBay && !claimed[bz * w + bx];
                }
                if (!ok) continue;
                claimed[i] = true;
                for (var t = 1; t < deep; t++) claimed[(z + LayoutGrid.Dz[back] * t) * w + x + LayoutGrid.Dx[back] * t] = true;
                int rx = x + LayoutGrid.Dx[k], rz = z + LayoutGrid.Dz[k];
                AddSlots(slots, i, rz * w + rx, x, z, k, deep, perCell, fp);
            }
            var used = 0;
            for (var i = 0; i < n; i++) if (claimed[i]) used++;
            return new ServiceBayPlan(slots, bayCells, bayCells - used, fp);
        }

        private static void AddSlots(List<ServiceBaySlot> slots, int cell, int roadCell, int x, int z, int k, int deep, int perCell, BayFootprint fp)
        {
            const float s = LotLayout.CellSize;
            var face = SiteLanes.Direction(k); // towards the road
            var into = -face;
            var edgeMid = SiteLanes.Center(x, z) + face * (s * 0.5f);
            // Edge direction with the slot on its right: Right(t) = (t.z, -t.x) = into  =>  t = (-into.z, 0, into.x).
            var t = new Vec3(-into.Z, 0f, into.X);
            for (var b = 0; b < perCell; b++)
            {
                // one slot: the middle of the edge; two: the middles of its halves (like car parking bays)
                var along = perCell == 1 ? 0f : -s * 0.5f + (b + 0.5f) * BayWidth;
                var mid = edgeMid + t * along;
                var a = mid - t * (fp.Width * 0.5f);
                var e = mid + t * (fp.Width * 0.5f);
                slots.Add(new ServiceBaySlot(cell, roadCell, k, b, deep, mid + into * (fp.Depth * 0.5f), a, e));
            }
        }
    }
}
