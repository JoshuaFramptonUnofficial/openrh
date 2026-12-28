# API reference

Everything in `OpenRH.API`, version 0.3.3. This page is made from the code, and your editor shows the same descriptions. To learn how the parts work together, read the guides first.

## OpenRH.API

### IRhContext

`interface IRhContext`

Everything OpenRH offers your mod. You get it in `OpenRhModule.OnInitialize`.

| Member | What it does |
| --- | --- |
| `Version ApiVersion { get; }` | The running version of OpenRH. |
| `IRhGameInfo Game { get; }` | The game folder, its build, and which mods are on. |
| `ISafePatchRegistry Patches { get; }` | What became of every patch. Patches marked with `RhSafePatchAttribute` are applied for you. |
| `IRhEventBus Events { get; }` | What happens in the game. |
| `IRhComponentRegistry Components { get; }` | Makes your own components known to the game. |
| `IRhAssetLoader Assets { get; }` | Your mod's files and Unity asset bundles. |
| `IRhSettingsStore Settings { get; }` | Saved settings. `RhSetting` is the easier way to use them. |
| `IRhOverlay Overlay { get; }` | Pages and messages in the in-game overlay. |
| `IRhLoadedMods Loaded { get; }` | What is loaded in this session, for display. Complete once OnGameReady runs. |
| `IRhLogger CreateLogger(string scope)` | A log of your own. Its lines carry `scope` as their source. |

### OpenRhModule

`abstract class OpenRhModule`

The start of every mod: inherit from it and override what you need. A mod that uses the loader directly can reach OpenRH through `OpenRhRuntime.Current` instead.

| Member | What it does |
| --- | --- |
| `virtual void OnInitialize(IRhContext context)` | Comes once, at the start of the game, before this module's patches are applied. Read settings and add pages here. An error here switches the whole module off. |
| `virtual void OnGameReady(IRhContext context)` | Comes once, when all modules have started and their patches are applied. |
| `virtual void OnShutdown()` | Comes when the game closes normally. |
| `virtual void OnUpdate()` | Comes every frame. Keep it short. |
| `virtual void OnFixedUpdate()` | Comes at the fixed pace of the game's physics. |
| `virtual void OnLateUpdate()` | Comes every frame, after all `Update` calls. The place for cameras and for moving bones. |
| `virtual void OnGui()` | Comes several times a frame, for drawing with Unity's `GUI`. For settings use an overlay page instead. |
| `virtual void OnSceneLoaded(int buildIndex, string sceneName)` | Comes when a scene has finished loading. |
| `virtual void OnSceneUnloaded(int buildIndex, string sceneName)` | Comes when a scene was removed. |

### OpenRhModuleAttribute

`class OpenRhModuleAttribute : Attribute`

Metadata describing an OpenRH code module.

| Member | What it does |
| --- | --- |
| `new OpenRhModuleAttribute(string id, string name, string version, string author)` | Describes the module. Every module needs this. |
| `string Id { get; }` | A name that never changes, such as `yourname.your-mod`. Settings, assets and other mods refer to it. |
| `string Name { get; }` | The name players see. |
| `string Version { get; }` | The mod's version, such as `1.0.0`. |
| `string Author { get; }` | Who made it. |
| `string[] RequiredDataModIds { get; set; }` | Optional base .wotwmod IDs; when non-empty, OpenRH only activates the module if at least one listed data mod is active in the player's profile. |

### OpenRhRuntime

`static class OpenRhRuntime`

Global entry point initialized by OpenRH.Core before any game mods load.

| Member | What it does |
| --- | --- |
| `static IRhContext? Current { get; }` | The running OpenRH, or null before it has started. |
| `static bool IsInitialized { get; }` | True once OpenRH has started. |
| `static IRhContext RequireCurrent()` | The running OpenRH. Throws when it is not there. |
| `static void Initialize(IRhContext context)` | Called once at the start. For OpenRH itself; a mod does not need it. |
| `static void Reset()` | Used by tests. For OpenRH itself; a mod does not need it. |

### OpenRhVersion

`static class OpenRhVersion`

