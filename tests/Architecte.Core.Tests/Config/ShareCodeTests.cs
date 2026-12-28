using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Architecte.Core.Config;

namespace Architecte.Core.Tests.Config
{
    public class ShareCodeTests
    {
        [Fact]
        public void RoundTrip()
        {
            var c = BuildingConfigSerializerTests.Sample();
            var code = ShareCode.Encode(c);
            Assert.StartsWith("ARCH1:", code);
            foreach (var ch in code.Substring(6)) Assert.True(char.IsLetterOrDigit(ch) || ch == '-' || ch == '_', $"bad char {ch}");
            Assert.True(ShareCode.TryDecode("  " + code + "\n", out var back, out var err), err);
            Assert.Equal(BuildingConfigSerializer.ToJson(c), BuildingConfigSerializer.ToJson(back!));
            Assert.Equal(c.Seed, ShareCode.Decode(code).Seed);
        }

        [Fact]
        public void IsCompact()
        {
            var code = ShareCode.Encode(new BuildingConfig { Id = "my_house", Name = "My house", Seed = 123456789 });
            Assert.True(code.Length < 250, $"{code.Length}: {code}");
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("hello")]
        [InlineData("ARCH2:abcd")]
        [InlineData("ARCH1:")]
        [InlineData("ARCH1:!!!!")]
        [InlineData("ARCH1:a")]
        [InlineData("ARCH1:AAAAAAAAAAAA")]
        [InlineData("ARCH1:SGVsbG8gd29ybGQ")]
        public void Garbage_IsRejectedWithoutThrowing(string? code)
        {
            Assert.False(ShareCode.TryDecode(code, out var c, out var err));
            Assert.Null(c);
            Assert.False(string.IsNullOrEmpty(err));
            Assert.Throws<FormatException>(() => ShareCode.Decode(code!));
        }

        private static string Pack(byte[] raw)
        {
            using var ms = new MemoryStream();
            using (var d = new DeflateStream(ms, CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
            return "ARCH1:" + Convert.ToBase64String(ms.ToArray()).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        [Fact]
        public void Oversized_IsRejected()
        {
            // a zip bomb: 10 MB of spaces compresses to a few KB
            var bomb = Pack(new byte[10 * 1024 * 1024]);
            Assert.True(bomb.Length < ShareCode.MaxCodeLength);
            Assert.False(ShareCode.TryDecode(bomb, out _, out var err));
            Assert.Contains("too large", err);

            var tooLong = "ARCH1:" + new string('A', ShareCode.MaxCodeLength);
            Assert.False(ShareCode.TryDecode(tooLong, out _, out err));
            Assert.Contains("too long", err);
        }

        [Fact]
        public void ValidCompressionButInvalidContent_IsRejected()
        {
            Assert.False(ShareCode.TryDecode(Pack(Encoding.UTF8.GetBytes("{\"id\":\"bad id\"}")), out _, out var err));
            Assert.Contains("invalid", err);
            Assert.False(ShareCode.TryDecode(Pack(Encoding.UTF8.GetBytes("not json")), out _, out err));
            Assert.False(ShareCode.TryDecode(Pack(new byte[] { 0xFF, 0xFE, 0x00 }), out _, out err));
        }

        [Fact]
        public void TruncatedCode_IsRejected()
        {
            var code = ShareCode.Encode(BuildingConfigSerializerTests.Sample());
            for (var cut = 7; cut < code.Length; cut += 5)
                Assert.False(ShareCode.TryDecode(code.Substring(0, cut), out _, out _));
        }
    }
}
