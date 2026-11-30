using System.Text.Json.Nodes;

namespace Azemichi.ORiN3.Exporter.Core.Values;

/// <summary>
/// Keeps the latest full state of a device that reports only what changed (Bambu Lab printers send a full report
/// after "pushall", then deltas). Objects merge member by member; arrays, values and nulls replace.
/// </summary>
public static class StateMerger
{
    public static void Merge(JsonObject state, JsonObject delta)
    {
        foreach (var (key, value) in delta)
        {
            if (value is JsonObject d && state[key] is JsonObject s) Merge(s, d);
            else state[key] = value?.DeepClone();
        }
    }
}
