using System.Diagnostics;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core;

/// <summary>Delays saves until a module's settings have been left alone for a moment. Main thread only.</summary>
internal sealed class SaveDebouncer
{
    internal const long DelayMs = 1000;

    private readonly Action<string> _save;
    private readonly IRhLogger? _logger;
    private readonly Func<long> _nowMs;
    private readonly Dictionary<string, long> _due = new(StringComparer.OrdinalIgnoreCase);

    public SaveDebouncer(Action<string> save, IRhLogger? logger = null, Func<long>? nowMs = null)
    {
        _save = save;
        _logger = logger;
        _nowMs = nowMs ?? (() => Stopwatch.GetTimestamp() / (Stopwatch.Frequency / 1000));
    }

    public void Request(string moduleId) => _due[moduleId] = _nowMs() + DelayMs;

    public void Forget(string moduleId) => _due.Remove(moduleId);

    public void FlushDue()
    {
        if (_due.Count == 0)
        {
            return;
        }

        var now = _nowMs();
        string? next;
        do
        {
            next = null;
            foreach (var (moduleId, due) in _due)
            {
                if (due <= now)
                {
                    next = moduleId;
                    break;
                }
            }

            if (next is not null)
            {
                Flush(next);
            }
        }
        while (next is not null);
    }

    public void FlushAll()
    {
        foreach (var moduleId in _due.Keys.ToArray())
        {
            Flush(moduleId);
        }
    }

    private void Flush(string moduleId)
    {
        _due.Remove(moduleId);
        try
        {
            _save(moduleId);
        }
        catch (Exception ex)
        {
            _logger?.Warn($"Could not save the settings of '{moduleId}': {ex.Message}");
        }
    }
}
