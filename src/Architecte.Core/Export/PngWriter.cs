using System;
using System.IO;
using System.IO.Compression;
using Architecte.Core.Textures;

namespace Architecte.Core.Export
{
    /// <summary>Minimal PNG encoder: RGBA8 (colour type 6, bit depth 8), non-interlaced, one IDAT chunk.
    /// The zlib stream (header + raw DEFLATE from <see cref="DeflateStream"/> + Adler-32) is built by
    /// hand so it works on netstandard2.0 (no ZLibStream). Each row picks the PNG filter (None/Sub/Up/
    /// Average/Paeth) with the smallest sum of absolute signed residuals (the libpng heuristic).
    /// Decoded pixels are always exact; the compressed bytes may differ between runtimes' DEFLATE
    /// implementations, so compare decoded pixels, not file bytes.</summary>
    public static class PngWriter
    {
        public static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

        public static byte[] Encode(TextureImage image)
        {
            using (var ms = new MemoryStream())
            {
                Write(image, ms);
                return ms.ToArray();
            }
        }

        public static void WriteFile(TextureImage image, string path)
        {
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
                Write(image, fs);
        }

        public static void Write(TextureImage image, Stream output)
        {
            if (image == null) throw new ArgumentNullException(nameof(image));
            output.Write(Signature, 0, Signature.Length);

            var ihdr = new byte[13];
            PutBE(ihdr, 0, (uint)image.Width);
            PutBE(ihdr, 4, (uint)image.Height);
            ihdr[8] = 8;  // bit depth
            ihdr[9] = 6;  // colour type RGBA
            ihdr[10] = 0; // compression
            ihdr[11] = 0; // filter method
            ihdr[12] = 0; // no interlace
            WriteChunk(output, "IHDR", ihdr, ihdr.Length);

            byte[] filtered = Filter(image);
            byte[] zlib = Zlib(filtered);
            WriteChunk(output, "IDAT", zlib, zlib.Length);
            WriteChunk(output, "IEND", Array.Empty<byte>(), 0);
        }

        private static byte[] Filter(TextureImage image)
        {
            const int bpp = 4;
            int stride = image.Width * bpp;
            var src = image.Pixels;
            var outBuf = new byte[(stride + 1) * image.Height];
            var cand = new byte[5][];
            for (int f = 0; f < 5; f++) cand[f] = new byte[stride];
            for (int y = 0; y < image.Height; y++)
            {
                int row = y * stride, prev = (y - 1) * stride;
                long bestScore = long.MaxValue; int best = 0;
                for (int f = 0; f < 5; f++)
                {
                    var c = cand[f];
                    long score = 0;
                    for (int i = 0; i < stride; i++)
                    {
                        int x = src[row + i];
                        int a = i >= bpp ? src[row + i - bpp] : 0;
                        int b = y > 0 ? src[prev + i] : 0;
                        int cc = (i >= bpp && y > 0) ? src[prev + i - bpp] : 0;
                        int p;
                        switch (f)
                        {
                            case 0: p = 0; break;
                            case 1: p = a; break;
                            case 2: p = b; break;
                            case 3: p = (a + b) >> 1; break;
                            default: p = Paeth(a, b, cc); break;
                        }
                        byte r = (byte)(x - p);
                        c[i] = r;
                        score += r < 128 ? r : 256 - r;
                    }
                    if (score < bestScore) { bestScore = score; best = f; }
                }
                int o = y * (stride + 1);
                outBuf[o] = (byte)best;
                Buffer.BlockCopy(cand[best], 0, outBuf, o + 1, stride);
            }
            return outBuf;
        }

        internal static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = System.Math.Abs(p - a), pb = System.Math.Abs(p - b), pc = System.Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            return pb <= pc ? b : c;
        }

        private static byte[] Zlib(byte[] data)
        {
            using (var ms = new MemoryStream())
            {
                ms.WriteByte(0x78); // CMF: deflate, 32K window
                ms.WriteByte(0xDA); // FLG: best compression hint, FCHECK so (CMF*256+FLG) % 31 == 0
                using (var ds = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                    ds.Write(data, 0, data.Length);
                var adler = new byte[4];
                PutBE(adler, 0, Adler32(data, 0, data.Length));
                ms.Write(adler, 0, 4);
                return ms.ToArray();
            }
        }

        private static void WriteChunk(Stream s, string type, byte[] data, int length)
        {
            var hdr = new byte[8];
            PutBE(hdr, 0, (uint)length);
            for (int i = 0; i < 4; i++) hdr[4 + i] = (byte)type[i];
            s.Write(hdr, 0, 8);
            if (length > 0) s.Write(data, 0, length);
            uint crc = Crc32.Update(0xFFFFFFFFu, hdr, 4, 4);
            crc = Crc32.Update(crc, data, 0, length) ^ 0xFFFFFFFFu;
            var c = new byte[4];
            PutBE(c, 0, crc);
            s.Write(c, 0, 4);
        }

        internal static void PutBE(byte[] b, int o, uint v)
        {
            b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v;
        }

        public static uint Adler32(byte[] data, int offset, int count)
        {
            const uint Mod = 65521;
            uint a = 1, b = 0;
            int i = offset, end = offset + count;
            while (i < end)
            {
                int n = System.Math.Min(5552, end - i); // max run before 32-bit overflow
                for (int k = 0; k < n; k++) { a += data[i++]; b += a; }
                a %= Mod; b %= Mod;
            }
            return (b << 16) | a;
        }
    }

    /// <summary>CRC-32 (ISO-HDLC / PNG polynomial 0xEDB88320, reflected).</summary>
    public static class Crc32
    {
        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        /// <summary>Running update (start with 0xFFFFFFFF, finish by XOR with 0xFFFFFFFF).</summary>
        public static uint Update(uint crc, byte[] data, int offset, int count)
        {
            for (int i = offset; i < offset + count; i++) crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
            return crc;
        }

        public static uint Compute(byte[] data, int offset, int count) => Update(0xFFFFFFFFu, data, offset, count) ^ 0xFFFFFFFFu;
    }
}
