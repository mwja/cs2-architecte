using System.Collections.Generic;
using Architecte.Core.Config;
using Architecte.Core.Geometry;
using Architecte.Core.Layout;
using Architecte.Core.Massing;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Generation
{
    /// <summary>Per-level growth envelope: how big a building of this zone/density may be at a level.
    /// Produced by the level-progression rules, consumed by styles when building massing.</summary>
    public sealed class LevelEnvelope
    {
        public int Level { get; set; }                 // 1..5 (CS2 building level)
        public int GeometryLevel { get; set; }         // which distinct geometry this level uses (e.g. 1,3,5)
        public int MinFloors { get; set; }
        public int MaxFloors { get; set; }
        /// <summary>0..1: how much of the upper massing (above the base) is filled at this level. NOT used for the
        /// base footprint, which must stay identical across levels of one design.</summary>
        public float Coverage { get; set; } = 1f;
        public bool AllowTower { get; set; }
        public bool AllowPodium { get; set; }
        /// <summary>The floors come from the design's own floor range (<see cref="FloorRange"/>): MinFloors == MaxFloors
        /// and styles should build exactly that many (e.g. no stub cap above a podium).</summary>
        public bool FloorsPinned { get; set; }
    }

    /// <summary>Fills Empty cells of a lot (auto layout). Must be deterministic for a given rng state.</summary>
    public interface ILayoutGenerator
    {
        LotLayout Generate(BuildingConfig config, DeterministicRandom rng);
    }

    /// <summary>A building style: turns a lot layout + level envelope into massing, and massing into a mesh.
    /// Styles must keep footprints stable across geometry levels of one design (an L3 building should read
    /// as a grown version of its L1), and use only <see cref="IAtlasLayout"/> UVs from the shared atlas.</summary>
    public interface IBuildingStyle
    {
        string Id { get; }
        string DisplayName { get; }
        /// <summary>One-line description for the UI.</summary>
        string Description { get; }
        /// <summary>Id of the procedural texture theme this style is drawn with.</summary>
        string TextureThemeId { get; }
        BuildingMassing BuildMassing(BuildingConfig config, LotLayout layout, LevelEnvelope envelope, DeterministicRandom rng);
        /// <summary>Highest-detail mesh (LOD0) including lot ground surfaces (walkways, parking, gardens).</summary>
        MeshData BuildMesh(BuildingMassing massing, LotLayout layout, IAtlasLayout atlas, DeterministicRandom rng);
    }

    /// <summary>Generates the texture set (albedo/normal/mask + atlas layout) for a theme.</summary>
    public interface ITextureThemeGenerator
    {
        IReadOnlyList<string> ThemeIds { get; }
        /// <summary>tileSize: pixel size of one atlas tile edge (keep modest: 128-256). Deterministic.</summary>
        TextureSet Generate(string themeId, int tileSize);
    }

    /// <summary>Produces lower LODs. lods[0] is the input LOD0; returns LOD1..LODn (fewer triangles each).
    /// lod0 may be empty and layout may be null (then no ground is emitted); implementations must cope.</summary>
    public interface ILodGenerator
    {
        IReadOnlyList<MeshData> Generate(MeshData lod0, BuildingMassing massing, LotLayout layout, IAtlasLayout atlas);
    }
}
