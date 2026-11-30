using System.Globalization;

namespace Azemichi.ORiN3.Exporter.Core.Metrics;

/// <summary>Writes the Prometheus text exposition format (version 0.0.4).</summary>
public static class PrometheusWriter
{
    public const string ContentType = "text/plain; version=0.0.4; charset=utf-8";

    public static void Write(TextWriter writer, IReadOnlyList<MetricFamily> families)
    {
        foreach (var f in families)
        {
            writer.Write("# HELP ");
            writer.Write(f.Name);
            if (f.Help.Length > 0)
            {
                writer.Write(' ');
                writer.Write(f.Help.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal));
            }
            writer.WriteLine();
            writer.Write("# TYPE ");
            writer.Write(f.Name);
            writer.WriteLine(f.Type == MetricType.Counter ? " counter" : " gauge");
            foreach (var s in f.Samples)
            {
                writer.Write(f.Name);
                writer.Write(s.Labels.ToString());
                writer.Write(' ');
                writer.WriteLine(Format(s.Value));
            }
        }
    }

    public static string Format(double v) => v switch
    {
        double.PositiveInfinity => "+Inf",
        double.NegativeInfinity => "-Inf",
        _ when double.IsNaN(v) => "NaN",
        _ => v.ToString("R", CultureInfo.InvariantCulture),
    };
}