Semantic version constants and simple comparison helpers for OpenRH API compatibility checks.

| Member | What it does |
| --- | --- |
| `const string CurrentString` | The version of OpenRH this file belongs to, as text. |
| `static Version Current` | The same version, for comparing. |
| `static bool TryParse(string? raw, out Version version)` | Reads a version such as `0.3.1` or `v0.3.1-beta.1`. |
| `static bool IsSatisfied(string? minimumRequired, Version? actual = null)` | True when the version is at least the required one. Compares with the running OpenRH unless `actual` is given. |

### RequiresOpenRhAttribute

`class RequiresOpenRhAttribute : Attribute`

Declares the minimum OpenRH version required by a mod assembly.

| Member | What it does |
| --- | --- |
| `new RequiresOpenRhAttribute(string minimumVersion)` | States the oldest OpenRH the mod works with. On an older one the mod stays off and the log says why. |
| `string MinimumVersion { get; }` | The oldest OpenRH the mod works with. |

## OpenRH.API.Assets

### IRhAssetLoader

`interface IRhAssetLoader`

Finds the files your mod ships and loads Unity asset bundles.

| Member | What it does |
| --- | --- |
| `string ResolveModuleAssetPath(string moduleId, string relativePath)` | The full path of a file in `Mods/OpenRH/Assets/<moduleId>/`. Throws when the path would leave that folder. |
| `bool TryLoadAssetBundle(string filePath, out object? bundle, out string? error)` | Loads a Unity asset bundle. False, with the reason in `error`, when it does not work. |
| `bool TryLoadAssetFromBundle(object bundle, string assetName, Type assetType, out object? asset, out string? error)` | Takes one asset out of a loaded bundle, such as a prefab or a texture. |
| `bool TryUnloadAssetBundle(object bundle, bool unloadAllLoadedObjects = false)` | Closes a bundle. With `unloadAllLoadedObjects` everything taken out of it disappears from the game too. |

### WavPcmData

`record WavPcmData`

A decoded sound.

| Member | What it does |
| --- | --- |
| `new WavPcmData(int Channels, int SampleRate, float[] Samples)` | A decoded sound. |
| `int Channels { get; init; }` | 1 for mono, 2 for stereo. |
| `int SampleRate { get; init; }` | Samples a second, such as 48000. |
| `float[] Samples { get; init; }` | The values from -1 to 1. With two channels: left, right, left, right. |
| `int SampleFrames { get; }` | Samples for each channel. |

### WavPcmParser

`static class WavPcmParser`

Dependency-free RIFF WAV decoder (PCM 8, 16, 24 and 32 bit, and 32-bit float) so OpenRH modules can create Unity AudioClips at runtime without needing a matching Unity Editor.

| Member | What it does |
| --- | --- |
| `static WavPcmData ParseFile(string path)` | Reads a WAV file. |
| `static WavPcmData Parse(ReadOnlySpan<byte> data)` | Reads a WAV from memory. Throws `InvalidDataException` when it is not one, or has a format it does not know. |

## OpenRH.API.Components

### IRhComponentRegistry

`interface IRhComponentRegistry`

Makes components you wrote yourself (MonoBehaviour) known to the game.

| Member | What it does |
| --- | --- |
| `bool IsRegistered(Type componentType)` | True when the game already knows this component. |
| `bool RegisterInIl2Cpp(Type componentType, out string? error)` | Makes your own MonoBehaviour known to the game, once, before it is added to an object. False, with the reason, when it does not work. |
| `bool RegisterInIl2Cpp<T>(out string? error)` | Makes your own MonoBehaviour known to the game, once, before it is added to an object. False, with the reason, when it does not work. |

## OpenRH.API.Diagnostics

### IRhLoadedMods

`interface IRhLoadedMods`

Read-only view of what the loader found in this session.

| Member | What it does |
| --- | --- |
| `IReadOnlyList<ModuleSummary> Modules { get; }` | Every OpenRH module that was found, including the ones that are not running. |
| `IReadOnlyList<string> LegacyMelonMods { get; }` | Code mods that use the loader directly, as "Name vVersion (Author)". |
| `string RuntimeHost { get; }` | The loader underneath and its version. |

