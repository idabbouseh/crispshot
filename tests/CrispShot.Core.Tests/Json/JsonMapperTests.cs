using System.Collections.Generic;
using CrispShot.Core.Json;
using Xunit;

namespace CrispShot.Tests.Json;

public class JsonMapperTests
{
    public enum Color { Red, Green }

    public sealed class Child
    {
        public int Value { get; set; } = 7;
    }

    public sealed class Sample
    {
        public string Name { get; set; } = "default";
        public int Count { get; set; } = 3;
        public double Ratio { get; set; } = 0.5;
        public Color Color { get; set; } = Color.Green;
        public int? Optional { get; set; }
        public Child Child { get; set; } = new Child();
        public List<int> Numbers { get; set; } = new List<int> { 1 };
        public string[] Tags { get; set; } = new string[0];
        public Dictionary<string, Child> Map { get; set; } = new Dictionary<string, Child>();
        [JsonIgnore] public string Ignored { get; set; } = "keep";
        public string ReadOnly => "ro";
    }

    [Fact]
    public void RoundTripsAnObjectGraph()
    {
        var s = new Sample
        {
            Name = "x", Count = 9, Ratio = 2.25, Color = Color.Red, Optional = 4,
            Child = new Child { Value = 11 }, Numbers = new List<int> { 5, 6 }, Tags = new[] { "a", "b" },
        };
        s.Map["k"] = new Child { Value = 3 };
        var json = JsonText.Serialize(JsonMapper.ToJsonValue(s));
        Assert.DoesNotContain("Ignored", json);
        Assert.DoesNotContain("ReadOnly", json);
        Assert.Contains("\"Color\": \"Red\"", json);

        var back = JsonMapper.FromJsonValue<Sample>(JsonText.Parse(json));
        Assert.Equal("x", back.Name);
        Assert.Equal(9, back.Count);
        Assert.Equal(2.25, back.Ratio);
        Assert.Equal(Color.Red, back.Color);
        Assert.Equal(4, back.Optional);
        Assert.Equal(11, back.Child.Value);
        Assert.Equal(new[] { 5, 6 }, back.Numbers);
        Assert.Equal(new[] { "a", "b" }, back.Tags);
        Assert.Equal(3, back.Map["k"].Value);
    }

    [Fact]
    public void WrongTypesAndUnknownMembersKeepDefaults()
    {
        var back = JsonMapper.FromJsonValue<Sample>(JsonText.Parse(
            "{\"Name\":5,\"Count\":\"many\",\"Color\":\"Purple\",\"Child\":[1],\"Numbers\":{},\"Unknown\":{\"deep\":[1,2]},\"Optional\":null}"));
        Assert.Equal("default", back.Name);
        Assert.Equal(3, back.Count);
        Assert.Equal(Color.Green, back.Color);
        Assert.Equal(7, back.Child.Value);
        Assert.Equal(new[] { 1 }, back.Numbers);
        Assert.Null(back.Optional);
    }

    [Fact]
    public void NumbersConvertBetweenIntegerAndDouble()
    {
        var back = JsonMapper.FromJsonValue<Sample>(JsonText.Parse("{\"Count\":4.6,\"Ratio\":3,\"Color\":\"red\"}"));
        Assert.Equal(5, back.Count);
        Assert.Equal(3.0, back.Ratio);
        Assert.Equal(Color.Red, back.Color);
        var overflow = JsonMapper.FromJsonValue<Sample>(JsonText.Parse("{\"Count\":1e40}"));
        Assert.Equal(3, overflow.Count);
    }

    [Fact]
    public void ListElementsOfTheWrongTypeAreSkipped()
    {
        var back = JsonMapper.FromJsonValue<Sample>(JsonText.Parse("{\"Numbers\":[1,\"x\",3]}"));
        Assert.Equal(new[] { 1, 3 }, back.Numbers);
    }
}
