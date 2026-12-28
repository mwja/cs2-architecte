using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Architecte.Core.Config
{
    public enum JsonKind : byte { Null, Bool, Number, String, Array, Object }

    /// <summary>Thrown by <see cref="Json.Parse"/> on malformed input. Line/Column are 1-based.</summary>
    public sealed class JsonException : FormatException
    {
        public int Line { get; }
        public int Column { get; }
        public int Position { get; }
        public JsonException(string message, int line, int column, int position)
            : base($"{message} (line {line}, column {column})") { Line = line; Column = column; Position = position; }
        public JsonException(string message) : base(message) { }
    }

    /// <summary>Minimal JSON DOM. Numbers keep their exact source text, so integers of any size (ulong seeds)
    /// round-trip without going through double. Objects keep member insertion order.</summary>
    public sealed class JsonValue
    {
        public static readonly JsonValue Null = new JsonValue(JsonKind.Null);
        public static readonly JsonValue True = new JsonValue(JsonKind.Bool) { _bool = true };
        public static readonly JsonValue False = new JsonValue(JsonKind.Bool) { _bool = false };

        private bool _bool;
        private string? _text;  // string value, or number text
        private List<JsonValue>? _items;
        private List<KeyValuePair<string, JsonValue>>? _members;
        private Dictionary<string, int>? _index;

        public JsonKind Kind { get; }

        private JsonValue(JsonKind kind) { Kind = kind; }

        // ---------------- construction ----------------
        public static JsonValue Of(bool b) => b ? True : False;
        public static JsonValue Of(string? s) => s == null ? Null : new JsonValue(JsonKind.String) { _text = s };
        public static JsonValue Of(int n) => new JsonValue(JsonKind.Number) { _text = n.ToString(CultureInfo.InvariantCulture) };
        public static JsonValue Of(long n) => new JsonValue(JsonKind.Number) { _text = n.ToString(CultureInfo.InvariantCulture) };
        public static JsonValue Of(ulong n) => new JsonValue(JsonKind.Number) { _text = n.ToString(CultureInfo.InvariantCulture) };
        public static JsonValue Of(double n)
        {
            if (double.IsNaN(n) || double.IsInfinity(n)) throw new ArgumentException("JSON cannot represent NaN or Infinity", nameof(n));
            return new JsonValue(JsonKind.Number) { _text = n.ToString("R", CultureInfo.InvariantCulture) };
        }
        /// <summary>A number from its literal text (must be valid JSON number syntax).</summary>
        public static JsonValue NumberFromText(string text)
        {
            if (!Json.IsValidNumber(text)) throw new ArgumentException($"'{text}' is not a valid JSON number", nameof(text));
            return new JsonValue(JsonKind.Number) { _text = text };
        }
        internal static JsonValue NumberFromTextUnchecked(string text) => new JsonValue(JsonKind.Number) { _text = text };
        public static JsonValue NewArray() => new JsonValue(JsonKind.Array) { _items = new List<JsonValue>() };
        public static JsonValue NewObject() => new JsonValue(JsonKind.Object) { _members = new List<KeyValuePair<string, JsonValue>>(), _index = new Dictionary<string, int>(StringComparer.Ordinal) };

        // ---------------- accessors ----------------
        public bool IsNull => Kind == JsonKind.Null;

        public bool AsBool => Kind == JsonKind.Bool ? _bool : throw TypeError("a boolean");
        public string AsString => Kind == JsonKind.String ? _text! : throw TypeError("a string");
        /// <summary>The exact number literal.</summary>
        public string NumberText => Kind == JsonKind.Number ? _text! : throw TypeError("a number");
        public double AsDouble => double.Parse(NumberText, NumberStyles.Float, CultureInfo.InvariantCulture);
        public long AsInt64 => TryGetInt64(out var v) ? v : throw new InvalidOperationException($"JSON value {Describe()} is not a 64-bit integer");
        public int AsInt32 => TryGetInt64(out var v) && v >= int.MinValue && v <= int.MaxValue ? (int)v : throw new InvalidOperationException($"JSON value {Describe()} is not a 32-bit integer");
        public ulong AsUInt64 => TryGetUInt64(out var v) ? v : throw new InvalidOperationException($"JSON value {Describe()} is not an unsigned 64-bit integer");

        public bool TryGetInt64(out long value)
        {
            value = 0;
            return Kind == JsonKind.Number && long.TryParse(_text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        public bool TryGetUInt64(out ulong value)
        {
            value = 0;
            return Kind == JsonKind.Number && ulong.TryParse(_text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>Array items (throws if not an array).</summary>
        public IReadOnlyList<JsonValue> Items => _items ?? throw TypeError("an array");
        /// <summary>Object members in insertion order (throws if not an object).</summary>
        public IReadOnlyList<KeyValuePair<string, JsonValue>> Members => _members ?? throw TypeError("an object");

        public int Count => Kind == JsonKind.Array ? _items!.Count : Kind == JsonKind.Object ? _members!.Count : throw TypeError("an array or object");

        public JsonValue this[int index] => Items[index];

        /// <summary>Object member, or null if absent (throws if this is not an object).</summary>
        public JsonValue? this[string key]
        {
            get
            {
                if (_index == null) throw TypeError("an object");
                return _index.TryGetValue(key, out var i) ? _members![i].Value : null;
            }
        }

        public bool Has(string key) => this[key] != null;

        public JsonValue Add(JsonValue item)
        {
            if (_items == null) throw TypeError("an array");
            _items.Add(item ?? Null);
            return this;
        }

        /// <summary>Set (add, or replace in place) an object member. Returns this for chaining.</summary>
        public JsonValue Set(string key, JsonValue value)
        {
            if (_index == null) throw TypeError("an object");
            if (key == null) throw new ArgumentNullException(nameof(key));
            value ??= Null;
            if (_index.TryGetValue(key, out var i)) _members![i] = new KeyValuePair<string, JsonValue>(key, value);
            else { _index[key] = _members!.Count; _members.Add(new KeyValuePair<string, JsonValue>(key, value)); }
            return this;
        }

        public bool Remove(string key)
        {
            if (_index == null) throw TypeError("an object");
            if (!_index.TryGetValue(key, out var i)) return false;
            _members!.RemoveAt(i);
            _index.Clear();
            for (var k = 0; k < _members.Count; k++) _index[_members[k].Key] = k;
            return true;
        }

        public override string ToString() => Json.Write(this, false);

        private string Describe() => Kind == JsonKind.Number ? _text! : Kind.ToString();

        private InvalidOperationException TypeError(string expected) => new InvalidOperationException($"JSON value is {Kind}, expected {expected}");
    }

    /// <summary>JSON reader/writer (RFC 8259). No dependencies; deterministic output.</summary>
    public static class Json
    {
        public const int MaxDepth = 128;

        public static JsonValue Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            return new Parser(text).ParseDocument();
        }

        public static bool TryParse(string text, out JsonValue? value, out string? error)
        {
            try { value = Parse(text); error = null; return true; }
            catch (JsonException e) { value = null; error = e.Message; return false; }
        }

        /// <summary>Serialise. pretty: 2-space indentation, arrays of scalars on one line; compact: no whitespace.</summary>
        public static string Write(JsonValue value, bool pretty = true)
        {
            var sb = new StringBuilder();
            WriteValue(sb, value ?? JsonValue.Null, pretty, 0);
            return sb.ToString();
        }

        internal static bool IsValidNumber(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            var i = 0;
            if (s[i] == '-') i++;
            if (i >= s.Length) return false;
            if (s[i] == '0') i++;
            else if (s[i] >= '1' && s[i] <= '9') { while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++; }
            else return false;
            if (i < s.Length && s[i] == '.')
            {
                i++;
                var start = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == start) return false;
            }
            if (i < s.Length && (s[i] == 'e' || s[i] == 'E'))
            {
                i++;
                if (i < s.Length && (s[i] == '+' || s[i] == '-')) i++;
                var start = i;
                while (i < s.Length && s[i] >= '0' && s[i] <= '9') i++;
                if (i == start) return false;
            }
            return i == s.Length;
        }

        // ---------------------------------------------------------------- writer

        private static void WriteValue(StringBuilder sb, JsonValue v, bool pretty, int depth)
        {
            switch (v.Kind)
            {
                case JsonKind.Null: sb.Append("null"); break;
                case JsonKind.Bool: sb.Append(v.AsBool ? "true" : "false"); break;
                case JsonKind.Number: sb.Append(v.NumberText); break;
                case JsonKind.String: WriteString(sb, v.AsString); break;
                case JsonKind.Array:
                {
                    var items = v.Items;
                    if (items.Count == 0) { sb.Append("[]"); break; }
                    var inline = !pretty || AllScalars(items);
                    sb.Append('[');
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (i > 0) sb.Append(pretty && inline ? ", " : ",");
                        if (!inline) NewLine(sb, depth + 1);
                        WriteValue(sb, items[i], pretty, depth + 1);
                    }
                    if (!inline) NewLine(sb, depth);
                    sb.Append(']');
                    break;
                }
                case JsonKind.Object:
                {
                    var members = v.Members;
                    if (members.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    for (var i = 0; i < members.Count; i++)
                    {
                        if (i > 0) sb.Append(',');
                        if (pretty) NewLine(sb, depth + 1);
                        WriteString(sb, members[i].Key);
                        sb.Append(pretty ? ": " : ":");
                        WriteValue(sb, members[i].Value, pretty, depth + 1);
                    }
                    if (pretty) NewLine(sb, depth);
                    sb.Append('}');
                    break;
                }
            }
        }

        private static bool AllScalars(IReadOnlyList<JsonValue> items)
        {
            foreach (var i in items) if (i.Kind == JsonKind.Array || i.Kind == JsonKind.Object) return false;
            return true;
        }

        private static void NewLine(StringBuilder sb, int depth)
        {
            sb.Append('\n');
            sb.Append(' ', depth * 2);
        }

        private static void WriteString(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (var c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        // Control chars must be escaped; U+2028/2029 too, for safe embedding in JS.
                        if (c < 0x20 || c == '\u2028' || c == '\u2029')
                            sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }

        // ---------------------------------------------------------------- parser

        private sealed class Parser
        {
            private readonly string _s;
            private int _pos;
            private int _depth;

            public Parser(string s) { _s = s; }

            public JsonValue ParseDocument()
            {
                if (_s.Length > 0 && _s[0] == '\uFEFF') _pos = 1; // tolerate a BOM decoded as text
                SkipWs();
                if (_pos >= _s.Length) throw Error("Empty JSON document");
                var v = ParseValue();
                SkipWs();
                if (_pos < _s.Length) throw Error($"Unexpected {Describe(_pos)} after the end of the JSON value");
                return v;
            }

            private JsonValue ParseValue()
            {
                SkipWs();
                if (_pos >= _s.Length) throw Error("Unexpected end of input, expected a value");
                var c = _s[_pos];
                switch (c)
                {
                    case '{': return ParseObject();
                    case '[': return ParseArray();
                    case '"': return JsonValue.Of(ParseString());
                    case 't': Expect("true"); return JsonValue.True;
                    case 'f': Expect("false"); return JsonValue.False;
                    case 'n': Expect("null"); return JsonValue.Null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9')) return ParseNumber();
                        throw Error($"Unexpected {Describe(_pos)}, expected a value");
                }
            }

            private JsonValue ParseObject()
            {
                Enter();
                var start = _pos;
                _pos++; // {
                var obj = JsonValue.NewObject();
                SkipWs();
                if (Peek() == '}') { _pos++; _depth--; return obj; }
                while (true)
                {
                    SkipWs();
                    if (_pos >= _s.Length) throw Error($"Unterminated object (opened at {Where(start)})");
                    if (Peek() != '"') throw Error($"Expected a quoted member name, got {Describe(_pos)}");
                    var keyPos = _pos;
                    var key = ParseString();
                    if (obj.Has(key)) throw Error($"Duplicate member name \"{key}\"", keyPos);
                    SkipWs();
                    if (Peek() != ':') throw Error($"Expected ':' after member name \"{key}\", got {Describe(_pos)}");
                    _pos++;
                    obj.Set(key, ParseValue());
                    SkipWs();
                    var c = Peek();
                    if (_pos >= _s.Length) throw Error($"Unterminated object (opened at {Where(start)})");
                    if (c == ',') { _pos++; continue; }
                    if (c == '}') { _pos++; break; }
                    throw Error($"Expected ',' or '}}' after object member, got {Describe(_pos)}");
                }
                _depth--;
                return obj;
            }

            private JsonValue ParseArray()
            {
                Enter();
                var start = _pos;
                _pos++; // [
                var arr = JsonValue.NewArray();
                SkipWs();
                if (Peek() == ']') { _pos++; _depth--; return arr; }
                while (true)
                {
                    arr.Add(ParseValue());
                    SkipWs();
                    if (_pos >= _s.Length) throw Error($"Unterminated array (opened at {Where(start)})");
                    var c = Peek();
                    if (c == ',') { _pos++; continue; }
                    if (c == ']') { _pos++; break; }
                    throw Error($"Expected ',' or ']' after array item, got {Describe(_pos)}");
                }
                _depth--;
                return arr;
            }

            private string ParseString()
            {
                var start = _pos;
                _pos++; // opening quote
                var sb = new StringBuilder();
                while (true)
                {
                    if (_pos >= _s.Length) throw Error($"Unterminated string (started at {Where(start)})");
                    var c = _s[_pos++];
                    if (c == '"') return sb.ToString();
                    if (c < 0x20) throw Error("Control character in string must be escaped", _pos - 1);
                    if (c != '\\') { sb.Append(c); continue; }
                    if (_pos >= _s.Length) throw Error($"Unterminated string (started at {Where(start)})");
                    var e = _s[_pos++];
                    switch (e)
                    {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case '/': sb.Append('/'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'n': sb.Append('\n'); break;
                        case 'r': sb.Append('\r'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                        {
                            if (_pos + 4 > _s.Length) throw Error("Truncated \\u escape", _pos - 2);
                            var code = 0;
                            for (var k = 0; k < 4; k++)
                            {
                                var h = HexVal(_s[_pos + k]);
                                if (h < 0) throw Error($"Invalid hex digit '{_s[_pos + k]}' in \\u escape", _pos + k);
                                code = code * 16 + h;
                            }
                            _pos += 4;
                            sb.Append((char)code);
                            break;
                        }
                        default: throw Error($"Invalid escape sequence '\\{e}'", _pos - 2);
                    }
                }
            }

            private JsonValue ParseNumber()
            {
                var start = _pos;
                if (Peek() == '-') _pos++;
                if (Peek() == '0') _pos++;
                else if (IsDigit(Peek())) { while (IsDigit(Peek())) _pos++; }
                else throw Error("Invalid number: expected a digit", _pos);
                if (Peek() == '.')
                {
                    _pos++;
                    if (!IsDigit(Peek())) throw Error("Invalid number: expected a digit after '.'", _pos);
                    while (IsDigit(Peek())) _pos++;
                }
                if (Peek() == 'e' || Peek() == 'E')
                {
                    _pos++;
                    if (Peek() == '+' || Peek() == '-') _pos++;
                    if (!IsDigit(Peek())) throw Error("Invalid number: expected a digit in the exponent", _pos);
                    while (IsDigit(Peek())) _pos++;
                }
                if (IsDigit(Peek())) throw Error("Invalid number: leading zeros are not allowed", start);
                return JsonValue.NumberFromTextUnchecked(_s.Substring(start, _pos - start));
            }

            private static bool IsDigit(char c) => c >= '0' && c <= '9';

            private void Expect(string word)
            {
                if (_pos + word.Length > _s.Length || string.CompareOrdinal(_s, _pos, word, 0, word.Length) != 0)
                    throw Error($"Unexpected {Describe(_pos)}, expected a value");
                _pos += word.Length;
            }

            private void Enter()
            {
                if (++_depth > MaxDepth) throw Error($"JSON nested deeper than {MaxDepth} levels");
            }

            private char Peek() => _pos < _s.Length ? _s[_pos] : '\0';

            private void SkipWs()
            {
                while (_pos < _s.Length)
                {
                    var c = _s[_pos];
                    if (c == ' ' || c == '\t' || c == '\n' || c == '\r') _pos++;
                    else break;
                }
            }

            private static int HexVal(char c)
            {
                if (c >= '0' && c <= '9') return c - '0';
                if (c >= 'a' && c <= 'f') return c - 'a' + 10;
                if (c >= 'A' && c <= 'F') return c - 'A' + 10;
                return -1;
            }

            private string Describe(int pos)
            {
                if (pos >= _s.Length) return "end of input";
                var c = _s[pos];
                if (c < 0x20) return $"character U+{(int)c:X4}";
                return $"'{c}'";
            }

            private void LineCol(int pos, out int line, out int col)
            {
                line = 1; col = 1;
                for (var i = 0; i < pos && i < _s.Length; i++)
                {
                    if (_s[i] == '\n') { line++; col = 1; }
                    else col++;
                }
            }

            private string Where(int pos) { LineCol(pos, out var l, out var c); return $"line {l}, column {c}"; }

            private JsonException Error(string message) => Error(message, _pos);

            private JsonException Error(string message, int pos)
            {
                LineCol(pos, out var l, out var c);
                return new JsonException(message, l, c, pos);
            }
        }
    }
}
