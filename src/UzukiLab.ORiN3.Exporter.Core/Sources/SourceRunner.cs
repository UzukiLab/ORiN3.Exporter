using UzukiLab.ORiN3.Exporter.Core.Configuration;
using UzukiLab.ORiN3.Exporter.Core.Mapping;
using UzukiLab.ORiN3.Exporter.Core.Metrics;

namespace UzukiLab.ORiN3.Exporter.Core.Sources;

/// <summary>
/// Runs one provider: wakes it, builds the configured object tree, then reads Variables, receives Events and writes
/// on schedule, turning everything into metrics. When starting fails, a Variable fails to read three times in a row, or a
/// write fails, it tears the tree down and starts again after 5 s, doubling up to 5 min (reset once a start succeeds).
/// </summary>
public sealed class SourceRunner
{
    public static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaxRetry = TimeSpan.FromMinutes(5);
    public const int ReadFailuresBeforeRestart = 3;

    public const string UpMetric = "orin3_exporter_source_up";
    public const string UpdatesMetric = "orin3_exporter_updates_total";
    public const string ErrorsMetric = "orin3_exporter_errors_total";

    private readonly ProviderConfig _provider;
    private readonly IOrin3Session _session;
    private readonly MetricRegistry _registry;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly Labels _source;

    public SourceRunner(ProviderConfig provider, IOrin3Session session, MetricRegistry registry, TimeProvider time, Action<string>? log = null)
    {
        _provider = provider;
        _session = session;
        _registry = registry;
        _time = time;
        _log = log ?? (_ => { });
        _source = Labels.Of(("source", provider.Name));
        registry.Describe(UpMetric, MetricType.Gauge, "1 while the exporter is connected to the provider and its objects are built.", neverStale: true);
        registry.Describe(UpdatesMetric, MetricType.Counter, "Series values written from ORiN3 reads and notifications.");
        registry.Describe(ErrorsMetric, MetricType.Counter, "Failures by reason: start, read, write, payload, event.");
    }

    private sealed class Restart(string reason, Exception inner) : Exception(reason, inner);