### IRhLogger

`interface IRhLogger`

Writes to the loader's log, which Redline shows on its OpenRH page.

| Member | What it does |
| --- | --- |
| `void Info(string message)` | Something worth knowing. |
| `void Warn(string message)` | Something went wrong and the mod copes. |
| `void Error(string message)` | Something does not work. |
| `void Debug(string message)` | Only written when the loader's debug mode is on. |

### RhFaultGuard

`class RhFaultGuard`

Runs code that comes every frame and gives up after several errors in a row, so a broken part of a mod does not fill the log or slow the game. OpenRH does this for the callbacks of your module; use it yourself inside patches. The idea comes from Ztmy Loader.

| Member | What it does |
| --- | --- |
| `new RhFaultGuard(string featureName, int maxConsecutiveErrors = 5, Action<string>? onTrip = null)` | Creates a guard. `onTrip` gets one line for the log when it gives up. |
| `bool IsTripped { get; }` | True once it has given up. |
| `int ConsecutiveErrors { get; }` | How many errors came in a row so far. |
| `bool Run(Action action)` | Runs the action and catches its errors. False when it failed or the guard has given up. |
| `void Reset()` | Starts again from zero. |

## OpenRH.API.Events

### GameReadyEvent

`record GameReadyEvent`

OpenRH has started all modules. Comes once per start of the game.

| Member | What it does |
| --- | --- |
| `new GameReadyEvent(long? SteamBuildId, string? UnityVersion)` | OpenRH has started all modules. Comes once per start of the game. |
| `long? SteamBuildId { get; init; }` | The installed Steam build, or null when it is unknown. |
| `string? UnityVersion { get; init; }` | The Unity version of the game. |

### IRhEventBus

`interface IRhEventBus`

Tells mods what happens in the game, and lets mods tell each other. An error in one subscriber does not stop the others.

| Member | What it does |
| --- | --- |
| `IDisposable Subscribe<TEvent>(Action<TEvent> handler)` | Runs `handler` each time an event of this type comes. Dispose the result to stop. |
| `void Publish<TEvent>(TEvent payload)` | Sends an event to everyone who subscribed to its type. The type may be your mod's own. |

### ProbeBuiltEvent

`record ProbeBuiltEvent`

The snake-like body of a probe was built.

| Member | What it does |
| --- | --- |
| `new ProbeBuiltEvent(object? ProbeLogic, object? RigBinder)` | The snake-like body of a probe was built. |
| `object? ProbeLogic { get; init; }` | Always null today. Start from `RigBinder`. |
| `object? RigBinder { get; init; }` | The game's `ProbeSnakeRigBinder` of that probe. |

### SceneLoadedEvent

`record SceneLoadedEvent`

A scene has finished loading.

| Member | What it does |
| --- | --- |
| `new SceneLoadedEvent(int BuildIndex, string SceneName)` | A scene has finished loading. |
| `int BuildIndex { get; init; }` | The scene's number in the game. |
| `string SceneName { get; init; }` | Its name, such as `MainMenu`. |

### SceneUnloadedEvent

`record SceneUnloadedEvent`

A scene was removed.

| Member | What it does |
| --- | --- |
| `new SceneUnloadedEvent(int BuildIndex, string SceneName)` | A scene was removed. |
| `int BuildIndex { get; init; }` | The scene's number in the game. |
| `string SceneName { get; init; }` | Its name. |

### TripodRiseFinishedEvent

`record TripodRiseFinishedEvent`

A tripod has finished coming out of the ground and its AI takes over.

| Member | What it does |
| --- | --- |
| `new TripodRiseFinishedEvent(object? TripodController, object? RiseManager)` | A tripod has finished coming out of the ground and its AI takes over. |
| `object? TripodController { get; init; }` | Always null today. Start from `RiseManager`. |
| `object? RiseManager { get; init; }` | The game's `TripodRiseManager` of that tripod. |

### UberpodConvertedEvent

`record UberpodConvertedEvent`

