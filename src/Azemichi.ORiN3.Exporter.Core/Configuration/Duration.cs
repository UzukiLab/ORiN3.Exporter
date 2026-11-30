using System.Globalization;
using System.Text.RegularExpressions;

namespace Azemichi.ORiN3.Exporter.Core.Configuration;

/// <summary>Durations written as in Prometheus' config: "500ms", "30s", "10m", "1h".</summary>
public static partial class Duration
{
    [GeneratedRegex(@"^(\d+(?:\.\d+)?)(ms|s|m|h)$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();

    public static TimeSpan Parse(string text)
    {
        var m = Pattern().Match(text ?? "");
        if (!m.Success) throw new FormatException($"Invalid duration '{text}' (use e.g. 500ms, 30s, 10m, 1h)");
        var n = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
        if (n <= 0) throw new FormatException($"Duration must be positive: '{text}'");
        return m.Groups[2].Value switch
        {
            "ms" => TimeSpan.FromMilliseconds(n),
            "s" => TimeSpan.FromSeconds(n),
            "m" => TimeSpan.FromMinutes(n),
            _ => TimeSpan.FromHours(n),
        };
    }
}
