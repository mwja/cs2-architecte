using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Architecte.Core.Layout;

namespace Architecte.Core.Config
{
    /// <summary>Thrown when JSON is well-formed but does not describe a BuildingConfig (wrong types, unknown
    /// enum names, newer format version...).</summary>
    public sealed class BuildingConfigFormatException : FormatException
    {
        public BuildingConfigFormatException(string message) : base(message) { }
    }

    /// <summary>BuildingConfig ⇄ JSON.
    /// <para>Format (camelCase members, written in this order):</para>
    /// <code>
    /// {
    ///   "formatVersion": 1, "generatorVersion": 1,
    ///   "id": "my_block", "name": "My block",
    ///   "width": 4, "depth": 3,
    ///   "zone": "Residential",          // enum NAME (case-insensitive on read; numbers also accepted)
    ///   "density": "High",
    ///   "styleId": "vanilla",
    ///   "seed": "18446744073709551615", // decimal STRING: ulong doesn't survive JS/double-based tools
    ///   "layoutMode": "Manual",
    ///   "cells": "1111/1441/1111",      // omitted when null
    ///   "geometryLevels": [1, 3, 5],
    ///   "styleOptions": { "podium": "true" },  // keys written sorted (ordinal) for stable output
    ///   "minFloors": 3, "maxFloors": 8, // growables: floor range L1..L5; services: min = max = their floors; omitted when automatic (0/0)
    ///   "kind": "Service", "service": "Power", "serviceVariant": "solar", "template": "SolarPowerStation01"
    ///                                   // service designs only; growables omit all four (old files unchanged)
    /// }
    /// </code>
    /// <para><b>cells</b>: one character per cell, row-major from the front row (z = 0) to the back; '/' separates
    /// rows (written for readability, optional on read; spaces are ignored too). Characters are the
    /// <see cref="CellFunction"/> value: '0'..'9', then 'a'..'z' for 10..35 (future values). On read, a JSON array
    /// of names ("Building") or numbers is also accepted.</para>
    /// <para>Reading: unknown members are ignored; missing members keep the BuildingConfig defaults; a seed may also
    /// be a JSON integer. Files with an older formatVersion go through <see cref="Upgrade"/>; a newer one is
    /// rejected. Reading does not validate ranges: call <see cref="Validate"/> (TryFromJson does).</para></summary>
    public static class BuildingConfigSerializer
    {
        public const int MaxIdLength = 64;
        public const int MaxNameLength = 128;
        public const int MaxStyleOptions = 64;
        public const int MaxStyleOptionValueLength = 1024;

        // ---------------------------------------------------------------- write

        public static string ToJson(BuildingConfig config, bool pretty = true) => Json.Write(ToJsonValue(config), pretty);

