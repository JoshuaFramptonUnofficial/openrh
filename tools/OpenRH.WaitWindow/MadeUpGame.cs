using System.IO.Compression;
using OpenRH.Core.StartWindow;

/// <summary>A made-up game folder in the temp directory, with one mod that can be "unpacked" step by step.</summary>
internal sealed class MadeUpGame : IDisposable
{
    private const long Size = 300_000_000;
    private const string Bundle = "example.bundle";

    private readonly string _payload;

    public MadeUpGame()
    {
        Root = Path.Combine(Path.GetTempPath(), "openrh-waitwindow-" + Guid.NewGuid().ToString("N"));
        var mods = Directory.CreateDirectory(Path.Combine(Root, "Mods")).FullName;
        _payload = Path.Combine(Root, "WotWMods", "PackageCache", "v1", new string('0', 64), "payload-1");
        using var zip = ZipFile.Open(Path.Combine(mods, "Example.wotwmod"), ZipArchiveMode.Create);
        using var stream = zip.CreateEntry(Bundle, CompressionLevel.Fastest).Open();
        var zeros = new byte[1_000_000];
        for (long written = 0; written < Size; written += zeros.Length)
        {
            stream.Write(zeros);
        }
    }

    public string Root { get; }

    /// <summary>Grows the unpacked file without writing its content.</summary>
    public void UnpackTo(double share)
    {
        Directory.CreateDirectory(_payload);
        using var file = File.OpenWrite(Path.Combine(_payload, Bundle));
        file.SetLength((long)(Size * share));
    }

    public void FinishUnpacking()
    {
        UnpackTo(1);
        File.WriteAllText(Path.Combine(_payload, UnpackWatch.DoneMarker), "{}");
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
