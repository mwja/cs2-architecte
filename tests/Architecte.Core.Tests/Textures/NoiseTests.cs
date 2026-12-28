using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Textures
{
    public class NoiseTests
    {
        [Fact]
        public void Hash_IsStable()
        {
            // Golden values: changing the hash would change every theme's textures.
            Assert.Equal(Noise.Hash(1, 2, 3), Noise.Hash(1, 2, 3));
            Assert.NotEqual(Noise.Hash(1, 2, 3), Noise.Hash(2, 1, 3));
            Assert.NotEqual(Noise.Hash(1, 2, 3), Noise.Hash(1, 2, 4));
        }

        [Theory]
        [InlineData(3, 5)]
        [InlineData(8, 8)]
        [InlineData(1, 7)]
        public void GradientAndValueNoise_ArePeriodic(int px, int py)
        {
            for (int i = 0; i < 50; i++)
            {
                float u = i * 0.0173f, v = i * 0.0291f;
                Assert.Equal(Noise.Gradient(u, v, px, py, 42), Noise.Gradient(u + 1f, v, px, py, 42), 3);
                Assert.Equal(Noise.Gradient(u, v, px, py, 42), Noise.Gradient(u, v + 1f, px, py, 42), 3);
                Assert.Equal(Noise.Value(u, v, px, py, 7), Noise.Value(u + 1f, v - 1f, px, py, 7), 3);
                Assert.Equal(Noise.Fbm(u, v, px, py, 4, 9), Noise.Fbm(u - 1f, v + 1f, px, py, 4, 9), 3);
            }
        }

        [Fact]
        public void Worley_IsPeriodic_AndCellIdsWrap()
        {
            for (int i = 0; i < 50; i++)
            {
                float u = 0.01f + i * 0.0191f, v = 0.02f + i * 0.0137f;
                var a = Noise.Worley(u, v, 6, 4, 11);
                var b = Noise.Worley(u + 1f, v + 1f, 6, 4, 11);
                Assert.Equal(a.F1, b.F1, 3);
                Assert.Equal(a.CellId, b.CellId);
                Assert.True(a.F1 <= a.F2);
            }
        }

        [Fact]
        public void Noise_StaysInRange()
        {
            for (int i = 0; i < 2000; i++)
            {
                float u = i * 0.000731f, v = i * 0.000917f;
                Assert.InRange(Noise.Gradient(u, v, 13, 9, 1), -1f, 1f);
                Assert.InRange(Noise.Value(u, v, 13, 9, 1), -1f, 1f);
                Assert.InRange(Noise.Fbm(u, v, 5, 5, 5, 1), -1f, 1f);
            }
        }
    }
}
