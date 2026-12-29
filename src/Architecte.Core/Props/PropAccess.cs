namespace Architecte.Core.Props
{
    /// <summary>Which planned props may stay "usable" (cims sit on benches, play on swings) and which must be
    /// purely decorative.
    ///
    /// Why (game layer, decompiled Game.dll): props with an ActivityLocation are pedestrian spawn locations.
    /// SpawnLocationConnectionSystem hooks each one to the nearest pedestrian lane within 32 m (3D distance to the
    /// lane curve, SpawnLocationConnectionSystem.cs:635-661); our lots have no pedestrian paths of their own, so in
    /// practice that is the street's sidewalk. ConnectionWarningSystem then puts the "no pedestrian access" icon
    /// on every unconnected one, unless ALL of the building's pathfind elements are ignorable
    /// (ConnectionWarningSystem.cs:949, 839, 1595-1617): as soon as one bench near the street connects, every
    /// bench deeper in the lot (courtyards, back gardens, roofs) shows the icon. Vanilla lots are shallow enough
    /// that this never happens. So: ground props close to the street stay usable; the rest use the decorative
    /// copy of the prefab (no ActivityLocation, so not a spawn location at all).</summary>
    public static class PropAccess
    {
        /// <summary>Deepest lot depth (metres from the street edge, core z) at which a ground prop still counts as
        /// reachable from the sidewalk. The game searches 32 m from the prop to the lane curve; the sidewalk lane
        /// lies a metre or two beyond the lot edge, so 20 m leaves a wide margin (wide roads, slopes, rounding).</summary>
        public const float StreetReach = 20f;

        /// <summary>True when the placement can keep its usable (activity) prefab: on the ground and within
        /// <see cref="StreetReach"/> of the street. Roof and facade props are never walked to.</summary>
        public static bool ReachableFromStreet(PropPlacement p)
            => p.Anchor == PropAnchor.Ground && p.Position.Z <= StreetReach;
    }
}
