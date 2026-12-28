using Architecte.Core.Config;

namespace Architecte.Core.Placement
{
    /// <summary>Whether the game's zone spawner may pick a design on its own. Stored in
    /// <see cref="BuildingConfig.StyleOptions"/> so the config format doesn't change: <c>growth = natural</c>
    /// lets the design grow on any matching zoned lot like a vanilla building. If the key is absent (the default),
    /// the design is place-only: it appears only where the player builds it with the "Build in city" tool.
    /// Placed buildings level up L1 → L5 either way. The option doesn't affect generation: geometry, seed and
    /// stats are the same.</summary>
    public static class GrowthPolicy
    {
        public const string OptionKey = "growth";
        public const string Natural = "natural";

        public static bool IsNatural(BuildingConfig config)
            => config != null && config.StyleOptions != null && config.StyleOptions.TryGetValue(OptionKey, out var v) && v == Natural;

        /// <summary>Sets or clears the option. Place-only is stored as "no key" so old designs stay unchanged.</summary>
        public static void Set(BuildingConfig config, bool natural)
        {
            if (config == null) return;
            if (config.StyleOptions == null) config.StyleOptions = new System.Collections.Generic.Dictionary<string, string>();
            if (natural) config.StyleOptions[OptionKey] = Natural;
            else config.StyleOptions.Remove(OptionKey);
        }
    }
}
