using System.Text.Json.Nodes;
using Azemichi.ORiN3.Exporter.Core.Values;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public class ValueConverterTests
{
    private static JsonNode? J(string json) => JsonNode.Parse(json);

    [Theory]
    [InlineData("42", 42)]
    [InlineData("20.5625", 20.5625)]
    [InlineData("true", 1)]
    [InlineData("false", 0)]
    [InlineData("\"15\"", 15)]
    [InlineData("\"-0.5\"", -0.5)]
    public void 数値と真偽値と数字の文字列(string json, double expected)
        => Assert.Equal(expected, new ValueConverter(null, null, 1, null).ToNumber(J(json)));

    [Theory]
    [InlineData("null")]
    [InlineData("\"RUNNING\"")]
    [InlineData("{\"a\":1}")]
    [InlineData("[1]")]
    public void 数値にできないものはnull(string json) => Assert.Null(new ValueConverter(null, null, 1, null).ToNumber(J(json)));

    [Fact]
    public void JSONでない値も扱う()
    {
        var c = new ValueConverter(null, null, 1, null);
        Assert.Equal(21.3, c.ToNumber(21.3));
        Assert.Equal(55, c.ToNumber(55));
        Assert.Equal(1, c.ToNumber(true));
        Assert.Equal(7, c.ToNumber("7"));
        Assert.Null(c.ToNumber(null));
        Assert.Equal(1764460800, c.ToNumber(new DateTime(2025, 11, 30, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void 正規表現で数字を取り出す()
    {
        var c = new ValueConverter("^(-?\\d+)dBm$", null, 1, null);
        Assert.Equal(-43, c.ToNumber(J("\"-43dBm\"")));
        Assert.Null(c.ToNumber(J("\"weak\"")));
    }

    [Fact]
    public void 倍率をかける() => Assert.Equal(120, new ValueConverter(null, null, 60, null).ToNumber(J("2")));

    [Fact]
    public void 状態ごとに1と0()
    {
        var c = new ValueConverter(null, ["IDLE", "RUNNING", "FINISH"], 1, null);
        var states = c.ToStateSet(J("\"RUNNING\""));
        Assert.Equal(new Dictionary<string, double> { ["IDLE"] = 0, ["RUNNING"] = 1, ["FINISH"] = 0 }, states);
        Assert.Null(c.ToStateSet(J("null")));
        // an unknown state: every listed state 0, so the metric still says "none of these"
        Assert.All(c.ToStateSet(J("\"PAUSE\""))!.Values, v => Assert.Equal(0, v));
    }

    [Fact]
    public void 一致したら1()
    {
        var c = new ValueConverter(null, null, 1, "FINISH");
        Assert.Equal(1, c.ToNumber(J("\"FINISH\"")));
        Assert.Equal(0, c.ToNumber(J("\"RUNNING\"")));
    }

    [Fact]
    public void 不正な正規表現は例外() => Assert.Throws<FormatException>(() => new ValueConverter("(", null, 1, null));
}
