using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MelonLoader;
using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;

namespace OpenRH.Core;

internal sealed record LoadedModuleRecord(
    OpenRhModuleAttribute Metadata,
    OpenRhModule? Instance,
    ModuleSummary Summary);

internal sealed class OpenRhModuleLoader
{
    // First, so the toolbox is there when the other modules start.
    private const string ToolboxFile = "OpenRH.Game.dll";

    private readonly IRhContext _context;
    private readonly IRhLogger _logger;
    private readonly ModuleBook _book;
    private readonly Func<string, bool> _isDisabled;
    private readonly List<LoadedModuleRecord> _records = new();
    private readonly List<Candidate> _candidates = new();

    public OpenRhModuleLoader(IRhContext context, IRhLogger logger, ModuleBook? book = null, Func<string, bool>? isDisabled = null)
    {
        _context = context;
        _logger = logger;
        _book = book ?? new ModuleBook();
        _isDisabled = isDisabled ?? (_ => false);
        Dispatcher = new ModuleDispatcher(logger, _book);
    }

    private sealed record Candidate(Type Type, OpenRhModuleAttribute Metadata, Assembly Assembly, string? DllSha256);

    public IReadOnlyList<LoadedModuleRecord> Modules => _records;
    public ModuleDispatcher Dispatcher { get; }

    /// <summary>
    /// Finds all modules, then starts them. In between, <paramref name="leaveOut"/> sees the ones that would run and
    /// returns those that must not.
    /// </summary>
    public void DiscoverAndInitialize(string openRhModsDirectory, Func<IReadOnlyList<NotedModule>, IReadOnlyList<NotedModule>>? leaveOut = null)
    {
        var assembliesToScan = new List<Assembly>();

        // 1. Dedicated pure-OpenRH module directory: Mods/OpenRH/*.dll
        if (Directory.Exists(openRhModsDirectory))
        {
            foreach (var dllPath in Directory.GetFiles(openRhModsDirectory, "*.dll", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => !string.Equals(Path.GetFileName(f), ToolboxFile, StringComparison.OrdinalIgnoreCase))
                         .ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    assembliesToScan.Add(Assembly.LoadFrom(dllPath));
                }
                catch (Exception ex)
                {
                    RecordAssemblyError(Path.GetFileNameWithoutExtension(dllPath), $"Could not load '{Path.GetFileName(dllPath)}': {ex.Message}", dllPath);
                }
            }
        }

        // 2. Also discover OpenRhModule subclasses inside already-loaded MelonMods.
        foreach (var melon in MelonMod.RegisteredMelons)
        {
            if (melon.MelonAssembly?.Assembly is not null)
            {
                assembliesToScan.Add(melon.MelonAssembly.Assembly);
            }
        }

        foreach (var asm in assembliesToScan.Distinct())
        {
            ScanAssembly(asm);
        }