A tripod turns into an Uberpod.

| Member | What it does |
| --- | --- |
| `new UberpodConvertedEvent(object? TripodController, object? Switcher)` | A tripod turns into an Uberpod. |
| `object? TripodController { get; init; }` | Always null today. Start from `Switcher`. |
| `object? Switcher { get; init; }` | The game's `UberPodSwitcher` of that tripod. |

## OpenRH.API.Game

### IRhGameInfo

`interface IRhGameInfo`

Read-only view of the running game installation, Steam build, and active .wotwmod profile.

| Member | What it does |
| --- | --- |
| `string GameDirectory { get; }` | The folder of the game, with `War of the Worlds.exe`. |
| `string DataDirectory { get; }` | The game's data folder, `War of the Worlds_Data`. |
| `string UserDataDirectory { get; }` | The folder `UserData` in the game folder, where mods keep their settings. |
| `long? SteamBuildId { get; }` | The installed Steam build, or null when it could not be read. |
| `string? UnityVersion { get; }` | The Unity version of the game. |
| `IReadOnlyCollection<string> ActiveDataModIds { get; }` | The ids of the `.wotwmod` mods that were switched on when the game started. |
| `bool IsDataModActive(string modId)` | True when this `.wotwmod` was switched on when the game started. Upper and lower case do not matter. |
| `bool IsAnyDataModActive(params string[] modIds)` | True when at least one of these `.wotwmod` mods was switched on when the game started. |

## OpenRH.API.Overlay

### IRhOverlay

`interface IRhOverlay`

The in-game overlay as mods see it. Mods describe pages; they never draw. Without the overlay module installed the calls still work and simply show nothing.

| Member | What it does |
| --- | --- |
| `bool IsOpen { get; }` | True while the overlay is on screen. Mods must ignore their own hotkeys and mouse input then. |
| `RhOverlayPage AddPage(string moduleId, string title, int order = 100)` | Adds a page, or returns the existing one with the same module id and title. Pages are listed by `order`, then by title. |
| `void Toast(string message)` | Shows a short message on screen, also while the overlay is closed. |

### RhKeyCombo

`record RhKeyCombo`

A key, alone or together with Ctrl, Shift and Alt (left or right). Written as `"Insert"` or `"Ctrl+Shift+Insert"`; `RhKeyCombo.Key` is a Unity Input System key name.

| Member | What it does |
| --- | --- |
| `new RhKeyCombo(string Key, bool Ctrl = false, bool Shift = false, bool Alt = false)` | A key, alone or together with Ctrl, Shift and Alt (left or right). Written as `"Insert"` or `"Ctrl+Shift+Insert"`; `RhKeyCombo.Key` is a Unity Input System key name. |
| `string Key { get; init; }` | The key, such as `Insert`. |
| `bool Ctrl { get; init; }` | Ctrl is held too. |
| `bool Shift { get; init; }` | Shift is held too. |
| `bool Alt { get; init; }` | Alt is held too. |
| `bool HasModifier { get; }` | True when Ctrl, Shift or Alt belongs to it. |
| `static bool TryParse(string? text, out RhKeyCombo combo)` | Only checks the form. Whether a key of that name exists is up to the game's keyboard. |
| `static string Prefix(bool ctrl, bool shift, bool alt)` | The held keys as text that goes before the key, such as "Ctrl+Shift+". |

### RhListRow

`record RhListRow`

One row of a list.

| Member | What it does |
| --- | --- |
| `new RhListRow(string Text, params RhRowAction[] Actions)` | One row of a list. |
| `string Text { get; init; }` | The text of the row. |
| `RhRowAction[] Actions { get; init; }` | Its buttons. |
| `string? Detail { get; init; }` | Smaller text under the row's text. |

### RhOverlayPage

`class RhOverlayPage`

One page of the overlay, built from simple controls. Every method returns the page, so calls chain. Getters run every frame the page is visible: keep them cheap. Setters and clicks run on the main thread.

