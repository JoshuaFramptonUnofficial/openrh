using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using OpenRH.API.Settings;
using OpenRH.Overlay.Game;
using OpenRH.Overlay.Logic;

namespace OpenRH.Overlay.Pages;

/// <summary>Settings for the loading picture, and the choice of which one comes next.</summary>
internal sealed class LoadingScreensPage
{
    private const string Off = "Off";
    private const string One = "One";
    private const string Random = "Random";
    private const string AllSets = "all";
    private const string PatchId = "openrh.overlay.loading-picture";

    private static readonly string[] Modes = { Off, One, Random };
    private static readonly string[] ModeNames = { "Game default", "One picture", "Random each time" };

    private readonly IRhContext _context;
    private readonly PictureLibrary _library;
    private readonly RandomPicture _random = new();
    private readonly LoadingPictures _pictures;
    private readonly RhSetting<string> _mode;
    private readonly RhSetting<string> _picture;
    private readonly RhSetting<string> _source;
    private IReadOnlyList<string> _pictureNames = Array.Empty<string>();
    private IReadOnlyList<string> _sourceIds = Array.Empty<string>();
    private IReadOnlyList<string> _sourceNames = Array.Empty<string>();
    private PictureFile? _lastShown;

    public LoadingScreensPage(IRhContext context, IRhLogger logger)
    {
        _context = context;
        _mode = new RhSetting<string>(context.Settings, OverlayModule.Id, "LoadingPictureMode", Off, "Off, One or Random.");
        _picture = new RhSetting<string>(context.Settings, OverlayModule.Id, "LoadingPicture", string.Empty, "Picture for mode One, as folder/file name.");
        _source = new RhSetting<string>(context.Settings, OverlayModule.Id, "LoadingPictureSource", AllSets, "Pictures for mode Random: all, own, or the id of a mod.");

        // .../Mods/OpenRH/Assets/<module id>/x
        var assetsRoot = Path.GetDirectoryName(Path.GetDirectoryName(context.Assets.ResolveModuleAssetPath(OverlayModule.Id, "x")))!;
        _library = new PictureLibrary(context.Game.UserDataDirectory, assetsRoot);
        Directory.CreateDirectory(_library.OwnFolder);
        _pictures = new LoadingPictures(Choose, logger);
        Refresh();
        LoadingPictures.Active = _pictures;
        AddPage();
    }

    private void AddPage() => _context.Overlay.AddPage(OverlayModule.Id, "Loading screens", 30)
        .WhenShown(Refresh)
        .Text(Status)
        .Choice("Loading picture", () => ModeNames, () => Math.Max(0, Array.IndexOf(Modes, _mode.Value)), i => _mode.Value = Modes[i],
            "Shown when a game loads and when you respawn.")
        .Choice("Picture", () => _pictureNames, () => IndexOf(_picture.Value), i => _picture.Value = _library.Files[i].Key,
            disabledReason: () => _library.Files.Count == 0 ? "There are no pictures yet."
                : _mode.Value == One ? null : "Used with \"One picture\".")
        .Choice("Pick from", () => _sourceNames, () => IndexOfSource(), i => _source.Value = _sourceIds[i],
            disabledReason: () => _library.Files.Count == 0 ? "There are no pictures yet."
                : _mode.Value == Random ? null : "Used with \"Random each time\".")
        .Picture(Preview)
        .Section("Your own pictures")
        .Text("Put PNG or JPG files in this folder. Wide pictures look best: the edges are cut off when the shape differs from your screen.")
        .Button("Open folder", () => Folders.Open(_library.OwnFolder))
        .Button("Look for new pictures", () =>
        {
            Refresh();
            _context.Overlay.Toast($"{_library.Files.Count} pictures found.");
        });

    private string Status()
    {
        if (_context.Patches.GetResult(PatchId) is { } patch && PlainWords.IsProblem(patch.State))
        {
            return $"Loading pictures do not work right now. {PlainWords.Patch(patch)}";
        }

        if (_mode.Value == One && _picture.Value.Length > 0 && _library.Find(_picture.Value) is null)
        {
            return "The chosen picture is gone, so the game's own is shown.";
        }

        return string.Empty;
    }

    private void Refresh()
    {
        _library.Refresh();
        _pictures.Cache.RetryUnusable();
        _pictureNames = _library.Files.Select(f => f.SetId == PictureLibrary.OwnSetId ? f.Name : $"{SetName(f.SetId)}: {f.Name}").ToArray();
        _sourceIds = _library.SetIds.Prepend(AllSets).ToArray();
        _sourceNames = _sourceIds.Select(id => id == AllSets ? "All pictures" : SetName(id)).ToArray();
    }

    private string SetName(string id) => id == PictureLibrary.OwnSetId
        ? "Your own pictures"
        : _context.Loaded.Modules.FirstOrDefault(m => m.Id == id)?.Name ?? id;

    private PictureFile? Choose(long originalPicture)
    {
        _lastShown = _mode.Value switch
        {
            One => Selected(),
            Random => _random.For(originalPicture, Environment.TickCount64 / 1000.0, Pool()),
            _ => null
        };
        return _lastShown;
    }

    private PictureFile? Selected() => _library.Find(_picture.Value);

    private IReadOnlyList<PictureFile> Pool() => _library.Files
        .Where(f => (IndexOfSource() == 0 || f.SetId == _source.Value) && !_pictures.Cache.IsUnusable(f.Path))
        .ToArray();

    private object? Preview()
    {
        var file = _mode.Value switch
        {
            One => Selected(),
            Random => _lastShown,
            _ => null
        };
        return file is null ? null : _pictures.Cache.Get(file.Path)?.Texture;
    }

    private int IndexOf(string key)
    {
        for (var i = 0; i < _library.Files.Count; i++)
        {
            if (string.Equals(_library.Files[i].Key, key, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    // A set that was removed counts as "all".
    private int IndexOfSource() => Math.Max(0, Array.IndexOf(_sourceIds.ToArray(), _source.Value));
}