        public static JsonValue ToJsonValue(BuildingConfig c)
        {
            if (c == null) throw new ArgumentNullException(nameof(c));
            var o = JsonValue.NewObject();
            o.Set("formatVersion", JsonValue.Of(BuildingConfig.CurrentFormatVersion));
            o.Set("generatorVersion", JsonValue.Of(c.GeneratorVersion));
            o.Set("id", JsonValue.Of(c.Id ?? ""));
            o.Set("name", JsonValue.Of(c.Name ?? ""));
            o.Set("width", JsonValue.Of(c.Width));
            o.Set("depth", JsonValue.Of(c.Depth));
            o.Set("zone", JsonValue.Of(c.Zone.ToString()));
            o.Set("density", JsonValue.Of(c.Density.ToString()));
            o.Set("styleId", JsonValue.Of(c.StyleId ?? ""));
            o.Set("seed", JsonValue.Of(c.Seed.ToString(CultureInfo.InvariantCulture)));
            o.Set("layoutMode", JsonValue.Of(c.LayoutMode.ToString()));
            if (c.Cells != null) o.Set("cells", JsonValue.Of(CellsToString(c.Cells, c.Width)));
            var gl = JsonValue.NewArray();
            foreach (var l in c.GeometryLevels ?? new int[0]) gl.Add(JsonValue.Of(l));
            o.Set("geometryLevels", gl);
            var so = JsonValue.NewObject();
            if (c.StyleOptions != null)
            {
                var keys = new List<string>(c.StyleOptions.Keys);
                keys.Sort(StringComparer.Ordinal);
                foreach (var k in keys) so.Set(k, JsonValue.Of(c.StyleOptions[k] ?? ""));
            }
            o.Set("styleOptions", so);
            // Floor range only when set: automatic designs keep the exact JSON (and share codes) older versions wrote.
            if (c.MinFloors != 0 || c.MaxFloors != 0)
            {
                o.Set("minFloors", JsonValue.Of(c.MinFloors));
                o.Set("maxFloors", JsonValue.Of(c.MaxFloors));
            }
            // Service designs only: growable JSON stays byte-for-byte what older versions wrote.
            if (c.Kind == BuildingKind.Service)
            {
                o.Set("kind", JsonValue.Of(c.Kind.ToString()));
                o.Set("service", JsonValue.Of(c.Service.ToString()));
                if (!string.IsNullOrEmpty(c.ServiceVariant)) o.Set("serviceVariant", JsonValue.Of(c.ServiceVariant));
                if (!string.IsNullOrEmpty(c.Template)) o.Set("template", JsonValue.Of(c.Template));
            }
            return o;
        }

        /// <summary>Compact cell string: one char per cell, rows separated by '/'.</summary>
        public static string CellsToString(IReadOnlyList<CellFunction> cells, int width)
        {
            var sb = new StringBuilder(cells.Count + cells.Count / System.Math.Max(1, width));
            for (var i = 0; i < cells.Count; i++)
            {
                if (i > 0 && width > 0 && i % width == 0) sb.Append('/');
                var v = (int)cells[i];
                sb.Append(v < 10 ? (char)('0' + v) : (char)('a' + v - 10));
            }
            return sb.ToString();
        }

        public static CellFunction[] CellsFromString(string s)
        {
            var list = new List<CellFunction>(s.Length);
            foreach (var ch in s)
            {
                if (ch == '/' || ch == ' ' || ch == '\n' || ch == '\r' || ch == '\t') continue;
                int v;
                if (ch >= '0' && ch <= '9') v = ch - '0';
                else if (ch >= 'a' && ch <= 'z') v = ch - 'a' + 10;
                else if (ch >= 'A' && ch <= 'Z') v = ch - 'A' + 10;
                else throw new BuildingConfigFormatException($"Invalid character '{ch}' in cells string");
                list.Add((CellFunction)v);
            }
            return list.ToArray();
        }

        // ---------------------------------------------------------------- read

        /// <summary>Parse JSON into a config. Throws <see cref="JsonException"/> (syntax) or
        /// <see cref="BuildingConfigFormatException"/> (structure). Does not range-validate.</summary>
        public static BuildingConfig FromJson(string json) => FromJsonValue(Json.Parse(json));

