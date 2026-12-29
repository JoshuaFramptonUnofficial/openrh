namespace OpenRH.API.Events;

/// <summary>Tells mods what happens in the game, and lets mods tell each other. An error in one subscriber does not stop the others.</summary>
public interface IRhEventBus
{
    /// <summary>Runs <paramref name="handler"/> each time an event of this type comes. Dispose the result to stop.</summary>
    IDisposable Subscribe<TEvent>(Action<TEvent> handler);

    /// <summary>Sends an event to everyone who subscribed to its type. The type may be your mod's own.</summary>
    void Publish<TEvent>(TEvent payload);

    /// <summary>True when somebody subscribed to this type. Ask before you build an event that is a lot of work.</summary>
    bool HasSubscribers<TEvent>() => true;
}

/// <summary>
/// Thread-safe, exception-isolated event bus so a failing subscriber never blocks other mods.
/// </summary>
public sealed class RhEventBus : IRhEventBus
{
    private readonly object _gate = new();
    private readonly Dictionary<Type, List<Delegate>> _handlers = new();
    private readonly Action<string>? _onHandlerError;

    /// <summary>Creates a bus. For OpenRH itself; a mod does not need it.</summary>
    public RhEventBus(Action<string>? onHandlerError = null)
    {
        _onHandlerError = onHandlerError;
    }

    /// <inheritdoc/>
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

    /// <inheritdoc/>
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

    /// <inheritdoc/>
    public bool HasSubscribers<TEvent>()
    {
        lock (_gate)
        {
            return _handlers.TryGetValue(typeof(TEvent), out var list) && list.Count > 0;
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
/// <summary>OpenRH has started all modules. Comes once per start of the game.</summary>
/// <param name="SteamBuildId">The installed Steam build, or null when it is unknown.</param>
/// <param name="UnityVersion">The Unity version of the game.</param>
public sealed record GameReadyEvent(long? SteamBuildId, string? UnityVersion);

/// <summary>A scene has finished loading.</summary>
/// <param name="BuildIndex">The scene's number in the game.</param>
/// <param name="SceneName">Its name, such as <c>MainMenu</c>.</param>
public sealed record SceneLoadedEvent(int BuildIndex, string SceneName);

/// <summary>A scene was removed.</summary>
/// <param name="BuildIndex">The scene's number in the game.</param>
/// <param name="SceneName">Its name.</param>
public sealed record SceneUnloadedEvent(int BuildIndex, string SceneName);

/// <summary>A tripod has finished coming out of the ground and its AI takes over.</summary>
/// <param name="TripodController">The game's <c>TripodAIController</c> of that tripod.</param>
/// <param name="RiseManager">The game's <c>TripodRiseManager</c> of that tripod.</param>
public sealed record TripodRiseFinishedEvent(object? TripodController, object? RiseManager);

/// <summary>A tripod turns into an Uberpod.</summary>
/// <param name="TripodController">The game's <c>TripodAIController</c> of that tripod.</param>
/// <param name="Switcher">The game's <c>UberPodSwitcher</c> of that tripod.</param>
public sealed record UberpodConvertedEvent(object? TripodController, object? Switcher);

/// <summary>The snake-like body of a probe was built.</summary>
/// <param name="ProbeLogic">The game's <c>ProbeSnakeAgent</c> of that probe.</param>
/// <param name="RigBinder">Always null: the game has no such object. Use <paramref name="ProbeLogic"/>.</param>
public sealed record ProbeBuiltEvent(object? ProbeLogic, object? RigBinder);
