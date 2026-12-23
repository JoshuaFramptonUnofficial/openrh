namespace OpenRH.API.Assets;

/// <summary>
/// Runtime AssetBundle and mod-local asset path loader.
/// </summary>
public interface IRhAssetLoader
{
    string ResolveModuleAssetPath(string moduleId, string relativePath);
    bool TryLoadAssetBundle(string filePath, out object? bundle, out string? error);
    bool TryLoadAssetFromBundle(object bundle, string assetName, Type assetType, out object? asset, out string? error);
    bool TryUnloadAssetBundle(object bundle, bool unloadAllLoadedObjects = false);
}

/// <summary>
/// Path safety helpers ensuring mod asset lookups cannot escape the module's folder.
/// </summary>
public static class SafeAssetPath
{
    public static string ResolveUnderRoot(string rootDirectory, string moduleId, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("Root directory is required.", nameof(rootDirectory));
        }

        if (string.IsNullOrWhiteSpace(moduleId) ||
            moduleId.Contains("..", StringComparison.Ordinal) ||
            moduleId.IndexOfAny(new[] { '/', '\\', ':' }) >= 0)
        {
            throw new ArgumentException($"Invalid module ID '{moduleId}'.", nameof(moduleId));
        }

        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
        {
            throw new ArgumentException($"Relative asset path required, got '{relativePath}'.", nameof(relativePath));
        }

        var moduleRoot = Path.GetFullPath(Path.Combine(rootDirectory, moduleId));
        var combined = Path.GetFullPath(Path.Combine(moduleRoot, relativePath));

        var prefix = moduleRoot.EndsWith(Path.DirectorySeparatorChar)
            ? moduleRoot
            : moduleRoot + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException($"Asset path '{relativePath}' escapes module directory '{moduleId}'.");
        }

        return combined;
    }
}
