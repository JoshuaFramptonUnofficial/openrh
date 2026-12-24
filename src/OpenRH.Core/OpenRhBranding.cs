using System.Runtime.InteropServices;
using System.Text;

namespace OpenRH.Core;

/// <summary>
/// Keeps the loader console window titled "OpenRH" and removes third-party splash/title clutter
/// while keeping the on-disk log intact for diagnostics.
/// </summary>
internal static class OpenRhBranding
{
    internal const string WindowTitle = "OpenRH";

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetConsoleTitleW(string lpConsoleTitle);

    internal static void ApplyConsoleTitle()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                SetConsoleTitleW(WindowTitle);
            }
        }
        catch
        {
            // Ignore when no console window is attached.
        }

        try
        {
            Console.Title = WindowTitle;
        }
        catch
        {
            // Ignore when console is hidden or redirected.
        }
    }

    internal static void ShowOpenRhBanner(string version)
    {
        ApplyConsoleTitle();

        try
        {
            if (!Console.IsOutputRedirected)
            {
                Console.Clear();
            }
        }
        catch
        {
            // Ignore if console handle is absent.
        }

        try
        {
            Console.WriteLine("========================================");
            Console.WriteLine($"  OpenRH v{version} — Red Horizon Code Loader");
            Console.WriteLine("========================================");
        }
        catch
        {
            // Ignore when console output is unavailable.
        }
    }

    /// <summary>
    /// Ensures UserData/Loader.cfg keeps the custom "OpenRH" console title and disables
    /// the upstream start-screen splash window on future launches.
    /// </summary>
    internal static void EnsureLoaderBrandingConfig(string userDataDir)
    {
        try
        {
            var cfgPath = Path.Combine(userDataDir, "Loader.cfg");
            if (!File.Exists(cfgPath))
            {
                return;
            }

            var text = File.ReadAllText(cfgPath, Encoding.UTF8);
            var updated = text;

            updated = SetTomlBool(updated, "disable_start_screen", true);
            updated = SetTomlBool(updated, "dont_set_title", true);

            if (!string.Equals(updated, text, StringComparison.Ordinal))
            {
                File.WriteAllText(cfgPath, updated, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            }
        }
        catch
        {
            // Never fail startup over cosmetic config updates.
        }
    }

    private static string SetTomlBool(string toml, string key, bool value)
    {
        var falsePattern = $"{key} = false";
        var truePattern = $"{key} = true";
        return value
            ? toml.Replace(falsePattern, truePattern, StringComparison.Ordinal)
            : toml.Replace(truePattern, falsePattern, StringComparison.Ordinal);
    }
}
