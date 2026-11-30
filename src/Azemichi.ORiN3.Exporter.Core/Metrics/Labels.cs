using System.Text;
using System.Text.RegularExpressions;

namespace Azemichi.ORiN3.Exporter.Core.Metrics;

/// <summary>An immutable label set, kept sorted by name so that equal sets compare and print the same.</summary>
public sealed partial class Labels : IEquatable<Labels>
{
    [GeneratedRegex("^[a-zA-Z_][a-zA-Z0-9_]*$", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    private readonly KeyValuePair<string, string>[] _pairs;
    private readonly string _text;

    private Labels(KeyValuePair<string, string>[] sortedPairs)
    {
        _pairs = sortedPairs;
        _text = Format(sortedPairs);
    }

    public static Labels Empty { get; } = new([]);

    public IReadOnlyList<KeyValuePair<string, string>> Pairs => _pairs;

    public static Labels Of(params (string Name, string Value)[] pairs)
    {
        var dict = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, value) in pairs)
        {
            Validate(name);
            if (!dict.TryAdd(name, value ?? "")) throw new ArgumentException($"Label '{name}' given twice.");
        }
        return new Labels(dict.ToArray());
    }

    public static Labels From(IEnumerable<KeyValuePair<string, string>> pairs) => Of(pairs.Select(p => (p.Key, p.Value)).ToArray());

    /// <summary>These labels with <paramref name="other"/>'s added; on a clash the other's value wins.</summary>
    public Labels With(Labels other)
    {
        if (other._pairs.Length == 0) return this;
        var dict = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in _pairs) dict[k] = v;
        foreach (var (k, v) in other._pairs) dict[k] = v;
        return new Labels(dict.ToArray());
    }

    public Labels With(string name, string value) => With(Of((name, value)));

    private static void Validate(string name)
    {
        if (name is null || !NamePattern().IsMatch(name) || name.StartsWith("__", StringComparison.Ordinal))
            throw new ArgumentException($"Invalid label name '{name}'.");
    }

    private static string Format(KeyValuePair<string, string>[] pairs)
    {
        if (pairs.Length == 0) return "";
        var sb = new StringBuilder("{");
        for (var i = 0; i < pairs.Length; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append(pairs[i].Key).Append("=\"");
            foreach (var ch in pairs[i].Value)
            {
                sb.Append(ch switch { '\\' => "\\\\", '"' => "\\\"", '\n' => "\\n", _ => ch.ToString() });
            }
            sb.Append('"');
        }
        return sb.Append('}').ToString();
    }

    /// <summary>The Prometheus text form, e.g. <c>{area="ベランダ",site="自宅"}</c>; empty for no labels.</summary>
    public override string ToString() => _text;

    public bool Equals(Labels? other) => other is not null && other._text == _text;

    public override bool Equals(object? obj) => Equals(obj as Labels);

    public override int GetHashCode() => _text.GetHashCode(StringComparison.Ordinal);
}
