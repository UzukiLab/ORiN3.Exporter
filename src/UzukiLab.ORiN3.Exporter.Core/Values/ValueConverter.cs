using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace UzukiLab.ORiN3.Exporter.Core.Values;

/// <summary>
/// Turns a value read from ORiN3 (a CLR value or a JSON node) into a metric value.
/// Numbers and numeric strings pass through, booleans become 1 / 0, <c>regex</c> takes the first group of a string
/// ("-43dBm" → -43), <c>equals</c> gives 1 when a string matches, <c>stateSet</c> gives one 1 / 0 value per state,
/// and <c>multiply</c> scales the result (minutes → seconds).
/// </summary>
public sealed class ValueConverter
{
    private readonly Regex? _regex;
    private readonly IReadOnlyList<string>? _states;
    private readonly double _multiply;
    private readonly string? _equals;

    public ValueConverter(string? regex, IReadOnlyList<string>? stateSet, double multiply, string? equals)
    {
        try
        {
            _regex = regex is null ? null : new Regex(regex, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
        }
        catch (ArgumentException ex)
        {
            throw new FormatException($"Invalid regex '{regex}': {ex.Message}", ex);
        }
        _states = stateSet;
        _multiply = multiply;
        _equals = equals;
    }

    public static ValueConverter Plain { get; } = new(null, null, 1, null);

    public bool IsStateSet => _states is not null;

    public double? ToNumber(object? value)
    {
        if (value is JsonNode node) return FromJson(node);
        return value switch
        {
            null => null,
            bool b => Scale(b ? 1 : 0),
            string s => FromString(s),
            DateTime dt => Scale(new DateTimeOffset(dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt).ToUnixTimeMilliseconds() / 1000.0),
            DateTimeOffset dto => Scale(dto.ToUnixTimeMilliseconds() / 1000.0),
            IConvertible c when IsNumeric(value) => Scale(c.ToDouble(CultureInfo.InvariantCulture)),
            _ => null,
        };
    }

    /// <summary>state → 1 / 0, or null when there is no value. An unknown state gives 0 for every listed state.</summary>
    public IReadOnlyDictionary<string, double>? ToStateSet(object? value)
    {
        if (_states is null) throw new InvalidOperationException("This converter has no stateSet.");
        var text = value switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            string s => s,
            _ => null,
        };
        if (text is null) return null;
        return _states.ToDictionary(s => s, s => s == text ? 1.0 : 0.0);
    }

    private double? FromJson(JsonNode node)
    {
        if (node is not JsonValue v) return null;
        return v.GetValueKind() switch
        {
            JsonValueKind.Number => Scale(v.GetValue<double>()),
            JsonValueKind.True => Scale(1),
            JsonValueKind.False => Scale(0),
            JsonValueKind.String => FromString(v.GetValue<string>()),
            _ => null,
        };
    }

    private double? FromString(string s)
    {
        if (_equals is not null) return Scale(s == _equals ? 1 : 0);
        if (_regex is not null)
        {
            var m = _regex.Match(s);
            if (!m.Success) return null;
            s = m.Groups.Count > 1 ? m.Groups[1].Value : m.Value;
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? Scale(d) : null;
    }

    private double Scale(double d) => d * _multiply;

    private static bool IsNumeric(object v) => v is byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal;
}