        public static BuildingConfig FromJsonValue(JsonValue root)
        {
            if (root == null || root.Kind != JsonKind.Object) throw new BuildingConfigFormatException("A building config must be a JSON object");
            var version = 1;
            var fv = root["formatVersion"];
            if (fv != null && !fv.IsNull) version = GetInt(root, "formatVersion", 1);
            if (version < 1) throw new BuildingConfigFormatException($"Invalid formatVersion {version}");
            if (version > BuildingConfig.CurrentFormatVersion)
                throw new BuildingConfigFormatException($"This config uses format version {version}, newer than this mod supports ({BuildingConfig.CurrentFormatVersion}). Update Architecte.");
            root = Upgrade(root, version);

            var c = new BuildingConfig();
            c.FormatVersion = BuildingConfig.CurrentFormatVersion;
            c.GeneratorVersion = GetInt(root, "generatorVersion", c.GeneratorVersion);
            c.Id = GetString(root, "id", c.Id);
            c.Name = GetString(root, "name", c.Name);
            c.Width = GetInt(root, "width", c.Width);
            c.Depth = GetInt(root, "depth", c.Depth);
            c.Zone = GetEnum(root, "zone", c.Zone);
            c.Density = GetEnum(root, "density", c.Density);
            c.StyleId = GetString(root, "styleId", c.StyleId);
            c.Seed = GetSeed(root, c.Seed);
            c.LayoutMode = GetEnum(root, "layoutMode", c.LayoutMode);
            c.Kind = GetEnum(root, "kind", c.Kind);
            c.Service = GetEnum(root, "service", c.Service);
            c.ServiceVariant = GetString(root, "serviceVariant", c.ServiceVariant);
            c.Template = GetString(root, "template", c.Template);
            c.MinFloors = GetInt(root, "minFloors", 0);
            c.MaxFloors = GetInt(root, "maxFloors", 0);

            var cells = root["cells"];
            if (cells != null && !cells.IsNull)
            {
                if (cells.Kind == JsonKind.String) c.Cells = CellsFromString(cells.AsString);
                else if (cells.Kind == JsonKind.Array)
                {
                    var arr = new CellFunction[cells.Count];
                    for (var i = 0; i < arr.Length; i++) arr[i] = ParseEnumValue<CellFunction>(cells[i], "cells");
                    c.Cells = arr;
                }
                else throw new BuildingConfigFormatException("'cells' must be a string or an array");
            }

            var gl = root["geometryLevels"];
            if (gl != null && !gl.IsNull)
            {
                if (gl.Kind != JsonKind.Array) throw new BuildingConfigFormatException("'geometryLevels' must be an array of integers");
                var levels = new int[gl.Count];
                for (var i = 0; i < levels.Length; i++)
                {
                    if (!gl[i].TryGetInt64(out var v) || v < int.MinValue || v > int.MaxValue) throw new BuildingConfigFormatException("'geometryLevels' must contain integers");
                    levels[i] = (int)v;
                }
                c.GeometryLevels = levels;
            }

            var so = root["styleOptions"];
            if (so != null && !so.IsNull)
            {
                if (so.Kind != JsonKind.Object) throw new BuildingConfigFormatException("'styleOptions' must be an object");
                foreach (var kv in so.Members)
                {
                    // Accept scalars for convenience (stored as their JSON text / string value).
                    var v = kv.Value;
                    string s = v.Kind switch
                    {
                        JsonKind.String => v.AsString,
                        JsonKind.Number => v.NumberText,
                        JsonKind.Bool => v.AsBool ? "true" : "false",
                        JsonKind.Null => "",
                        _ => throw new BuildingConfigFormatException($"styleOptions.{kv.Key} must be a string"),
                    };
                    c.StyleOptions[kv.Key] = s;
                }
            }
            return c;
        }

        /// <summary>Parse and validate. On failure config is null and error describes the first problem(s).</summary>
        public static bool TryFromJson(string json, out BuildingConfig? config, out string error)
        {
            config = null;
            try
            {
                var c = FromJson(json);
                var errors = Validate(c);
                if (errors.Count > 0) { error = string.Join("; ", errors); return false; }
                config = c;
                error = "";
                return true;
            }
            catch (FormatException e) { error = e.Message; return false; }   // JsonException and BuildingConfigFormatException
            catch (InvalidOperationException e) { error = e.Message; return false; }
        }

        /// <summary>Upgrade hook: transforms a document of formatVersion <paramref name="fromVersion"/> to the
        /// current format, one step at a time. Add a case per version bump; never remove old steps.</summary>
        public static JsonValue Upgrade(JsonValue root, int fromVersion)
        {
            for (var v = fromVersion; v < BuildingConfig.CurrentFormatVersion; v++) root = UpgradeStep(root, v);
            return root;
        }

