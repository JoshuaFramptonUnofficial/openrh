using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Settings;
using OpenRH.Overlay.Game;
using OpenRH.Overlay.Logic;

namespace OpenRH.Overlay.Pages;

/// <summary>Sound sets that mods ship, and the player's own sound files.</summary>
internal sealed class SoundsPage
{
    private const char Separator = '|';
    private const string NameList = "Game sound names.txt";

    private readonly IRhContext _context;
    private readonly IRhLogger _logger;
    private readonly SoundLibrary _library;
    private readonly SoundReplacer _replacer;
    private readonly RhFaultGuard _guard;
    private readonly Action _update;
    private readonly RhOverlayPage _page;
    private readonly RhSetting<string> _off;
    private readonly RhSetting<string> _seen;
    private readonly Dictionary<string, RhSetting<string>> _chosen = new();
    private readonly Dictionary<string, int> _listenTo = new();
    private HashSet<string> _offFiles;
    private HashSet<string> _seenNames;
    private HashSet<string> _loadedNames = new(StringComparer.Ordinal);
    private IReadOnlyList<RhListRow> _usedRows = Array.Empty<RhListRow>();
    private IReadOnlyList<RhListRow> _unusedRows = Array.Empty<RhListRow>();
    private (int Remaining, string? Playing) _rowsShow;
    private string? _playing;

    public SoundsPage(IRhContext context, IRhLogger logger)
    {
        _context = context;
        _logger = logger;
        _off = new RhSetting<string>(context.Settings, OverlayModule.Id, "SoundsOff", string.Empty, "Own sound files that are switched off.");
        _seen = new RhSetting<string>(context.Settings, OverlayModule.Id, "SoundsSeen", string.Empty, "Names of own sounds that were found in the game before.");
        _offFiles = Split(_off.Value, StringComparer.OrdinalIgnoreCase);
        _seenNames = Split(_seen.Value, StringComparer.Ordinal);

        // .../Mods/OpenRH/Assets/<module id>/x
        var assetsRoot = Path.GetDirectoryName(Path.GetDirectoryName(context.Assets.ResolveModuleAssetPath(OverlayModule.Id, "x")))!;
        _library = new SoundLibrary(context.Game.UserDataDirectory, assetsRoot);
        Directory.CreateDirectory(_library.OwnFolder);
        _replacer = new SoundReplacer(logger);
        _guard = new RhFaultGuard("sounds", onTrip: logger.Error);
        _update = _replacer.Update;
        _page = context.Overlay.AddPage(OverlayModule.Id, "Sounds", 35);
        _page.WhenShown(() =>
        {
            LookForNames();
            Build();
        });
    }

    /// <summary>Call when all modules are loaded.</summary>
    public void Start() => _guard.Run(() => Reload(retryFailed: false));

    /// <summary>Call once per frame.</summary>
    public void Update() => _guard.Run(_update);

    private void Reload(bool retryFailed)
    {
        _library.Refresh();
        foreach (var id in _library.Sets.Select(s => s.ModuleId).Distinct().Where(id => !_chosen.ContainsKey(id)))
        {
            _chosen[id] = new RhSetting<string>(_context.Settings, OverlayModule.Id, $"SoundSet_{id}", string.Empty, "The sound set of this mod that is on; empty for none.");
        }

        Apply(retryFailed);
    }

    private void Apply(bool retryFailed = false)
    {
        _replacer.Set(_library.Choose(id => IsRunning(id) ? _chosen[id].Value : string.Empty, _offFiles.Contains), retryFailed);
        BuildRows();
    }

    private void Build()
    {
        _page.Clear();
        _page.Text(Status).Section("Sounds from mods");
        var modules = _library.Sets.GroupBy(s => s.ModuleId).ToArray();
        if (modules.Length == 0)
        {
            _page.Text("None of your mods comes with extra sounds.");
        }

        foreach (var module in modules)
        {
            AddModule(module.Key, module.ToArray());
        }

        _page.Section("Your own sounds")
            .Text("Put WAV, OGG or MP3 files in this folder. Name each one like the game sound it replaces, for example Click.wav. They win over the sounds from mods.")
            .Button("Open folder", () => Folders.Open(_library.OwnFolder))
            .Button("Reload", () =>
            {
                Reload(retryFailed: true);
                LookForNames();
                Build();
            }, "Use this after you added or changed files.")
            .Button("Save a list of names", SaveNames, $"Writes the names of all sounds the game has loaded right now to \"{NameList}\" in the folder. Do it during a game to get the most.")
            .List(() => Rows(ref _usedRows), "There are no sounds here yet.")
            .Section("Files without effect")
            .List(() => Rows(ref _unusedRows), "None.");
        BuildRows();
    }

