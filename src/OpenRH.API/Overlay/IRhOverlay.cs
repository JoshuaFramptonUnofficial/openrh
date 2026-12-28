namespace OpenRH.API.Overlay;

/// <summary>
/// The in-game overlay as mods see it. Mods describe pages; they never draw. Without the overlay
/// module installed the calls still work and simply show nothing.
/// </summary>
public interface IRhOverlay
{
    /// <summary>True while the overlay is on screen. Mods must ignore their own hotkeys and mouse input then.</summary>
    bool IsOpen { get; }

    /// <summary>
    /// Adds a page, or returns the existing one with the same module id and title.
    /// Pages are listed by <paramref name="order"/>, then by title.
    /// </summary>
    RhOverlayPage AddPage(string moduleId, string title, int order = 100);

    /// <summary>Shows a short message on screen, also while the overlay is closed.</summary>
    void Toast(string message);
}

/// <summary>
/// Implemented by the module that draws the overlay.
/// </summary>
public interface IRhOverlayRenderer
{
    /// <summary>True while the overlay is on screen.</summary>
    bool IsOpen { get; }

    /// <summary>Shows a short message.</summary>
    void ShowToast(string message);
}

/// <summary>
/// Holds the pages of all mods and hands them to whichever renderer is attached.
/// All calls are expected on Unity's main thread.
/// </summary>
public sealed class RhOverlayRegistry : IRhOverlay
{
    private readonly List<RhOverlayPage> _pages = new();
    private IRhOverlayRenderer? _renderer;

    /// <summary>All pages, in the order they are listed.</summary>
    public IReadOnlyList<RhOverlayPage> Pages => _pages;

    /// <summary>Increases whenever a page is added, so a renderer can refresh its page list.</summary>
    public int Revision { get; private set; }

    /// <inheritdoc/>
    public bool IsOpen => _renderer?.IsOpen ?? false;

    /// <inheritdoc/>
    public RhOverlayPage AddPage(string moduleId, string title, int order = 100)
    {
        if (string.IsNullOrWhiteSpace(moduleId) || string.IsNullOrWhiteSpace(title))
        {
            throw new ArgumentException("A page needs a module id and a title.");
        }

        var existing = _pages.Find(p => p.ModuleId == moduleId && p.Title == title);
        if (existing is not null)
        {
            return existing;
        }

        var page = new RhOverlayPage(moduleId, title, order);
        var index = _pages.FindIndex(p =>
            p.Order > order || (p.Order == order && string.Compare(p.Title, title, StringComparison.OrdinalIgnoreCase) > 0));
        _pages.Insert(index < 0 ? _pages.Count : index, page);
        Revision++;
        return page;
    }

    /// <inheritdoc/>
    public void Toast(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            _renderer?.ShowToast(message);
        }
    }

    /// <summary>Connects the renderer. Dispose the result to detach it. Only one can be attached.</summary>
    public IDisposable AttachRenderer(IRhOverlayRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (_renderer is not null)
        {
            throw new InvalidOperationException("An overlay renderer is already attached.");
        }

        _renderer = renderer;
        return new Attachment(this, renderer);
    }

    private sealed class Attachment : IDisposable
    {
        private readonly RhOverlayRegistry _owner;
        private readonly IRhOverlayRenderer _renderer;

        public Attachment(RhOverlayRegistry owner, IRhOverlayRenderer renderer)
        {
            _owner = owner;
            _renderer = renderer;
        }

        public void Dispose()
        {
            if (ReferenceEquals(_owner._renderer, _renderer))
            {
                _owner._renderer = null;
            }
        }
    }
}
