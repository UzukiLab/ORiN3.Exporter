using System.Collections.Concurrent;
using UzukiLab.ORiN3.Exporter.Core.Sources;

namespace UzukiLab.ORiN3.Exporter.Core.Tests;

/// <summary>An in-memory ORiN3: records what is created, connected, read and written; values and failures are scripted.</summary>
public sealed class FakeOrin3 : IOrin3Session
{
    public ConcurrentQueue<string> Log { get; } = new();
    public int Wakes;
    public int WakeFailuresLeft;
    public ConcurrentDictionary<string, Func<object?>> Values { get; } = new();   // "Ctrl/Var" → value (may throw)
    public ConcurrentDictionary<string, FakeEvent> Events { get; } = new();        // "Ctrl/Event"
    public ConcurrentQueue<(string Path, string Value)> Writes { get; } = new();
    public int RootsDisposed;

    public Task<IO3Root> WakeAsync(Guid providerId, string version, CancellationToken token)
    {
        Interlocked.Increment(ref Wakes);
        if (Interlocked.Decrement(ref WakeFailuresLeft) >= 0) throw new InvalidOperationException("provider not installed");
        Log.Enqueue($"wake {providerId} {version}");
        return Task.FromResult<IO3Root>(new Root(this));
    }

    private sealed class Root(FakeOrin3 f) : IO3Root
    {
        public Task<IO3Controller> CreateControllerAsync(string name, string typeName, string option, CancellationToken token)
        {
            f.Log.Enqueue($"controller {name} {typeName} {option}");
            return Task.FromResult<IO3Controller>(new Controller(f, name));
        }

        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref f.RootsDisposed);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Controller(FakeOrin3 f, string path) : IO3Controller
    {
        public Task<IO3Controller> CreateControllerAsync(string name, string typeName, string option, CancellationToken token)
        {
            f.Log.Enqueue($"controller {path}/{name} {typeName} {option}");
            return Task.FromResult<IO3Controller>(new Controller(f, $"{path}/{name}"));
        }

        public Task ConnectAsync(CancellationToken token)
        {
            f.Log.Enqueue($"connect {path}");
            return Task.CompletedTask;
        }

        public Task<IO3Variable> CreateVariableAsync(string name, string typeName, string option, string valueType, CancellationToken token)
        {
            f.Log.Enqueue($"variable {path}/{name}");
            return Task.FromResult<IO3Variable>(new Variable(f, $"{path}/{name}"));
        }

        public Task<IO3Event> CreateEventAsync(string name, string typeName, string option, CancellationToken token)
        {
            f.Log.Enqueue($"event {path}/{name}");
            return Task.FromResult<IO3Event>(f.Events.GetOrAdd($"{path}/{name}", _ => new FakeEvent()));
        }
    }

    private sealed class Variable(FakeOrin3 f, string path) : IO3Variable
    {
        public Task<object?> GetValueAsync(CancellationToken token)
            => Task.FromResult(f.Values.TryGetValue(path, out var get) ? get() : null);

        public Task SetValueAsync(string value, CancellationToken token)
        {
            f.Writes.Enqueue((path, value));
            return Task.CompletedTask;
        }
    }
}

public sealed class FakeEvent : IO3Event
{
    private readonly List<Action<IReadOnlyDictionary<string, object?>>> _handlers = [];

    public int Subscribers { get { lock (_handlers) return _handlers.Count; } }

    public IDisposable Subscribe(Action<IReadOnlyDictionary<string, object?>> handler)
    {
        lock (_handlers) _handlers.Add(handler);
        return new Unsub(() => { lock (_handlers) _handlers.Remove(handler); });
    }

    public void Raise(IReadOnlyDictionary<string, object?> n)
    {
        Action<IReadOnlyDictionary<string, object?>>[] hs;
        lock (_handlers) hs = _handlers.ToArray();
        foreach (var h in hs) h(n);
    }

    private sealed class Unsub(Action a) : IDisposable
    {
        public void Dispose() => a();
    }
}
