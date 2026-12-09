using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using UzukiLab.ORiN3.Exporter.Core.Configuration;
using UzukiLab.ORiN3.Exporter.Core.Metrics;

namespace UzukiLab.ORiN3.Exporter.Core.Mapping;

/// <summary>
/// Maps a Variable's value to metrics: straight to <c>metric</c>, or for each of <c>metrics</c> by <c>field</c>
/// (a dictionary value such as a snapshot) or <c>path</c> (a JSON text value).
/// </summary>
public sealed class VariableMapper
{
    private readonly IReadOnlyList<MetricBinding> _bindings;

    public VariableMapper(VariableConfig config, Labels inherited)
    {
        var labels = inherited.With(Labels.From(config.Labels));
        var list = new List<MetricBinding>();
        if (config.Metric is not null) list.Add(new MetricBinding(config.Metric, config.Help, config.Convert, labels));
        list.AddRange(config.Metrics.Select(m => MetricBinding.From(m, labels)));
        _bindings = list;
    }

    public int Handle(object? value, MetricRegistry registry)
    {
        foreach (var b in _bindings) b.Describe(registry);
        JsonNode? json = null;
        var written = 0;
        foreach (var b in _bindings)
        {
            object? v = value;
            if (b.Field is not null) v = Item(value, b.Field);
            else if (b.Path is not null)
            {
                json ??= value as JsonNode ?? (value is string s ? TryParse(s) : null);
                v = b.Path.Select(json);
            }
            written += b.Apply(registry, v);
        }
        return written;
    }

    private static object? Item(object? value, string field) => value switch
    {
        IReadOnlyDictionary<string, object?> d => d.TryGetValue(field, out var v) ? v : null,
        IDictionary d => d.Contains(field) ? d[field] : null,
        JsonObject o => o[field],
        _ => null,
    };

    private static JsonNode? TryParse(string s)
    {
        try { return JsonNode.Parse(s); }
        catch (JsonException) { return null; }
    }
}