        StartCandidates(leaveOut);
    }

    internal void StartCandidates(Func<IReadOnlyList<NotedModule>, IReadOnlyList<NotedModule>>? leaveOut = null)
    {
        var willRun = _candidates.Where(c => !_isDisabled(c.Metadata.Id)).ToList();
        IReadOnlyList<NotedModule> leftOut = Array.Empty<NotedModule>();
        try
        {
            leftOut = leaveOut?.Invoke(willRun.Select(c => new NotedModule(c.Metadata.Id, c.Metadata.Name, c.DllSha256)).ToArray()) ?? leftOut;
        }
        catch (Exception ex)
        {
            _logger.Warn($"The note about this start could not be made: {ex.Message}");
        }

        foreach (var candidate in _candidates)
        {
            var meta = candidate.Metadata;
            if (!willRun.Contains(candidate))
            {
                _logger.Info($"Module '{meta.Id}' is switched off (DisabledModules in OpenRH.cfg).");
                Record(candidate, null, "Disabled", null);
            }
            else if (leftOut.Any(m => m.Id == meta.Id))
            {
                _logger.Warn($"Module '{meta.Id}' is left out: the game did not reach the menu twice in a row, and it is new or changed since it last did.");
                Record(candidate, null, "Disabled", "Left out, because the game did not reach the menu twice in a row and this mod is new or changed.");
            }
            else
            {
                Start(candidate);
            }
        }

        _candidates.Clear();
    }

    private void Record(Candidate candidate, OpenRhModule? instance, string status, string? note)
    {
        var meta = candidate.Metadata;
        _records.Add(new LoadedModuleRecord(
            meta,
            instance,
            new ModuleSummary(meta.Id, meta.Name, meta.Version, meta.Author, status, note) { DllSha256 = candidate.DllSha256 }));
    }

    private void Start(Candidate candidate)
    {
        var meta = candidate.Metadata;
        var before = _book.Enter(_book.Of(meta.Id));
        var started = false;

        // First of all, because it subscribes to events and starts timers right away.
        _book.BeginStart(candidate.Assembly, meta.Id);
        try
        {
            var instance = (OpenRhModule?)Activator.CreateInstance(candidate.Type);
            if (instance is null)
            {
                throw new InvalidOperationException($"Could not instantiate '{candidate.Type.FullName}'.");
            }

            instance.OnInitialize(_context);
            _context.Patches.RegisterAll(meta.Id, candidate.Assembly);
            Dispatcher.Add(meta.Id, instance);

            _logger.Info($"Loaded OpenRH module '{meta.Name}' ({meta.Id} v{meta.Version}) by {meta.Author}.");
            Record(candidate, instance, "Active", null);
            started = true;
        }
        catch (Exception ex)
        {
            _logger.Error($"Failed to initialize module '{meta.Id}': {ex}");
            Record(candidate, null, "Error", ex.Message);
        }
        finally
        {
            _book.EndStart(failed: !started);
            _book.Leave(before);
        }
    }

    public void NotifyGameReady()
    {
        foreach (var record in _records)
        {
            if (record.Instance is null)
            {
                continue;
            }

            try
            {
                record.Instance.OnGameReady(_context);
            }
            catch (Exception ex)
            {
                _logger.Error($"Module '{record.Metadata.Id}' threw in OnGameReady: {ex}");
            }
        }
    }

    public void NotifyShutdown()
    {
        foreach (var record in _records)
        {
            if (record.Instance is null)
            {
                continue;
            }

            try
            {
                record.Instance.OnShutdown();
            }
            catch (Exception ex)
            {
                _logger.Warn($"Module '{record.Metadata.Id}' threw in OnShutdown: {ex.Message}");
            }
        }
    }

    // One unreadable assembly must not stop the modules after it.
    internal void ScanAssembly(Assembly asm)
    {
        try
        {
            ScanAssemblyTypes(asm);
        }
        catch (Exception ex)
        {
            if (UsesOpenRh(asm))
            {
                RecordAssemblyError(asm.GetName().Name ?? "unknown", $"Could not scan for modules: {ex.Message}", asm.Location);
            }
        }
    }

    private static bool UsesOpenRh(Assembly asm) =>
        asm.GetReferencedAssemblies().Any(a => a.Name == typeof(OpenRhModule).Assembly.GetName().Name);

    private void RecordAssemblyError(string name, string note, string dllPath)
    {
        _logger.Error(note);
        _records.Add(new LoadedModuleRecord(
            new OpenRhModuleAttribute(name, name, string.Empty, string.Empty),
            null,
            new ModuleSummary(name, name, string.Empty, string.Empty, "Error", note) { DllSha256 = DiagnosticsTools.TryHashFile(dllPath) }));
    }

    private void ScanAssemblyTypes(Assembly asm)
    {
        var asmReq = asm.GetCustomAttribute<RequiresOpenRhAttribute>();
        Type[] types;
        try
        {
            types = asm.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray();

            // Usual cause: a game update removed something the module uses. Without this it just vanishes.
            if (UsesOpenRh(asm))
            {
                RecordAssemblyError(
                    asm.GetName().Name ?? "unknown",
                    $"{ex.Types.Length - types.Length} type(s) could not be loaded: {ex.LoaderExceptions.FirstOrDefault()?.Message}",
                    asm.Location);
            }
        }

        string? dllSha256 = null;
        foreach (var type in types)
        {
            if (type.IsAbstract || !typeof(OpenRhModule).IsAssignableFrom(type))
            {
                continue;
            }

            var meta = type.GetCustomAttribute<OpenRhModuleAttribute>();
            if (meta is null)
            {
                _logger.Warn($"Skipping OpenRhModule '{type.FullName}' because it lacks [OpenRhModule].");
                continue;
            }

            dllSha256 ??= DiagnosticsTools.TryHashFile(asm.Location);

            var minVer = type.GetCustomAttribute<RequiresOpenRhAttribute>()?.MinimumVersion ?? asmReq?.MinimumVersion;
            if (!OpenRhVersion.IsSatisfied(minVer, _context.ApiVersion))
            {
                var note = $"Requires OpenRH >= {minVer} (running {_context.ApiVersion}).";
                _logger.Warn($"Skipping module '{meta.Id}': {note}");
                _records.Add(new LoadedModuleRecord(
                    meta,
                    null,
                    new ModuleSummary(meta.Id, meta.Name, meta.Version, meta.Author, "IncompatibleVersion", note) { DllSha256 = dllSha256 }));
                continue;
            }

            if (meta.RequiredDataModIds.Length > 0 && !_context.Game.IsAnyDataModActive(meta.RequiredDataModIds))
            {
                var note = $"Base data mod not active (requires one of: {string.Join(", ", meta.RequiredDataModIds)}).";
                _logger.Info($"Module '{meta.Id}' dormant: {note}");
                _records.Add(new LoadedModuleRecord(
                    meta,
                    null,
                    new ModuleSummary(meta.Id, meta.Name, meta.Version, meta.Author, "Dormant", note) { DllSha256 = dllSha256 }));
                continue;
            }

            // Usually an older version that was left behind under another file name.
            if (_candidates.Any(c => string.Equals(c.Metadata.Id, meta.Id, StringComparison.OrdinalIgnoreCase)))
            {
                RecordAssemblyError($"{meta.Id} ({Path.GetFileName(asm.Location)})", $"'{meta.Name}' is there twice. '{Path.GetFileName(asm.Location)}' is not used; delete the one you do not need.", asm.Location);
                continue;
            }

            _candidates.Add(new Candidate(type, meta, asm, dllSha256));
        }
    }
}

