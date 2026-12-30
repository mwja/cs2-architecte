namespace Architecte.Core.Layout
{
    /// <summary>What a single 8 m x 8 m lot cell is used for. Stored as a byte in configs/saves:
    /// NEVER renumber existing values, only append.</summary>
    public enum CellFunction : byte
    {
        /// <summary>Unassigned. Auto-gen fills these; the mesh layer treats them as plain ground.</summary>
        Empty = 0,
        Building = 1,
        Walkway = 2,
        Parking = 3,
        Courtyard = 4,
        Garden = 5,
        Plaza = 6,
        /// <summary>Internal driveway (Citystate-style road tile): becomes two-way car lanes in game, joined at
        /// corners / T-junctions and connected to the street where it touches the front row (z = 0); a driveway
        /// that doesn't reach the front row but touches the back or a side edge connects to a road there (rear access). Parking cells
        /// next to a road cell become two side-by-side parking bays facing it (see <see cref="SiteLanes"/>).
        /// A layout without any Road cell keeps the pre-road behaviour: Parking is just paved ground.</summary>
        Road = 7,
        /// <summary>City service vehicle bay: a paved stand facing an adjacent Road cell where the building's own
        /// service vehicles (patrol cars, fire engines, ambulances) park when idle. On a service building the number
        /// of usable bay slots sets its vehicle count (<see cref="ServiceBays"/>); elsewhere it is plain asphalt.</summary>
        ServiceBay = 8,
    }

    public static class CellFunctionExtensions
    {
        public static bool IsBuilt(this CellFunction f) => f == CellFunction.Building;
        public static bool IsOpenSpace(this CellFunction f) => f != CellFunction.Building;
        /// <summary>The highest defined value (validators use it to reject unknown bytes).</summary>
        public const CellFunction MaxDefined = CellFunction.ServiceBay;
    }
}