| Member | What it does |
| --- | --- |
| `string ModuleId { get; }` | The module the page belongs to. |
| `string Title { get; }` | The title of the page. |
| `int Order { get; }` | Smaller numbers are listed first. |
| `IReadOnlyList<RhControl> Controls { get; }` | The controls, from top to bottom. |
| `RhOverlayPage WhenShown(Action refresh)` | Runs the action each time the player opens this page. Use it to look things up again, or to `RhOverlayPage.Clear` and rebuild a page whose controls are not known beforehand. |
| `RhOverlayPage Clear()` | Removes all controls. Not from inside a getter: those run while the page is drawn. |
| `void NotifyShown()` | Called by the renderer. |
| `RhOverlayPage Section(string title)` | Starts a titled group; the controls after it belong to it. |
| `RhOverlayPage Text(Func<string> text)` | A line of text that may change, such as a status. |
| `RhOverlayPage Text(string text)` | A line of text that stays the same. |
| `RhOverlayPage Toggle(string label, Func<bool> get, Action<bool> set, string? help = null, Func<string?>? disabledReason = null)` | A switch for a value of your own. |
| `RhOverlayPage Toggle(string label, RhSetting<bool> setting, string? help = null, Func<string?>? disabledReason = null)` | A switch for a saved setting, with a Reset button. |
| `RhOverlayPage Slider(string label, Func<float> get, Action<float> set, float min, float max, float step = 0f, string format = "0.##", string? help = null, Func<string?>? disabledReason = null)` | A number. The format is a .NET number format plus unit, for example `"0 km/h"` or `"0%"`. |
| `RhOverlayPage Slider(string label, RhSetting<float> setting, float min, float max, float step = 0f, string format = "0.##", string? help = null, Func<string?>? disabledReason = null)` | A number for a saved setting, with a Reset button. The format is as in the other `Slider`. |
| `RhOverlayPage Choice(string label, Func<IReadOnlyList<string>> options, Func<int> getIndex, Action<int> setIndex, string? help = null, Func<string?>? disabledReason = null)` | Picks one of a list that may change while the game runs. |
| `RhOverlayPage Button(string label, Action onClick, string? help = null, Func<string?>? disabledReason = null)` | A button. A disabledReason returns why it cannot be used right now, or null when it can. |
| `RhOverlayPage KeyBind(string label, RhSetting<string> setting, string? help = null)` | A key the player can change. The value is a Unity Input System key name such as `"Insert"`. |
| `RhOverlayPage KeyCombination(string label, RhSetting<string> setting, string? help = null)` | Like `RhOverlayPage.KeyBind`, but the player may add Ctrl, Shift and Alt. The value may then be `"Ctrl+Insert"`; read it with `RhKeyCombo.TryParse`. |
| `RhOverlayPage List(Func<IReadOnlyList<RhListRow>> rows, string emptyText)` | Rows that come and go, each with its own buttons, for example the vehicles that are spawned now. |
| `RhOverlayPage Picture(Func<object?> texture, float maxHeight = 240f)` | A picture across the page. The function returns a UnityEngine.Texture, or null to leave the picture out. The caller keeps ownership of the texture. |

### RhRowAction

`record RhRowAction`

A button in a row.

| Member | What it does |
| --- | --- |
| `new RhRowAction(string Label, Action OnClick)` | A button in a row. |
| `string Label { get; init; }` | The text on the button. |
| `Action OnClick { get; init; }` | Called when it is pressed. |

## OpenRH.API.Patching

### ISafePatchRegistry

`interface ISafePatchRegistry`

Applies patches after checking that they fit, and remembers what became of each.

| Member | What it does |
| --- | --- |
| `IReadOnlyList<SafePatchResult> Results { get; }` | Every patch of this session. |
| `SafePatchResult Apply(SafePatchDescriptor descriptor)` | Applies one patch from code. Marking a class with `RhSafePatchAttribute` is simpler. |
| `IReadOnlyList<SafePatchResult> RegisterAll(string moduleId, Assembly assembly)` | Applies every marked patch class of an assembly. OpenRH does this for your module. |
| `SafePatchResult? GetResult(string patchId)` | What became of one patch, or null when it is unknown. |

