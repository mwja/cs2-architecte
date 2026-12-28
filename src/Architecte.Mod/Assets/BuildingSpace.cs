using Architecte.Core.Math;
using UnityEngine;

namespace Architecte.Mod.Assets
{
    /// <summary>THE single place where core lot space is mapped to the game's building-local space.
    ///
    /// Core (LotLayout): metres, X in [0, W*8] along the frontage, Z in [0, D*8] with Z = 0 at the road,
    /// Y up, origin at the front-left corner as seen from the street.
    ///
    /// Game (BuildingPrefab / RenderPrefab local space): origin at the lot centre on the ground, the road
    /// side is +Z (BuildingUtils.CalculateFrontPosition = local (0, 0, lotDepth*4)), Unity left-handed axes.
    ///
    /// Mapping = 180° rotation about Y plus a translation (a proper rotation, so triangle winding, normals
    /// and tangent handedness stay valid):
    ///     game.x = W*4 - core.x      game.y = core.y      game.z = D*4 - core.z
    ///     directions (normals, tangents): (x, y, z) -> (-x, y, -z), tangent.w unchanged.
    /// Check: core front edge z=0 -> game z=+D*4 (road). Core x=0 -> game x=+W*4, which is the left-hand side
    /// of a viewer standing on the road looking at the building (they face -Z, so their left is +X).
    /// If the in-game test shows buildings facing away from the road, flip ONLY this class.</summary>
    public readonly struct BuildingSpace
    {
        public readonly float HalfWidth;
        public readonly float HalfDepth;

        public BuildingSpace(int lotWidth, int lotDepth)
        {
            HalfWidth = lotWidth * 4f;
            HalfDepth = lotDepth * 4f;
        }

        public Vector3 Point(Vec3 p) => new Vector3(HalfWidth - p.X, p.Y, HalfDepth - p.Z);

        public Vector3 Direction(Vec3 d) => new Vector3(-d.X, d.Y, -d.Z);

        public Vector4 Tangent(Vec4 t) => new Vector4(-t.X, t.Y, -t.Z, t.W >= 0 ? 1f : -1f);
    }
}
