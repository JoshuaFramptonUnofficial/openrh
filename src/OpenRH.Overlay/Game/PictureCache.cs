using OpenRH.API.Diagnostics;
using OpenRH.Overlay.Logic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace OpenRH.Overlay.Game;

/// <summary>Loads picture files and keeps the last few. A file that cannot be read is logged once.</summary>
internal sealed class PictureCache
{
    private const int MaxLoaded = 2;
    private const int MaxSide = 4096;
    private const int MaxSourceSide = 16384;
    private const long MaxSourcePixels = 100_000_000;
    private const long MaxFileBytes = 200_000_000;

    private readonly IRhLogger _logger;
    private readonly List<Loaded> _loaded = new();
    private readonly HashSet<string> _unusable = new(StringComparer.OrdinalIgnoreCase);
    private string? _onScreen;

    public PictureCache(IRhLogger logger) => _logger = logger;

    internal sealed record Loaded(string Path, Texture2D Texture, Sprite Sprite);

    public bool IsUnusable(string path) => _unusable.Contains(path);

    public void RetryUnusable() => _unusable.Clear();

    public bool Owns(Sprite sprite) => _loaded.Exists(p => p.Sprite.Pointer == sprite.Pointer);

    /// <summary>The picture a loading screen uses now is never unloaded to make room.</summary>
    public void MarkOnScreen(string path) => _onScreen = path;

    public Loaded? Get(string path)
    {
        var index = _loaded.FindIndex(p => p.Path == path);
        if (index >= 0 && _loaded[index].Texture != null && _loaded[index].Sprite != null)
        {
            var hit = _loaded[index];
            _loaded.RemoveAt(index);
            _loaded.Add(hit);
            return hit;
        }

        if (index >= 0)
        {
            _loaded.RemoveAt(index);
        }

        if (_unusable.Contains(path))
        {
            return null;
        }

        try
        {
            var picture = Load(path);
            _loaded.Add(picture);
            MakeRoom();
            return picture;
        }
        catch (Exception ex)
        {
            _unusable.Add(path);
            _logger.Warn($"Loading picture '{System.IO.Path.GetFileName(path)}' cannot be used: {ex.Message}");
            return null;
        }
    }

    private void MakeRoom()
    {
        for (var i = 0; _loaded.Count > MaxLoaded && i < _loaded.Count - 1;)
        {
            if (_loaded[i].Path == _onScreen)
            {
                i++;
                continue;
            }

            Destroy(_loaded[i].Sprite);
            Destroy(_loaded[i].Texture);
            _loaded.RemoveAt(i);
        }
    }

    private static Loaded Load(string path)
    {
        if (new FileInfo(path).Length > MaxFileBytes)
        {
            throw new InvalidDataException("the file is larger than 200 MB");
        }

        var bytes = File.ReadAllBytes(path);
        if (!ImageHeader.TryReadSize(bytes, out var width, out var height))
        {
            throw new InvalidDataException("it is not a PNG or JPG picture");
        }

        if (width > MaxSourceSide || height > MaxSourceSide || (long)width * height > MaxSourcePixels)
        {
            throw new InvalidDataException($"{width} x {height} is too large");
        }

        var shrink = width > MaxSide || height > MaxSide;
        // Mipmaps make the single shrinking step smooth. They are not needed otherwise.
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: shrink) { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            texture.ignoreMipmapLimit = true;
            if (!ImageConversion.LoadImage(texture, (Il2CppStructArray<byte>)bytes, markNonReadable: !shrink))
            {
                throw new InvalidDataException("the picture data is damaged");
            }

            if (shrink)
            {
                var large = texture;
                texture = Shrink(large);
                Destroy(large);
            }

            texture.name = System.IO.Path.GetFileNameWithoutExtension(path);
            texture.wrapMode = TextureWrapMode.Clamp;
            var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100f, 0u, SpriteMeshType.FullRect);
            // The game unloads unused assets on every load and cannot see that this one is in use.
            sprite.hideFlags = HideFlags.HideAndDontSave;
            sprite.name = "OpenRH loading picture";
            return new Loaded(path, texture, sprite);
        }
        catch
        {
            Destroy(texture);
            throw;
        }
    }

    private static Texture2D Shrink(Texture2D source)
    {
        var scale = (float)MaxSide / Math.Max(source.width, source.height);
        var width = Math.Max(1, (int)MathF.Round(source.width * scale));
        var height = Math.Max(1, (int)MathF.Round(source.height * scale));
        source.filterMode = FilterMode.Trilinear;

        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var active = RenderTexture.active;
        try
        {
            Graphics.Blit(source, target);
            RenderTexture.active = target;
            var result = new Texture2D(width, height, TextureFormat.RGBA32, mipChain: false) { hideFlags = HideFlags.HideAndDontSave };
            result.ReadPixels(new Rect(0f, 0f, width, height), 0, 0);
            result.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            return result;
        }
        finally
        {
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    private static void Destroy(UnityEngine.Object? item)
    {
        if (item != null)
        {
            UnityEngine.Object.Destroy(item);
        }
    }
}
