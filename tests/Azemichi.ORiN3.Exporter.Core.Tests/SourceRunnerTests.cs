using Azemichi.ORiN3.Exporter.Core.Configuration;
using Azemichi.ORiN3.Exporter.Core.Metrics;
using Azemichi.ORiN3.Exporter.Core.Sources;
using Microsoft.Extensions.Time.Testing;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public sealed class SourceRunnerTests : IAsyncDisposable
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero));
    private readonly FakeOrin3 _o3 = new();
    private readonly MetricRegistry _reg;
    private readonly CancellationTokenSource _cts = new();
    private Task? _run;

    public SourceRunnerTests() => _reg = new MetricRegistry(_time);

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_run is not null) await _run;
    }

    private static ProviderConfig Provider(string objects) => ConfigLoader.Parse(
        $$"""{ "providers": [ { "name": "home", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1.0.0-beta.1", "objects": [ {{objects}} ] } ] }""",
        Path.GetTempPath()).Providers[0];

    private const string SwitchBot = """
        { "controller": "Bt", "type": "B, A", "option": { "@Version": "1.0.0" }, "connect": true, "labels": { "site": "自宅" },
          "children": [ { "controller": "M", "type": "M, A", "option": { "@Version": "1.0.0", "MAC Address": "X" }, "connect": true,
            "labels": { "device": "室内" },
            "variables": [ { "name": "Temperature", "type": "T, A", "option": { "@Version": "1.0.0" }, "every": "30s", "metric": "env_temperature_celsius" } ] } ] }
        """;

    private const string Mqtt = """
        { "controller": "Sub", "type": "S, M", "option": { "@Version": "1.0.0" }, "connect": true, "labels": { "device": "A1 mini" },
          "events": [ { "name": "Report", "type": "E, M", "option": { "@Version": "1.0.0", "Topic Filter": "device/X/report" },
            "payload": { "field": "Payload", "format": "json", "merge": true },
            "metrics": [ { "metric": "printer_progress_percent", "path": "$.print.mc_percent" },
                         { "metric": "printer_bed_temperature_celsius", "path": "$.print.bed_temper" } ] } ] },
        { "controller": "Pub", "type": "P, M", "option": { "@Version": "1.0.0" }, "connect": true,
          "writes": [ { "name": "Request", "type": "V, M", "option": { "@Version": "1.0.0", "Topic": "device/X/request" }, "message": "pushall", "every": "10m" } ] }
        """;

    private void Start(ProviderConfig p) => _run = new SourceRunner(p, _o3, _reg, _time).RunAsync(_cts.Token);

    private double? Value(string metric, Labels labels)
        => _reg.Snapshot().FirstOrDefault(f => f.Name == metric)?.Samples.FirstOrDefault(s => s.Labels.Equals(labels))?.Value;

    private static async Task Until(Func<bool> condition, string what)
    {
        for (var i = 0; i < 400; i++)
        {
            if (condition()) return;
            await Task.Delay(5);
        }
        throw new TimeoutException($"timed out waiting for: {what}");
    }

    /// <summary>Lets the runner reach its next timer wait (a fake clock only fires timers already registered).</summary>
    private static Task Settle() => Task.Delay(50);

    private static readonly Labels Up = Labels.Of(("source", "home"));
    private static readonly Labels Indoor = Labels.Of(("site", "自宅"), ("device", "室内"));

    [Fact]
    public async Task 木を順に組み立てて接続し_すぐに読み_間隔ごとに読む()
    {
        var temp = 21.0;
        _o3.Values["Bt/M/Temperature"] = () => temp;
        Start(Provider(SwitchBot));
        await Until(() => Value("env_temperature_celsius", Indoor) == 21.0, "first read");
        await Settle();
        Assert.Equal(
            ["wake ef3ad9b9-b20b-4fb1-b852-cca74557f2a0 1.0.0-beta.1", "controller Bt B, A {\"@Version\":\"1.0.0\"}", "connect Bt",
             "controller Bt/M M, A {\"@Version\":\"1.0.0\",\"MAC Address\":\"X\"}", "connect Bt/M", "variable Bt/M/Temperature"],
            _o3.Log.ToArray());
        Assert.Equal(1, Value("orin3_exporter_source_up", Up));

        temp = 22.5;
        _time.Advance(TimeSpan.FromSeconds(29));
        await Task.Delay(30);
        Assert.Equal(21.0, Value("env_temperature_celsius", Indoor));
        _time.Advance(TimeSpan.FromSeconds(1));
        await Until(() => Value("env_temperature_celsius", Indoor) == 22.5, "second read after 30s");
    }

    [Fact]
    public async Task イベントの差分を最新の状態にして指標にする_書き込みは最初と間隔ごと()
    {
        Start(Provider(Mqtt));
        await Until(() => _o3.Events.TryGetValue("Sub/Report", out var e) && e.Subscribers == 1, "subscribed");
        await Until(() => _o3.Writes.Count == 1, "pushall at start");
        await Settle();
        var ev = _o3.Events["Sub/Report"];
        ev.Raise(new Dictionary<string, object?> { ["Payload"] = """{"print":{"mc_percent":40,"bed_temper":60.0}}""" });
        ev.Raise(new Dictionary<string, object?> { ["Payload"] = """{"print":{"bed_temper":61.5}}""" });
        var a1 = Labels.Of(("device", "A1 mini"));
        Assert.Equal(40, Value("printer_progress_percent", a1));
        Assert.Equal(61.5, Value("printer_bed_temperature_celsius", a1));

        ev.Raise(new Dictionary<string, object?> { ["Payload"] = "{broken" });
        Assert.Equal(1, Value("orin3_exporter_errors_total", Up.With("reason", "payload")));
        Assert.Equal(4, Value("orin3_exporter_updates_total", Up)); // 2 + 2: after a merge every path is read again

        _time.Advance(TimeSpan.FromMinutes(10));
        await Until(() => _o3.Writes.Count == 2, "pushall after 10m");
        Assert.All(_o3.Writes, w => Assert.Equal(("Pub/Request", "pushall"), w));
    }

    [Fact]
    public async Task 起動に失敗したら5秒_10秒と待ってやり直す()
    {
        _o3.WakeFailuresLeft = 2;
        _o3.Values["Bt/M/Temperature"] = () => 20.0;
        Start(Provider(SwitchBot));
        await Until(() => _o3.Wakes == 1 && Value("orin3_exporter_source_up", Up) == 0, "first failure");
        Assert.Equal(1, Value("orin3_exporter_errors_total", Up.With("reason", "start")));
        await Settle();
        _time.Advance(TimeSpan.FromSeconds(4));
        await Task.Delay(30);
        Assert.Equal(1, _o3.Wakes);
        _time.Advance(TimeSpan.FromSeconds(1));
        await Until(() => _o3.Wakes == 2, "retry after 5s");
        await Settle();
        _time.Advance(TimeSpan.FromSeconds(9));
        await Task.Delay(30);
        Assert.Equal(2, _o3.Wakes);
        _time.Advance(TimeSpan.FromSeconds(1));
        await Until(() => Value("orin3_exporter_source_up", Up) == 1, "third try succeeds after 10s");
        Assert.Equal(20.0, Value("env_temperature_celsius", Indoor));
    }

    [Fact]
    public async Task 読み取りが3回続けて失敗したら組み立て直す()
    {
        var fail = false;
        _o3.Values["Bt/M/Temperature"] = () => fail ? throw new IOException("provider gone") : 20.0;
        Start(Provider(SwitchBot));
        await Until(() => Value("env_temperature_celsius", Indoor) == 20.0, "first read");
        await Settle();
        fail = true;
        for (var i = 1; i <= 2; i++)
        {
            _time.Advance(TimeSpan.FromSeconds(30));
            await Until(() => Value("orin3_exporter_errors_total", Up.With("reason", "read")) == i, $"read failure {i}");
            await Settle();
        }
        Assert.Equal(1, _o3.Wakes);
        _time.Advance(TimeSpan.FromSeconds(30));
        await Until(() => Value("orin3_exporter_source_up", Up) == 0 && _o3.RootsDisposed == 1, "torn down after 3 failures");
        fail = false;
        await Settle();
        _time.Advance(TimeSpan.FromSeconds(5));
        await Until(() => _o3.Wakes == 2 && Value("orin3_exporter_source_up", Up) == 1, "rebuilt");
    }

    [Fact]
    public async Task 止めると購読を外して後片付けする()
    {
        Start(Provider(Mqtt));
        await Until(() => _o3.Events.TryGetValue("Sub/Report", out var e) && e.Subscribers == 1, "subscribed");
        _cts.Cancel();
        await _run!;
        Assert.Equal(0, _o3.Events["Sub/Report"].Subscribers);
        Assert.Equal(1, _o3.RootsDisposed);
    }
}
