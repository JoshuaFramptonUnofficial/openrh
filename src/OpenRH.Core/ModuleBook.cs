using System.Diagnostics;
using System.Reflection;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;

namespace OpenRH.Core;

/// <summary>What one module has used in this frame and the last seconds.</summary>
internal sealed class ModuleMeter
{
    private long _sum;
    private long _worst;
    private int _frames;
    internal long Ticks;

    public ModuleMeter(string moduleId) => ModuleId = moduleId;

    public string ModuleId { get; }
    public ModuleTime? Last { get; private set; }

    /// <summary>Set when the module could not start: what it had already subscribed to stays silent.</summary>
    public bool IsOff { get; set; }

    internal void EndFrame(bool endOfWindow)
    {
        _sum += Ticks;
        _worst = Math.Max(_worst, Ticks);
        _frames++;
        Ticks = 0;
        if (endOfWindow)
        {
            Last = new ModuleTime(Ms(_sum) / _frames, Ms(_worst));
            (_sum, _worst, _frames) = (0, 0, 0);
        }
    }

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}

/// <summary>
/// Books time and errors to the module whose code runs, wherever it runs: in a callback, an event or a timer.
/// Time inside another module's code counts for that one only. Does not allocate while a frame runs.
/// </summary>
internal sealed class ModuleBook
{
    private static readonly long Window = Stopwatch.Frequency * 5;

    private readonly object _gate = new();
    private readonly Dictionary<Assembly, string> _owners = new();
    private readonly Dictionary<string, ModuleMeter> _meters = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<long> _now;
    private readonly int _thread = Environment.CurrentManagedThreadId;
    private (Assembly Assembly, ModuleMeter Meter)? _starting;
    private ModuleMeter? _current;
    private long _since;
    private long _windowEnds;

    public ModuleBook(Func<long>? now = null)
    {
        _now = now ?? Stopwatch.GetTimestamp;
        _windowEnds = _now() + Window;
    }

    /// <summary>An assembly with several modules counts for the first, except for what each sets up while it starts.</summary>
    public void Register(Assembly assembly, string moduleId)
    {
        lock (_gate)
        {
            _owners.TryAdd(assembly, moduleId);
        }
    }

    public void BeginStart(Assembly assembly, string moduleId)
    {
        var meter = Of(moduleId);
        lock (_gate)
        {
            _owners.TryAdd(assembly, moduleId);
            _starting = (assembly, meter);
        }
    }

    /// <summary>After a failed start, everything the module had set up stays silent.</summary>
    public void EndStart(bool failed)
    {
        lock (_gate)
        {
            if (failed && _starting is var (assembly, meter))
            {
                meter.IsOff = true;
                if (_owners.TryGetValue(assembly, out var owner) && owner == meter.ModuleId)
                {
                    _owners.Remove(assembly);
                }
            }

            _starting = null;
        }
    }

    public ModuleMeter Of(string moduleId)
    {
        lock (_gate)
        {
            if (!_meters.TryGetValue(moduleId, out var meter))
            {
                _meters[moduleId] = meter = new ModuleMeter(moduleId);
            }

            return meter;
        }
    }

    /// <summary>The module that wrote the code, also when it is a mod that uses the loader directly.</summary>
    public ModuleMeter Of(Delegate code)
    {
        Assembly assembly;
        try
        {
            assembly = code.Method.Module.Assembly;
        }
        catch
        {
            return Of("unknown");
        }

        string? owner;
        lock (_gate)
        {
            if (_starting is var (startingAssembly, starting) && startingAssembly == assembly)
            {
                return starting;
            }

            _owners.TryGetValue(assembly, out owner);
        }

        return Of(owner ?? assembly.GetName().Name ?? "unknown");
    }

    public ModuleTime? TimeOf(string moduleId)
    {
        lock (_gate)
        {
            return _meters.TryGetValue(moduleId, out var meter) ? meter.Last : null;
        }
    }

