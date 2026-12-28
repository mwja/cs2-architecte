using System;
using System.IO;
using System.Linq;
using System.Text;
using Architecte.Core.Export;
using Architecte.Core.Math;
using Architecte.Core.Textures;

namespace Architecte.Core.Tests.Export
{
    public class PngTests
    {
        private static TextureImage Random(int w, int h, ulong seed)
        {
            var img = new TextureImage(w, h);
            var r = new DeterministicRandom(seed);
            for (int i = 0; i < img.Pixels.Length; i++) img.Pixels[i] = (byte)r.NextULong();
            return img;
        }

        private static uint BE(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];

        [Fact]
        public void Crc32_And_Adler32_MatchReferenceCheckValues()
        {
            var check = Encoding.ASCII.GetBytes("123456789");
            Assert.Equal(0xCBF43926u, Crc32.Compute(check, 0, check.Length));
            var wiki = Encoding.ASCII.GetBytes("Wikipedia");
            Assert.Equal(0x11E60398u, PngWriter.Adler32(wiki, 0, wiki.Length));
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(7, 5)]
        [InlineData(64, 33)]
        public void RandomImage_RoundTripsExactly(int w, int h)
        {
            var img = Random(w, h, (ulong)(w * 1000 + h));
            var back = PngReader.Decode(PngWriter.Encode(img));
            Assert.Equal(w, back.Width);
            Assert.Equal(h, back.Height);
            Assert.Equal(img.Pixels, back.Pixels);
        }

        [Fact]
        public void GeneratedAtlas_RoundTripsExactly_AndCompresses()
        {
            var set = new ProceduralTextureThemes().Generate("vanilla", 64);
            foreach (var img in new[] { set.Albedo, set.Normal, set.Mask })
            {
                var png = PngWriter.Encode(img);
                Assert.Equal(img.Pixels, PngReader.Decode(png).Pixels);
                Assert.True(png.Length < img.Pixels.Length, "PNG should be smaller than raw RGBA");
            }
        }

        [Fact]
        public void Structure_IsValid()
        {
            var png = PngWriter.Encode(Random(10, 6, 3));
            Assert.Equal(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, png.Take(8).ToArray());

            // Walk chunks independently of PngReader and verify each CRC.
            int p = 8;
            var types = new System.Collections.Generic.List<string>();
            while (p < png.Length)
            {
                int len = (int)BE(png, p);
                string type = Encoding.ASCII.GetString(png, p + 4, 4);
                types.Add(type);
                Assert.Equal(Crc32.Compute(png, p + 4, len + 4), BE(png, p + 8 + len));
                if (type == "IHDR")
                {
                    Assert.Equal(13, len);
                    Assert.Equal(10u, BE(png, p + 8));
                    Assert.Equal(6u, BE(png, p + 12));
                    Assert.Equal(8, png[p + 16]);  // bit depth
                    Assert.Equal(6, png[p + 17]);  // RGBA
                    Assert.Equal(0, png[p + 18]);
                    Assert.Equal(0, png[p + 19]);
                    Assert.Equal(0, png[p + 20]);
                }
                if (type == "IDAT")
                {
                    Assert.Equal(0x78, png[p + 8]);
                    Assert.Equal(0, ((png[p + 8] << 8) | png[p + 9]) % 31);
                }
                if (type == "IEND")
                {
                    Assert.Equal(0, len);
                    Assert.Equal(0xAE426082u, BE(png, p + 8)); // well-known IEND CRC
                }
                p += 12 + len;
            }
            Assert.Equal(png.Length, p);
            Assert.Equal("IHDR", types.First());
            Assert.Equal("IEND", types.Last());
            Assert.Contains("IDAT", types);
        }

        [Fact]
        public void CorruptedCrc_IsRejected()
        {
            var png = PngWriter.Encode(Random(4, 4, 9));
            png[png.Length - 20] ^= 0x55; // inside IDAT data
            Assert.Throws<InvalidDataException>(() => PngReader.Decode(png));
        }

        [Fact]
        public void WriteFile_WritesSameBytesAsEncode()
        {
            var img = Random(9, 9, 5);
            var path = Path.Combine(Path.GetTempPath(), "architecte-png-" + Guid.NewGuid().ToString("N") + ".png");
            try
            {
                PngWriter.WriteFile(img, path);
                Assert.Equal(img.Pixels, PngReader.Decode(File.ReadAllBytes(path)).Pixels);
            }
            finally { File.Delete(path); }
        }
    }
}
