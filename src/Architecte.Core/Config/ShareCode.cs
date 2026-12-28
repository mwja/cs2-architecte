using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Architecte.Core.Config
{
    /// <summary>Compact, copy-pasteable share string for a config:
    /// <c>"ARCH1:" + base64url(raw DEFLATE(UTF-8 compact JSON))</c> (no padding).
    /// Decoding is defensive: the code length is capped, decompression stops past
    /// <see cref="MaxDecompressedBytes"/> (zip-bomb safe), and the config is validated.</summary>
    public static class ShareCode
    {
        public const string Prefix = "ARCH1:";
        public const int MaxDecompressedBytes = 64 * 1024;
        /// <summary>Longest accepted code (base64 of the largest plausible compressed payload).</summary>
        public const int MaxCodeLength = 96 * 1024;

        public static string Encode(BuildingConfig config)
        {
            var json = BuildingConfigSerializer.ToJson(config, pretty: false);
            var raw = new UTF8Encoding(false).GetBytes(json);
            if (raw.Length > MaxDecompressedBytes) throw new ArgumentException($"Config JSON is larger than {MaxDecompressedBytes} bytes", nameof(config));
            using var ms = new MemoryStream();
            using (var deflate = new DeflateStream(ms, CompressionLevel.Optimal, leaveOpen: true))
                deflate.Write(raw, 0, raw.Length);
            return Prefix + ToBase64Url(ms.ToArray());
        }

        /// <summary>Decode and validate. Never throws for bad input; returns false with a readable error.</summary>
        public static bool TryDecode(string? code, out BuildingConfig? config, out string error)
        {
            config = null;
            if (code == null) { error = "No share code."; return false; }
            code = code.Trim();
            if (code.Length > MaxCodeLength) { error = "Share code is too long."; return false; }
            if (!code.StartsWith(Prefix, StringComparison.Ordinal))
            {
                error = code.StartsWith("ARCH", StringComparison.Ordinal) ? "Share code is from an unsupported Architecte version." : "Not an Architecte share code (must start with \"ARCH1:\").";
                return false;
            }
            var payload = code.Substring(Prefix.Length);
            if (!TryFromBase64Url(payload, out var compressed)) { error = "Share code is corrupted (invalid characters or length)."; return false; }
            string json;
            try
            {
                using var input = new MemoryStream(compressed);
                using var deflate = new DeflateStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                var buf = new byte[4096];
                int n;
                while ((n = deflate.Read(buf, 0, buf.Length)) > 0)
                {
                    if (output.Length + n > MaxDecompressedBytes) { error = "Share code content is too large."; return false; }
                    output.Write(buf, 0, n);
                }
                json = new UTF8Encoding(false, true).GetString(output.ToArray());
            }
            catch (Exception e) when (e is InvalidDataException || e is IOException || e is ArgumentException || e is DecoderFallbackException)
            {
                error = "Share code is corrupted (cannot decompress).";
                return false;
            }
            if (!BuildingConfigSerializer.TryFromJson(json, out config, out var err)) { error = "Share code content is invalid: " + err; config = null; return false; }
            error = "";
            return true;
        }

        /// <summary>Decode or throw <see cref="FormatException"/>.</summary>
        public static BuildingConfig Decode(string code)
        {
            if (!TryDecode(code, out var c, out var error)) throw new FormatException(error);
            return c!;
        }

        internal static string ToBase64Url(byte[] data)
            => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        internal static bool TryFromBase64Url(string s, out byte[] data)
        {
            data = Array.Empty<byte>();
            if (s.Length == 0 || s.Length % 4 == 1) return false;
            var sb = new StringBuilder(s.Length + 3);
            foreach (var ch in s)
            {
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9')) sb.Append(ch);
                else if (ch == '-') sb.Append('+');
                else if (ch == '_') sb.Append('/');
                else return false;
            }
            while (sb.Length % 4 != 0) sb.Append('=');
            try { data = Convert.FromBase64String(sb.ToString()); return true; }
            catch (FormatException) { return false; }
        }
    }
}
