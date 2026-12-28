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

    // The first frame of the first scene can take another 20 s, and its Update comes before that work.
    // Only the second Update proves that a frame is finished.
    private const int FramesAfterScene = 2;

    // In case the scene event never comes: frames that keep coming mean that the game runs.
    private const int FramesWithoutScene = 60;

    private readonly long _startedAt;
    private long _lastSignOfLife;
    private int _frames;
    private volatile bool _sceneLoaded;
    private volatile string? _endReason;

    public WaitPlan(long now) => _startedAt = _lastSignOfLife = now;

    /// <summary>Why the wait is over, or null while it is not.</summary>
    public string? EndReason => _endReason;

    public bool IsOver(long now)
    {
        if (now - _startedAt >= LimitMs)
        {
            End("time limit");
        }

        return _endReason is not null;
    }

    /// <param name="hasWork">Whether mods are switched on or being unpacked; without them the wait has another cause.</param>
    public bool ShouldOpen(long now, bool hasWork) =>
        hasWork && !IsOver(now) && now - Interlocked.Read(ref _lastSignOfLife) >= QuietMs;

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
