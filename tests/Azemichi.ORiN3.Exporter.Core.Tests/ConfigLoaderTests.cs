using Azemichi.ORiN3.Exporter.Core.Configuration;

namespace Azemichi.ORiN3.Exporter.Core.Tests;

public sealed class ConfigLoaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("exporter-config-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    internal const string Sample = """
        {
          // comments and trailing commas are allowed
          "staleAfter": "15m",
          "providers": [
            {
              "name": "switchbot",
              "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0",
              "version": "1.0.0-beta.1",
              "objects": [
                {
                  "controller": "Bluetooth",
                  "type": "Azemichi.ORiN3.Provider.SwitchBot.Meter.O3Object.Controller.BluetoothController, Azemichi.ORiN3.Provider.SwitchBot.Meter",
                  "option": { "@Version": "1.0.0" },
                  "connect": true,
                  "children": [
                    {
                      "controller": "Balcony",
                      "type": "T.ThermoHygrometerController, A",
                      "option": { "@Version": "1.0.0", "MAC Address": "E4:56:78:9A:BC:DE" },
                      "connect": true,
                      "labels": { "site": "自宅", "area": "ベランダ", "device": "防水温湿度計" },
                      "variables": [
                        { "name": "Temperature", "type": "T.TemperatureVariable, A", "option": { "@Version": "1.0.0" }, "every": "30s", "metric": "env_temperature_celsius" },
                        { "name": "IsAlive", "type": "T.IsAliveVariable, A", "option": { "@Version": "1.0.0" }, "every": "30s", "metric": "device_up" },
                      ]
                    }
                  ]
                }
              ]
            },
            {
              "name": "mqtt",
              "id": "1D90D67B-32B6-4B8C-AEEE-8935C169641F",
              "version": "1.0.0",
              "objects": [
                {
                  "controller": "A1mini",
                  "type": "ORiN3.Provider.Mqtt.O3Object.Controller.SubscriberController, ORiN3.Provider.MQTT",
                  "option": { "@Version": "1.0.0", "IP Address": "192.168.1.5", "Port Number": 8883, "Password": { "fromFile": "secrets/a1mini.txt" } },
                  "connect": true,
                  "labels": { "site": "自宅", "area": "作業部屋", "device": "A1 mini" },
                  "events": [
                    {
                      "name": "Report",
                      "type": "ORiN3.Provider.Mqtt.O3Object.Event.StringMessageReceivedEvent, ORiN3.Provider.MQTT",
                      "option": { "@Version": "1.0.0", "Topic Filter": "device/01P00A000000000/report" },
                      "payload": { "field": "Payload", "format": "json", "merge": true },
                      "metrics": [
                        { "metric": "printer_progress_percent", "path": "$.print.mc_percent", "help": "Print progress." },
                        { "metric": "device_rssi_dbm", "path": "$.print.wifi_signal", "convert": { "regex": "^(-?\\d+)" } },
                        { "metric": "printer_remaining_seconds", "path": "$.print.mc_remaining_time", "convert": { "multiply": 60 } },
                        { "metric": "printer_state", "path": "$.print.gcode_state", "convert": { "stateSet": ["IDLE", "RUNNING", "FINISH"] } }
                      ]
                    }
                  ]
                },
                {
                  "controller": "A1miniRequest",
                  "type": "ORiN3.Provider.Mqtt.O3Object.Controller.PublisherController, ORiN3.Provider.MQTT",
                  "option": { "@Version": "1.0.0", "IP Address": "192.168.1.5" },
                  "connect": true,
                  "writes": [
                    { "name": "Request", "type": "ORiN3.Provider.Mqtt.O3Object.Variable.StringMessageVariable, ORiN3.Provider.MQTT",
                      "option": { "@Version": "1.0.0", "Topic": "device/01P00A000000000/request" },
                      "message": "{\"pushing\":{\"sequence_id\":\"0\",\"command\":\"pushall\"}}", "every": "10m" }
                  ]
                }
              ]
            }
          ]
        }
        """;

    [Fact]
    public void サンプルを読み込む()
    {
        Write("secrets/a1mini.txt", "ENCRYPTED-VALUE\r\n");
        var cfg = ConfigLoader.Load(Write("exporter.json", Sample));

        Assert.Equal(new Uri("http://127.0.0.1:7103"), cfg.RemoteEngine);
        Assert.Equal("http://0.0.0.0:9464", cfg.Listen);
        Assert.Equal(TimeSpan.FromMinutes(15), cfg.StaleAfter);
        Assert.Equal(2, cfg.Providers.Count);

        var sb = cfg.Providers[0];
        Assert.Equal(Guid.Parse("EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0"), sb.Id);
        var balcony = sb.Objects[0].Children[0];
        Assert.Equal("防水温湿度計", balcony.Labels["device"]);
        Assert.Equal(TimeSpan.FromSeconds(30), balcony.Variables[0].Every);
        Assert.Equal("env_temperature_celsius", balcony.Variables[0].Metric);

        var a1 = cfg.Providers[1].Objects[0];
        // fromFile is replaced by the file's text (trimmed); the option goes to ORiN3 as JSON
        Assert.Equal("ENCRYPTED-VALUE", a1.Option["Password"]!.GetValue<string>());
        Assert.Contains("\"Port Number\":8883", a1.OptionJson);
        var ev = a1.Events[0];
        Assert.Equal("Payload", ev.Payload.Field);
        Assert.True(ev.Payload.Merge);
        Assert.Equal(60, ev.Metrics[2].Convert!.Multiply);
        Assert.Equal(["IDLE", "RUNNING", "FINISH"], ev.Metrics[3].Convert!.StateSet!);
        Assert.Equal(TimeSpan.FromMinutes(10), cfg.Providers[1].Objects[1].Writes[0].Every);
    }

    [Fact]
    public void 既定値()
    {
        var cfg = ConfigLoader.Parse("""
            { "providers": [ { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1.0.0",
              "objects": [ { "controller": "c", "type": "T, A", "option": { "@Version": "1.0.0" },
                "variables": [ { "name": "v", "type": "V, A", "option": { "@Version": "1.0.0" }, "metric": "m" } ] } ] } ] }
            """, _dir);
        Assert.Equal(TimeSpan.FromMinutes(15), cfg.StaleAfter);
        var o = cfg.Providers[0].Objects[0];
        Assert.False(o.Connect);
        Assert.Equal(TimeSpan.FromSeconds(30), o.Variables[0].Every);
    }

    [Fact]
    public void 問題をまとめて報告する()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Parse("""
            { "staleAfter": "soon",
              "providers": [ { "name": "", "id": "not-a-guid", "version": "",
                "objects": [ { "controller": "", "type": "", "option": { },
                  "labels": { "1bad": "x" },
                  "variables": [ { "name": "v", "type": "V, A", "option": { "@Version": "1.0.0" }, "every": "10ms" } ],
                  "events": [ { "name": "e", "type": "E, A", "option": { "@Version": "1.0.0" }, "payload": { "format": "json" },
                    "metrics": [ { "metric": "bad-name" }, { "metric": "ok", "path": "nope", "convert": { "regex": "(" } } ] } ],
                  "writes": [ { "name": "w", "type": "W, A", "option": { "@Version": "1.0.0" }, "message": "", "every": "1m" } ] } ] } ] }
            """, _dir));
        var errors = string.Join("\n", ex.Errors);
        Assert.Contains("staleAfter", errors);
        Assert.Contains("providers[0].name", errors);
        Assert.Contains("providers[0].id", errors);
        Assert.Contains("providers[0].version", errors);
        Assert.Contains("providers[0].objects[0].controller", errors);
        Assert.Contains("providers[0].objects[0].type", errors);
        Assert.Contains("providers[0].objects[0].option", errors); // @Version is required
        Assert.Contains("providers[0].objects[0].labels.1bad", errors);
        Assert.Contains("providers[0].objects[0].variables[0].every", errors); // at least 1s
        Assert.Contains("providers[0].objects[0].variables[0].metric", errors); // metric or metrics
        Assert.Contains("providers[0].objects[0].events[0].payload.field", errors);
        Assert.Contains("providers[0].objects[0].events[0].metrics[0].metric", errors);
        Assert.Contains("providers[0].objects[0].events[0].metrics[0].path", errors); // json needs a path
        Assert.Contains("providers[0].objects[0].events[0].metrics[1].path", errors);
        Assert.Contains("providers[0].objects[0].events[0].metrics[1].convert.regex", errors);
        Assert.Contains("providers[0].objects[0].writes[0].message", errors);
        Assert.Contains("providers[0].objects[0].writes[0].every", errors); // at least 5m
    }

    [Fact]
    public void 秘密情報のファイルが無ければエラー()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Load(Write("exporter.json", Sample)));
        Assert.Contains(ex.Errors, e => e.Contains("providers[1].objects[0].option.Password", StringComparison.Ordinal) && e.Contains("a1mini.txt", StringComparison.Ordinal));
    }

    [Fact]
    public void 名前の重複はエラー()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Parse("""
            { "providers": [
                { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1", "objects": [
                    { "controller": "c", "type": "T, A", "option": { "@Version": "1" } },
                    { "controller": "c", "type": "T, A", "option": { "@Version": "1" } } ] },
                { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1", "objects": [] } ] }
            """, _dir));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[1].name", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[0].objects[1].controller", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[1].objects", StringComparison.Ordinal)); // at least one object
    }

    [Fact]
    public void 状態の重複と空はエラー()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Parse("""
            { "providers": [ { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1", "objects": [
                { "controller": "c", "type": "T, A", "option": { "@Version": "1" },
                  "variables": [ { "name": "v", "type": "V, A", "option": { "@Version": "1.0.0" }, "metric": "m", "convert": { "stateSet": [] } },
                                 { "name": "w", "type": "V, A", "option": { "@Version": "1.0.0" }, "metric": "n", "convert": { "stateSet": ["A", "A"], "multiply": 0 } } ] } ] } ] }
            """, _dir));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[0].objects[0].variables[0].convert.stateSet", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[0].objects[0].variables[1].convert.stateSet", StringComparison.Ordinal));
        Assert.Contains(ex.Errors, e => e.StartsWith("providers[0].objects[0].variables[1].convert.multiply", StringComparison.Ordinal));
    }

    [Fact]
    public void 壊れたJSONはエラー()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Parse("{ \"providers\": [ ", _dir));
        Assert.Single(ex.Errors);
    }
}

public class ConfigLoaderValueTypeTests
{
    private const string Base = """
        { "providers": [ { "name": "p", "id": "EF3AD9B9-B20B-4FB1-B852-CCA74557F2A0", "version": "1.0.0", "objects": [
          { "controller": "c", "type": "T", "option": { "@Version": "1.0.0" },
            "variables": [ { "name": "v", "type": "V", "option": { "@Version": "1.0.0" }, "metric": "m", VT } ] } ] } ] }
        """;

    [Fact]
    public void 値の型の既定はobject()
    {
        var cfg = ConfigLoader.Parse(Base.Replace(", VT", ""), ".");
        Assert.Equal("object", cfg.Providers[0].Objects[0].Variables[0].ValueType);
    }

    [Fact]
    public void 値の型を指定できる()
    {
        var cfg = ConfigLoader.Parse(Base.Replace("VT", "\"valueType\": \"double\""), ".");
        Assert.Equal("double", cfg.Providers[0].Objects[0].Variables[0].ValueType);
    }

    [Fact]
    public void 知らない値の型はエラー()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.Parse(Base.Replace("VT", "\"valueType\": \"decimal\""), "."));
        Assert.Contains(ex.Errors, e => e.Contains("valueType", StringComparison.Ordinal));
    }
}
