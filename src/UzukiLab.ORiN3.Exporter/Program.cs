using System.Text;
using UzukiLab.ORiN3.Exporter;
using UzukiLab.ORiN3.Exporter.Core.Configuration;
using UzukiLab.ORiN3.Exporter.Core.Metrics;
using UzukiLab.ORiN3.Exporter.Core.Sources;

// Usage: UzukiLab.ORiN3.Exporter [config.json] [--check]
//   config.json  defaults to exporter.json in the current directory
//   --check      validate the configuration and exit (0 = valid, 2 = invalid)
var check = args.Contains("--check");
var path = args.FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal)) ?? "exporter.json";

ExporterConfig config;
try
{
    config = ConfigLoader.Load(Path.GetFullPath(path));
}
catch (ConfigException ex)
{
    Console.Error.WriteLine($"設定ファイルに誤りがあります: {path}");
    foreach (var e in ex.Errors) Console.Error.WriteLine($"  - {e}");
    return 2;
}
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine($"設定ファイルを読めません: {path} ({ex.Message})");
    return 2;
}
if (check)
{
    Console.WriteLine($"OK: {path}（プロバイダー {config.Providers.Count} 件）");
    return 0;
}

var builder = WebApplication.CreateSlimBuilder(args.Where(a => a != path && a != "--check").ToArray());
builder.WebHost.UseUrls(config.Listen);
builder.Services.AddSingleton(config);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(sp => new MetricRegistry(sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<IOrin3Session>(_ => new Orin3Session(config.RemoteEngine));
builder.Services.AddHostedService<ExporterService>();

var app = builder.Build();
app.MapGet("/metrics", (MetricRegistry registry) =>
{
    var sb = new StringBuilder();
    using (var w = new StringWriter(sb)) PrometheusWriter.Write(w, registry.Snapshot());
    return Results.Text(sb.ToString(), PrometheusWriter.ContentType);
});
// 200 while the process runs; the body lists each source's state (1 = providers started and objects created).
app.MapGet("/healthz", (MetricRegistry registry) =>
{
    var up = registry.Snapshot().FirstOrDefault(f => f.Name == SourceRunner.UpMetric)?.Samples ?? [];
    var lines = config.Providers.Select(p =>
    {
        var s = up.FirstOrDefault(x => x.Labels.ToString().Contains($"source=\"{p.Name}\"", StringComparison.Ordinal));
        return $"{p.Name} {(s?.Value == 1 ? "up" : "down")}";
    });
    return Results.Text("ok\n" + string.Join('\n', lines) + "\n", "text/plain; charset=utf-8");
});
await app.RunAsync().ConfigureAwait(false);
return 0;
