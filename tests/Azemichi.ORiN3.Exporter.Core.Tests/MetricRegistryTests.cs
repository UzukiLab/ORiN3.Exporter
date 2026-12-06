using Azemichi.ORiN3.Exporter.Core.Metrics;
using Microsoft.Extensions.Time.Testing;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public class MetricRegistryTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
    private static readonly Labels Balcony = Labels.Of(("site", "自宅"), ("area", "ベランダ"), ("device", "防水温湿度計"));

    private static string Text(MetricRegistry r)
    {
        var w = new StringWriter();
        PrometheusWriter.Write(w, r.Snapshot());
        return w.ToString();
    }

    [Fact]
    public void 改行はどのOSでもLFだけ()
    {
        // Prometheus rejects "gauge\r" (found on Windows, where TextWriter.NewLine is CRLF).
        var r = new MetricRegistry(_time);
        r.Describe("env_temperature_celsius", MetricType.Gauge, "Air temperature.");
        r.Set("env_temperature_celsius", Balcony, 21.3);
        var w = new StringWriter { NewLine = "\r\n" };
        PrometheusWriter.Write(w, r.Snapshot());
        Assert.DoesNotContain('\r', w.ToString());
        Assert.EndsWith("21.3\n", w.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ゲージを書き出す()
    {
        var r = new MetricRegistry(_time);
        r.Describe("env_temperature_celsius", MetricType.Gauge, "Air temperature.");
        r.Set("env_temperature_celsius", Balcony, 21.3);
        Assert.Equal(
            "# HELP env_temperature_celsius Air temperature.\n" +
            "# TYPE env_temperature_celsius gauge\n" +
            "env_temperature_celsius{area=\"ベランダ\",device=\"防水温湿度計\",site=\"自宅\"} 21.3\n", Text(r));
    }

    [Fact]
    public void 同じラベルは上書き_違うラベルは別の系列()
    {
        var r = new MetricRegistry(_time);
        r.Set("device_up", Balcony, 1);
        r.Set("device_up", Balcony, 0);
        r.Set("device_up", Labels.Of(("device", "A1 mini")), 1);
        var lines = Text(r).Split('\n', StringSplitOptions.RemoveEmptyEntries).Where(l => !l.StartsWith('#')).ToArray();
        Assert.Equal(["device_up{area=\"ベランダ\",device=\"防水温湿度計\",site=\"自宅\"} 0", "device_up{device=\"A1 mini\"} 1"], lines.OrderBy(l => l, StringComparer.Ordinal));
    }

    [Fact]
    public void カウンター()
    {
        var r = new MetricRegistry(_time);
        r.Describe("orin3_exporter_updates_total", MetricType.Counter, "Values received.");
        r.Increment("orin3_exporter_updates_total", Labels.Of(("source", "mqtt")));
        r.Increment("orin3_exporter_updates_total", Labels.Of(("source", "mqtt")), 2);
        Assert.Contains("# TYPE orin3_exporter_updates_total counter\norin3_exporter_updates_total{source=\"mqtt\"} 3\n", Text(r));
    }

    [Fact]
    public void ラベル値のエスケープと特殊な値()
    {
        var r = new MetricRegistry(_time);
        r.Set("x", Labels.Of(("name", "a\"b\\c\nd")), double.NaN);
        r.Set("y", Labels.Empty, double.PositiveInfinity);
        r.Set("z", Labels.Empty, -0.000125);
        var t = Text(r);
        Assert.Contains("x{name=\"a\\\"b\\\\c\\nd\"} NaN\n", t);
        Assert.Contains("y +Inf\n", t);
        Assert.Contains("z -0.000125\n", t);
    }

    [Fact]
    public void 古い系列を消す_カウンターは残す()
    {
        var r = new MetricRegistry(_time);
        r.Set("env_temperature_celsius", Balcony, 21.3);
        r.Increment("orin3_exporter_errors_total", Labels.Empty);
        _time.Advance(TimeSpan.FromMinutes(10));
        r.Set("device_up", Balcony, 1);
        _time.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, r.RemoveStale(TimeSpan.FromMinutes(15)));
        var t = Text(r);
        Assert.DoesNotContain("env_temperature_celsius", t);
        Assert.Contains("device_up", t);
        Assert.Contains("orin3_exporter_errors_total", t);
    }

    [Fact]
    public void 系列を消す()
    {
        var r = new MetricRegistry(_time);
        r.Set("device_up", Balcony, 1);
        Assert.True(r.Remove("device_up", Balcony));
        Assert.False(r.Remove("device_up", Balcony));
        Assert.Equal("", Text(r));
    }

    [Theory]
    [InlineData("1abc")]
    [InlineData("a-b")]
    [InlineData("")]
    public void 不正な指標名は例外(string name) => Assert.Throws<ArgumentException>(() => new MetricRegistry(_time).Set(name, Labels.Empty, 1));

    [Theory]
    [InlineData("1a")]
    [InlineData("__reserved")]
    [InlineData("a-b")]
    public void 不正なラベル名は例外(string label) => Assert.Throws<ArgumentException>(() => Labels.Of((label, "v")));

    [Fact]
    public void 同じラベル名を2回は例外() => Assert.Throws<ArgumentException>(() => Labels.Of(("a", "1"), ("a", "2")));

    [Fact]
    public void 種類の食い違いは例外()
    {
        var r = new MetricRegistry(_time);
        r.Describe("c_total", MetricType.Counter, "");
        Assert.Throws<InvalidOperationException>(() => r.Set("c_total", Labels.Empty, 1));
        r.Set("g", Labels.Empty, 1);
        Assert.Throws<InvalidOperationException>(() => r.Increment("g", Labels.Empty));
    }

    [Fact]
    public void ラベルの合成_後から来た方が勝つ()
    {
        var merged = Labels.Of(("site", "自宅"), ("device", "x")).With(Labels.Of(("device", "y"), ("state", "RUNNING")));
        Assert.Equal("{device=\"y\",site=\"自宅\",state=\"RUNNING\"}", merged.ToString());
        Assert.Equal(Labels.Of(("b", "2"), ("a", "1")), Labels.Of(("a", "1"), ("b", "2")));
    }

    [Fact]
    public void 系列の無い説明は書き出さない()
    {
        var r = new MetricRegistry(_time);
        r.Describe("unused", MetricType.Gauge, "nothing yet");
        Assert.Equal("", Text(r));
    }

    [Fact]
    public void 古い値の削除から外せる()
    {
        // The exporter's own "source up" is set once at start; it must not vanish after staleAfter (healthz said "down").
        var r = new MetricRegistry(_time);
        r.Describe("orin3_exporter_source_up", MetricType.Gauge, "up", neverStale: true);
        r.Describe("env_temperature_celsius", MetricType.Gauge, "t");
        r.Set("orin3_exporter_source_up", Labels.Of(("source", "switchbot")), 1);
        r.Set("env_temperature_celsius", Balcony, 20);
        _time.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(1, r.RemoveStale(TimeSpan.FromMinutes(15)));
        Assert.Equal(["orin3_exporter_source_up"], r.Snapshot().Select(f => f.Name));
    }
}
