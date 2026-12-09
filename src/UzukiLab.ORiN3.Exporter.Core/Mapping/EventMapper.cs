using System.Text.Json;
using System.Text.Json.Nodes;
using UzukiLab.ORiN3.Exporter.Core.Configuration;
using UzukiLab.ORiN3.Exporter.Core.Metrics;
using UzukiLab.ORiN3.Exporter.Core.Values;

namespace UzukiLab.ORiN3.Exporter.Core.Mapping;

/// <summary>
/// Maps an Event's notifications to metrics. For a JSON payload with <c>merge</c>, keeps the latest full state so that
/// devices that report only what changed still show every value.
/// </summary>
public sealed class EventMapper
{
    private readonly PayloadConfig _payload;
    private readonly IReadOnlyList<MetricBinding> _bindings;
    private readonly object _lock = new();
    private JsonObject _state = [];

    public EventMapper(EventConfig config, Labels inherited)
    {
        _payload = config.Payload;
        _bindings = config.Metrics.Select(m => MetricBinding.From(m, inherited)).ToList();
    }

    /// <summary>Forgets the merged state (after a reconnect the next full report rebuilds it).</summary>
    public void ResetState()
    {
        lock (_lock) _state = [];
    }

    /// <summary>Returns the number of series written. A missing or malformed JSON payload throws <see cref="FormatException"/>.</summary>
    public int Handle(IReadOnlyDictionary<string, object?> notification, MetricRegistry registry)
    {
        foreach (var b in _bindings) b.Describe(registry);
        if (!_payload.IsJson)
        {
            return _bindings.Sum(b => b.Apply(registry, b.Field is not null && notification.TryGetValue(b.Field, out var v) ? v : null));
        }

        if (!notification.TryGetValue(_payload.Field!, out var raw) || raw is not string text)
            throw new FormatException($"Notification has no text item '{_payload.Field}'.");
        JsonObject doc;
        try
        {
            doc = JsonNode.Parse(text) as JsonObject ?? throw new FormatException("Payload is not a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new FormatException($"Payload is not valid JSON: {ex.Message}", ex);
        }
        lock (_lock)
        {
            if (_payload.Merge)
            {
                StateMerger.Merge(_state, doc);
                doc = _state;
            }
            return _bindings.Sum(b => b.Apply(registry, b.Path?.Select(doc)));
        }
    }
}
