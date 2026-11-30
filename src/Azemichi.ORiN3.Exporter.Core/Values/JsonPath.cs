using System.Text.Json.Nodes;

namespace Azemichi.ORiN3.Exporter.Core.Values;

/// <summary>
/// A small JSONPath subset: <c>$</c>, <c>.name</c>, <c>['name']</c> and <c>[index]</c>.
/// Enough to pick one value out of a report such as <c>$.print.mc_percent</c>; no wildcards, filters or recursion.
/// </summary>
public sealed class JsonPath
{
    private readonly IReadOnlyList<object> _steps; // string = member, int = index

    private JsonPath(string text, IReadOnlyList<object> steps)
    {
        Text = text;
        _steps = steps;
    }

    public string Text { get; }

    public static JsonPath Compile(string text)
    {
        if (string.IsNullOrEmpty(text) || text[0] != '$') throw new FormatException($"JSON path must start with '$': '{text}'");
        var steps = new List<object>();
        var i = 1;
        while (i < text.Length)
        {
            if (text[i] == '.')
            {
                var start = ++i;
                while (i < text.Length && text[i] != '.' && text[i] != '[') i++;
                if (i == start) throw new FormatException($"Empty member name at {start} in '{text}'");
                steps.Add(text[start..i]);
            }
            else if (text[i] == '[')
            {
                i++;
                if (i < text.Length && text[i] == '\'')
                {
                    var end = text.IndexOf('\'', i + 1);
                    if (end < 0 || end + 1 >= text.Length || text[end + 1] != ']') throw new FormatException($"Unterminated ['name'] in '{text}'");
                    steps.Add(text[(i + 1)..end]);
                    i = end + 2;
                }
                else
                {
                    var end = text.IndexOf(']', i);
                    if (end < 0) throw new FormatException($"Unterminated [index] in '{text}'");
                    var digits = text[i..end];
                    if (digits.Length == 0 || !digits.All(char.IsAsciiDigit)) throw new FormatException($"Index must be a non-negative integer: '[{digits}]' in '{text}'");
                    steps.Add(int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture));
                    i = end + 1;
                }
            }
            else
            {
                throw new FormatException($"Unexpected '{text[i]}' at {i} in '{text}'");
            }
        }
        return new JsonPath(text, steps);
    }

    /// <summary>The node at this path, or null when any step is missing (a JSON null also returns null).</summary>
    public JsonNode? Select(JsonNode? root)
    {
        var node = root;
        foreach (var step in _steps)
        {
            node = (step, node) switch
            {
                (string name, JsonObject o) => o.TryGetPropertyValue(name, out var v) ? v : null,
                (int index, JsonArray a) => index < a.Count ? a[index] : null,
                _ => null,
            };
            if (node is null) return null;
        }
        return node;
    }

    public override string ToString() => Text;
}
