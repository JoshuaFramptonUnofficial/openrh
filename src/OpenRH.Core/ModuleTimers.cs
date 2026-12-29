using System.Collections.Concurrent;
using OpenRH.API.Diagnostics;
using OpenRH.API.Toolbox;

namespace OpenRH.Core;

/// <summary>
/// Runs the timers of all modules, on the main thread. They may be started from any thread. Time only goes on
/// while the game does, and a long frame counts as a short one, so nothing piles up behind a loading screen.
/// </summary>
internal sealed class ModuleTimers : IRhTimers
{
    internal const double LongestFrame = 0.25;

    private readonly ModuleBook _book;
    private readonly IRhLogger _logger;
    private readonly ConcurrentQueue<Timer> _new = new();
    private readonly List<Timer> _timers = new();
    private double _now;

    public ModuleTimers(ModuleBook book, IRhLogger logger) => (_book, _logger) = (book, logger);

    internal int Count => _timers.Count + _new.Count;

    public IDisposable In(double seconds, Action action, bool untilWorldLeft = false) => Add(seconds, null, action, untilWorldLeft);

    public IDisposable Every(double seconds, Action action, bool untilWorldLeft = false) =>
        Add(seconds, double.IsFinite(seconds) ? Math.Max(0, seconds) : 0, action, untilWorldLeft);

    public IDisposable NextFrame(Action action) => Add(0, null, action, false);

    public void Frame(double seconds, bool isPaused)
    {
        // Those started from here on wait for the next frame, or one that starts itself again would never end.
        for (var waiting = _new.Count; waiting > 0 && _new.TryDequeue(out var timer); waiting--)
        {
            timer.Due += _now;
            _timers.Add(timer);
        }

        if (!isPaused)
        {
            _now += Math.Clamp(seconds, 0, LongestFrame);
        }

        var count = _timers.Count;
        for (var i = 0; i < count; i++)
        {
            var timer = _timers[i];
            if (timer.IsOver || timer.Due > _now || (isPaused && timer.Period is not null))
            {
                continue;
            }

            if (timer.Period is { } period)
            {
                timer.Due = Math.Max(timer.Due + period, _now);
            }
            else
            {
                timer.Dispose();
            }

            timer.Run();
        }

        _timers.RemoveAll(static t => t.IsOver);
    }

    public void WorldLeft()
    {
        foreach (var timer in _timers.Concat(_new))
        {
            if (timer.UntilWorldLeft)
            {
                timer.Dispose();
            }
        }
    }

    private IDisposable Add(double seconds, double? period, Action action, bool untilWorldLeft)
    {
        ArgumentNullException.ThrowIfNull(action);
        var meter = _book.Of(action);
        var code = new GuardedCode($"{meter.ModuleId}, a timer,", _book, meter, _logger);
        var timer = new Timer(action, code, double.IsFinite(seconds) ? Math.Max(0, seconds) : 0, period, untilWorldLeft);
        _new.Enqueue(timer);
        return timer;
    }

    private sealed class Timer : IDisposable
    {
        private readonly Action _action;
        private readonly GuardedCode _code;
        private volatile bool _over;

        public Timer(Action action, GuardedCode code, double due, double? period, bool untilWorldLeft) =>
            (_action, _code, Due, Period, UntilWorldLeft) = (action, code, due, period, untilWorldLeft);

        /// <summary>Seconds from now while it waits in the queue, afterwards the time on the timers' own clock.</summary>
        public double Due { get; set; }
        public double? Period { get; }
        public bool UntilWorldLeft { get; }
        public bool IsOver => _over || _code.IsOff;
        public void Run() => _code.Run(_action);
        public void Dispose() => _over = true;
    }
}
