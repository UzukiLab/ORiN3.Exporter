using System.Text.Json.Nodes;
using Azemichi.ORiN3.Exporter.Core.Values;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public class StateMergerTests
{
    [Fact]
    public void 差分の項目だけ上書きし他は残す()
    {
        var state = new JsonObject();
        StateMerger.Merge(state, JsonNode.Parse("""{"print":{"bed_temper":20.0,"nozzle_temper":21.0,"gcode_state":"FINISH"}}""")!.AsObject());
        StateMerger.Merge(state, JsonNode.Parse("""{"print":{"bed_temper":20.03125,"command":"push_status"}}""")!.AsObject());
        Assert.Equal("""{"print":{"bed_temper":20.03125,"nozzle_temper":21.0,"gcode_state":"FINISH","command":"push_status"}}""", state.ToJsonString());
    }

    [Fact]
    public void 配列は丸ごと置き換える()
    {
        var state = JsonNode.Parse("""{"hms":[{"code":1},{"code":2}]}""")!.AsObject();
        StateMerger.Merge(state, JsonNode.Parse("""{"hms":[]}""")!.AsObject());
        Assert.Equal("""{"hms":[]}""", state.ToJsonString());
    }

    [Fact]
    public void 型が変わったら置き換える()
    {
        var state = JsonNode.Parse("""{"a":{"b":1},"c":5}""")!.AsObject();
        StateMerger.Merge(state, JsonNode.Parse("""{"a":3,"c":{"d":1}}""")!.AsObject());
        Assert.Equal("""{"a":3,"c":{"d":1}}""", state.ToJsonString());
    }

    [Fact]
    public void nullも値として書く()
    {
        var state = JsonNode.Parse("""{"a":1}""")!.AsObject();
        StateMerger.Merge(state, JsonNode.Parse("""{"a":null}""")!.AsObject());
        Assert.Equal("""{"a":null}""", state.ToJsonString());
    }

    [Fact]
    public void 差分の木を共有しない()
    {
        var state = new JsonObject();
        var delta = JsonNode.Parse("""{"print":{"x":1}}""")!.AsObject();
        StateMerger.Merge(state, delta);
        delta["print"]!["x"] = 2;
        Assert.Equal(1, state["print"]!["x"]!.GetValue<int>());
    }
}
