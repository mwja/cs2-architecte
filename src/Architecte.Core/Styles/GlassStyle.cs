using Architecte.Core.Config;
using Architecte.Core.Generation;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;

namespace Architecte.Core.Styles
{
    /// <summary>Contemporary glass and concrete: the Metro Podium massing (podium with set-back towers, or purely
    /// vertical with the massing toggle) drawn with the glass theme: floor-to-ceiling glazing between exposed concrete
    /// slab edges and columns, glass balconies on homes, curtain walls with fins on office towers, glass lobbies,
    /// slim slab-edge cornices and roof plant.</summary>
    public sealed class GlassStyle : StyleBase
    {
        public const string StyleId = "glass";
        public override string Id => StyleId;
        public override string DisplayName => "Glass (contemporary)";
        public override string Description => "Glass and concrete: floor-to-ceiling glazing, exposed slab edges, glass balconies and lobbies, podium towers.";

        private static readonly MetroPodiumStyle PodiumMassing = new MetroPodiumStyle();

        public override bool SupportsMassingToggle => true;

        protected override MesherOptions MeshOptions => new MesherOptions
        {
            CorniceHeight = 0.32f, CorniceOutset = 0.06f,
            ParapetHeight = 1.1f, ParapetThickness = 0.2f,
            SlabBandHeight = 0.32f, SlabBandOutset = 0.06f,
        };

        public override BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng)
            => PodiumMassing.BuildMassing(config, layout, envelope, rng);
    }
}
