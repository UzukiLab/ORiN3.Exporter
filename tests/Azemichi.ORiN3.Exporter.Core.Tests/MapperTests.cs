using Azemichi.ORiN3.Exporter.Core.Configuration;
using Azemichi.ORiN3.Exporter.Core.Mapping;
using Azemichi.ORiN3.Exporter.Core.Metrics;
using Microsoft.Extensions.Time.Testing;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public class MapperTests
{
    private readonly MetricRegistry _reg = new(new FakeTimeProvider());
    private static readonly Labels Printer = Labels.Of(("site", "自宅"), ("device", "A1 mini"));

    private static ExporterConfig Cfg(string objectsJson) => ConfigLoader.Parse(
        $$"""{ "providers": [ { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1", "objects": [ {{objectsJson}} ] } ] }""",
        Path.GetTempPath());

    private double? Value(string metric, Labels labels)
        => _reg.Snapshot().FirstOrDefault(f => f.Name == metric)?.Samples.FirstOrDefault(s => s.Labels.Equals(labels))?.Value;

    private EventMapper A1Mapper()
    {
        var o = Cfg("""
            { "controller": "A1mini", "type": "S, M", "option": { "@Version": "1" }, "labels": { "device": "A1 mini" },
              "events": [ { "name": "Report", "type": "E, M", "option": { "@Version": "1" },
                "payload": { "field": "Payload", "format": "json", "merge": true },
                "metrics": [
                  { "metric": "printer_progress_percent", "path": "$.print.mc_percent", "help": "Print progress." },
                  { "metric": "printer_bed_temperature_celsius", "path": "$.print.bed_temper" },
                  { "metric": "printer_bed_temperature_celsius", "path": "$.print.bed_target_temper", "labels": { "kind": "target" } },
                  { "metric": "device_rssi_dbm", "path": "$.print.wifi_signal", "convert": { "regex": "^(-?\\d+)" } },
                  { "metric": "printer_remaining_seconds", "path": "$.print.mc_remaining_time", "convert": { "multiply": 60 } },
                  { "metric": "printer_state", "path": "$.print.gcode_state", "convert": { "stateSet": ["IDLE", "RUNNING", "FINISH"] } }
                ] } ] }
            """).Providers[0].Objects[0];
        return new EventMapper(o.Events[0], Labels.Of(("site", "自宅")).With(Labels.From(o.Labels)));
    }

    private static Dictionary<string, object?> Note(string payload) => new() { ["Client ID"] = "x", ["Topic"] = "t", ["Payload"] = payload };

    [Fact]
    public void 全項目のあと差分だけ来ても最新の状態で指標を出す()
    {
        var m = A1Mapper();
        m.Handle(Note("""{"print":{"mc_percent":100,"bed_temper":20.0,"bed_target_temper":0,"wifi_signal":"-43dBm","mc_remaining_time":0,"gcode_state":"FINISH"}}"""), _reg);
        m.Handle(Note("""{"print":{"bed_temper":20.03125,"command":"push_status"}}"""), _reg);

        Assert.Equal(100, Value("printer_progress_percent", Printer));
        Assert.Equal(20.03125, Value("printer_bed_temperature_celsius", Printer));
        Assert.Equal(0, Value("printer_bed_temperature_celsius", Printer.With("kind", "target")));
        Assert.Equal(-43, Value("device_rssi_dbm", Printer));
        Assert.Equal(0, Value("printer_remaining_seconds", Printer));
        Assert.Equal(1, Value("printer_state", Printer.With("state", "FINISH")));
        Assert.Equal(0, Value("printer_state", Printer.With("state", "RUNNING")));
        Assert.Equal("Print progress.", _reg.Snapshot().Single(f => f.Name == "printer_progress_percent").Help);
    }

    [Fact]
    public void 状態を捨てると差分だけでは出ない()
    {
        var m = A1Mapper();
        m.Handle(Note("""{"print":{"mc_percent":40}}"""), _reg);
        m.ResetState();
        var reg2 = new MetricRegistry(new FakeTimeProvider());
        m.Handle(Note("""{"print":{"bed_temper":21.0}}"""), reg2);
        Assert.DoesNotContain(reg2.Snapshot(), f => f.Name == "printer_progress_percent");
    }

    [Fact]
    public void 壊れたJSONは例外_それまでの状態は残る()
    {
        var m = A1Mapper();
        m.Handle(Note("""{"print":{"mc_percent":40}}"""), _reg);
        Assert.Throws<FormatException>(() => m.Handle(Note("{not json"), _reg));
        Assert.Throws<FormatException>(() => m.Handle(Note("[1,2]"), _reg));
        Assert.Throws<FormatException>(() => m.Handle(new Dictionary<string, object?> { ["Topic"] = "t" }, _reg));
        m.Handle(Note("""{"print":{"bed_temper":21.0}}"""), _reg);
        Assert.Equal(40, Value("printer_progress_percent", Printer));
    }

    [Fact]
    public void 更新した系列の数を返す()
    {
        var m = A1Mapper();
        // progress + bed + state x3 (rssi, target, remaining missing)
        Assert.Equal(5, m.Handle(Note("""{"print":{"mc_percent":5,"bed_temper":60.0,"gcode_state":"RUNNING"}}"""), _reg));
    }

    [Fact]
    public void 値形式のイベントは項目名で取る()
    {
        var o = Cfg("""
            { "controller": "Meter", "type": "T, A", "option": { "@Version": "1" }, "labels": { "device": "室内" },
              "events": [ { "name": "Measurement", "type": "E, A", "option": { "@Version": "1" },
                "metrics": [ { "metric": "env_temperature_celsius", "field": "Temperature" },
                             { "metric": "device_rssi_dbm", "field": "Rssi" } ] } ] }
            """).Providers[0].Objects[0];
        var m = new EventMapper(o.Events[0], Labels.From(o.Labels));
        m.Handle(new Dictionary<string, object?> { ["Temperature"] = 21.6, ["Humidity"] = 43, ["Rssi"] = -59 }, _reg);
        Assert.Equal(21.6, Value("env_temperature_celsius", Labels.Of(("device", "室内"))));
        Assert.Equal(-59, Value("device_rssi_dbm", Labels.Of(("device", "室内"))));
    }

    [Fact]
    public void Variableの値_単一の指標()
    {
        var o = Cfg("""
            { "controller": "Meter", "type": "T, A", "option": { "@Version": "1" }, "labels": { "device": "室内" },
              "variables": [ { "name": "Temperature", "type": "V, A", "option": { "@Version": "1.0.0" }, "metric": "env_temperature_celsius", "help": "Air temperature." },
                             { "name": "IsAlive", "type": "V, A", "option": { "@Version": "1.0.0" }, "metric": "device_up" },
                             { "name": "Snapshot", "type": "V, A", "option": { "@Version": "1.0.0" }, "metrics": [ { "metric": "device_battery_percent", "field": "Battery" } ] } ] }
            """).Providers[0].Objects[0];
        var labels = Labels.From(o.Labels);
        Assert.Equal(1, new VariableMapper(o.Variables[0], labels).Handle(21.6, _reg));
        Assert.Equal(1, new VariableMapper(o.Variables[1], labels).Handle(false, _reg));
        Assert.Equal(0, new VariableMapper(o.Variables[0], labels).Handle(null, _reg)); // null = no value, nothing written
        new VariableMapper(o.Variables[2], labels).Handle(new Dictionary<string, object?> { ["Battery"] = 100, ["Model"] = "Meter" }, _reg);
        var d = Labels.Of(("device", "室内"));
        Assert.Equal(21.6, Value("env_temperature_celsius", d));
        Assert.Equal(0, Value("device_up", d));
        Assert.Equal(100, Value("device_battery_percent", d));
    }

    [Fact]
    public void Variableの値がJSON文字列ならパスで取る()
    {
        var o = Cfg("""
            { "controller": "Sub", "type": "T, A", "option": { "@Version": "1" },
              "variables": [ { "name": "Last", "type": "V, A", "option": { "@Version": "1.0.0" }, "metrics": [ { "metric": "printer_layer", "path": "$.print.layer_num" } ] } ] }
            """).Providers[0].Objects[0];
        new VariableMapper(o.Variables[0], Labels.Empty).Handle("""{"print":{"layer_num":36}}""", _reg);
        Assert.Equal(36, Value("printer_layer", Labels.Empty));
    }

    [Fact]
    public void 木を下りながらラベルを引き継ぐ()
    {
        var cfg = ConfigLoader.Parse("""
            { "providers": [ { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1", "objects": [
              { "controller": "Bt", "type": "T, A", "option": { "@Version": "1" }, "labels": { "site": "自宅" },
                "children": [ { "controller": "M", "type": "T, A", "option": { "@Version": "1" }, "labels": { "area": "ベランダ", "device": "防水" } } ] } ] } ] }
            """, Path.GetTempPath());
        var bt = cfg.Providers[0].Objects[0];
        var labels = LabelTree.For(LabelTree.For(Labels.Empty, bt), bt.Children[0]);
        Assert.Equal(Labels.Of(("site", "自宅"), ("area", "ベランダ"), ("device", "防水")), labels);
    }
}
