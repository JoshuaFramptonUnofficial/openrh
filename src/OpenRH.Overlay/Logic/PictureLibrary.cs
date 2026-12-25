namespace OpenRH.Overlay.Logic;

/// <summary>One picture. <see cref="Key"/> is what gets saved: set id, slash, file name.</summary>
internal sealed record PictureFile(string SetId, string Path)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Key => $"{SetId}/{System.IO.Path.GetFileName(Path)}";
}

/// <summary>Finds loading pictures in the player's own folder and in the asset folders of mods.</summary>
internal sealed class PictureLibrary
{
    public const string OwnSetId = "own";
    private const string FolderName = "LoadingScreens";
    private const int MaxPerSet = 500;

    private readonly string _modAssetsRoot;
    private List<PictureFile> _files = new();

    public PictureLibrary(string userDataDirectory, string modAssetsRoot)
    {
        OwnFolder = Path.Combine(userDataDirectory, "OpenRH", FolderName);
        _modAssetsRoot = modAssetsRoot;
    }

    public string OwnFolder { get; }
    public IReadOnlyList<PictureFile> Files => _files;
    public IReadOnlyList<string> SetIds { get; private set; } = Array.Empty<string>();

    public void Refresh()
    {
        var files = new List<PictureFile>();
        AddSet(files, OwnSetId, OwnFolder);
        if (Directory.Exists(_modAssetsRoot))
        {
            foreach (var directory in Directory.GetDirectories(_modAssetsRoot).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                AddSet(files, Path.GetFileName(directory), Path.Combine(directory, FolderName));
            }
        }

        _files = files;
        SetIds = files.Select(f => f.SetId).Distinct().ToArray();
    }

    public PictureFile? Find(string key) =>
        _files.Find(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));

    private static void AddSet(List<PictureFile> files, string setId, string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        files.AddRange(Directory.EnumerateFiles(folder)
            .Where(IsPicture)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPerSet)
            .Select(f => new PictureFile(setId, f)));
    }

    private static bool IsPicture(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg";
}

/// <summary>
/// Random choice that stays the same for one load. The game shows one of its own pictures through
/// several screens in a row; the same original keeps the same replacement, a new one draws again.
/// </summary>
internal sealed class RandomPicture
{
    // Longer than a slow load, shorter than the game usually takes to show the same original again.
    internal const double SameLoadSeconds = 300;

    private readonly Random _random;
    private long _original;
    private double _lastUse = double.NegativeInfinity;
    private PictureFile? _current;

    public RandomPicture(Random? random = null) => _random = random ?? new Random();

    public PictureFile? For(long original, double now, IReadOnlyList<PictureFile> pool)
    {
        var sameLoad = original == _original && now - _lastUse < SameLoadSeconds;
        (_original, _lastUse) = (original, now);
        if (sameLoad && _current is not null && pool.Contains(_current))
        {
            return _current;
        }

        if (pool.Count == 0)
        {
            return _current = null;
        }

        var last = _current is null ? -1 : IndexOf(pool, _current);
        var index = _random.Next(last >= 0 && pool.Count > 1 ? pool.Count - 1 : pool.Count);
        if (last >= 0 && pool.Count > 1 && index >= last)
        {
            index++;
        }

        return _current = pool[index];
    }

    private static int IndexOf(IReadOnlyList<PictureFile> pool, PictureFile file)
    {
        for (var i = 0; i < pool.Count; i++)
        {
            if (pool[i] == file)
            {
                return i;
            }
        }

        return -1;
    }
}
