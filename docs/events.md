# Events

An event tells your mod that something happened, so you do not have to look every frame or patch the game yourself.

<!-- code: sdk/examples/LightningBrightness/LightningBrightness.cs#event -->
```csharp
context.Events.Subscribe<UberpodConvertedEvent>(_ =>
{
    _uberpods++;
    _log.Info($"Uberpod number {_uberpods}.");
});

// A new level starts the count again.
context.Events.Subscribe<SceneLoadedEvent>(_ => _uberpods = 0);
```

| Event | When | Brings |
| --- | --- | --- |
| `GameReadyEvent` | OpenRH has started all mods | The Steam build and the Unity version |
| `SceneLoadedEvent` | A scene has loaded | Its number and name |
| `SceneUnloadedEvent` | A scene was removed | Its number and name |
| `TripodRiseFinishedEvent` | A tripod is out of the ground | `RiseManager` |
| `UberpodConvertedEvent` | A tripod turns into an Uberpod | `Switcher` |
| `ProbeBuiltEvent` | A probe's body was built | `RigBinder` |

The first scene is `MainMenu`. Some fields, such as `TripodController`, are there for later and are always null today.

The objects are the game's own. Turn them into their class to use them:

<!-- code: tools/GuideSamples/Samples.cs#event-object -->
```csharp
context.Events.Subscribe<UberpodConvertedEvent>(e =>
{
    if (e.Switcher is UberPodSwitcher switcher)
    {
        _log.Info($"{switcher.gameObject.name} is an Uberpod now.");
    }
});
```

They may be gone a moment later. Compare them with null before you use one that you kept.

## Your own events

Mods can tell each other things through `context.Events` (`IRhEventBus`). An event is any class of yours. Whoever listens needs a reference to the DLL that has it.

<!-- code: tools/GuideSamples/Samples.cs#own-event -->
```csharp
// In the mod that has something to tell:
context.Events.Publish(new StormStarted(0.8f));

// In the mod that wants to know:
IDisposable listening = context.Events.Subscribe<StormStarted>(storm => _log.Info($"A storm of {storm.Strength:P0}."));
listening.Dispose(); // stops listening
```

An error in one listener does not stop the others. Events come at once, on the thread that sent them. For everything OpenRH sends, that is Unity's main thread.

Missing an event many mods would need? [Ask for it](ask-for-a-feature.md).
