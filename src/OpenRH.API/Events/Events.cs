namespace OpenRH.API.Events;

public interface IRhEventBus
{
    IDisposable Subscribe<TEvent>(Action<TEvent> handler);
    void Publish<TEvent>(TEvent payload);
}

/// <summary>
/// Thread-safe, exception-isolated event bus so a failing subscriber never blocks other mods.
/// </summary>
public sealed class RhEventBus : IRhEventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();
    private readonly Action<string>? _onHandlerError;

    public RhEventBus(Action<string>? onHandlerError = null)
    {
        _onHandlerError = onHandlerError;
    }

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var key = typeof(TEvent);

        lock (_gate)
        {
            if (!_handlers.TryGetValue(key, out var list))
            {
                list = new List<Delegate>();
                _handlers[key] = list;
            }

            list.Add(handler);
        }

        return new Subscription(() => Unsubscribe(key, handler));
    }

    public void Publish<TEvent>(TEvent payload)
    {
        Delegate[] snapshot;
        lock (_gate)
        {
            if (!_handlers.TryGetValue(typeof(TEvent), out var list) || list.Count == 0)
            {
                return;
            }

            snapshot = list.ToArray();
        }

        foreach (var raw in snapshot)
        {
            if (raw is not Action<TEvent> typed)
            {
                continue;
            }

            try
            {
                typed(payload);
            }
            catch (Exception ex)
            {
                _onHandlerError?.Invoke($"Event subscriber for {typeof(TEvent).Name} threw {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    private void Unsubscribe(Type key, Delegate handler)
    {
        lock (_gate)
        {
            if (_handlers.TryGetValue(key, out var list))
            {
                list.Remove(handler);
            }
        }
    }

    private sealed class Subscription : IDisposable
    {
        private Action? _dispose;

        public Subscription(Action dispose) => _dispose = dispose;

        public void Dispose()
        {
            var action = Interlocked.Exchange(ref _dispose, null);
            action?.Invoke();
        }
    }
}

// Core game lifecycle events emitted by OpenRH.Core.
public sealed record GameReadyEvent(long? SteamBuildId, string? UnityVersion);
public sealed record SceneLoadedEvent(int BuildIndex, string SceneName);
public sealed record SceneUnloadedEvent(int BuildIndex, string SceneName);
public sealed record TripodRiseFinishedEvent(object? TripodController, object? RiseManager);
public sealed record UberpodConvertedEvent(object? TripodController, object? Switcher);
public sealed record ProbeBuiltEvent(object? ProbeLogic, object? RigBinder);
