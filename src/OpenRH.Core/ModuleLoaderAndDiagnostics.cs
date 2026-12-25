using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MelonLoader;
using OpenRH.API;
using OpenRH.API.Diagnostics;

namespace OpenRH.Core;

internal sealed record LoadedModuleRecord(
    OpenRhModuleAttribute Metadata,
    OpenRhModule? Instance,
    ModuleSummary Summary);

internal sealed class OpenRhModuleLoader
{
    private readonly IRhContext _context;
    private readonly IRhLogger _logger;
    private readonly List<LoadedModuleRecord> _records = new();

    public OpenRhModuleLoader(IRhContext context, IRhLogger logger)
    {
        _context = context;
        _logger = logger;
        Dispatcher = new ModuleDispatcher(logger);
    }

    public IReadOnlyList<LoadedModuleRecord> Modules => _records;
    public ModuleDispatcher Dispatcher { get; }

    public void DiscoverAndInitialize(string openRhModsDirectory)
    {
        var assembliesToScan = new HashSet<Assembly>();

        // 1. Dedicated pure-OpenRH module directory: Mods/OpenRH/*.dll
        if (Directory.Exists(openRhModsDirectory))
        {
            foreach (var dllPath in Directory.GetFiles(openRhModsDirectory, "*.dll", SearchOption.TopDirectoryOnly))
            {
                try
                {
                    var asm = Assembly.LoadFrom(dllPath);
                    assembliesToScan.Add(asm);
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

        foreach (var asm in assembliesToScan)
        {
            ScanAssembly(asm);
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

            try
            {
                var instance = (OpenRhModule?)Activator.CreateInstance(type);
                if (instance is null)
                {
                    throw new InvalidOperationException($"Could not instantiate '{type.FullName}'.");
                }

                instance.OnInitialize(_context);
                _context.Patches.RegisterAll(meta.Id, asm);
                Dispatcher.Add(meta.Id, instance);

                _logger.Info($"Loaded OpenRH module '{meta.Name}' ({meta.Id} v{meta.Version}) by {meta.Author}.");
                _records.Add(new LoadedModuleRecord(
                    meta,
                    instance,
                    new ModuleSummary(meta.Id, meta.Name, meta.Version, meta.Author, "Active") { DllSha256 = dllSha256 }));
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to initialize module '{meta.Id}': {ex}");
                _records.Add(new LoadedModuleRecord(
                    meta,
                    null,
                    new ModuleSummary(meta.Id, meta.Name, meta.Version, meta.Author, "Error", ex.Message) { DllSha256 = dllSha256 }));
            }
        }
    }
}

/// <summary>Backs <see cref="IRhContext.Loaded"/>.</summary>
internal sealed class LoadedMods : IRhLoadedMods
{
    private readonly OpenRhModuleLoader _loader;

    public LoadedMods(OpenRhModuleLoader loader) => _loader = loader;

    public static string HostName => $"MelonLoader {MelonLoader.Properties.BuildInfo.Version}";

    public static string[] LegacyMods() => MelonMod.RegisteredMelons
        .Select(m => $"{m.Info.Name} v{m.Info.Version} ({m.Info.Author})")
        .ToArray();

    public IReadOnlyList<ModuleSummary> Modules => _loader.Modules.Select(m => m.Summary).ToArray();
    public IReadOnlyList<string> LegacyMelonMods => LegacyMods();
    public string RuntimeHost => HostName;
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