        private static JsonValue UpgradeStep(JsonValue root, int fromVersion)
        {
            switch (fromVersion)
            {
                // case 1: return UpgradeV1ToV2(root);
                default: throw new BuildingConfigFormatException($"No upgrade path from format version {fromVersion}");
            }
        }

        // ---------------------------------------------------------------- validation

        /// <summary>[A-Za-z0-9_-], 1..64 chars.</summary>
        public static bool IsSafeId(string? id)
        {
            if (string.IsNullOrEmpty(id) || id!.Length > MaxIdLength) return false;
            foreach (var ch in id)
            {
                var ok = (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-';
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>All problems with a config (empty list = valid). Layout warnings (e.g. unenclosed courtyard)
        /// are not included: use <see cref="LayoutValidator"/> for those.</summary>
        public static List<string> Validate(BuildingConfig c)
        {
            var e = new List<string>();
            if (c == null) { e.Add("Config is null"); return e; }
            if (!IsSafeId(c.Id)) e.Add($"Id '{c.Id}' must be 1..{MaxIdLength} characters of A-Z, a-z, 0-9, '_' or '-'");
            if (c.Name == null || c.Name.Length > MaxNameLength) e.Add($"Name must be at most {MaxNameLength} characters");
            if (c.FormatVersion < 1 || c.FormatVersion > BuildingConfig.CurrentFormatVersion) e.Add($"Unsupported format version {c.FormatVersion}");
            if (c.GeneratorVersion < 1 || c.GeneratorVersion > BuildingConfig.CurrentGeneratorVersion)
                e.Add($"Generator version {c.GeneratorVersion} is not supported (this mod supports 1..{BuildingConfig.CurrentGeneratorVersion})");
            var sizeOk = true;
            if (c.Width < LotLayout.MinSize || c.Width > LotLayout.MaxWidth) { e.Add($"Width {c.Width} must be {LotLayout.MinSize}..{LotLayout.MaxWidth}"); sizeOk = false; }
            if (c.Depth < LotLayout.MinSize || c.Depth > LotLayout.MaxDepth) { e.Add($"Depth {c.Depth} must be {LotLayout.MinSize}..{LotLayout.MaxDepth}"); sizeOk = false; }
            if (!Enum.IsDefined(typeof(ZoneKind), c.Zone)) e.Add($"Unknown zone {(int)c.Zone}");
            if (!Enum.IsDefined(typeof(Density), c.Density)) e.Add($"Unknown density {(int)c.Density}");
            if (!Enum.IsDefined(typeof(LayoutMode), c.LayoutMode)) e.Add($"Unknown layout mode {(int)c.LayoutMode}");
            if (!IsSafeId(c.StyleId)) e.Add($"Style id '{c.StyleId}' is not a valid id");
            if (!Enum.IsDefined(typeof(BuildingKind), c.Kind)) e.Add($"Unknown kind {(int)c.Kind}");
            if (c.Kind == BuildingKind.Service)
            {
                if (Generation.ServiceTypes.Find(c.Service, c.ServiceVariant) == null)
                    e.Add($"Unknown service type {c.Service}/{(string.IsNullOrEmpty(c.ServiceVariant) ? "default" : c.ServiceVariant)}");
                if (c.Template != null && c.Template.Length > MaxNameLength) e.Add($"Template name must be at most {MaxNameLength} characters");
            }
            var floors = Generation.FloorRange.Validate(c);
            if (floors != null) e.Add(floors);
            if (c.LayoutMode == LayoutMode.Manual && c.Cells == null) e.Add("Manual layout requires cells");
            if (c.Cells != null && sizeOk)
            {
                if (c.Cells.Length != c.Width * c.Depth) e.Add($"Expected {c.Width * c.Depth} cells for a {c.Width}x{c.Depth} lot, got {c.Cells.Length}");
                foreach (var cell in c.Cells)
                    if (!LayoutValidator.IsDefined(cell)) { e.Add($"Unknown cell function {(int)cell}"); break; }
            }
            var gl = c.GeometryLevels;
            if (gl == null || gl.Length == 0) e.Add("Geometry levels must not be empty");
            else
            {
                var ok = gl[0] == 1;
                for (var i = 0; i < gl.Length; i++)
                {
                    if (gl[i] < 1 || gl[i] > 5) ok = false;
                    if (i > 0 && gl[i] <= gl[i - 1]) ok = false;
                }
                if (!ok) e.Add("Geometry levels must be strictly increasing values in 1..5 starting with 1");
            }
            if (c.StyleOptions != null)
            {
                if (c.StyleOptions.Count > MaxStyleOptions) e.Add($"At most {MaxStyleOptions} style options");
                var keys = new List<string>(c.StyleOptions.Keys);
                keys.Sort(StringComparer.Ordinal); // stable message order
                foreach (var k in keys)
                {
                    if (string.IsNullOrEmpty(k) || k.Length > MaxIdLength) { e.Add($"Style option key '{k}' must be 1..{MaxIdLength} characters"); break; }
                    var v = c.StyleOptions[k];
                    if (v != null && v.Length > MaxStyleOptionValueLength) { e.Add($"Style option '{k}' value is longer than {MaxStyleOptionValueLength}"); break; }
                }
            }
            return e;
        }

        // ---------------------------------------------------------------- helpers

        private static int GetInt(JsonValue o, string key, int def)
        {
            var v = o[key];
            if (v == null || v.IsNull) return def;
            if (v.TryGetInt64(out var l) && l >= int.MinValue && l <= int.MaxValue) return (int)l;
            throw new BuildingConfigFormatException($"'{key}' must be an integer");
        }

        private static string GetString(JsonValue o, string key, string def)
        {
            var v = o[key];
            if (v == null || v.IsNull) return def;
            if (v.Kind != JsonKind.String) throw new BuildingConfigFormatException($"'{key}' must be a string");
            return v.AsString;
        }

        private static ulong GetSeed(JsonValue o, ulong def)
        {
            var v = o["seed"];
            if (v == null || v.IsNull) return def;
            if (v.Kind == JsonKind.String)
            {
                if (ulong.TryParse(v.AsString.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var s)) return s;
                throw new BuildingConfigFormatException("'seed' must be a decimal unsigned 64-bit integer");
            }
            if (v.TryGetUInt64(out var n)) return n;
            throw new BuildingConfigFormatException("'seed' must be a decimal unsigned 64-bit integer (preferably as a string)");
        }

        private static T GetEnum<T>(JsonValue o, string key, T def) where T : struct, Enum
        {
            var v = o[key];
            if (v == null || v.IsNull) return def;
            return ParseEnumValue<T>(v, key);
        }

        private static T ParseEnumValue<T>(JsonValue v, string key) where T : struct, Enum
        {
            if (v.Kind == JsonKind.String)
            {
                var s = v.AsString.Trim();
                // Names only: reject numeric strings and comma lists that Enum.TryParse would otherwise accept.
                if (s.Length > 0 && char.IsLetter(s[0]) && s.IndexOf(',') < 0 && Enum.TryParse<T>(s, true, out var r) && Enum.IsDefined(typeof(T), r)) return r;
                throw new BuildingConfigFormatException($"'{key}': unknown value \"{s}\" (expected one of {string.Join(", ", Enum.GetNames(typeof(T)))})");
            }
            if (v.TryGetInt64(out var n) && n >= 0 && n <= 255)
            {
                var boxed = (T)Enum.ToObject(typeof(T), (byte)n);
                if (Enum.IsDefined(typeof(T), boxed)) return boxed;
            }
            throw new BuildingConfigFormatException($"'{key}': invalid value {v}");
        }
    }
}
