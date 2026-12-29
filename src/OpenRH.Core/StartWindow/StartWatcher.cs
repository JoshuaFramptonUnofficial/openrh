using System.Diagnostics;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core.StartWindow;

/// <summary>
/// Shows a small "please wait" window while the loader or the mods keep the game busy at the start: nothing
/// inside the game can be drawn then, and Windows calls it "not responding". Runs on background threads
/// of its own, which end with the process, and never touches the game or Unity.
/// </summary>
internal sealed class StartWatcher
{
    private const int LookEveryMs = 250;

    private readonly string _modsDir;
    private readonly string _cacheDir;
    private readonly string? _gameDir;
    private readonly bool _hasActiveMods;
    private readonly IRhLogger _logger;
    private readonly Action? _beforeWindow;
    private readonly WaitPlan _plan;
    private readonly long _processStartedAt = ProcessStart();
    private volatile WaitText _text = WaitText.For(null);
    private int _failed;

    private StartWatcher(string modsDir, string cacheDir, string? gameDir, bool hasActiveMods, IRhLogger logger, Action? beforeWindow)
    {
        (_modsDir, _cacheDir, _gameDir, _hasActiveMods) = (modsDir, cacheDir, gameDir, hasActiveMods);
        (_logger, _beforeWindow) = (logger, beforeWindow);
        _plan = new WaitPlan(Environment.TickCount64, preparing: gameDir is not null);
    }

    public bool IsOver => _plan.IsOver(Environment.TickCount64);

    /// <summary>Returns at once; all work, also looking into the folders, happens on another thread.</summary>
    /// <param name="gameDataDir">The game's folder in LocalLow, with Mods and WotWMods in it.</param>
    /// <param name="gameDir">The game's own folder, when this is before the loader's work; then <see cref="ModsBegin"/> has to follow.</param>
    /// <param name="beforeWindow">For the developer tool: runs first on the window's thread.</param>
    public static StartWatcher? Begin(string gameDataDir, string? gameDir, bool hasActiveMods, IRhLogger logger, Action? beforeWindow = null)
    {
        try
        {
            var watcher = new StartWatcher(
                Path.Combine(gameDataDir, "Mods"),
                Path.Combine(gameDataDir, "WotWMods", "PackageCache", "v1"),
                gameDir,
                hasActiveMods,
                logger,
                beforeWindow);
            StartThread("OpenRH start watcher", () => watcher.Guard(watcher.Watch));
            return watcher;
        }
        catch (Exception ex)
        {
            logger.Warn($"The please wait window is not available: {ex.Message}");
            return null;
        }
    }

    /// <summary>The loader is done, from here on it is the mods that take the time.</summary>
    public void ModsBegin() => _plan.ModsBegin(Environment.TickCount64);

    /// <summary>The game's main thread has begun a frame.</summary>
    public void Frame() => _plan.Frame(Environment.TickCount64);

    public void SceneLoaded() => _plan.SceneLoaded();

    public void Stop() => _plan.End("game closed");

    private static void StartThread(string name, ThreadStart work) =>
        new Thread(work) { IsBackground = true, Name = name }.Start();

    private void Watch()
    {
        var rebuild = NeedsRebuild();
        var hasMods = UnpackWatch.InstalledArchives(_modsDir).Length > 0;
        var unpackWatch = new UnpackWatch(_modsDir, _cacheDir);
        UnpackProgress? unpacking = null;
        var unpackingSeen = false;
        long? openedAt = null;
        while (!IsOver)
        {
            if (_plan.IsPreparing)
            {
                _plan.GameAnswers(Environment.TickCount64, WaitWindow.GameAnswers());
            }
            else if (!hasMods)
            {
                _plan.End("no mods");
                break;
            }

            try
            {
                unpacking = unpackWatch.Look();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The game is working in these folders; the next look will tell.
            }

            unpackingSeen |= unpacking is not null;
            _text = rebuild && _plan.IsPreparing ? WaitText.Rebuilding : WaitText.For(unpacking);
            if (openedAt is null && _plan.ShouldOpen(Environment.TickCount64, hasMods && (_hasActiveMods || unpackingSeen), rebuild))
            {
                openedAt = Environment.TickCount64;
                StartThread("OpenRH please wait window", () => Guard(ShowWindow));
            }

            Thread.Sleep(LookEveryMs);
        }

        if (openedAt is { } opened)
        {
            _logger.Info(
                $"Please wait window: open for {(Environment.TickCount64 - opened) / 1000} s, closed by: {_plan.EndReason}. " +
                $"The game's code was read anew: {(rebuild ? "yes" : "no")}. A mod was unpacked: {(unpackingSeen ? "yes" : "no")}.");
        }
    }

    private bool NeedsRebuild()
    {
        try
        {
            return _gameDir is not null && RebuildCheck.IsNeeded(_gameDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ShowWindow()
    {
        _beforeWindow?.Invoke();
        new WaitWindow(() => _text, () => Environment.TickCount64 - _processStartedAt, () => IsOver).Run();
    }

    // Nothing here may reach the game, and one line in the log is enough.
    private void Guard(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            _plan.End("error");
            if (Interlocked.Exchange(ref _failed, 1) == 0)
            {
                _logger.Warn($"The please wait window failed, the start goes on without it: {ex}");
            }
        }
    }

    // The player has been waiting since the click, not since OpenRH was loaded.
    private static long ProcessStart()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            var age = (long)(DateTime.Now - process.StartTime).TotalMilliseconds;
            return Environment.TickCount64 - Math.Clamp(age, 0, WaitPlan.LimitMs);
        }
        catch
        {
            return Environment.TickCount64;
        }
    }
}