/// <summary>Backs <see cref="IRhContext.Loaded"/>.</summary>
internal sealed class LoadedMods : IRhLoadedMods
{
    private readonly OpenRhModuleLoader _loader;
    private readonly ISafePatchRegistry _patches;
    private readonly ModuleBook _book;
    private readonly OpenRhConfig _config;
    private readonly StartNotes _notes;

    public LoadedMods(OpenRhModuleLoader loader, ISafePatchRegistry patches, ModuleBook book, OpenRhConfig config, StartNotes notes) =>
        (_loader, _patches, _book, _config, _notes) = (loader, patches, book, config, notes);

    public static string HostName => $"MelonLoader {MelonLoader.Properties.BuildInfo.Version}";

    public static string[] LegacyMods() => MelonMod.RegisteredMelons
        .Select(m => $"{m.Info.Name} v{m.Info.Version} ({m.Info.Author})")
        .ToArray();

    public IReadOnlyList<ModuleSummary> Modules => _loader.Modules.Select(m => m.Summary).ToArray();
    public IReadOnlyList<string> LegacyMelonMods => LegacyMods();
    public string RuntimeHost => HostName;
    public ModuleTime? TimeOf(string moduleId) => _book.TimeOf(moduleId);
    public bool RunsNextStart(string moduleId) => !_config.IsModuleDisabled(moduleId);

    public void SetRunsNextStart(string moduleId, bool runs) => _config.SetModuleDisabled(moduleId, !runs);

    public IReadOnlyList<ModuleOverlap> Overlaps => FindOverlaps(_patches.Results);
    public CrashSuspicion? Suspicion => _notes.Suspicion;
    public IReadOnlyList<string> LeftOut { get; internal set; } = Array.Empty<string>();

