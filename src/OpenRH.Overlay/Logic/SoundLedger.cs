namespace OpenRH.Overlay.Logic;

/// <summary>One state of a sound file: a changed file is a new version.</summary>
internal readonly record struct SoundVersion(string Path, float GainDb, long Changed, long Size)
{
    public static SoundVersion Of(SoundSource source)
    {
        var info = new FileInfo(source.Path);
        return new SoundVersion(source.Path, source.GainDb, info.Exists ? info.LastWriteTimeUtc.Ticks : 0, info.Exists ? info.Length : 0);
    }
}

/// <summary>
/// One clip object: a file, loaded to stand for one game clip. A file that replaces several game clips is
/// loaded once for each, because the object is all that later tells which of them it replaced.
/// </summary>
internal readonly record struct SoundCopy(SoundVersion File, string StandsFor)
{
    public string FileName => Path.GetFileNameWithoutExtension(File.Path);

    /// <summary>For every replaced clip the copy to play.</summary>
    public static Dictionary<string, SoundCopy> For(IReadOnlyDictionary<string, SoundSource> replacements, Func<SoundSource, SoundVersion> versionOf)
    {
        var result = new Dictionary<string, SoundCopy>(StringComparer.Ordinal);
        foreach (var file in replacements.GroupBy(r => r.Value.Path))
        {
            var mapped = file.Where(r => r.Key != r.Value.Name).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
            foreach (var (clip, source) in mapped)
            {
                result[clip] = new SoundCopy(versionOf(source), clip);
            }

            // The name of a file with entries in sounds.json is rarely a game clip as well: no copy of its own.
            foreach (var (clip, source) in file.Where(r => r.Key == r.Value.Name))
            {
                result[clip] = mapped.Length > 0 ? result[mapped[0].Key] : new SoundCopy(versionOf(source), clip);
            }
        }

        return result;
    }
}

/// <summary>What the ledger needs from the game.</summary>
internal interface ISoundGame<TClip>
    where TClip : class
{
    bool Same(TClip a, TClip b);
    void Rename(TClip clip, string name);

    /// <summary>Undoes all replacements, then makes these, together with those of the game's sound and weapon mods.</summary>
    void Replace(IReadOnlyDictionary<string, TClip> clips);

    /// <summary>What the game plays instead of this clip now, no matter who asked for it.</summary>
    TClip? Replacement(string clip);

    /// <summary>The game's own clips of these names. A name that several clips share is left out.</summary>
    IReadOnlyDictionary<string, TClip> Originals(IReadOnlyCollection<string> names);
}

/// <summary>
/// Remembers every clip that was ever given to the game. The game swaps clips in prefabs too, and an object
/// spawned meanwhile has our clip from the start: the game's undo does not know it. So a clip that is no
/// longer wanted gets a name of its own and an entry that leads from this name to whatever belongs there now.
/// Such entries touch nothing but our own clips, and the clips are never unloaded.
/// </summary>
internal sealed class SoundLedger<TClip>
    where TClip : class
{
    private readonly ISoundGame<TClip> _game;
    private readonly Dictionary<SoundCopy, Given> _given = new();
    private Dictionary<string, SoundCopy> _active = new(StringComparer.Ordinal);
    private Dictionary<string, TClip> _handed = new(StringComparer.Ordinal);

    private sealed class Given
    {
        public Given(TClip clip, int number) => (Clip, Number) = (clip, number);
        public TClip Clip { get; }
        public int Number { get; }
        public string? Name { get; set; }
    }

    public SoundLedger(ISoundGame<TClip> game) => _game = game;

    /// <summary>False once the game has the clip: any object may refer to it until the game closes.</summary>
    public bool MayUnload(SoundCopy copy) => !_given.ContainsKey(copy);

    /// <summary>True once the game has had any clip of ours.</summary>
    public bool HasGiven => _given.Count > 0;

    /// <summary>How many game clips are replaced.</summary>
    public int Count => _active.Count;

    /// <summary>Switches to these replacements. False when there was nothing to change.</summary>
    public bool Switch(IReadOnlyDictionary<string, SoundCopy> wanted, Func<SoundCopy, TClip?> loaded)
    {
        var active = new Dictionary<string, SoundCopy>(StringComparer.Ordinal);
        foreach (var (name, copy) in wanted)
        {
            if (!_given.ContainsKey(copy) && loaded(copy) is { } clip)
            {
                _given[copy] = new Given(clip, _given.Count + 1);
            }

            if (_given.ContainsKey(copy))
            {
                active[name] = copy;
            }
        }

        if (active.Count == _active.Count && active.All(a => _active.TryGetValue(a.Key, out var old) && old == a.Value))
        {
            return false;
        }

        _active = active;
        foreach (var (copy, given) in _given)
        {
            var name = NameOf(copy, given);
            if (given.Name != name)
            {
                _game.Rename(given.Clip, name);
                given.Name = name;
            }
        }

        _handed = Build(copy => _active.TryGetValue(copy.StandsFor, out var now) ? _given[now].Clip : null);
        _game.Replace(_handed);
        Correct();
        return true;
    }

    /// <summary>
    /// Call when the replacements of other mods have changed. They win or lose against ours by the game's
    /// rules, and the entries of our old clips have to lead to the winner.
    /// </summary>
    public void Correct()
    {
        if (!_given.Any(g => NeedsEntry(g.Key, g.Value)))
        {
            return;
        }

        var corrected = Build(copy => _game.Replacement(copy.StandsFor));
        if (corrected.Count != _handed.Count || corrected.Any(c => !_handed.TryGetValue(c.Key, out var old) || !_game.Same(old, c.Value)))
        {
            _handed = corrected;
            _game.Replace(corrected);
        }
    }

    private Dictionary<string, TClip> Build(Func<SoundCopy, TClip?> replacement)
    {
        var map = _active.ToDictionary(a => a.Key, a => _given[a.Value].Clip, StringComparer.Ordinal);
        var unreplaced = new List<(string Name, string StandsFor)>();
        foreach (var (copy, given) in _given.Where(g => NeedsEntry(g.Key, g.Value)))
        {
            if (replacement(copy) is { } clip)
            {
                map[given.Name!] = clip;
            }
            else
            {
                unreplaced.Add((given.Name!, copy.StandsFor));
            }
        }

        if (unreplaced.Count > 0)
        {
            var originals = _game.Originals(unreplaced.Select(u => u.StandsFor).ToHashSet(StringComparer.Ordinal));
            foreach (var (name, standsFor) in unreplaced)
            {
                // Without one certain original our clip stays: an old sound is better than a wrong one or none.
                if (originals.TryGetValue(standsFor, out var original))
                {
                    map[name] = original;
                }
            }
        }

        return map;
    }

    private static bool NeedsEntry(SoundCopy copy, Given given) => given.Name != copy.StandsFor;

    // The game ties some timing and loudness to clip names, so a file named like the clip keeps that name while it plays.
    private string NameOf(SoundCopy copy, Given given) =>
        copy.FileName == copy.StandsFor && _active.TryGetValue(copy.StandsFor, out var now) && now == copy
            ? copy.FileName
            : $"{copy.FileName} (OpenRH {given.Number})";
}