    /// <summary>Give the result to <see cref="Leave"/>, also when the code failed.</summary>
    public ModuleMeter? Enter(ModuleMeter meter)
    {
        if (Environment.CurrentManagedThreadId != _thread)
        {
            return null;
        }

        var now = _now();
        if (_current is not null)
        {
            _current.Ticks += now - _since;
        }

        var before = _current;
        (_current, _since) = (meter, now);
        return before;
    }

    public void Leave(ModuleMeter? before)
    {
        if (Environment.CurrentManagedThreadId != _thread || _current is null)
        {
            return;
        }

        var now = _now();
        _current.Ticks += now - _since;
        (_current, _since) = (before, now);
    }

    /// <summary>Call once per frame, before the first module runs.</summary>
    public void EndFrame()
    {
        var now = _now();
        var endOfWindow = now >= _windowEnds;
        if (endOfWindow)
        {
            _windowEnds = now + Window;
        }

        lock (_gate)
        {
            foreach (var meter in _meters.Values)
            {
                meter.EndFrame(endOfWindow);
            }
        }
    }
}

/// <summary>
/// One piece of a module's code that OpenRH calls again and again. Logs its first error in full, and switches it off
/// after several in a row, so a broken part of one mod neither fills the log nor slows the game.
/// </summary>
internal sealed class GuardedCode
{
    private const int MaxErrorsInARow = 5;

    private readonly string _name;
    private readonly ModuleBook _book;
    private readonly ModuleMeter _meter;
    private readonly IRhLogger _logger;
    private int _errorsInARow;
    private bool _firstErrorLogged;
    private bool _isOff;

    public GuardedCode(string name, ModuleBook book, ModuleMeter meter, IRhLogger logger) =>
        (_name, _book, _meter, _logger) = (name, book, meter, logger);

    public bool IsOff => _isOff || _meter.IsOff;

    public void Run(Action action)
    {
        if (IsOff)
        {
            return;
        }

        var before = _book.Enter(_meter);
        try
        {
            action();
            _errorsInARow = 0;
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
        finally
        {
            _book.Leave(before);
        }
    }

    public void Run<T>(Action<T> action, T argument)
    {
        if (IsOff)
        {
            return;
        }

        var before = _book.Enter(_meter);
        try
        {
            action(argument);
            _errorsInARow = 0;
        }
        catch (Exception ex)
        {
            Failed(ex);
        }
        finally
        {
            _book.Leave(before);
        }
    }

    private void Failed(Exception ex)
    {
        _errorsInARow++;
        if (!_firstErrorLogged)
        {
            _firstErrorLogged = true;
            _logger.Warn($"{_name} threw: {ex}");
        }

        if (_errorsInARow >= MaxErrorsInARow)
        {
            _isOff = true;
            _logger.Error($"{_name} failed {_errorsInARow} times in a row and is off until the game restarts: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

/// <summary>The event bus of the running game: like <see cref="RhEventBus"/>, with every listener booked to its module.</summary>
internal sealed class ModuleEventBus : IRhEventBus
{
    private readonly RhEventBus _bus;
    private readonly ModuleBook _book;
    private readonly IRhLogger _logger;

    public ModuleEventBus(ModuleBook book, IRhLogger logger)
    {
        _bus = new RhEventBus(logger.Error);
        _book = book;
        _logger = logger;
    }

    public IDisposable Subscribe<TEvent>(Action<TEvent> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var meter = _book.Of(handler);
        var code = new GuardedCode($"{meter.ModuleId}, on {typeof(TEvent).Name},", _book, meter, _logger);
        return _bus.Subscribe<TEvent>(payload => code.Run(handler, payload));
    }

    public void Publish<TEvent>(TEvent payload) => _bus.Publish(payload);

    public bool HasSubscribers<TEvent>() => _bus.HasSubscribers<TEvent>();
}