### PatchState

`enum PatchState`

What became of a patch.

| Member | What it does |
| --- | --- |
| `Applied` | It runs, on a game build it was tested on or without a list of builds. |
| `AppliedUncheckedBuild` | It runs, but this game build is not in its list. |
| `DisabledByConfig` | The player switched it off. |
| `DisabledUncheckedBuild` | This game build is not in its list, and the player does not allow that. |
| `DisabledMissingType` | The game has no such class (any more). |
| `DisabledMissingMethod` | The class has no such method (any more). |
| `DisabledAmbiguousMethod` | Several methods have that name. State `ParameterTypeNames`. |
| `DisabledError` | It does not fit the method, or applying it failed. The reason says which. |

### RhSafePatchAttribute

`class RhSafePatchAttribute : Attribute`

Marks a static patch holder class or method for discovery by `ISafePatchRegistry.RegisterAll`.

| Member | What it does |
| --- | --- |
| `new RhSafePatchAttribute(string id, string targetTypeName, string targetMethodName, params long[] testedBuilds)` | Marks a static class whose methods `Prefix`, `Postfix`, `Finalizer` or `Transpiler` change a method of the game. |
| `string Id { get; }` | A name that never changes. Players use it to switch the patch off. |
| `string TargetTypeName { get; }` | The game's class, with its namespace when it has one. |
| `string TargetMethodName { get; }` | The method. A constructor is `.ctor`. |
| `long[] TestedBuilds { get; }` | The Steam builds you tried it on. |
| `string[]? ParameterTypeNames { get; set; }` | The types of the parameters, to pick one of several methods with the same name. |
| `string? Description { get; set; }` | What the patch does, for people who read the code. |

### SafePatchDescriptor

`record SafePatchDescriptor`

Everything about one patch, for `ISafePatchRegistry.Apply`.

| Member | What it does |
| --- | --- |
| `new SafePatchDescriptor(string Id, string ModuleId, string TargetTypeName, string TargetMethodName, IReadOnlyList<long> TestedBuilds, MethodInfo? Prefix = null, MethodInfo? Postfix = null, MethodInfo? Transpiler = null, MethodInfo? Finalizer = null, IReadOnlyList<string>? ParameterTypeNames = null, string? Description = null)` | Everything about one patch, for `ISafePatchRegistry.Apply`. |
| `string Id { get; init; }` | A name that never changes. |
| `string ModuleId { get; init; }` | The module it belongs to. |
| `string TargetTypeName { get; init; }` | The game's class. |
| `string TargetMethodName { get; init; }` | The method. |
| `IReadOnlyList<long> TestedBuilds { get; init; }` | The Steam builds it was tried on. |
| `MethodInfo? Prefix { get; init; }` | Runs before the method. |
| `MethodInfo? Postfix { get; init; }` | Runs after it. |
| `MethodInfo? Transpiler { get; init; }` | Rewrites the method's code. Does not work on the game's own methods, which are not C# any more. |
| `MethodInfo? Finalizer { get; init; }` | Runs after it, also when it failed. |
| `IReadOnlyList<string>? ParameterTypeNames { get; init; }` | Picks one of several methods with the same name. |
| `string? Description { get; init; }` | What it does. |

### SafePatchResult

`record SafePatchResult`

What became of one patch.

| Member | What it does |
| --- | --- |
| `new SafePatchResult(string Id, string ModuleId, PatchState State, string TargetTypeName, string TargetMethodName, IReadOnlyList<long> TestedBuilds, string? ResolvedTarget = null, string? Reason = null)` | What became of one patch. |
| `string Id { get; init; }` | The patch. |
| `string ModuleId { get; init; }` | Its module. |
| `PatchState State { get; init; }` | Whether it runs, or why not. |
| `string TargetTypeName { get; init; }` | The game's class as the patch names it. |
| `string TargetMethodName { get; init; }` | The method as the patch names it. |
| `IReadOnlyList<long> TestedBuilds { get; init; }` | The Steam builds it was tried on. |
| `string? ResolvedTarget { get; init; }` | The method that was found. |
| `string? Reason { get; init; }` | Why it is off, in words. |

