using System.IO;
using System.Text;

namespace Architecte.Mod.Library
{
    /// <summary>Writes a whole file through a ".tmp" sibling and swaps it in, so a crash, a kill or a hung shutdown
    /// never leaves a half-written file behind (the old one stays until the new one is complete). Synchronous and
    /// short; main thread.</summary>
    public static class SafeFile
    {
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public static void WriteAllText(string path, string text, Encoding encoding = null)
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var w = new StreamWriter(fs, encoding ?? Utf8NoBom))
            {
                w.Write(text);
                w.Flush();
                fs.Flush(true);
            }
            if (File.Exists(path))
            {
                try { File.Replace(tmp, path, null); return; }
                catch { File.Delete(path); } // File.Replace unsupported here: fall back to delete + move
            }
            File.Move(tmp, path);
        }
    }
}
