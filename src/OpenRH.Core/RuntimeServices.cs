using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using OpenRH.API.Assets;
using OpenRH.API.Components;
using OpenRH.API.Game;

namespace OpenRH.Core;

internal sealed class RuntimeGameInfo : IRhGameInfo
{
    private readonly HashSet<string> _activeModIds;

    public RuntimeGameInfo(
        string gameDirectory,
        string dataDirectory,
        string userDataDirectory,
        long? steamBuildId,
        string? unityVersion,
        IEnumerable<string> activeModIds)
    {
        GameDirectory = gameDirectory;
        DataDirectory = dataDirectory;
        UserDataDirectory = userDataDirectory;
        SteamBuildId = steamBuildId;
        UnityVersion = unityVersion;
        _activeModIds = new HashSet<string>(activeModIds, StringComparer.OrdinalIgnoreCase);
    }

    public string GameDirectory { get; }
    public string DataDirectory { get; }
    public string UserDataDirectory { get; }
    public long? SteamBuildId { get; }
    public string? UnityVersion { get; }
    public IReadOnlyCollection<string> ActiveDataModIds => _activeModIds;

    public bool IsDataModActive(string modId) =>
        !string.IsNullOrWhiteSpace(modId) && _activeModIds.Contains(modId.Trim());

    public bool IsAnyDataModActive(params string[] modIds) =>
        modIds.Any(IsDataModActive);
}

internal sealed class Il2CppComponentRegistry : IRhComponentRegistry
{
    private readonly object _gate = new();

    public bool IsRegistered(Type componentType)
    {
        ArgumentNullException.ThrowIfNull(componentType);
        try
        {
            return ClassInjector.IsTypeRegisteredInIl2Cpp(componentType);
        }
        catch
        {
            return false;
        }
    }

    public bool RegisterInIl2Cpp(Type componentType, out string? error)
    {
        ArgumentNullException.ThrowIfNull(componentType);
        lock (_gate)
        {
            try
            {
                if (ClassInjector.IsTypeRegisteredInIl2Cpp(componentType))
                {
                    error = null;
                    return true;
                }

                ClassInjector.RegisterTypeInIl2Cpp(componentType);
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }

    public bool RegisterInIl2Cpp<T>(out string? error) => RegisterInIl2Cpp(typeof(T), out error);
}

internal sealed class UnityAssetLoader : IRhAssetLoader
{
    private readonly string _moduleAssetsRoot;

    public UnityAssetLoader(string moduleAssetsRoot)
    {
        _moduleAssetsRoot = moduleAssetsRoot;
    }

    public string ResolveModuleAssetPath(string moduleId, string relativePath)
    {
        return SafeAssetPath.ResolveUnderRoot(_moduleAssetsRoot, moduleId, relativePath);
    }

    public bool TryLoadAssetBundle(string filePath, out object? bundle, out string? error)
    {
        bundle = null;
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = $"AssetBundle file not found: '{filePath}'.";
            return false;
        }

        try
        {
            var managerType = typeof(UnityEngine.Il2CppAssetBundleManager);
            var loadFromFile = managerType.GetMethod(
                "LoadFromFile",
                new[] { typeof(string) });

            if (loadFromFile is null)
            {
                error = "Il2CppAssetBundleManager.LoadFromFile(string) not available.";
                return false;
            }

            bundle = loadFromFile.Invoke(null, new object[] { filePath });
            if (bundle is null)
            {
                error = $"Unity returned null when loading AssetBundle '{filePath}'.";
                return false;
            }

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
    }

    public bool TryLoadAssetFromBundle(
        object bundle,
        string assetName,
        Type assetType,
        out object? asset,
        out string? error)
    {
        asset = null;
        ArgumentNullException.ThrowIfNull(bundle);
        ArgumentNullException.ThrowIfNull(assetType);

        try
        {
            var fromMethod = typeof(Il2CppType).GetMethod("From", new[] { typeof(Type) });
            var il2CppType = fromMethod?.Invoke(null, new object[] { assetType });
            if (il2CppType is null)
            {
                error = $"Could not resolve Il2CppType for '{assetType.FullName}'.";
                return false;
            }

            var method = bundle.GetType().GetMethod(
                "LoadAsset",
                new[] { typeof(string), il2CppType.GetType() });

            if (method is null)
            {
                error = $"Bundle type '{bundle.GetType().Name}' has no LoadAsset(string, Il2CppSystem.Type) method.";
                return false;
            }

            asset = method.Invoke(bundle, new object[] { assetName, il2CppType });
            if (asset is null)
            {
                error = $"Asset '{assetName}' ({assetType.Name}) was not found in bundle.";
                return false;
            }

            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.InnerException?.Message ?? ex.Message;
            return false;
        }
    }

    public bool TryUnloadAssetBundle(object bundle, bool unloadAllLoadedObjects = false)
    {
        if (bundle is null)
        {
            return false;
        }

        try
        {
            var unload = bundle.GetType().GetMethod("Unload", new[] { typeof(bool) });
            if (unload is null)
            {
                return false;
            }

            unload.Invoke(bundle, new object[] { unloadAllLoadedObjects });
            return true;
        }
        catch
        {
            return false;
        }
    }
}
