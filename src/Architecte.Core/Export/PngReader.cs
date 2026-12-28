using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Architecte.Core.Textures;

namespace Architecte.Core.Export
{
    /// <summary>Tiny PNG decoder for round-trip tests and tooling: RGBA8 / RGB8, non-interlaced only
    /// (everything <see cref="PngWriter"/> produces). Verifies the signature, every chunk CRC and the
    /// zlib Adler-32; throws <see cref="InvalidDataException"/> on anything else.</summary>
    public static class PngReader
    {
        public readonly struct Chunk
        {
            public readonly string Type;
            public readonly byte[] Data;
            public readonly uint Crc;
            public Chunk(string type, byte[] data, uint crc) { Type = type; Data = data; Crc = crc; }
        }

        /// <summary>Split a PNG into chunks, checking the signature and each CRC.</summary>
        public static List<Chunk> ReadChunks(byte[] png)
        {
            if (png.Length < 8) throw new InvalidDataException("Too short");
            for (int i = 0; i < 8; i++) if (png[i] != PngWriter.Signature[i]) throw new InvalidDataException("Bad PNG signature");
            var chunks = new List<Chunk>();
            int p = 8;
            while (p < png.Length)
            {
                if (p + 12 > png.Length) throw new InvalidDataException("Truncated chunk");
                int len = (int)BE(png, p);
                if (len < 0 || p + 12 + len > png.Length) throw new InvalidDataException("Bad chunk length");
                string type = new string(new[] { (char)png[p + 4], (char)png[p + 5], (char)png[p + 6], (char)png[p + 7] });
                var data = new byte[len];
                Buffer.BlockCopy(png, p + 8, data, 0, len);
                uint crc = BE(png, p + 8 + len);
                uint calc = Crc32.Compute(png, p + 4, len + 4);
                if (crc != calc) throw new InvalidDataException($"CRC mismatch in {type}");
                chunks.Add(new Chunk(type, data, crc));
                p += 12 + len;
                if (type == "IEND") break;
            }
            return chunks;
        }

        public static TextureImage Decode(byte[] png)
        {
            var chunks = ReadChunks(png);
            if (chunks.Count == 0 || chunks[0].Type != "IHDR") throw new InvalidDataException("IHDR must come first");
            if (chunks[chunks.Count - 1].Type != "IEND") throw new InvalidDataException("Missing IEND");
            var ihdr = chunks[0].Data;
            int w = (int)BE(ihdr, 0), h = (int)BE(ihdr, 4);
            int depth = ihdr[8], colour = ihdr[9], interlace = ihdr[12];
            if (depth != 8 || (colour != 6 && colour != 2) || interlace != 0 || ihdr[10] != 0 || ihdr[11] != 0)
                throw new InvalidDataException("Unsupported PNG format");
            int bpp = colour == 6 ? 4 : 3;

            var idat = new MemoryStream();
            foreach (var c in chunks) if (c.Type == "IDAT") idat.Write(c.Data, 0, c.Data.Length);
            var z = idat.ToArray();
            if (z.Length < 6) throw new InvalidDataException("Empty IDAT");
            if ((z[0] & 0x0F) != 8 || ((z[0] << 8) | z[1]) % 31 != 0 || (z[1] & 0x20) != 0) throw new InvalidDataException("Bad zlib header");

            int stride = w * bpp;
            var raw = new byte[(stride + 1) * h];
            using (var ds = new DeflateStream(new MemoryStream(z, 2, z.Length - 6), CompressionMode.Decompress))
            {
                int read = 0;
                while (read < raw.Length)
                {
                    int n = ds.Read(raw, read, raw.Length - read);
                    if (n <= 0) throw new InvalidDataException("Truncated image data");
                    read += n;
                }
            }
            uint adler = BE(z, z.Length - 4);
            if (adler != PngWriter.Adler32(raw, 0, raw.Length)) throw new InvalidDataException("Adler-32 mismatch");

            var cur = new byte[stride];
            var prev = new byte[stride];
            var img = new TextureImage(w, h);
            for (int y = 0; y < h; y++)
            {
                int o = y * (stride + 1);
                int f = raw[o];
                for (int i = 0; i < stride; i++)
                {
                    int x = raw[o + 1 + i];
                    int a = i >= bpp ? cur[i - bpp] : 0;
                    int b = prev[i];
                    int c = i >= bpp ? prev[i - bpp] : 0;
                    int p;
                    switch (f)
                    {
                        case 0: p = 0; break;
                        case 1: p = a; break;
                        case 2: p = b; break;
                        case 3: p = (a + b) >> 1; break;
                        case 4: p = PngWriter.Paeth(a, b, c); break;
                        default: throw new InvalidDataException("Bad filter type");
                    }
                    cur[i] = (byte)(x + p);
                }
                int dst = y * w * 4;
                for (int xPix = 0; xPix < w; xPix++)
                {
                    img.Pixels[dst + xPix * 4] = cur[xPix * bpp];
                    img.Pixels[dst + xPix * 4 + 1] = cur[xPix * bpp + 1];
                    img.Pixels[dst + xPix * 4 + 2] = cur[xPix * bpp + 2];
                    img.Pixels[dst + xPix * 4 + 3] = bpp == 4 ? cur[xPix * bpp + 3] : (byte)255;
                }
                var t = prev; prev = cur; cur = t;
            }
            return img;
        }

        private static uint BE(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
    }
}
