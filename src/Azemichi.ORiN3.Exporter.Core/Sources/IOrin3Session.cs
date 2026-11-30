namespace Azemichi.ORiN3.Exporter.Core.Sources;

// The few ORiN3 operations the exporter needs. The real implementation (Message.Client.ORiN3.*) lives in the host;
// tests use a fake, so everything above this line runs without ORiN3.

public interface IOrin3Session
{
    /// <summary>Wakes the provider up through the Remote Engine and attaches to its root object.</summary>
    Task<IO3Root> WakeAsync(Guid providerId, string version, CancellationToken token);
}

public interface IO3Parent
{
    Task<IO3Controller> CreateControllerAsync(string name, string typeName, string option, CancellationToken token);
}

public interface IO3Root : IO3Parent, IAsyncDisposable;

public interface IO3Controller : IO3Parent
{
    Task ConnectAsync(CancellationToken token);
    /// <param name="valueType">One of <see cref="Configuration.VariableValueTypes.All"/>; writes use "string".</param>
    Task<IO3Variable> CreateVariableAsync(string name, string typeName, string option, string valueType, CancellationToken token);
    Task<IO3Event> CreateEventAsync(string name, string typeName, string option, CancellationToken token);
}

public interface IO3Variable
{
    Task<object?> GetValueAsync(CancellationToken token);
    Task SetValueAsync(string value, CancellationToken token);
}

public interface IO3Event
{
    IDisposable Subscribe(Action<IReadOnlyDictionary<string, object?>> handler);
}
