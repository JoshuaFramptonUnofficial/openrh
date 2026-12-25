using System.Text.Json;
using OpenRH.Overlay.Logic.Audio;

namespace OpenRH.Overlay.Logic;

/// <summary>What to play instead of a game clip.</summary>
internal sealed record SoundSource(string Path, float GainDb = 0f)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

/// <summary>A sound file and the game clips it replaces: the one it is named after, and those sounds.json gives it.</summary>
internal sealed record SoundFile(SoundSource Source, IReadOnlyList<string> Clips)
{
    public string FileName => System.IO.Path.GetFileName(Source.Path);
}

/// <summary>
/// The sounds in one folder. The rules are those of the game's own sound packs: a file named like a game
/// clip replaces it, and sounds.json can give other names. OpenRH adds an optional gainDb to its entries.
/// </summary>
internal sealed class SoundFolder
{
    public const string MapFile = "sounds.json";
    private const int MaxFiles = 1000;
    private const long MaxMapBytes = 5_000_000;
    private const float MaxGainDb = 40f;

    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    private readonly List<SoundFile> _files = new();
    private readonly List<string> _problems = new();
    private readonly Dictionary<string, SoundSource> _replacements = new(StringComparer.Ordinal);

    private SoundFolder()
    {
    }

    public IReadOnlyList<SoundFile> Files => _files;

    /// <summary>Game clip name to sound.</summary>
    public IReadOnlyDictionary<string, SoundSource> Replacements => _replacements;

    /// <summary>Sentences for the player about files or entries that do nothing.</summary>
    public IReadOnlyList<string> Problems => _problems;

    public static SoundFolder Read(string folder)
    {
        var result = new SoundFolder();
        if (Directory.Exists(folder))
        {
            result.Fill(folder);
        }

        return result;
    }

    private void Fill(string folder)
    {
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFiles(folder).Where(AudioFile.IsSupported).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
        {
            if (paths.Count == MaxFiles)
            {
                _problems.Add($"Only the first {MaxFiles} files are used.");
                break;
            }

            if (!paths.TryAdd(Path.GetFileNameWithoutExtension(path), path))
            {
                _problems.Add($"{Path.GetFileName(path)} is not used: {Path.GetFileName(paths[Path.GetFileNameWithoutExtension(path)])} has the same name.");
            }
        }

        var sources = paths.ToDictionary(p => p.Key, p => new SoundSource(p.Value), StringComparer.Ordinal);
        foreach (var (name, source) in sources)
        {
            _replacements[name] = source;
        }

        foreach (var (clip, with, gain) in ReadMap(Path.Combine(folder, MapFile)))
        {
            var name = paths.ContainsKey(with) ? with : paths.Keys.FirstOrDefault(n => n.Equals(with, StringComparison.OrdinalIgnoreCase));
            if (name is null)
            {
                _problems.Add($"{MapFile} asks for the file \"{with}\", which is not in the folder.");
                continue;
            }

            _replacements[clip] = sources[name] = new SoundSource(paths[name], gain);
        }

        var clips = _replacements.ToLookup(r => r.Value.Path, r => r.Key);
        _files.AddRange(sources.Values.Select(s => new SoundFile(s, clips[s.Path].ToArray())));
    }

    private IEnumerable<(string Clip, string With, float Gain)> ReadMap(string path)
    {
        var entries = new List<(string, string, float)>();
        if (!File.Exists(path))
        {
            return entries;
        }

        try
        {
            if (new FileInfo(path).Length > MaxMapBytes)
            {
                throw new InvalidDataException("it is too large");
            }

            using var json = JsonDocument.Parse(File.ReadAllText(path), Lenient);
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("replace", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                throw new InvalidDataException("it has no \"replace\" list");
            }

            foreach (var entry in list.EnumerateArray())
            {
                if (Text(entry, "clip") is { Length: > 0 } clip && Text(entry, "with") is { Length: > 0 } with)
                {
                    entries.Add((clip, with, Gain(entry)));
                }
                else
                {
                    _problems.Add($"{MapFile}: an entry without \"clip\" and \"with\" is skipped.");
                }
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            _problems.Add($"{MapFile} cannot be read: {ex.Message}");
        }

        return entries;
    }

    private static string? Text(JsonElement entry, string name) =>
        entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static float Gain(JsonElement entry) =>
        entry.TryGetProperty("gainDb", out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetSingle(out var gain) && float.IsFinite(gain)
            ? Math.Clamp(gain, -MaxGainDb, MaxGainDb)
            : 0f;
}
