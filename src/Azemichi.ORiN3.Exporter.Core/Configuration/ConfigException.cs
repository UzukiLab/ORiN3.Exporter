namespace Azemichi.ORiN3.Exporter.Core.Configuration;

/// <summary>The configuration has problems; <see cref="Errors"/> lists every one as "path: message".</summary>
public sealed class ConfigException(IReadOnlyList<string> errors)
    : Exception("Invalid configuration:\n" + string.Join("\n", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}
