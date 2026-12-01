using System.Collections.Generic;
using CrispShot.Core.Json;
using Xunit;

namespace CrispShot.Tests.Json;

public class JsonTextTests
{
    [Fact]
    public void ParsesAllValueKinds()
    {
        var root = (JsonObject)JsonText.Parse("{\"s\":\"a\\\"b\\\\c\\u00e9\\n\",\"i\":-42,\"d\":1.5e2,\"t\":true,\"f\":false,\"n\":null,\"a\":[1,[],{}]}")!;
        Assert.Equal("a\"b\\c\u00e9\n", root["s"]);
        Assert.Equal(-42L, root["i"]);
        Assert.Equal(150.0, root["d"]);
        Assert.Equal(true, root["t"]);
        Assert.Equal(false, root["f"]);
        Assert.True(root.ContainsKey("n"));
        Assert.Null(root["n"]);
        var a = Assert.IsType<List<object?>>(root["a"]);
        Assert.Equal(3, a.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("{\"a\":}")]
    [InlineData("{\"a\":1,}")]
    [InlineData("[1 2]")]
    [InlineData("\"unterminated")]
    [InlineData("tru")]
    [InlineData("{} extra")]
    [InlineData("{'a':1}")]
    public void RejectsInvalidJson(string text) => Assert.Throws<JsonException>(() => JsonText.Parse(text));

    [Fact]
    public void RoundTripsThroughSerialize()
    {
        var obj = new JsonObject();
        obj["name"] = "Line\tbreak \u0001 \"quoted\" \u2028";
        obj["int"] = 12L;
        obj["double"] = 0.1;
        obj["list"] = new List<object?> { 1L, "two", null, true };
        obj["empty"] = new JsonObject();
        foreach (bool indented in new[] { true, false })
        {
            string text = JsonText.Serialize(obj, indented);
            var back = (JsonObject)JsonText.Parse(text)!;
            Assert.Equal(obj["name"], back["name"]);
            Assert.Equal(12L, back["int"]);
            Assert.Equal(0.1, back["double"]);
            Assert.Equal(4, ((List<object?>)back["list"]!).Count);
            Assert.Equal(JsonText.Serialize(obj, indented), JsonText.Serialize(back, indented));
        }
    }

    [Fact]
    public void NumbersUseInvariantCulture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
            Assert.Equal("1.25", JsonText.Serialize(1.25));
            Assert.Equal(1.25, JsonText.Parse("1.25"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ObjectLookupFallsBackToCaseInsensitive()
    {
        var obj = (JsonObject)JsonText.Parse("{\"Theme\":\"Dark\",\"theme\":\"Light\",\"Other\":1}")!;
        Assert.Equal("Light", obj["theme"]);
        Assert.Equal(1L, obj["other"]);
        Assert.Equal(3, obj.Count);
    }

    [Fact]
    public void ToleratesByteOrderMarkAndWhitespace() =>
        Assert.Equal(1L, ((JsonObject)JsonText.Parse("\uFEFF \r\n{ \"a\" : 1 } \n")!)["a"]);

    [Fact]
    public void RejectsExcessiveNesting() =>
        Assert.Throws<JsonException>(() => JsonText.Parse(new string('[', 200) + new string(']', 200)));
}
