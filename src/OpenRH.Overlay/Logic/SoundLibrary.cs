namespace OpenRH.Overlay.Logic;

/// <summary>A sound set that a mod ships.</summary>
internal sealed record SoundSet(string ModuleId, string Name, SoundFolder Folder);

/// <summary>Finds the player's own sounds and the sound sets of mods, and decides what replaces what.</summary>
internal sealed class SoundLibrary
{
    /// <summary>Not a clip of the game: it plays a sound of this name behind its loading screens, when there is one.</summary>
    public const string LoadingMusic = "wotw_loading_music";
    private const string FolderName = "Sounds";

    private readonly string _modAssetsRoot;

    public SoundLibrary(string userDataDirectory, string modAssetsRoot)
    {
        OwnFolder = Path.Combine(userDataDirectory, "OpenRH", FolderName);
        _modAssetsRoot = modAssetsRoot;
    }

    public string OwnFolder { get; }
    public SoundFolder Own { get; private set; } = SoundFolder.Read(string.Empty);
    public IReadOnlyList<SoundSet> Sets { get; private set; } = Array.Empty<SoundSet>();

    public void Refresh()
    {
        Own = SoundFolder.Read(OwnFolder);
        Sets = Folders(_modAssetsRoot)
            .SelectMany(module => Folders(Path.Combine(module, FolderName))
                .Select(set => new SoundSet(Path.GetFileName(module), Path.GetFileName(set), SoundFolder.Read(set))))
            .Where(set => set.Folder.Files.Count > 0)
            .ToArray();
    }

    /// <summary>
    /// Game clip name to sound. The player's own files win over the sets of mods. When two mods replace the
    /// same clip, the one whose id comes last alphabetically wins, as with the game's sound packs.
    /// </summary>
    public IReadOnlyDictionary<string, SoundSource> Choose(Func<string, string> chosenSetOf, Func<string, bool> isOff)
    {
        var result = new Dictionary<string, SoundSource>(StringComparer.Ordinal);
        foreach (var set in Sets.Where(s => s.Name == chosenSetOf(s.ModuleId)))
        {
            Add(set.Folder.Replacements);
        }

        Add(Own.Replacements.Where(r => !isOff(Path.GetFileName(r.Value.Path))));
        return result;

        void Add(IEnumerable<KeyValuePair<string, SoundSource>> replacements)
        {
            foreach (var (clip, source) in replacements)
            {
                result[clip] = source;
            }
        }
    }

    /// <summary>The game's spelling of a name that only differs in capitals, or null.</summary>
    public static string? OtherCapitals(string name, IEnumerable<string> gameClips) =>
        gameClips.FirstOrDefault(clip => clip != name && clip.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<string> Folders(string parent) =>
        Directory.Exists(parent)
            ? Directory.GetDirectories(parent).OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            : Array.Empty<string>();
}
