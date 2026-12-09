using UzukiLab.ORiN3.Exporter.Core.Sources;
using Design.ORiN3.Provider.Core.V1.Telemetry;
using Design.ORiN3.Provider.V1;
using Grpc.Net.Client;
using Message.Client.ORiN3.Provider.V1;
using Message.Client.ORiN3.RemoteEngine.V1;

namespace UzukiLab.ORiN3.Exporter;

/// <summary>
/// <see cref="IOrin3Session"/> over the ORiN3 client libraries: wake the provider through the Remote Engine, attach
/// to its root object, and wrap the few calls the exporter needs. Each <see cref="WakeAsync"/> starts a provider
/// process of its own; disposing the returned root shuts it down again.
/// </summary>
internal sealed class Orin3Session(Uri remoteEngine, uint attachTimeoutMs = 90000) : IOrin3Session
{
    public async Task<IO3Root> WakeAsync(Guid providerId, string version, CancellationToken token)
    {
        var reChannel = GrpcChannel.ForAddress(remoteEngine);
        Design.ORiN3.RemoteEngine.V1.IRemoteEngine? engine = null;
        GrpcChannel? channel = null;
        Guid? process = null;
        try
        {
            engine = await RemoteEngine.AttachAsync(reChannel, 30000u, token).ConfigureAwait(false);
            var wake = await engine.WakeupProviderAsync(providerId.ToString().ToUpperInvariant(), version, threadSafeMode: false,
                new[] { new ProviderEndpoint(0, "127.0.0.1", 0, Array.Empty<byte>()) },
                ORiN3LogLevel.Information,
                new TelemetryOption(true, Array.Empty<ITelemetryEndpoint>(), new Dictionary<string, string>()),
                new Dictionary<string, string>(), token).ConfigureAwait(false);
            process = wake.Id;
            channel = GrpcChannel.ForAddress(wake.ProviderInformation.EndPoints.First().Uri);
            var root = await ORiN3RootObject.AttachAsync(channel, attachTimeoutMs, token).ConfigureAwait(false);
            return new Root(root, channel, engine, reChannel, wake.Id);
        }
        catch
        {
            channel?.Dispose();
            if (engine is not null)
            {
                if (process is Guid id) { try { await engine.TerminateProviderAsync(id, CancellationToken.None).ConfigureAwait(false); } catch { /* best effort */ } }
                ((IDisposable)engine).Dispose();
            }
            reChannel.Dispose();
            throw;
        }
    }

    private sealed class Root(IRootObject root, GrpcChannel channel, Design.ORiN3.RemoteEngine.V1.IRemoteEngine engine, GrpcChannel reChannel, Guid process)
        : IO3Root
    {
        public async Task<IO3Controller> CreateControllerAsync(string name, string typeName, string option, CancellationToken token)
            => new Controller(await root.CreateControllerAsync(name, typeName, option, token).ConfigureAwait(false));

        public async ValueTask DisposeAsync()
        {
            try { await root.ShutdownAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* the process may already be gone */ }
            root.Dispose();
            channel.Dispose();
            try { await engine.TerminateProviderAsync(process, CancellationToken.None).ConfigureAwait(false); } catch { /* already ended by ShutdownAsync */ }
            ((IDisposable)engine).Dispose();
            reChannel.Dispose();
        }
    }

    private sealed class Controller(IController controller) : IO3Controller
    {
        public async Task<IO3Controller> CreateControllerAsync(string name, string typeName, string option, CancellationToken token)
            => new Controller(await controller.CreateControllerAsync(name, typeName, option, token).ConfigureAwait(false));

        public Task ConnectAsync(CancellationToken token) => controller.ConnectAsync(token);

        public async Task<IO3Variable> CreateVariableAsync(string name, string typeName, string option, string valueType, CancellationToken token)
            => valueType switch
            {
                "string" => await Make<string>(name, typeName, option, token).ConfigureAwait(false),
                "double" => await Make<double?>(name, typeName, option, token).ConfigureAwait(false),
                "float" => await Make<float?>(name, typeName, option, token).ConfigureAwait(false),
                "int" => await Make<int?>(name, typeName, option, token).ConfigureAwait(false),
                "long" => await Make<long?>(name, typeName, option, token).ConfigureAwait(false),
                "bool" => await Make<bool>(name, typeName, option, token).ConfigureAwait(false),
                "datetime" => await Make<DateTime?>(name, typeName, option, token).ConfigureAwait(false),
                _ => await Make<object>(name, typeName, option, token).ConfigureAwait(false),
            };

        // ORiN3 compares T with the provider's variable class, so T must be exactly the declared value type.
        private async Task<IO3Variable> Make<T>(string name, string typeName, string option, CancellationToken token)
            => new Variable<T>(await controller.CreateVariableAsync<T>(name, typeName, option, token).ConfigureAwait(false));

        public async Task<IO3Event> CreateEventAsync(string name, string typeName, string option, CancellationToken token)
            => new Event(await controller.CreateEventAsync(name, typeName, option, token).ConfigureAwait(false));
    }

    private sealed class Variable<T>(IVariable<T> variable) : IO3Variable
    {
        public async Task<object?> GetValueAsync(CancellationToken token) => await variable.GetValueAsync(token).ConfigureAwait(false);

        public Task SetValueAsync(string value, CancellationToken token)
            => variable is IVariable<string> s ? s.SetValueAsync(value, token) : throw new InvalidOperationException("only string variables are written");
    }

    private sealed class Event(IEvent ev) : IO3Event
    {
        public IDisposable Subscribe(Action<IReadOnlyDictionary<string, object?>> handler)
        {
            var id = ev.Subscribe(n => handler(n.ToDictionary(kv => kv.Key, kv => (object?)kv.Value)));
            return new Unsubscriber(ev, id);
        }

        private sealed class Unsubscriber(IEvent ev, int id) : IDisposable
        {
            private int _done;
            public void Dispose()
            {
                if (Interlocked.Exchange(ref _done, 1) == 0) { try { ev.Unsubscribe(id); } catch { /* the provider may be gone */ } }
            }
        }
    }
}
