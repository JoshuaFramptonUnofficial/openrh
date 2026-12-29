using System.Text;
using System.Text.Json;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core;

/// <summary>A module as it is remembered from one start to the next.</summary>
internal sealed record NotedModule(string Id, string Name, string? Sha256)
{
    public bool IsOwn => Id.StartsWith("openrh.", StringComparison.OrdinalIgnoreCase);
}

/// <summary>What a start of the game ran with. Kept until the game closes normally.</summary>
internal sealed record NotedStart(string StartedAtUtc, IReadOnlyList<NotedModule> Modules, IReadOnlyList<string> DataMods, bool ReachedMenu, int FailedStarts);

/// <summary>The content of <c>OpenRH/start-notes.json</c>.</summary>
internal sealed record NotedStarts
{
    public int SchemaVersion { get; init; } = 1;

    /// <summary>The start that is running, or that ended without closing normally.</summary>
    public NotedStart? Running { get; init; }

    /// <summary>The hash of each module at the last time the game closed normally with it.</summary>
    public Dictionary<string, string?> GoodModules { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The hash of each module the player kept on when asked. No question about it again, but it can still be left out.</summary>
    public Dictionary<string, string?> TrustedModules { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> GoodDataMods { get; init; } = new();
}

/// <summary>
/// Notes at every start which modules run, and crosses the note off when the game closes normally. If the note is still
/// there at the next start, whatever is new since the last normal end is a suspect. Only a suspect: a power cut looks the same.
/// </summary>
internal sealed class StartNotes
{
    internal const int FailedStartsAllowed = 2;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly string _path;
    private readonly IRhLogger _logger;
    private NotedStarts _notes;

    public StartNotes(string openRhRoot, IRhLogger logger)
    {
        _path = Path.Combine(openRhRoot, "start-notes.json");
        _logger = logger;
        _notes = Read();
    }

    /// <summary>What to ask the player about, or null.</summary>
    public CrashSuspicion? Suspicion { get; private set; }

    /// <summary>
    /// Call with every module that would run now, before the first one starts. Returns those that must not:
    /// the new ones, when the game did not reach the menu twice in a row.
    /// </summary>
    public IReadOnlyList<NotedModule> Begin(string startedAtUtc, IReadOnlyList<NotedModule> modules, IReadOnlyList<string> dataMods, bool mayAsk)
    {
        var leftOut = new List<NotedModule>();
        var failedStarts = 0;
        if (_notes.Running is { } last)
        {
            failedStarts = last.ReachedMenu ? 0 : last.FailedStarts + 1;

            // One that was removed or replaced since then is not worth a question.
            var suspects = last.Modules.Where(m => !m.IsOwn && !IsIn(_notes.GoodModules, m) && modules.Contains(m)).ToList();
            var toAsk = suspects.Where(m => !IsIn(_notes.TrustedModules, m)).ToList();
            if (failedStarts >= FailedStartsAllowed && suspects.Count > 0)
            {
                leftOut = suspects;
                failedStarts = 0;
            }
            else if (mayAsk && toAsk.Count > 0 && _notes.GoodModules.Count > 0)
            {
                Suspicion = new CrashSuspicion(
                    toAsk.Select(m => m.Id).ToArray(),
                    toAsk.Select(m => m.Name).ToArray(),
                    last.DataMods.Except(_notes.GoodDataMods, StringComparer.OrdinalIgnoreCase).ToArray());
            }
        }

        _notes = _notes with { Running = new NotedStart(startedAtUtc, modules.Except(leftOut).ToArray(), dataMods, false, failedStarts) };
        Write();
        return leftOut;
    }

    public void ReachedMenu()
    {
        if (_notes.Running is { ReachedMenu: false } running)
        {
            _notes = _notes with { Running = running with { ReachedMenu = true, FailedStarts = 0 } };
            Write();
        }
    }

    /// <summary>The player keeps them on, so they are not asked about again until they change.</summary>
    public void Trust(IEnumerable<string> moduleIds)
    {
        foreach (var module in _notes.Running?.Modules.Where(m => moduleIds.Contains(m.Id, StringComparer.OrdinalIgnoreCase)) ?? Array.Empty<NotedModule>())
        {
            _notes.TrustedModules[module.Id] = module.Sha256;
        }

        Suspicion = null;
        Write();
    }

    /// <summary>The player leaves them off. They still run until the game closes, but that says nothing good about them.</summary>
    public void Reject(IEnumerable<string> moduleIds)
    {
        if (_notes.Running is { } running)
        {
            var kept = running.Modules.Where(m => !moduleIds.Contains(m.Id, StringComparer.OrdinalIgnoreCase)).ToArray();
            _notes = _notes with { Running = running with { Modules = kept } };
        }

        Suspicion = null;
        Write();
    }

    public void ClosedNormally()
    {
        if (_notes.Running is not { } running)
        {
            return;
        }

        // Closing it before the menu says nothing about the mods.
        if (running.ReachedMenu)
        {
            foreach (var module in running.Modules)
            {
                _notes.GoodModules[module.Id] = module.Sha256;
            }

            _notes = _notes with { GoodDataMods = running.DataMods.ToList() };
        }

        _notes = _notes with { Running = null };
        Write();
    }

    private static bool IsIn(Dictionary<string, string?> known, NotedModule module) =>
        known.TryGetValue(module.Id, out var hash) && string.Equals(hash, module.Sha256, StringComparison.OrdinalIgnoreCase);

    private NotedStarts Read()
    {
        try
        {
            if (File.Exists(_path) && JsonSerializer.Deserialize<NotedStarts>(File.ReadAllText(_path), Json) is { } notes)
            {
                return notes with
                {
                    GoodModules = new Dictionary<string, string?>(notes.GoodModules ?? new(), StringComparer.OrdinalIgnoreCase),
                    TrustedModules = new Dictionary<string, string?>(notes.TrustedModules ?? new(), StringComparer.OrdinalIgnoreCase),
                    GoodDataMods = notes.GoodDataMods ?? new(),
                    Running = notes.Running is { Modules: not null, DataMods: not null } ? notes.Running : null
                };
            }
        }
        catch (Exception ex)
        {
            _logger.Warn($"start-notes.json could not be read and begins anew: {ex.Message}");
        }

        return new NotedStarts();
    }

    private void Write()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_notes, Json), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger.Warn($"start-notes.json could not be written: {ex.Message}");
        }
    }
}
