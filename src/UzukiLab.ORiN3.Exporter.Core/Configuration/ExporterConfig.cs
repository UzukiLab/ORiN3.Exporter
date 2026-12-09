using System.Text.Json.Nodes;

namespace UzukiLab.ORiN3.Exporter.Core.Configuration;

/// <summary>The validated configuration. Built by <see cref="ConfigLoader"/>.</summary>
public sealed record ExporterConfig(Uri RemoteEngine, string Listen, TimeSpan StaleAfter, IReadOnlyList<ProviderConfig> Providers);

/// <summary>One ORiN3 provider to wake up, and the object tree to build under its root.</summary>
public sealed record ProviderConfig(string Name, Guid Id, string Version, IReadOnlyList<ObjectConfig> Objects);

/// <summary>A controller: created under its parent with <c>CreateControllerAsync(Controller, Type, OptionJson)</c>.</summary>
public sealed record ObjectConfig(
    string Controller,
    string Type,
    JsonObject Option,
    bool Connect,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<ObjectConfig> Children,
    IReadOnlyList<VariableConfig> Variables,
    IReadOnlyList<EventConfig> Events,
    IReadOnlyList<WriteConfig> Writes)
{
    public string OptionJson => Option.ToJsonString();
}

/// <summary>A Variable read every <see cref="Every"/>: its value goes to <see cref="Metric"/>, or to each of <see cref="Metrics"/>.</summary>
public sealed record VariableConfig(string Name, string Type, JsonObject Option, TimeSpan Every, string? Metric, string? Help,
    ConvertConfig? Convert, IReadOnlyDictionary<string, string> Labels, IReadOnlyList<MetricMappingConfig> Metrics,
    string ValueType = VariableValueTypes.Object)
{
    public string OptionJson => Option.ToJsonString();
}

/// <summary>An Event whose notifications are mapped to metrics.</summary>
public sealed record EventConfig(string Name, string Type, JsonObject Option, PayloadConfig Payload, IReadOnlyList<MetricMappingConfig> Metrics)
{
    public string OptionJson => Option.ToJsonString();
}

/// <summary>
/// How to read a notification. <c>format = "value"</c>: each metric takes the notification item named by its <c>field</c>.
/// <c>format = "json"</c>: the item named <see cref="Field"/> holds JSON text; each metric takes its <c>path</c> from it,
/// after merging it into the latest state when <see cref="Merge"/> is set.
/// </summary>
public sealed record PayloadConfig(string? Field, string Format, bool Merge)
{
    public bool IsJson => Format == "json";
}

/// <summary>A Variable written with <see cref="Message"/> at start and every <see cref="Every"/> (for example "pushall").</summary>
public sealed record WriteConfig(string Name, string Type, JsonObject Option, string Message, TimeSpan Every)
{
    public string OptionJson => Option.ToJsonString();
}

public sealed record MetricMappingConfig(string Metric, string? Path, string? Field, string? Help, ConvertConfig? Convert, IReadOnlyDictionary<string, string> Labels);

public sealed record ConvertConfig(string? Regex, IReadOnlyList<string>? StateSet, double Multiply, string? EqualsTo);

/// <summary>
/// The value type the Variable is created with. ORiN3 checks it against the provider's class, so it must match:
/// SwitchBot Meter's TemperatureVariable is "double", BatteryVariable "int", IsAliveVariable "bool", and so on.
/// "double", "int", "long", "datetime" stand for the nullable forms (double? …); "bool!" etc. are not needed so far.
/// </summary>
public static class VariableValueTypes
{
    public const string Object = "object";
    public const string String = "string";
    public static readonly IReadOnlyList<string> All = [Object, String, "double", "float", "int", "long", "bool", "datetime"];
}
