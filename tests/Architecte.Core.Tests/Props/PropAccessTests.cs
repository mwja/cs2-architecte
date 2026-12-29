using Architecte.Core.Math;
using Architecte.Core.Props;

namespace Architecte.Core.Tests.Props
{
    public class PropAccessTests
    {
        private static PropPlacement At(PropAnchor anchor, float z, float y = 0f)
            => new PropPlacement(PropKind.Bench, anchor, new Vec3(10f, y, z), 0f, 1, 0);

        [Fact]
        public void GroundPropsNearTheStreetStayUsable()
        {
            Assert.True(PropAccess.ReachableFromStreet(At(PropAnchor.Ground, 2f)));
            Assert.True(PropAccess.ReachableFromStreet(At(PropAnchor.Ground, PropAccess.StreetReach)));
        }

        [Fact]
        public void DeepGroundPropsAreDecorative()
        {
            Assert.False(PropAccess.ReachableFromStreet(At(PropAnchor.Ground, PropAccess.StreetReach + 0.5f)));
            Assert.False(PropAccess.ReachableFromStreet(At(PropAnchor.Ground, 60f)));
        }

        [Fact]
        public void RoofAndFacadePropsAreDecorative()
        {
            Assert.False(PropAccess.ReachableFromStreet(At(PropAnchor.Roof, 2f, 18f)));
            Assert.False(PropAccess.ReachableFromStreet(At(PropAnchor.Facade, 0f, 3f)));
        }

        [Fact]
        public void ReachStaysWellInsideTheGameSearchRadius()
        {
            // SpawnLocationConnectionSystem searches 32 m; keep room for the sidewalk offset beyond the lot edge.
            Assert.True(PropAccess.StreetReach <= 24f);
        }
    }
}
