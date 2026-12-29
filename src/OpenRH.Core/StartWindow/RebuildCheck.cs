using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace OpenRH.Core.StartWindow;

/// <summary>
/// Knows beforehand whether the loader will read the game's code anew. It does that at the first start
/// and after every game update, for some minutes, and before the game has a window of its own.
/// </summary>
internal static class RebuildCheck
{
    private static readonly Regex Recorded = new("GameAssemblyHash\\s*=\\s*\"([0-9A-Fa-f]{128})\"", RegexOptions.CultureInvariant);

    /// <summary>The loader's own rule: the hash it wrote down last time is not that of the game's code file.</summary>
    public static bool IsNeeded(string gameDir)
    {
        var code = Path.Combine(gameDir, "GameAssembly.dll");
        if (!File.Exists(code))
        {
            return false;
        }

        var config = Path.Combine(gameDir, "MelonLoader", "Dependencies", "Il2CppAssemblyGenerator", "Config.cfg");
        var recorded = File.Exists(config) ? Recorded.Match(File.ReadAllText(config)) : Match.Empty;
        if (!recorded.Success)
        {
            return true;
        }

        using var stream = new FileStream(code, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sha = SHA512.Create();
        return !string.Equals(Convert.ToHexString(sha.ComputeHash(stream)), recorded.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
    }
}
