using System;

namespace Architecte.Core.Lod
{
    /// <summary>Recommended LOD switching hints, as plain data the game layer maps onto whatever CS2 really
    /// uses (still being researched: RenderPrefab LOD lists / mesh LOD bias, or a pixel-size metric).
    /// The metric is Unity-LODGroup style <b>screen-relative height</b>: the fraction of the screen height
    /// covered by the object's bounding size. The building switches to LOD i once the fraction drops BELOW
    /// <c>SwitchBelow(i)</c>; below <see cref="CullBelow"/> it may be culled. Tuned aggressively for a 6 GB
    /// RTX 2060 laptop running a big city: full detail only up close. Thresholds must decrease with i.
    /// Example (60° FOV): a 30 m low-rise goes LOD1 at ~104 m, LOD2 at ~325 m, LOD3 at ~1 km;
    /// a 100 m tower goes LOD1 at ~350 m, LOD2 at ~1.1 km, LOD3 at ~3.5 km.</summary>
    public sealed class LodSettings
    {
        /// <summary>LOD0 -> LOD1 (massing boxes with far-facade tiles) when the screen fraction drops below this.</summary>
        public float Lod1Below { get; set; } = 0.25f;
        /// <summary>LOD1 -> LOD2 (&lt;= 12 merged boxes, one tile per face).</summary>
        public float Lod2Below { get; set; } = 0.08f;
        /// <summary>LOD2 -> LOD3 (single box).</summary>
        public float Lod3Below { get; set; } = 0.025f;
        /// <summary>Below this the building may be culled (the game layer may ignore this: CS2 has its own
        /// far-object handling).</summary>
        public float CullBelow { get; set; } = 0.0015f;

        /// <summary>Reference vertical field of view (degrees) used to turn fractions into distances.</summary>
        public float ReferenceVerticalFovDegrees { get; set; } = 60f;

        public static LodSettings Default => new LodSettings();

        /// <summary>Switch threshold into LOD <paramref name="lod"/> (1..3); 4 = cull threshold.</summary>
        public float SwitchBelow(int lod)
        {
            switch (lod)
            {
                case 1: return Lod1Below;
                case 2: return Lod2Below;
                case 3: return Lod3Below;
                case 4: return CullBelow;
                default: throw new ArgumentOutOfRangeException(nameof(lod));
            }
        }

        /// <summary>LOD index for a screen fraction: 0..3, or 4 = culled.</summary>
        public int SelectLod(float screenFraction)
        {
            var lod = 0;
            for (var i = 1; i <= 4; i++) if (screenFraction < SwitchBelow(i)) lod = i;
            return lod;
        }

        /// <summary>Camera distance (m) at which an object of the given bounding size (e.g. max(height,
        /// width) or bounding-sphere diameter) switches into LOD <paramref name="lod"/> (1..3; 4 = cull).
        /// d = size / (2 tan(fov/2) * fraction).</summary>
        public float SwitchDistance(int lod, float objectSize)
        {
            var halfFov = ReferenceVerticalFovDegrees * 0.5f * (float)System.Math.PI / 180f;
            return objectSize / (2f * (float)System.Math.Tan(halfFov) * SwitchBelow(lod));
        }
    }

    /// <summary>Knobs for <see cref="MassingLodGenerator"/>. Defaults follow docs/PLAN.md budgets.</summary>
    public sealed class MassingLodOptions
    {
        /// <summary>Geometric tolerance (m) for coplanarity / touching tests.</summary>
        public float Epsilon { get; set; } = 0.02f;
        /// <summary>LOD1 must be at most this fraction of LOD0's triangles (falls back to cheaper variants).</summary>
        public float Lod1MaxTriangleFraction { get; set; } = 0.25f;
        /// <summary>LOD1 roof tiles cover RoofTileWorldSize * this (the membrane reads fine stretched far away).</summary>
        public float Lod1RoofTileScale { get; set; } = 2f;
        /// <summary>Allowed stretch/squeeze of a roof tile before an extra partial tile is used.</summary>
        public float StretchTolerance { get; set; } = 0.2f;
        /// <summary>Ground height of the LOD1 lot surface (just above LOD0 ground to avoid z-fight at the switch).</summary>
        public float GroundY { get; set; } = 0.05f;
        /// <summary>More ground rectangles than this collapse to one Paving quad over the lot.</summary>
        public int MaxGroundQuads { get; set; } = 6;
        /// <summary>LOD2 box budget.</summary>
        public int Lod2MaxBoxes { get; set; } = 12;
        /// <summary>LOD2 box budget on lots larger than the vanilla 8x6 (perimeter blocks with cross wings and tower
        /// rows have more distinct volumes; fusing them fills the courtyards).</summary>
        public int Lod2MaxBoxesLarge { get; set; } = 20;
        /// <summary>LOD2: neighbouring volumes whose base/top differ by at most this merge into one box.</summary>
        public float Lod2HeightMergeTolerance { get; set; } = 0.6f;
        /// <summary>LOD2: FarFacade/roof tiles may stretch or squeeze by this much to fit a face evenly.</summary>
        public float Lod2StretchTolerance { get; set; } = 0.35f;
        /// <summary>LOD2: at most this many tiles along each face axis (8 x 8 per face).</summary>
        public int Lod2MaxTilesPerAxis { get; set; } = 8;
        /// <summary>LOD2/LOD3 drop volumes thinner/lower than this (canopies, small crowns).</summary>
        public float Lod2MinFeatureSize { get; set; } = 1.5f;
        /// <summary>LOD3: volumes whose top reaches this fraction of the building height define the box footprint.</summary>
        public float Lod3SilhouetteThreshold { get; set; } = 0.5f;
        /// <summary>LOD3: how far the footprint grows towards the full bounds, times the low volumes' share of total volume.</summary>
        public float Lod3LowMassBlend { get; set; } = 0.5f;
    }
}
