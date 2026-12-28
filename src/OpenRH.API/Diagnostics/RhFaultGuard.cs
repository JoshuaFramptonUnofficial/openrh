namespace OpenRH.API.Diagnostics;

/// <summary>
/// Runtime circuit breaker for tight per-frame / per-tick hooks (inspired by Ztmy Loader's
/// per-subsystem self-disabling fault isolation). Trips after consecutive failures so one
/// misbehaving feature disables itself cleanly without spamming logs or harming other mods.
/// </summary>
public sealed class RhFaultGuard
{
    private readonly string _featureName;
    private readonly int _maxConsecutiveErrors;
    private readonly Action<string>? _onTrip;
    private int _consecutiveErrors;
    private bool _tripped;

    /// <summary>Creates a guard. <paramref name="onTrip"/> gets one line for the log when it gives up.</summary>
    public RhFaultGuard(string featureName, int maxConsecutiveErrors = 5, Action<string>? onTrip = null)
    {
        _featureName = featureName;
        _maxConsecutiveErrors = Math.Max(1, maxConsecutiveErrors);
        _onTrip = onTrip;
    }

    /// <summary>True once it has given up.</summary>
    public bool IsTripped => _tripped;

    /// <summary>How many errors came in a row so far.</summary>
    public int ConsecutiveErrors => _consecutiveErrors;

    /// <summary>Runs the action and catches its errors. False when it failed or the guard has given up.</summary>
    public bool Run(Action action)
    {
        if (_tripped)
        {
            return false;
        }

        try
        {
            action();
            _consecutiveErrors = 0;
            return true;
        }
        catch (Exception ex)
        {
            _consecutiveErrors++;
            if (_consecutiveErrors >= _maxConsecutiveErrors)
            {
                _tripped = true;
                try
                {
                    _onTrip?.Invoke(
                        $"[FaultGuard] Feature '{_featureName}' tripped after {_consecutiveErrors} consecutive errors and disabled itself: {ex.GetType().Name}: {ex.Message}");
                }
                catch
                {
                    // A failing callback must not escape into the game method being guarded.
                }
            }
            return false;
        }
    }

    /// <summary>Starts again from zero.</summary>
    public void Reset()
    {
        _consecutiveErrors = 0;
        _tripped = false;
    }
}
