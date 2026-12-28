using Architecte.Core.Layout;
using Architecte.Core.Math;

namespace Architecte.Core.Tests
{
    public class SmokeTests
    {
        [Fact]
        public void DeterministicRandom_IsStable()
        {
            // Golden values: if these change, every saved building would regenerate differently.
            var r = new DeterministicRandom(42);
            Assert.Equal(13679457532755275413UL, r.NextULong());
        }

        [Fact]
        public void LotLayout_RejectsDepthOverSix()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new LotLayout(4, 7));
        }
    }
}