    public async Task RunAsync(CancellationToken token)
    {
        var delay = FirstRetry;
        _registry.Set(UpMetric, _source, 0);
        while (!token.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(() => delay = FirstRetry, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                break;
            }
            catch (Restart r)
            {
                _log($"[{_provider.Name}] restarting in {delay.TotalSeconds:0}s ({r.Message}): {r.InnerException?.Message}");
            }
            _registry.Set(UpMetric, _source, 0);
            try
            {
                await Task.Delay(delay, _time, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            delay = TimeSpan.FromTicks(Math.Min(delay.Ticks * 2, MaxRetry.Ticks));
        }
        _registry.Set(UpMetric, _source, 0);
    }

    private sealed class Built
    {
        public List<(IO3Variable Variable, VariableMapper Mapper, TimeSpan Every, string Path)> Reads { get; } = [];
        public List<(IO3Event Event, EventMapper Mapper, string Path)> Events { get; } = [];
        public List<(IO3Variable Variable, WriteConfig Config, string Path)> Writes { get; } = [];
    }

    private async Task RunOnceAsync(Action started, CancellationToken token)
    {
        IO3Root? root = null;
        var subscriptions = new List<IDisposable>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var fault = new TaskCompletionSource<Restart>(TaskCreationOptions.RunContinuationsAsynchronously);
        var loops = new List<Task>();
        Built built;
        try
        {
            try
            {
                root = await _session.WakeAsync(_provider.Id, _provider.Version, token).ConfigureAwait(false);
                built = new Built();
                foreach (var o in _provider.Objects) await BuildAsync(root, o, Labels.Empty, "", built, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
            {
                _registry.Increment(ErrorsMetric, _source.With("reason", "start"));
                throw new Restart("start", ex);
            }

            started();
            _registry.Set(UpMetric, _source, 1);
            _log($"[{_provider.Name}] started: {built.Reads.Count} variables, {built.Events.Count} events, {built.Writes.Count} writes");

            foreach (var (ev, mapper, path) in built.Events)
            {
                subscriptions.Add(ev.Subscribe(n => OnNotification(mapper, path, n)));
            }
            foreach (var r in built.Reads) loops.Add(ReadLoopAsync(r.Variable, r.Mapper, r.Every, r.Path, fault, stop.Token));
            foreach (var w in built.Writes) loops.Add(WriteLoopAsync(w.Variable, w.Config, w.Path, fault, stop.Token));

            var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => cancelled.TrySetResult()))
            {
                var first = await Task.WhenAny(fault.Task, cancelled.Task).ConfigureAwait(false);
                if (first == fault.Task) throw await fault.Task.ConfigureAwait(false);
            }
        }
        finally
        {
            stop.Cancel();
            foreach (var s in subscriptions) s.Dispose();
            try { await Task.WhenAll(loops).ConfigureAwait(false); } catch (OperationCanceledException) { }
            if (root is not null)
            {
                try { await root.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) { _log($"[{_provider.Name}] cleanup failed: {ex.Message}"); }
            }
        }
    }

    private async Task BuildAsync(IO3Parent parent, ObjectConfig o, Labels inherited, string prefix, Built built, CancellationToken token)
    {
        var path = prefix.Length == 0 ? o.Controller : $"{prefix}/{o.Controller}";
        var labels = LabelTree.For(inherited, o);
        var c = await parent.CreateControllerAsync(o.Controller, o.Type, o.OptionJson, token).ConfigureAwait(false);
        if (o.Connect) await c.ConnectAsync(token).ConfigureAwait(false);
        foreach (var v in o.Variables)
        {
            var variable = await c.CreateVariableAsync(v.Name, v.Type, v.OptionJson, v.ValueType, token).ConfigureAwait(false);
            built.Reads.Add((variable, new VariableMapper(v, labels), v.Every, $"{path}/{v.Name}"));
        }
        foreach (var e in o.Events)
        {
            var ev = await c.CreateEventAsync(e.Name, e.Type, e.OptionJson, token).ConfigureAwait(false);
            built.Events.Add((ev, new EventMapper(e, labels), $"{path}/{e.Name}"));
        }
        foreach (var w in o.Writes)
        {
            var variable = await c.CreateVariableAsync(w.Name, w.Type, w.OptionJson, VariableValueTypes.String, token).ConfigureAwait(false);
            built.Writes.Add((variable, w, $"{path}/{w.Name}"));
        }
        foreach (var child in o.Children) await BuildAsync(c, child, labels, path, built, token).ConfigureAwait(false);
    }

    private void OnNotification(EventMapper mapper, string path, IReadOnlyDictionary<string, object?> n)
    {
        try
        {
            var written = mapper.Handle(n, _registry);
            if (written > 0) _registry.Increment(UpdatesMetric, _source, written);
        }
        catch (FormatException ex)
        {
            _registry.Increment(ErrorsMetric, _source.With("reason", "payload"));
            _log($"[{_provider.Name}] {path}: bad payload: {ex.Message}");
        }
        catch (Exception ex)
        {
            _registry.Increment(ErrorsMetric, _source.With("reason", "event"));
            _log($"[{_provider.Name}] {path}: {ex.Message}");
        }
    }

    private async Task ReadLoopAsync(IO3Variable variable, VariableMapper mapper, TimeSpan every, string path, TaskCompletionSource<Restart> fault, CancellationToken token)
    {
        var failures = 0;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var value = await variable.GetValueAsync(token).ConfigureAwait(false);
                var written = mapper.Handle(value, _registry);
                if (written > 0) _registry.Increment(UpdatesMetric, _source, written);
                failures = 0;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _registry.Increment(ErrorsMetric, _source.With("reason", "read"));
                _log($"[{_provider.Name}] {path}: read failed ({failures + 1}): {ex.Message}");
                if (++failures >= ReadFailuresBeforeRestart)
                {
                    fault.TrySetResult(new Restart($"{path} failed {failures} times", ex));
                    return;
                }
            }
            try { await Task.Delay(every, _time, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    private async Task WriteLoopAsync(IO3Variable variable, WriteConfig config, string path, TaskCompletionSource<Restart> fault, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await variable.SetValueAsync(config.Message, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _registry.Increment(ErrorsMetric, _source.With("reason", "write"));
                fault.TrySetResult(new Restart($"{path} write failed", ex));
                return;
            }
            try { await Task.Delay(config.Every, _time, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }
}
