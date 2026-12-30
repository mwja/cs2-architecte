using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Styles
{
    /// <summary>Old American main street in brick: the Vanilla massing (same footprints, floors and roofs as a
    /// Vanilla design with the same seed) drawn with the brick theme: brick in common bond, segmental arches and
    /// stone sills, cast-iron shopfronts with sign bands, a deep corbelled cornice and a tall parapet with a cream
    /// coping. Offices get shopfronts and punched windows instead of curtain-wall bays. Brick tone per design
    /// (<see cref="ToneOptionKey"/>): red, brown or dark; unset = picked from the seed.</summary>
    public sealed class BrickStyle : StyleBase
    {
        public const string StyleId = "brick";
        public override string Id => StyleId;
        public override string DisplayName => "Brick (historic)";
        public override string Description => "Old main-street brick: arched windows, cast-iron shopfronts with sign bands, corbelled cornices and parapets.";

        /// <summary>StyleOptions key of the brick tone: <see cref="ToneRed"/>, <see cref="ToneBrown"/>, <see cref="ToneDark"/>;
        /// absent or unknown = picked from the design's seed.</summary>
        public const string ToneOptionKey = "brick.tone";
        public const string ToneRed = "red";
        public const string ToneBrown = "brown";
        public const string ToneDark = "dark";
        public static readonly string[] Tones = { ToneRed, ToneBrown, ToneDark };

        public override string? VariantOptionKey => ToneOptionKey;
        public override System.Collections.Generic.IReadOnlyList<string> Variants => Tones;

        private static readonly VanillaStyle VanillaMassing = new VanillaStyle();

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.6f, CorniceOutset = 0.28f,
            ParapetHeight = 1.25f, ParapetThickness = 0.3f,
            SlabBandHeight = 0.3f, SlabBandOutset = 0.14f,
            // the corbelled cornice crowns the parapet; caps and cornice tops show the cream coping of the Trim tile
            CorniceOnParapet = true, TrimTopT0 = 0.8f, BandTopT1 = 0.98f, CapT1 = 0.98f,
        };

        public override string TextureThemeFor(BuildingConfig config)
        {
            switch (ToneOf(config))
            {
                case ToneBrown: return ProceduralTextureThemes.BrickBrown;
                case ToneDark: return ProceduralTextureThemes.BrickDark;
                default: return ProceduralTextureThemes.Brick;
            }
        }

        /// <summary>The tone a design is drawn with: its option, else one picked from the seed (red 1/2, brown 1/3,
        /// dark 1/6). Uses its own hash of the seed, not the generation rng streams.</summary>
        public static string ToneOf(BuildingConfig config)
        {
            if (config.StyleOptions != null && config.StyleOptions.TryGetValue(ToneOptionKey, out var t) && System.Array.IndexOf(Tones, t) >= 0) return t;
            var h = DeterministicRandom.HashString("brick.tone:" + config.Seed);
            var r = (int)(h % 6UL);
            return r < 3 ? ToneRed : r < 5 ? ToneBrown : ToneDark;
        }

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
        {
            var m = VanillaMassing.BuildMassing(config, layout, envelope, rng);
            foreach (var v in m.Volumes)
            {
                var spec = FacadeSpec.Parse(v.Facade);
                if (spec.Kind == FacadeKind.Office || spec.Kind == FacadeKind.Curtain)
                {
                    spec.Kind = spec.Kind == FacadeKind.Office ? FacadeKind.Shop : FacadeKind.Residential;
                    v.Facade = spec.ToId();
                }
            }
            return m;
        }
    }
}
