using Azemichi.ORiN3.Exporter.Core.Configuration;
using Azemichi.ORiN3.Exporter.Core.Metrics;
using Azemichi.ORiN3.Exporter.Core.Values;

namespace Azemichi.ORiN3.Exporter.Core.Mapping;

/// <summary>One value → one metric (or one series per state for a stateSet), with its labels.</summary>
public sealed class MetricBinding
{
    public MetricBinding(string metric, string? help, ConvertConfig? convert, Labels labels, string? path = null, string? field = null)
    {
        Metric = metric;
        Help = help;
        Labels = labels;
        Path = path is null ? null : JsonPath.Compile(path);
        Field = field;
        Converter = convert is null ? ValueConverter.Plain : new ValueConverter(convert.Regex, convert.StateSet, convert.Multiply, convert.EqualsTo);
    }

    public static MetricBinding From(MetricMappingConfig m, Labels inherited)
        => new(m.Metric, m.Help, m.Convert, inherited.With(Labels.From(m.Labels)), m.Path, m.Field);

    public string Metric { get; }
    public string? Help { get; }
    public Labels Labels { get; }
    public JsonPath? Path { get; }
    public string? Field { get; }
    public ValueConverter Converter { get; }

    public void Describe(MetricRegistry registry)
    {
        if (Help is not null) registry.Describe(Metric, MetricType.Gauge, Help);
    }

    /// <summary>Writes the value; returns the number of series written (0 when there is no value).</summary>
    public int Apply(MetricRegistry registry, object? value)
    {
        if (Converter.IsStateSet)
        {
            var states = Converter.ToStateSet(value);
            if (states is null) return 0;
            foreach (var (state, v) in states) registry.Set(Metric, Labels.With("state", state), v);
            return states.Count;
        }
        var number = Converter.ToNumber(value);
        if (number is null) return 0;
        registry.Set(Metric, Labels, number.Value);
        return 1;
    }
}
