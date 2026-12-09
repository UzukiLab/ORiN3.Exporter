using System.Text.Json.Nodes;
using UzukiLab.ORiN3.Exporter.Core.Values;

namespace UzukiLab.ORiN3.Exporter.Core.Tests;

public class JsonPathTests
{
    private static readonly JsonNode Doc = JsonNode.Parse("""
        {"print":{"mc_percent":42,"gcode_state":"RUNNING","lights_report":[{"node":"chamber_light","mode":"off"}],
         "a b":{"c":1},"nozzle_temper":20.5625,"flag":true,"none":null}}
        """)!;

    [Theory]
    [InlineData("$.print.mc_percent", "42")]
    [InlineData("$.print.gcode_state", "\"RUNNING\"")]
    [InlineData("$.print.lights_report[0].mode", "\"off\"")]
    [InlineData("$['print']['a b'].c", "1")]
    [InlineData("$.print.nozzle_temper", "20.5625")]
    [InlineData("$.print.flag", "true")]
    public void 値を取り出す(string path, string expectedJson)
    {
        var node = JsonPath.Compile(path).Select(Doc);
        Assert.NotNull(node);
        Assert.Equal(expectedJson, node!.ToJsonString());
    }

    [Theory]
    [InlineData("$.print.missing")]
    [InlineData("$.print.lights_report[5].mode")]
    [InlineData("$.print.mc_percent.deeper")]
    [InlineData("$.print.none")]
    [InlineData("$.print[0]")]
    public void 無い場所はnull(string path) => Assert.Null(JsonPath.Compile(path).Select(Doc));

    [Fact]
    public void ルートだけ() => Assert.Same(Doc, JsonPath.Compile("$").Select(Doc));

    [Theory]
    [InlineData("")]
    [InlineData("print.mc_percent")]
    [InlineData("$.")]
    [InlineData("$..print")]
    [InlineData("$.print[")]
    [InlineData("$.print[-1]")]
    [InlineData("$.print['x")]
    [InlineData("$.print[*]")]
    public void 書式が不正なら例外(string path) => Assert.Throws<FormatException>(() => JsonPath.Compile(path));

    [Fact]
    public void 元の文字列を保持() => Assert.Equal("$.print.mc_percent", JsonPath.Compile("$.print.mc_percent").Text);
}
