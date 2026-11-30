using Azemichi.ORiN3.Exporter.Core.Configuration;
using Azemichi.ORiN3.Exporter.Core.Mapping;
using Azemichi.ORiN3.Exporter.Core.Metrics;
using Microsoft.Extensions.Time.Testing;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

/// <summary>
/// The full report an A1 mini sent after "pushall" in LAN-only developer mode (firmware of 2026-11; serial number,
/// network and AMS details removed), followed by a real delta, through the sample configuration's printer metrics.
/// </summary>
public class A1MiniFixtureTests
{
    [Fact]
    public void 実機の全項目レポートと差分()
    {
        var cfg = ConfigLoader.Load(Path.Combine(AppContext.BaseDirectory, "exporter.sample.json"));
        var a1 = cfg.Providers.Single(p => p.Name == "mqtt").Objects.Single(o => o.Controller == "A1mini");
        var labels = LabelTree.For(Labels.Empty, a1);
        var mapper = new EventMapper(a1.Events[0], labels);
        var reg = new MetricRegistry(new FakeTimeProvider());
        var full = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "a1mini_pushall.json"));
        mapper.Handle(new Dictionary<string, object?> { ["Payload"] = full }, reg);
        mapper.Handle(new Dictionary<string, object?> { ["Payload"] = """{"print":{"bed_temper":20,"command":"push_status","msg":1,"sequence_id":"40185"}}""" }, reg);

        double V(string metric, Labels l) => reg.Snapshot().Single(f => f.Name == metric).Samples.Single(s => s.Labels.Equals(l)).Value;
        Assert.Equal(100, V("printer_progress_percent", labels));
        Assert.Equal(0, V("printer_remaining_seconds", labels));
        Assert.Equal(36, V("printer_layer", labels));
        Assert.Equal(36, V("printer_total_layers", labels));
        Assert.Equal(20.5625, V("printer_nozzle_temperature_celsius", labels));
        Assert.Equal(0, V("printer_nozzle_temperature_celsius", labels.With("kind", "target")));
        Assert.Equal(20, V("printer_bed_temperature_celsius", labels));
        Assert.Equal(-43, V("device_rssi_dbm", labels));
        Assert.Equal(0, V("printer_error", labels));
        Assert.Equal(1, V("printer_state", labels.With("state", "FINISH")));
        Assert.Equal(0, V("printer_state", labels.With("state", "RUNNING")));
    }
}
