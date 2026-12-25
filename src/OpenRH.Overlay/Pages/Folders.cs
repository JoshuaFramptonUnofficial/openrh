using System.Diagnostics;

namespace OpenRH.Overlay.Pages;

internal static class Folders
{
    public static void Open(string folder)
    {
        Directory.CreateDirectory(folder);
        Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose();
    }
}
