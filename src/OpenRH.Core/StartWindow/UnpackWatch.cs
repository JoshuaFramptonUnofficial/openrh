using System.IO.Compression;

namespace OpenRH.Core.StartWindow;

/// <summary>One mod being unpacked. <paramref name="Total"/> is null while it is not known for certain.</summary>
internal sealed record UnpackProgress(long Written, long? Total);

/// <summary>
/// Sees from the outside whether the game is unpacking a .wotwmod. The game unpacks each new version
/// of a mod once, into a new folder PackageCache/v1/(hash of the file)/payload-(id), and adds
/// .wotwmod-cache.json when it is done. Only folder listings and the archives' tables of contents are
/// read: hashing the archive to find its folder would cost as much as unpacking it.
/// </summary>
internal sealed class UnpackWatch
{
    internal const string DoneMarker = ".wotwmod-cache.json";

    private readonly string _modsDir;
    private readonly string _cacheDir;
    private readonly HashSet<string> _known;
    private Dictionary<string, Dictionary<string, long>>? _archives;

    /// <summary>Folders that exist now are from earlier starts, also unfinished ones: the game begins anew after a crash.</summary>
    public UnpackWatch(string modsDir, string cacheDir)
    {
        _modsDir = modsDir;
        _cacheDir = cacheDir;
        _known = new HashSet<string>(PayloadFolders(), StringComparer.OrdinalIgnoreCase);
    }

    public static string[] InstalledArchives(string modsDir) =>
        Directory.Exists(modsDir) ? Directory.GetFiles(modsDir, "*.wotwmod") : Array.Empty<string>();

    /// <summary>The mod being unpacked right now, or null.</summary>
    public UnpackProgress? Look()
    {
        foreach (var folder in PayloadFolders())
        {
            if (_known.Contains(folder))
            {
                continue;
            }

            if (File.Exists(Path.Combine(folder, DoneMarker)))
            {
                _known.Add(folder);
                continue;
            }

            var files = Measure(folder);
            var written = files.Values.Sum();
            var total = FindTotal(files);

            // The big file is complete and only small ones are missing: from here on the game checks
            // and loads the mod, and a bar at 99% would look stuck.
            return total is { } all && written >= all - all / 1000 ? null : new UnpackProgress(written, total);
        }

        return null;
    }

    private IEnumerable<string> PayloadFolders() =>
        Directory.Exists(_cacheDir)
            ? Directory.GetDirectories(_cacheDir).SelectMany(d => Directory.GetDirectories(d, "payload-*"))
            : Array.Empty<string>();

    // Asks for each file's size by its path: a folder listing shows the old size while a file is being written.
    private static Dictionary<string, long> Measure(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Normalize(Path.GetRelativePath(folder, f)), f => new FileInfo(f).Length, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The unpacked size of the archive these files come from. Null when no archive or several fit,
    /// because the folder's name is a hash and does not tell which file it belongs to.
    /// </summary>
    private long? FindTotal(Dictionary<string, long> files)
    {
        if (files.Count == 0)
        {
            return null;
        }

        _archives ??= ReadArchives();
        var totals = _archives.Values
            .Where(entries => files.All(f => entries.TryGetValue(f.Key, out var size) && f.Value <= size))
            .Select(entries => entries.Values.Sum())
            .ToArray();
        return totals.Length == 1 && totals[0] > 0 ? totals[0] : null;
    }

    private Dictionary<string, Dictionary<string, long>> ReadArchives()
    {
        var archives = new Dictionary<string, Dictionary<string, long>>();
        foreach (var path in InstalledArchives(_modsDir))
        {
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
                var entries = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries.Where(e => e.Name.Length > 0))
                {
                    entries[Normalize(entry.FullName)] = entry.Length;
                }

                archives[path] = entries;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // A broken archive is the game's to report; here it only means no percentage.
            }
        }

        return archives;
    }

    private static string Normalize(string path) => path.Replace('\\', '/');
}
