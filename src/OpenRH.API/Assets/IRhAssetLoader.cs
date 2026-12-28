namespace OpenRH.API.Assets;

/// <summary>
/// Finds the files your mod ships and loads Unity asset bundles.
/// </summary>
public interface IRhAssetLoader
{
    /// <summary>The full path of a file in <c>Mods/OpenRH/Assets/&lt;moduleId&gt;/</c>. Throws when the path would leave that folder.</summary>
    string ResolveModuleAssetPath(string moduleId, string relativePath);

    /// <summary>Loads a Unity asset bundle. False, with the reason in <paramref name="error"/>, when it does not work.</summary>
    bool TryLoadAssetBundle(string filePath, out object? bundle, out string? error);

    /// <summary>Takes one asset out of a loaded bundle, such as a prefab or a texture.</summary>
    bool TryLoadAssetFromBundle(object bundle, string assetName, Type assetType, out object? asset, out string? error);

    /// <summary>Closes a bundle. With <paramref name="unloadAllLoadedObjects"/> everything taken out of it disappears from the game too.</summary>
    bool TryUnloadAssetBundle(object bundle, bool unloadAllLoadedObjects = false);
}

/// <summary>
/// Path safety helpers ensuring mod asset lookups cannot escape the module's folder.
/// </summary>
public static class SafeAssetPath
{
    /// <summary>Joins the parts to a full path and throws when the result would leave the module's folder.</summary>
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
