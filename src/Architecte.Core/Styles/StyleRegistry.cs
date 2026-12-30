using System;
using System.Collections.Generic;
using Architecte.Core.Generation;

namespace Architecte.Core.Styles
{
    /// <summary>Known building styles: lookup by id and a stable ordered list for the UI (registration order).</summary>
    public sealed class StyleRegistry
    {
        private readonly List<IBuildingStyle> _ordered = new List<IBuildingStyle>();
        private readonly Dictionary<string, IBuildingStyle> _byId = new Dictionary<string, IBuildingStyle>(StringComparer.Ordinal);

        public const string DefaultStyleId = VanillaStyle.StyleId;

        /// <summary>Registry with the built-in styles: vanilla (default), metro-podium, metro-terrace, brick, glass, haussmann, altbau, swiss (the last three: styles study).</summary>
        public static StyleRegistry CreateDefault()
        {
            var r = new StyleRegistry();
            r.Register(new VanillaStyle());
            r.Register(new MetroPodiumStyle());
            r.Register(new MetroTerraceStyle());
            r.Register(new BrickStyle());
            r.Register(new GlassStyle());
            r.Register(new HaussmannStyle());
            r.Register(new AltbauStyle());
            r.Register(new SwissStyle());
            r.Register(new GeorgianStyle());
            return r;
        }

        /// <summary>Shared default instance (styles are stateless).</summary>
        public static StyleRegistry Default { get; } = CreateDefault();

        public IReadOnlyList<IBuildingStyle> Styles => _ordered;

        public void Register(IBuildingStyle style)
        {
            if (style == null) throw new ArgumentNullException(nameof(style));
            if (_byId.ContainsKey(style.Id)) throw new ArgumentException($"Style '{style.Id}' is already registered", nameof(style));
            _byId.Add(style.Id, style);
            _ordered.Add(style);
        }

        public bool TryGet(string id, out IBuildingStyle style)
        {
            if (id != null && _byId.TryGetValue(id, out var s)) { style = s; return true; }
            style = null!;
            return false;
        }

        /// <summary>Style by id; unknown ids fall back to the default style (old/shared configs keep loading).</summary>
        public IBuildingStyle GetOrDefault(string? id)
        {
            if (id != null && _byId.TryGetValue(id, out var s)) return s;
            return _byId.TryGetValue(DefaultStyleId, out var d) ? d : _ordered[0];
        }

        public IBuildingStyle Get(string id)
            => TryGet(id, out var s) ? s : throw new KeyNotFoundException($"Unknown style '{id}'");
    }
}
