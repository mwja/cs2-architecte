using Architecte.Core.Config;

namespace Architecte.Core.Tests.Config
{
    public class JsonTests
    {
        [Fact]
        public void Parse_AllKinds()
        {
            var v = Json.Parse(" { \"a\": [1, -2.5e3, true, false, null, \"x\"], \"b\": {} } ");
            Assert.Equal(JsonKind.Object, v.Kind);
            var a = v["a"]!;
            Assert.Equal(6, a.Count);
            Assert.Equal(1, a[0].AsInt32);
            Assert.Equal(-2500.0, a[1].AsDouble);
            Assert.True(a[2].AsBool);
            Assert.False(a[3].AsBool);
            Assert.True(a[4].IsNull);
            Assert.Equal("x", a[5].AsString);
            Assert.Equal(0, v["b"]!.Count);
            Assert.Null(v["missing"]);
        }

        [Fact]
        public void Numbers_RoundTripExactly()
        {
            foreach (var text in new[] { "18446744073709551615", "-9223372036854775808", "0", "-0", "1.000000000000000000001", "1E+400", "123e-5" })
            {
                var v = Json.Parse(text);
                Assert.Equal(text, v.NumberText);
                Assert.Equal(text, Json.Write(v));
            }
            Assert.Equal(ulong.MaxValue, Json.Parse("18446744073709551615").AsUInt64);
            Assert.False(Json.Parse("18446744073709551616").TryGetUInt64(out _));
            Assert.False(Json.Parse("-1").TryGetUInt64(out _));
            Assert.Equal(0.1, Json.Parse(Json.Write(JsonValue.Of(0.1))).AsDouble);
        }

        [Fact]
        public void Strings_EscapeAndUnicode()
        {
            var s = "héllo \"wörld\" \\ / \n\t\u0001 \u2028 日本語 🏙️";
            var json = Json.Write(JsonValue.Of(s));
            Assert.DoesNotContain("\n", json);
            Assert.Contains("\\u0001", json);
            Assert.Contains("\\u2028", json);
            Assert.Contains("日本語", json);
            Assert.Equal(s, Json.Parse(json).AsString);
            Assert.Equal("é🏙", Json.Parse("\"\\u00e9\\ud83c\\udfd9\"").AsString);
        }

        [Fact]
        public void Writer_PrettyAndCompact()
        {
            var o = JsonValue.NewObject().Set("a", JsonValue.Of(1)).Set("l", JsonValue.NewArray().Add(JsonValue.Of(1)).Add(JsonValue.Of(3)))
                .Set("o", JsonValue.NewObject().Set("k", JsonValue.Of("v"))).Set("e", JsonValue.NewArray());
            Assert.Equal("{\"a\":1,\"l\":[1,3],\"o\":{\"k\":\"v\"},\"e\":[]}", Json.Write(o, false));
            Assert.Equal("{\n  \"a\": 1,\n  \"l\": [1, 3],\n  \"o\": {\n    \"k\": \"v\"\n  },\n  \"e\": []\n}", Json.Write(o, true));
            Assert.Equal(Json.Write(o, false), Json.Write(Json.Parse(Json.Write(o, true)), false));
        }

        [Fact]
        public void Set_ReplacesInPlace_Remove_Works()
        {
            var o = JsonValue.NewObject().Set("a", JsonValue.Of(1)).Set("b", JsonValue.Of(2)).Set("a", JsonValue.Of(3));
            Assert.Equal("{\"a\":3,\"b\":2}", o.ToString());
            Assert.True(o.Remove("a"));
            Assert.Equal("{\"b\":2}", o.ToString());
            Assert.Equal(2, o["b"]!.AsInt32);
        }

        [Theory]
        [InlineData("", "Empty")]
        [InlineData("{", "Unterminated object")]
        [InlineData("[1,", "Unexpected end")]
        [InlineData("[1 2]", "Expected ',' or ']'")]
        [InlineData("{\"a\" 1}", "Expected ':'")]
        [InlineData("{a:1}", "quoted member name")]
        [InlineData("{\"a\":1,}", "quoted member name")]
        [InlineData("[1,]", "expected a value")]
        [InlineData("01", "leading zeros")]
        [InlineData("1.", "after '.'")]
        [InlineData("-", "expected a digit")]
        [InlineData("\"abc", "Unterminated string")]
        [InlineData("\"a\\x\"", "Invalid escape")]
        [InlineData("\"\\u12g4\"", "hex digit")]
        [InlineData("tru", "expected a value")]
        [InlineData("NaN", "expected a value")]
        [InlineData("{\"a\":1,\"a\":2}", "Duplicate")]
        [InlineData("1 2", "after the end")]
        [InlineData("\"a\nb\"", "Control character")]
        public void Parse_Errors_AreDescriptive(string input, string fragment)
        {
            var e = Assert.Throws<JsonException>(() => Json.Parse(input));
            Assert.Contains(fragment, e.Message);
            Assert.Contains("line", e.Message);
        }

        [Fact]
        public void Parse_ErrorPosition()
        {
            var e = Assert.Throws<JsonException>(() => Json.Parse("{\n  \"a\": 1,\n  \"b\" 2\n}"));
            Assert.Equal(3, e.Line);
            Assert.Equal(7, e.Column);
        }

        [Fact]
        public void Parse_DepthLimit()
        {
            var deep = new string('[', 200) + new string(']', 200);
            Assert.Throws<JsonException>(() => Json.Parse(deep));
            var ok = new string('[', 100) + new string(']', 100);
            Json.Parse(ok);
        }

        [Fact]
        public void TryParse_ReportsError()
        {
            Assert.False(Json.TryParse("[", out var v, out var err));
            Assert.Null(v);
            Assert.NotNull(err);
            Assert.True(Json.TryParse("[]", out v, out err));
        }

        [Fact]
        public void TypeMismatch_Throws()
        {
            Assert.Throws<System.InvalidOperationException>(() => Json.Parse("\"x\"").AsInt32);
            Assert.Throws<System.InvalidOperationException>(() => Json.Parse("1.5").AsInt64);
            Assert.Throws<System.InvalidOperationException>(() => Json.Parse("[]")["a"]);
            Assert.Throws<System.ArgumentException>(() => JsonValue.Of(double.NaN));
            Assert.Throws<System.ArgumentException>(() => JsonValue.NumberFromText("1."));
        }
    }
}
