using System.Runtime.CompilerServices;
using OpenRH.API.Diagnostics;
using OpenRH.API.Patching;
using OpenRH.Overlay.Logic;
using UnityEngine;

namespace OpenRH.Overlay.Game;

/// <summary>Puts the player's picture on the game's loading screens.</summary>
internal sealed class LoadingPictures
{
    private readonly Func<long, PictureFile?> _choose;
    private readonly IRhLogger _logger;
    private readonly RhFaultGuard _guard;

    public LoadingPictures(Func<long, PictureFile?> choose, IRhLogger logger)
    {
        _choose = choose;
        _logger = logger;
        _guard = new RhFaultGuard("loading pictures", maxConsecutiveErrors: 3, onTrip: logger.Error);
        Cache = new PictureCache(logger);
    }

    public static LoadingPictures? Active { get; set; }

    public PictureCache Cache { get; }

    public void Apply(object look) => _guard.Run(() => Replace(look));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Replace(object instance)
    {
        var look = (Il2Cpp.WotWLoadingLook)instance;
        var image = look.Art;
        if (image == null || !image.enabled)
        {
            return;
        }

        var original = image.sprite;
        if (original == null || Cache.Owns(original))
        {
            return;
        }

        var file = _choose(original.Pointer.ToInt64());
        var picture = file is null ? null : Cache.Get(file.Path);
        if (picture is null)
        {
            return;
        }

        Cache.MarkOnScreen(file!.Path);
        image.sprite = picture.Sprite;

        // The screen fits the picture to the display, without distortion, when this size differs.
        look._lastFit = new Vector2(-1f, -1f);
        _logger.Debug($"Loading picture: {file.Key}");
    }
}

/// <summary>
/// The start, chapter and respawn screens all show their picture through WotWLoadingLook. Both of its
/// ways to set one (Build and SetArt) end in UpdateCredit, which also looks up the credit line for the
/// picture that is set by then.
/// </summary>
[RhSafePatch("openrh.overlay.loading-picture", "WotWLoadingLook", "UpdateCredit", 27655002, 27696340, 27720280, 27748924,
    Description = "Shows the player's own picture on loading screens.")]
internal static class LoadingPicturePatch
{
    internal static void Prefix(object __instance) => LoadingPictures.Active?.Apply(__instance);
}
