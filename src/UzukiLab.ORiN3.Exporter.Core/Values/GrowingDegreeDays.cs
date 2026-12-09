using System.Text.Json;
using System.Text.Json.Serialization;

namespace UzukiLab.ORiN3.Exporter.Core.Values;

/// <summary>
/// Growing degree days for one temperature series: for each finished local day from <see cref="Start"/>,
/// max(0, daily mean − base) is added. The daily mean is the mean of the samples received that day; a day without
/// samples adds nothing. Today's value is available separately (<see cref="TodayContribution"/>) because it is still moving.
/// </summary>
public sealed class GrowingDegreeDays
{
    private readonly TimeZoneInfo _zone;
    private readonly SortedDictionary<DateOnly, (double Sum, int Count)> _days = [];
    private readonly object _lock = new();

    public GrowingDegreeDays(double baseCelsius, DateOnly start, TimeZoneInfo zone)
    {
        BaseCelsius = baseCelsius;
        Start = start;
        _zone = zone;
    }

    public double BaseCelsius { get; }
    public DateOnly Start { get; }

    public void Add(DateTimeOffset at, double celsius)
    {
        if (!double.IsFinite(celsius)) return;
        var day = LocalDay(at);
        if (day < Start) return;
        lock (_lock)
        {
            _days.TryGetValue(day, out var d);
            _days[day] = (d.Sum + celsius, d.Count + 1);
        }
    }

    /// <summary>The total over finished days (before today, local time).</summary>
    public double Total(DateTimeOffset now)
    {
        var today = LocalDay(now);
        lock (_lock) return _days.Where(d => d.Key < today).Sum(d => Contribution(d.Value));
    }

    /// <summary>What today would add if it ended now.</summary>
    public double TodayContribution(DateTimeOffset now)
    {
        lock (_lock) return _days.TryGetValue(LocalDay(now), out var d) ? Contribution(d) : 0;
    }

    private double Contribution((double Sum, int Count) d) => Math.Max(0, d.Sum / d.Count - BaseCelsius);

    private DateOnly LocalDay(DateTimeOffset at) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, _zone).DateTime);

    private sealed record Saved(
        [property: JsonPropertyName("base")] double Base,
        [property: JsonPropertyName("start")] DateOnly Start,
        [property: JsonPropertyName("days")] Dictionary<string, double[]> Days);

    public string ToJson()
    {
        lock (_lock)
        {
            var days = _days.ToDictionary(d => d.Key.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), d => new[] { d.Value.Sum, d.Value.Count });
            return JsonSerializer.Serialize(new Saved(BaseCelsius, Start, days));
        }
    }

    public static GrowingDegreeDays FromJson(string json, TimeZoneInfo zone)
    {
        var s = JsonSerializer.Deserialize<Saved>(json) ?? throw new FormatException("Empty growing degree days state.");
        var g = new GrowingDegreeDays(s.Base, s.Start, zone);
        foreach (var (day, v) in s.Days)
        {
            if (v.Length != 2) throw new FormatException($"Bad entry for {day}.");
            g._days[DateOnly.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)] = (v[0], (int)v[1]);
        }
        return g;
    }
}
