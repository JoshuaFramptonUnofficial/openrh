using System.Reflection;
using System.Runtime.Loader;
using OpenRH.API.Patching;

// Runs the real SafePatch coordinator against the interop assemblies with an engine that patches
// nothing. Assemblies are only reflected over, so no game code runs.
var libDirs = new List<string>();
args = args.Where(a => !string.IsNullOrWhiteSpace(a)).ToArray();
var positional = new List<string>();
var allowNoPatches = false;
for (var i = 0; i < args.Length; i++)
{
    if (args[i] == "--lib" && i + 1 < args.Length)
    {
        libDirs.Add(Path.GetFullPath(args[++i]));
    }
    else if (args[i] == "--allow-no-patches")
    {
        allowNoPatches = true;
    }
    else
    {
        positional.Add(Path.GetFullPath(args[i]));
    }
}

if (positional.Count < 2 || !Directory.Exists(positional[0]) || positional.Skip(1).Any(p => !File.Exists(p)))
{
    Console.Error.WriteLine("Usage: OpenRH.Preflight <interop-dir> <module.dll> [<module.dll>...] [--lib <dir>] [--allow-no-patches]");
    return 2;
}

var interopDir = positional[0];
libDirs.Insert(0, interopDir);
libDirs.Add(Path.GetFullPath(Path.Combine(interopDir, "..", "net6")));

AssemblyLoadContext.Default.Resolving += (context, name) => libDirs
    .Select(dir => Path.Combine(dir, name.Name + ".dll"))
    .Where(File.Exists)
    .Select(context.LoadFromAssemblyPath)
    .FirstOrDefault();

var gameAssemblies = new List<Assembly>();
foreach (var file in Directory.GetFiles(interopDir, "*.dll"))
{
    try
    {
        gameAssemblies.Add(AssemblyLoadContext.Default.LoadFromAssemblyName(AssemblyName.GetAssemblyName(file)));
    }
    catch (Exception ex) when (ex is IOException or BadImageFormatException)
    {
        Console.Error.WriteLine($"warning: could not load {Path.GetFileName(file)}: {ex.Message}");
    }
}

if (gameAssemblies.Count == 0)
{
    Console.Error.WriteLine("No assemblies found in the interop folder.");
    return 2;
}

var failed = false;
foreach (var modulePath in positional.Skip(1))
{
    var fileName = Path.GetFileName(modulePath);
    Console.WriteLine(fileName);

    var coordinator = new SafePatchCoordinator(
        new DryRunEngine(gameAssemblies),
        getSteamBuildId: () => null,
        isDisabledByConfig: _ => false,
        allowUncheckedBuilds: () => true);

    try
    {
        var module = AssemblyLoadContext.Default.LoadFromAssemblyPath(modulePath);
        module.GetTypes(); // RegisterAll skips unloadable types; here that must be a failure.
        coordinator.RegisterAll(fileName, module);
    }
    catch (Exception ex)
    {
        var detail = ex is ReflectionTypeLoadException load ? load.LoaderExceptions.FirstOrDefault()?.Message : ex.Message;
        Console.WriteLine($"  FAIL  could not inspect the module: {detail}");
        failed = true;
        continue;
    }

    var passed = 0;
    foreach (var result in coordinator.Results)
    {
        if (result.State is PatchState.Applied or PatchState.AppliedUncheckedBuild)
        {
            passed++;
            Console.WriteLine($"  PASS  {result.Id}  {result.ResolvedTarget}");
        }
        else
        {
            failed = true;
            Console.WriteLine($"  FAIL  {result.Id}  {result.State}: {result.Reason}");
        }
    }

    if (coordinator.Results.Count == 0 && allowNoPatches)
    {
        Console.WriteLine("  OK    changes no game method.");
        continue;
    }

    if (coordinator.Results.Count == 0)
    {
        failed = true;
        Console.WriteLine("  FAIL  no [RhSafePatch] classes found.");
    }

    Console.WriteLine($"  {passed}/{coordinator.Results.Count} patches passed.");
}

return failed ? 1 : 0;

internal sealed class DryRunEngine : ISafePatchEngine
{
    private readonly IReadOnlyList<Assembly> _assemblies;

    public DryRunEngine(IReadOnlyList<Assembly> assemblies) => _assemblies = assemblies;

    public Type? ResolveType(string targetTypeName) => GameTypeResolver.Resolve(targetTypeName, _assemblies);

    public void ApplyPatch(
        string patchId,
        MethodBase target,
        MethodInfo? prefix,
        MethodInfo? postfix,
        MethodInfo? transpiler,
        MethodInfo? finalizer = null)
    {
    }
}
