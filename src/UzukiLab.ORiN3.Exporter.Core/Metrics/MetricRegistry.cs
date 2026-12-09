using System.Text.RegularExpressions;

namespace UzukiLab.ORiN3.Exporter.Core.Metrics;

public enum MetricType { Gauge, Counter }

public sealed record MetricSample(Labels Labels, double Value);

public sealed record MetricFamily(string Name, MetricType Type, string Help, IReadOnlyList<MetricSample> Samples);

/// <summary>
/// The current value of every series, safe to use from several threads. Gauges that are not updated for a while can be
/// dropped (<see cref="RemoveStale"/>), so a device that stops reporting disappears instead of showing its last value.
/// </summary>
public sealed partial class MetricRegistry
{
    [GeneratedRegex("^[a-zA-Z_:][a-zA-Z0-9_:]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private sealed class Family(MetricType type, string help)
    {
        public MetricType Type { get; } = type;
        public string Help { get; set; } = help;
        public bool NeverStale { get; set; }
        public Dictionary<Labels, (double Value, DateTimeOffset Updated)> Series { get; } = [];
    }

    private readonly object _lock = new();
    private readonly Dictionary<string, Family> _families = new(StringComparer.Ordinal);
    private readonly TimeProvider _time;

    public MetricRegistry(TimeProvider time) => _time = time;

    public static bool IsValidName(string name) => !string.IsNullOrEmpty(name) && NamePattern().IsMatch(name);

    /// <param name="neverStale">
    /// Keep the series even when they are not updated (state that is set once and stays true, such as the exporter's own
    /// "source up"). Device values must stay stale-able so that a silent device disappears.
    /// </param>
    public void Describe(string name, MetricType type, string help, bool neverStale = false)
    {
        lock (_lock)
        {
            var f = GetFamily(name, type);
            f.Help = help ?? "";
            f.NeverStale = neverStale;
        }
    }

    public void Set(string name, Labels labels, double value)
    {
        lock (_lock) GetFamily(name, MetricType.Gauge).Series[labels] = (value, _time.GetUtcNow());
    }

    public void Increment(string name, Labels labels, double by = 1)
    {
        if (by < 0) throw new ArgumentOutOfRangeException(nameof(by), "A counter only goes up.");
        lock (_lock)
        {
            var f = GetFamily(name, MetricType.Counter);
            var current = f.Series.TryGetValue(labels, out var s) ? s.Value : 0;
            f.Series[labels] = (current + by, _time.GetUtcNow());
        }
    }

    public bool Remove(string name, Labels labels)
    {
        lock (_lock) return _families.TryGetValue(name, out var f) && f.Series.Remove(labels);
    }

    /// <summary>Drops gauge series not updated within <paramref name="staleAfter"/>; returns how many were dropped.</summary>
    public int RemoveStale(TimeSpan staleAfter)
    {
        var limit = _time.GetUtcNow() - staleAfter;
        var removed = 0;
        lock (_lock)
        {
            foreach (var f in _families.Values.Where(f => f.Type == MetricType.Gauge && !f.NeverStale))
            {
                foreach (var key in f.Series.Where(s => s.Value.Updated < limit).Select(s => s.Key).ToList())
                {
                    f.Series.Remove(key);
                    removed++;
                }
            }
        }
        return removed;
    }

    /// <summary>A copy of every family that has series, sorted by name, each sorted by labels.</summary>
    public IReadOnlyList<MetricFamily> Snapshot()
    {
        lock (_lock)
        {
            return _families
                .Where(f => f.Value.Series.Count > 0)
                .OrderBy(f => f.Key, StringComparer.Ordinal)
                .Select(f => new MetricFamily(f.Key, f.Value.Type, f.Value.Help,
                    f.Value.Series.OrderBy(s => s.Key.ToString(), StringComparer.Ordinal).Select(s => new MetricSample(s.Key, s.Value.Value)).ToList()))
                .ToList();
        }
    }

    private Family GetFamily(string name, MetricType type)
    {
        if (!IsValidName(name)) throw new ArgumentException($"Invalid metric name '{name}'.");
        if (_families.TryGetValue(name, out var f))
        {
            if (f.Type != type) throw new InvalidOperationException($"Metric '{name}' is a {f.Type}, not a {type}.");
            return f;
        }
        return _families[name] = new Family(type, "");
    }
}
