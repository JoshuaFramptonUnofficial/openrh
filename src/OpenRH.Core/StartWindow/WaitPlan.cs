namespace OpenRH.Core.StartWindow;

/// <summary>
/// Decides when the "please wait" window opens and closes. The game's main thread reports its frames
/// and scenes; the window's threads ask. Times are in milliseconds of any steadily rising clock.
/// </summary>
internal sealed class WaitPlan
{
    /// <summary>So long without a frame before the window opens, so a quick start never flashes one.</summary>
    internal const long QuietMs = 2_000;

    /// <summary>Safety net: whatever happens, the window is gone after this.</summary>
    internal const long LimitMs = 600_000;

    /// <summary>The same for the rebuild that comes before the mods; it took 150 s on a fast PC.</summary>
    internal const long PrepareLimitMs = 1_800_000;

    /// <summary>So long with a working game window before the mods' turn: the loader has given up and the game runs without it.</summary>
    internal const long RunsWithoutUsMs = 10_000;

    // The first frame of the first scene can take another 20 s, and its Update comes before that work.
    // Only the second Update proves that a frame is finished.
    private const int FramesAfterScene = 2;

    // In case the scene event never comes: frames that keep coming mean that the game runs.
    private const int FramesWithoutScene = 60;

    private long _startedAt;
    private long _lastSignOfLife;
    private long? _gameAnswersSince;
    private volatile bool _preparing;
    private int _frames;
    private volatile bool _sceneLoaded;
    private volatile string? _endReason;

    /// <param name="preparing">The loader is still at work; <see cref="ModsBegin"/> tells when it is done.</param>
    public WaitPlan(long now, bool preparing = false) => (_startedAt, _lastSignOfLife, _preparing) = (now, now, preparing);

    /// <summary>Before the mods' turn: the loader starts, and may read the game's code anew.</summary>
    public bool IsPreparing => _preparing;

    /// <summary>Why the wait is over, or null while it is not.</summary>
    public string? EndReason => _endReason;

    public bool IsOver(long now)
    {
        if (now - Interlocked.Read(ref _startedAt) >= (_preparing ? PrepareLimitMs : LimitMs))
        {
            End("time limit");
        }

        return _endReason is not null;
    }

    /// <param name="hasWork">Whether mods are switched on or being unpacked; without them the wait has another cause.</param>
    /// <param name="rebuild">The game's code is read anew: that takes minutes for certain, so there is nothing to wait for.</param>
    public bool ShouldOpen(long now, bool hasWork, bool rebuild = false) =>
        !IsOver(now) && ((rebuild && _preparing) || (hasWork && now - Interlocked.Read(ref _lastSignOfLife) >= QuietMs));

    /// <summary>The loader is done and the mods come next.</summary>
    public void ModsBegin(long now)
    {
        Interlocked.Exchange(ref _startedAt, now);
        _preparing = false;
    }

    /// <summary>Whether the game has a window that answers. While the loader works it cannot have one.</summary>
    public void GameAnswers(long now, bool answers)
    {
        if (!_preparing || !answers)
        {
            _gameAnswersSince = null;
        }
        else if (now - (_gameAnswersSince ??= now) >= RunsWithoutUsMs)
        {
            End("the game runs without mods");
        }
    }

    public void Frame(long now)
    {
        if (_endReason is not null)
        {
            return;
        }

        Interlocked.Exchange(ref _lastSignOfLife, now);
        if (++_frames >= (_sceneLoaded ? FramesAfterScene : FramesWithoutScene))
        {
            End("first frame");
        }
    }

    public void SceneLoaded()
    {
        if (!_sceneLoaded)
        {
            _frames = 0;
            _sceneLoaded = true;
        }
    }

    public void End(string reason) => _endReason ??= reason;
}
