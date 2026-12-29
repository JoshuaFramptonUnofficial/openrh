using Il2Cpp;
using Il2CppWotW.Save;
using OpenRH.API;
using OpenRH.API.Events;
using OpenRH.API.Patching;

namespace OpenRH.Game.Events;

/// <summary>For what cannot be seen by looking a few times a second. Every patch only reports; none changes the game.</summary>
internal static class EventPatches
{
    private static void Publish<T>(string what, Func<T?> make) where T : class
    {
        if (OpenRhRuntime.Current is { } game && game.Events.HasSubscribers<T>() && Ask.For(what, make, null) is { } happened)
        {
            game.Events.Publish(happened);
        }
    }

    [RhSafePatch("openrh.game.event.tripod-arrival", "RisingSequenceSync", "OnPhaseChanged", 27748924,
        Description = "Emits TripodArrivalEvent at each stage of an arrival.")]
    internal static class TripodArrival
    {
        // On the host the game may report the same stage twice.
        private static readonly Dictionary<IntPtr, RisingSequenceSync.Phase> Last = new();

        /// <summary>The game uses the addresses again in the next world.</summary>
        internal static void Forget() => Last.Clear();

        internal static void Postfix(RisingSequenceSync __instance, RisingSequenceSync.Phase newP)
        {
            if (Last.TryGetValue(__instance.Pointer, out var last) && last == newP)
            {
                return;
            }

            Last[__instance.Pointer] = newP;
            RhArrivalStage? stage = newP switch
            {
                RisingSequenceSync.Phase.Storm => RhArrivalStage.Storm,
                RisingSequenceSync.Phase.Lightning => RhArrivalStage.Lightning,
                RisingSequenceSync.Phase.Sinkhole => RhArrivalStage.GroundBreaks,
                RisingSequenceSync.Phase.Rising => RhArrivalStage.Rising,
                RisingSequenceSync.Phase.Risen => RhArrivalStage.Risen,
                _ => null
            };
            if (stage is { } now)
            {
                Publish("tripod arrival", () => new TripodArrivalEvent(
                    now, __instance.arrivalPoint.ToNumerics(), __instance.arrivalMode == TripodArrivalMode.LightningStorm, __instance));
            }
        }
    }

    [RhSafePatch("openrh.game.event.saved", "Il2CppWotW.Save.SaveManager", "FinishSlotSave", 27748924,
        Description = "Emits GameSavedEvent when the game has written a save.")]
    internal static class Saved
    {
        internal static void Postfix(int slot, bool success)
        {
            if (success)
            {
                // The game may write the file on another thread.
                OpenRhRuntime.Current?.Timers.NextFrame(() => Publish("game saved", () => new GameSavedEvent(slot)));
            }
        }
    }

    [RhSafePatch("openrh.game.event.player-alien-died", "EldePodHealth", "Die", 27748924,
        Description = "Emits AlienDiedEvent for an alien that a person plays.")]
    internal static class PlayerAlienDied
    {
        internal static void Postfix(EldePodHealth __instance) => Publish("player's alien died",
            () => new AlienDiedEvent(__instance.netId, __instance.transform.position.ToNumerics(), WasPlayer: true, __instance));
    }

    [RhSafePatch("openrh.core.event.tripod-rise-finished", "TripodRiseManager", "AIGo", 27615308, 27655002, 27696340, 27720280, 27748924,
        Description = "Emits TripodRiseFinishedEvent when TripodRiseManager.AIGo hands control to tripod AI.")]
    internal static class TripodRiseFinished
    {
        internal static void Postfix(TripodRiseManager __instance) => Publish("tripod rise finished",
            () => new TripodRiseFinishedEvent(__instance.ai != null ? __instance.ai : null, __instance));
    }

    [RhSafePatch("openrh.core.event.uberpod-converted", "UberPodSwitcher", "ConvertToUber", 27615308, 27655002, 27696340, 27720280, 27748924,
        Description = "Emits UberpodConvertedEvent when a tripod converts to an Uberpod.")]
    internal static class UberpodConverted
    {
        internal static void Postfix(UberPodSwitcher __instance) => Publish("Uberpod converted",
            () => new UberpodConvertedEvent(__instance.ai != null ? __instance.ai : null, __instance));
    }

    // Not ProbeSnakeRigBinder.Build, as before 0.4: that class has no object to hand out, and grabbing tentacles use it too.
    [RhSafePatch("openrh.core.event.probe-built", "ProbeSnakeAgent", "BuildRig", 27748924,
        Description = "Emits ProbeBuiltEvent when a probe snake rig is built.")]
    internal static class ProbeBuilt
    {
        internal static void Postfix(ProbeSnakeAgent __instance) => Publish("probe built", () => new ProbeBuiltEvent(__instance, null));
    }
}