## OpenRH.API.Settings

### IRhSettingsStore

`interface IRhSettingsStore`

Saves the settings of each module in `UserData/OpenRH/`.

| Member | What it does |
| --- | --- |
| `T GetOrCreate<T>(string moduleId, string key, T defaultValue, string? description = null)` | Reads a setting, or creates it with the default value. `T` is a bool, a number, a text or an enum. The description is written into the file as a comment. |
| `void Set<T>(string moduleId, string key, T value)` | Changes a setting in memory. Save it with `IRhSettingsStore.SaveSoon`. |
| `void Save(string moduleId)` | Writes the module's settings file now. |
| `void SaveSoon(string moduleId)` | Saves a moment after the last call, and at the latest when the game closes. |

### RhSetting<T>

`class RhSetting<T>`

One saved setting of a module. Setting `RhSetting.Value` applies at once; the file is written shortly after, so dragging a slider does not write to disk every frame.

| Member | What it does |
| --- | --- |
| `new RhSetting<T>(IRhSettingsStore store, string moduleId, string key, T defaultValue, string? description = null)` | Reads the setting, or creates it with the default value. |
| `T DefaultValue { get; }` | The value it starts with, and goes back to on Reset. |
| `string? Description { get; }` | What it does, for the settings file and the overlay. |
| `T Value { get; set; }` | The value now. Setting it saves it and raises `RhSetting.Changed`. |
| `event Action<T> Changed` | Raised after the value changed, with the new value. |
| `void Reset()` | Goes back to the default value. |

## For OpenRH itself

These are public because OpenRH's own parts and its tools share them. A mod does not need them.

| Type | What it is |
| --- | --- |
| `SafeAssetPath` | Path safety helpers ensuring mod asset lookups cannot escape the module's folder. |
| `ModuleSummary` | One module as it is shown to players. |
| `OpenRhSessionReport` | Structured diagnostic summary written to OpenRH/last-session.json so Redline can attach clean loader/patch state to player bug reports. |
| `RhNoLoadedMods` | Used by contexts that do not track loaded mods, such as test doubles. |
| `SafePatchSummary` | One patch as it stands in `last-session.json`. |
| `RhEventBus` | Thread-safe, exception-isolated event bus so a failing subscriber never blocks other mods. |
| `SteamManifestParser` | Parses Steam appmanifest ACF files to read the installed game build ID. |
| `WotWProfileParser` | Parses the game's WotWMods/profile.json to determine which .wotwmod data mods are enabled. |
| `IRhOverlayRenderer` | Implemented by the module that draws the overlay. |
| `RhButton` | A button. |
| `RhChoice` | One of a list. |
| `RhControl` | One control of an overlay page. Made by the methods of `RhOverlayPage`. |
| `RhKeyBind` | A key the player can change. |
| `RhList` | Rows that come and go. |
| `RhOverlayRegistry` | Holds the pages of all mods and hands them to whichever renderer is attached. All calls are expected on Unity's main thread. |
| `RhPicture` | A picture across the page. |
| `RhSection` | A title with the controls after it. |
| `RhSlider` | A number on a track. |
| `RhText` | A line of text. |
| `RhToggle` | A switch. |
| `GameTypeResolver` | Resolves a patch target type name against loaded assemblies. Shared by OpenRH.Core and the offline preflight so both agree on what a name means. |
| `ISafePatchEngine` | Low-level patch backend implemented by OpenRH.Core (HarmonyX) or a mock in unit tests. |
| `PatchSignatureValidator` | Checks Prefix/Postfix/Finalizer parameters against a target using the injection rules of HarmonyX 2.10.2 (the version MelonLoader ships), so mistakes are named before Harmony fails. Anything not clearly wrong is accepted. |
| `SafePatchCoordinator` | Pure, testable coordinator that verifies target types, method signatures, game-build checks, and kill-switches before handing off to `ISafePatchEngine`. |
| `IRhPatchConfig` | Global OpenRH patch policy and per-patch kill-switch settings. |
