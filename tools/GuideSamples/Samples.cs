using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using OpenRH.API;
using OpenRH.API.Assets;
using OpenRH.API.Diagnostics;
using OpenRH.API.Events;
using OpenRH.API.Overlay;
using OpenRH.API.Patching;
using UnityEngine;

namespace GuideSamples;

#region needs-mod
[OpenRhModule(ModInfo.Id, ModInfo.Name, ModInfo.Version, ModInfo.Author,
    RequiredDataModIds = new[] { "id.of.the.wotwmod" })]
#endregion
public sealed class Samples : OpenRhModule
{
    private readonly List<Light> _lights = new();
    private IRhLogger _log = null!;

    public override void OnInitialize(IRhContext context)
    {
        _log = context.CreateLogger(ModInfo.Name);

        #region event-object
        context.Events.Subscribe<UberpodConvertedEvent>(e =>
        {
            if (e.Switcher is UberPodSwitcher switcher)
            {
                _log.Info($"{switcher.gameObject.name} is an Uberpod now.");
            }
        });
        #endregion

        #region own-event
        // In the mod that has something to tell:
        context.Events.Publish(new StormStarted(0.8f));

        // In the mod that wants to know:
        IDisposable listening = context.Events.Subscribe<StormStarted>(storm => _log.Info($"A storm of {storm.Strength:P0}."));
        listening.Dispose(); // stops listening
        #endregion

        #region list
        context.Overlay.AddPage(ModInfo.Id, "Lights")
            .List(() => _lights.Select(light => new RhListRow(
                    light.name,
                    new RhRowAction(light.enabled ? "Off" : "On", () => light.enabled = !light.enabled))
                { Detail = $"Brightness {light.intensity:0}" }).ToList(),
                emptyText: "No lights yet.");
        #endregion

        #region sound
        var file = context.Assets.ResolveModuleAssetPath(ModInfo.Id, "bell.wav");
        var wav = WavPcmParser.ParseFile(file);
        var clip = AudioClip.Create("bell", wav.SampleFrames, wav.Channels, wav.SampleRate, false);
        clip.SetData((Il2CppStructArray<float>)wav.Samples, 0);
        clip.hideFlags = HideFlags.HideAndDontSave; // or the game removes it with the next level
        #endregion

        #region picture
        var picture = new Texture2D(2, 2) { hideFlags = HideFlags.HideAndDontSave };
        ImageConversion.LoadImage(picture, (Il2CppStructArray<byte>)File.ReadAllBytes(context.Assets.ResolveModuleAssetPath(ModInfo.Id, "map.png")));
        context.Overlay.AddPage(ModInfo.Id, "Map").Picture(() => picture);
        #endregion

        #region component
        if (!context.Components.RegisterInIl2Cpp<Spinner>(out var problem))
        {
            _log.Error($"Spinner cannot be used: {problem}");
        }
        #endregion

        #region bundle
        var path = context.Assets.ResolveModuleAssetPath(ModInfo.Id, "lamp.bundle");
        if (!context.Assets.TryLoadAssetBundle(path, out var bundle, out var error)
            || !context.Assets.TryLoadAssetFromBundle(bundle!, "Lamp", typeof(GameObject), out var lamp, out error))
        {
            _log.Error($"The lamp cannot be loaded: {error}");
        }
        #endregion
    }
}

internal sealed record StormStarted(float Strength);

#region component-class
public sealed class Spinner : MonoBehaviour
{
    public Spinner(IntPtr pointer) : base(pointer) { } // the game needs this one

    private void Update() => transform.Rotate(0f, 90f * Time.deltaTime, 0f);
}
#endregion

#region guard
[RhSafePatch("openrh.guide-samples.guard", "LightningStrikeFlash", "Awake")]
internal static class GuardedPatch
{
    private static readonly RhFaultGuard Guard = new("lightning colour", onTrip: OpenRhRuntime.RequireCurrent().CreateLogger(ModInfo.Name).Warn);

    public static void Postfix(LightningStrikeFlash __instance) => Guard.Run(() =>
    {
        __instance.GetComponent<Light>().color = Color.red;
    });
}
#endregion

#region overload
[RhSafePatch("openrh.guide-samples.overload", "UnityEngine.AudioSource", "PlayOneShot",
    ParameterTypeNames = new[] { "AudioClip", "Single" })]
#endregion
internal static class OverloadPatch
{
    public static void Prefix(ref float volumeScale) => volumeScale *= 1f;
}
