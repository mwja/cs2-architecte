#nullable enable
using System;
using System.Collections.Generic;

namespace Architecte.Mod.Services
{
    /// <summary>Static hand-off point between the game-integration layer (sets the properties, typically in
    /// Mod.OnLoad or once its systems are created) and the UI systems (read them every frame, null-safe: the UI
    /// shows a "not ready" state while either service is null). Main thread only.</summary>
    public static class ArchitecteServices
    {
        public static IDesignLibrary? Library { get; set; }

        public static IDesignPreviewer? Previewer { get; set; }

        /// <summary>Optional: (style id, display name) pairs for the style dropdown, e.g. from the core
        /// StyleRegistry once it exists. When null the UI uses <see cref="DefaultStyles"/>.</summary>
        public static Func<IEnumerable<KeyValuePair<string, string>>>? StyleProvider { get; set; }

        public static readonly IReadOnlyList<KeyValuePair<string, string>> DefaultStyles = new[]
        {
            new KeyValuePair<string, string>("vanilla", "Vanilla"),
            new KeyValuePair<string, string>("metro-podium", "Metro podium"),
            new KeyValuePair<string, string>("metro-terrace", "Metro terrace"),
            new KeyValuePair<string, string>("brick", "Brick (historic)"),
            new KeyValuePair<string, string>("glass", "Glass (contemporary)"),
        };

        public static bool IsReady => Library != null && Previewer != null;
    }
}