    public void AnswerSuspicion(bool leaveOff, bool askAgain)
    {
        if (_notes.Suspicion is { } suspicion)
        {
            if (leaveOff)
            {
                foreach (var id in suspicion.ModuleIds)
                {
                    _config.SetModuleDisabled(id, true);
                }

                _notes.Reject(suspicion.ModuleIds);
            }
            else
            {
                _notes.Trust(suspicion.ModuleIds);
            }
        }

        if (!askAgain)
        {
            _config.AskAfterCrash = false;
        }
    }

    internal static IReadOnlyList<ModuleOverlap> FindOverlaps(IEnumerable<SafePatchResult> patches) => patches
        .Where(p => p.State is PatchState.Applied or PatchState.AppliedUncheckedBuild && p.ResolvedTarget is not null)
        .GroupBy(p => p.ResolvedTarget!, StringComparer.Ordinal)
        .Select(g => new ModuleOverlap(g.Key, g.Select(p => p.ModuleId).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()))
        .Where(o => o.ModuleIds.Count > 1)
        .ToArray();
}

internal static class DiagnosticsTools
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static string? TryHashFile(string? path)
    {
        try
        {
            return string.IsNullOrEmpty(path)
                ? null
                : Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        }
        catch
        {
            return null;
        }
    }

    public static void WriteSessionReport(string openRhRoot, OpenRhSessionReport report, IRhLogger logger)
    {
        try
        {
            Directory.CreateDirectory(openRhRoot);
            var outPath = Path.Combine(openRhRoot, "last-session.json");
            var json = JsonSerializer.Serialize(report, JsonOptions);

            // Replace in one step so a crash while writing cannot leave a truncated report.
            var tempPath = outPath + ".tmp";
            File.WriteAllText(tempPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            File.Move(tempPath, outPath, overwrite: true);
        }
        catch (Exception ex)
        {
            logger.Warn($"Could not write OpenRH/last-session.json: {ex.Message}");
        }
    }

    public static void DumpMatchingGameTypes(
        string openRhRoot,
        long? steamBuildId,
        IReadOnlyList<string> keywords,
        IRhLogger logger)
    {
        try
        {
            var gameAsm = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(a => string.Equals(a.GetName().Name, "Assembly-CSharp", StringComparison.OrdinalIgnoreCase));

            if (gameAsm is null)
            {
                logger.Warn("Type dump skipped: Assembly-CSharp is not loaded yet.");
                return;
            }

            var dumpsDir = Path.Combine(openRhRoot, "dumps");
            Directory.CreateDirectory(dumpsDir);
            var fileName = $"build-{steamBuildId?.ToString() ?? "unknown"}-types.txt";
            var outPath = Path.Combine(dumpsDir, fileName);

            Type[] types;
            try
            {
                types = gameAsm.GetTypes();
            }
            catch (ReflectionTypeLoadException ex)
            {
                types = ex.Types.Where(t => t is not null).Cast<Type>().ToArray();
            }

            var sb = new StringBuilder();
            sb.AppendLine($"# OpenRH Type Dump — build {steamBuildId?.ToString() ?? "unknown"} — UTC {DateTime.UtcNow:O}");
            var matched = types
                .Where(t => keywords.Count == 0 || keywords.Any(k => t.Name.Contains(k, StringComparison.OrdinalIgnoreCase)))
                .OrderBy(t => t.FullName, StringComparer.Ordinal)
                .ToArray();

            sb.AppendLine($"# Matched {matched.Length} types out of {types.Length} in Assembly-CSharp");
            sb.AppendLine();

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            foreach (var t in matched)
            {
                sb.AppendLine($"TYPE {t.FullName} : {t.BaseType?.FullName ?? "none"}");
                foreach (var m in t.GetMethods(flags).OrderBy(m => m.Name, StringComparer.Ordinal))
                {
                    if (m.IsSpecialName)
                    {
                        continue;
                    }

                    var args = string.Join(", ", m.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"));
                    sb.AppendLine($"  METHOD {m.ReturnType.Name} {m.Name}({args})");
                }
                sb.AppendLine();
            }

            File.WriteAllText(outPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            logger.Info($"Wrote type dump ({matched.Length} types) to {outPath}");
        }
        catch (Exception ex)
        {
            logger.Warn($"Type dump failed: {ex.Message}");
        }
    }
}
