using System;
using System.IO;
using Colossal.IO.AssetDatabase;
using Colossal.PSI.Common;
using Colossal.PSI.Environment;

namespace Architecte.Mod.Assets
{
    /// <summary>Descriptor of Architecte's private, file-backed asset database
    /// (EnvPath.kUserDataPath/ModsData/Architecte/.Database). Geometry, surface and texture assets must live
    /// on disk in a database registered with AssetDatabase.global: the renderer streams geometry from the file
    /// and re-reads surfaces from disk (research report §1.3).</summary>
    public readonly struct ArchitecteDbDescriptor : IAssetDatabaseDescriptor<ArchitecteDbDescriptor>
    {
        public string name => "Architecte";
        public bool canWriteSettings => false;
        public DlcId dlcId => DlcId.Virtual;
        public IAssetFactory assetFactory => DefaultAssetFactory.instance;
        public IDataSourceProvider dataSourceProvider => new FileSystemDataSource(name, ArchitecteDatabase.RootPath, assetFactory);

        public bool Equals(ArchitecteDbDescriptor other) => true;
        public override bool Equals(object obj) => obj is ArchitecteDbDescriptor;
        public override int GetHashCode() => typeof(ArchitecteDbDescriptor).GetHashCode();
    }

    /// <summary>Owns the private database: wipes the generated content once per boot (everything in it is
    /// regenerated deterministically from configs, so it can never grow unbounded), then registers it once.</summary>
    public static class ArchitecteDatabase
    {
        public static string ModsDataPath => Path.Combine(EnvPath.kUserDataPath, "ModsData", Mod.Id);
        public static string RootPath => Path.Combine(ModsDataPath, ".Database");

        private static ILocalAssetDatabase s_Db;

        public static bool IsReady => s_Db != null;

        /// <summary>Main thread. Idempotent. Returns the registered database.</summary>
        public static ILocalAssetDatabase Get()
        {
            if (s_Db != null) return s_Db;

            var root = RootPath;
            // Safety: only ever delete our own ".Database" folder under ModsData/Architecte.
            if (root.EndsWith(".Database", StringComparison.Ordinal) && root.Contains(Path.Combine("ModsData", Mod.Id)) && Directory.Exists(root))
            {
                try
                {
                    long bytes = 0; var files = 0;
                    foreach (var f in Directory.GetFiles(root, "*", SearchOption.AllDirectories)) { bytes += new FileInfo(f).Length; files++; }
                    Directory.Delete(root, recursive: true);
                    Mod.Log.Info($"[Architecte] DB: wiped previous generated content ({files} files, {bytes / 1024} KiB) at {root}");
                }
                catch (Exception e)
                {
                    Mod.Log.Warn(e, $"[Architecte] DB: could not wipe {root}; deterministic GUIDs will overwrite files instead");
                }
            }
            Directory.CreateDirectory(root);

            var db = AssetDatabase<ArchitecteDbDescriptor>.instance;
            var already = false;
            foreach (var d in AssetDatabase.global.databases) if (ReferenceEquals(d, db)) { already = true; break; }
            if (!already)
            {
                // RegisterDatabase only takes a semaphore and adds to a list; waiting is safe on the main thread.
                AssetDatabase.global.RegisterDatabase(db).Wait();
            }
            s_Db = db;
            Mod.Log.Info($"[Architecte] DB: registered private database '{db.name}' at {root} (already registered: {already})");
            return s_Db;
        }

        /// <summary>Disk use of the database folder, for status/diagnostics.</summary>
        public static long DiskBytes()
        {
            try
            {
                if (!Directory.Exists(RootPath)) return 0;
                long bytes = 0;
                foreach (var f in Directory.GetFiles(RootPath, "*", SearchOption.AllDirectories)) bytes += new FileInfo(f).Length;
                return bytes;
            }
            catch { return -1; }
        }
    }
}