    private void AddModule(string id, SoundSet[] sets)
    {
        var setting = _chosen[id];
        var names = sets.Select(s => s.Name).Prepend("Game default").ToArray();
        _page.Choice(ModuleName(id), () => names, () => Math.Max(0, Array.IndexOf(names, setting.Value, 1)),
            i =>
            {
                setting.Value = i == 0 ? string.Empty : names[i];
                Apply();
                Build();
            },
            "Works within seconds, also during a game. Sounds that are already playing finish first.",
            () => IsRunning(id) ? null : "This mod is not running.");

        var set = Array.Find(sets, s => s.Name == setting.Value);
        if (set is null || !IsRunning(id))
        {
            return;
        }

        var files = set.Folder.Files;
        var fileNames = files.Select(f => f.Source.Name).ToArray();
        _page.Choice($"Listen to {set.Name}", () => fileNames, () => Math.Min(_listenTo.GetValueOrDefault(id), files.Count - 1), i => _listenTo[id] = i)
            .Button("Play or stop", () => PlayOrStop(files[Math.Min(_listenTo.GetValueOrDefault(id), files.Count - 1)].Source));
        foreach (var problem in set.Folder.Problems)
        {
            _page.Text(problem);
        }
    }

    private string Status()
    {
        if (_guard.IsTripped)
        {
            return "Replacing sounds does not work with this game version.";
        }

        return _replacer.Remaining > 0 ? $"Loading sounds: {_replacer.Remaining} to go." : string.Empty;
    }

    /// <summary>The rows are only built again when something in them changed.</summary>
    private IReadOnlyList<RhListRow> Rows(ref IReadOnlyList<RhListRow> rows)
    {
        if (_playing is not null && !_replacer.IsPlaying(_playing))
        {
            _playing = null;
        }

        if (_rowsShow != (_replacer.Remaining, _playing))
        {
            BuildRows();
        }

        return rows;
    }

    private void BuildRows()
    {
        _rowsShow = (_replacer.Remaining, _playing);
        var (used, unused) = (new List<RhListRow>(), new List<RhListRow>());
        foreach (var file in _library.Own.Files)
        {
            var isOff = _offFiles.Contains(file.FileName);
            var problem = _replacer.ErrorOf(file.Source) is { } error ? $"It cannot be used: {error}." : WhyUnknown(file);
            var actions = new List<RhRowAction>
            {
                new(file.Source.Path == _playing ? "Stop" : "Play", () => PlayOrStop(file.Source)),
                new(isOff ? "Turn on" : "Turn off", () => Switch(file.FileName))
            };
            (problem is null ? used : unused).Add(new RhListRow(file.FileName, actions.ToArray())
            {
                Detail = problem ?? (isOff ? "Off." : $"On. Replaces {string.Join(", ", file.Clips.Where(IsKnown))}.")
            });
        }

        unused.AddRange(_library.Own.Problems.Select(p => new RhListRow(p)));
        (_usedRows, _unusedRows) = (used, unused);
    }

    private string? WhyUnknown(SoundFile file)
    {
        if (file.Clips.Any(IsKnown))
        {
            return null;
        }

        var name = file.Clips.Count > 0 ? file.Clips[0] : file.Source.Name;
        return SoundLibrary.OtherCapitals(name, _loadedNames) is { } right
            ? $"The game's sound is called \"{right}\". Capital letters have to match."
            : $"The game has not loaded a sound called \"{name}\" so far. If the name is right, it is used as soon as the game loads it.";
    }

    private bool IsKnown(string clip) => clip == SoundLibrary.LoadingMusic || _seenNames.Contains(clip) || _loadedNames.Contains(clip);

    private void LookForNames()
    {
        var clips = _library.Own.Files.SelectMany(f => f.Clips).ToArray();
        if (clips.All(IsKnown))
        {
            return;
        }

        _guard.Run(() => _loadedNames = LoadedSounds.Names());
        _seenNames = clips.Where(IsKnown).ToHashSet(StringComparer.Ordinal);
        _seen.Value = string.Join(Separator, _seenNames.OrderBy(n => n, StringComparer.Ordinal));
    }

    private void SaveNames()
    {
        var names = LoadedSounds.Names().Where(n => n.Length > 0).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
        File.WriteAllLines(Path.Combine(_library.OwnFolder, NameList), names);
        _context.Overlay.Toast($"{names.Length} names saved.");
    }

    private void PlayOrStop(SoundSource source)
    {
        if (_replacer.IsPlaying(source.Path))
        {
            _replacer.Stop();
            _playing = null;
            return;
        }

        if (_replacer.ErrorOf(source) is { } error)
        {
            _context.Overlay.Toast($"{source.Name} cannot be played: {error}.");
            return;
        }

        _replacer.Play(source);
        _playing = source.Path;
    }

    private void Switch(string fileName)
    {
        if (!_offFiles.Remove(fileName))
        {
            _offFiles.Add(fileName);
        }

        _off.Value = string.Join(Separator, _offFiles.OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        Apply();
    }

    private string ModuleName(string id) => _context.Loaded.Modules.FirstOrDefault(m => m.Id == id)?.Name ?? id;

    // A folder without a module of that name belongs to a mod that is only files.
    private bool IsRunning(string id) => _context.Loaded.Modules.FirstOrDefault(m => m.Id == id) is not { } module || module.Status == "Active";

    private static HashSet<string> Split(string value, StringComparer comparer) =>
        value.Split(Separator, StringSplitOptions.RemoveEmptyEntries).ToHashSet(comparer);
}
