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
    }

    public static class CellFunctionExtensions
    {
        public static bool IsBuilt(this CellFunction f) => f == CellFunction.Building;
        public static bool IsOpenSpace(this CellFunction f) => f != CellFunction.Building;
    }
}
