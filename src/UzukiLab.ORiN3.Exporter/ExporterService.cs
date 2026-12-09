using UzukiLab.ORiN3.Exporter.Core.Configuration;
using UzukiLab.ORiN3.Exporter.Core.Metrics;
using UzukiLab.ORiN3.Exporter.Core.Sources;

namespace UzukiLab.ORiN3.Exporter;

/// <summary>Runs one <see cref="SourceRunner"/> per provider and drops series that stopped updating.</summary>
internal sealed class ExporterService(ExporterConfig config, IOrin3Session session, MetricRegistry registry, TimeProvider time,
    ILogger<ExporterService> logger) : BackgroundService
{
    public static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var runners = config.Providers
            .Select(p => new SourceRunner(p, session, registry, time, m => logger.LogInformation("{Message}", m)))
            .Select(r => r.RunAsync(stoppingToken))
            .ToList();
        runners.Add(SweepAsync(stoppingToken));
        try { await Task.WhenAll(runners).ConfigureAwait(false); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task SweepAsync(CancellationToken token)
    {
        using var timer = new PeriodicTimer(SweepInterval, time);
        while (await timer.WaitForNextTickAsync(token).ConfigureAwait(false))
        {
            var removed = registry.RemoveStale(config.StaleAfter);
            if (removed > 0) logger.LogInformation("Dropped {Count} series not updated for {StaleAfter}", removed, config.StaleAfter);
        }
    }
}
