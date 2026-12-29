using Il2Cpp;
using OpenRH.API;
using OpenRH.API.Toolbox;
using UnityEngine;

namespace GuideSamples;

// The code samples of docs/toolbox.md. Only compiled, never run.
internal sealed class ToolboxSamples
{
    private readonly IRhContext _context;

    public ToolboxSamples(IRhContext context)
    {
        _context = context;
    }

    public void Ask()
    {
        #region toolbox-ask
        RhPlayer? me = _context.Players.Local;
        if (me is null)
        {
            return; // The player is not in a world.
        }

        RhTripod? tripod = _context.Tripods.Nearest(me.Position, within: 500f);
        _context.Say.ToMe(tripod is null
            ? "No living tripod within 500 metres."
            : $"The nearest tripod is {tripod.DistanceTo(me.Position):0} metres away.");
        #endregion
    }

    public void Places()
    {
        #region toolbox-places
        RhView? view = _context.Players.View;
        var spot = view is null ? null : _context.World.FreeSpot(view.Ahead(20f), size: 5f);
        if (spot is null)
        {
            return; // No picture, or no free spot there.
        }

        var unityPlace = spot.Value.ToUnity() + Vector3.up; // for Unity
        var place = unityPlace.ToNumerics();                // for the toolbox
        _context.Say.ToMe($"One metre above the free spot: {place}");
        #endregion
    }

    public void ChangeTime()
    {
        #region toolbox-change
        RhResult result = _context.Change.SetHour(21f);
        if (!result.Ok)
        {
            _context.Say.ToMe($"The time did not change: {result.Problem}");
        }
        #endregion
    }

    public void Spawn()
    {
        #region toolbox-spawn
        RhPlayer? me = _context.Players.Local;
        var spot = me is null ? null : _context.World.FreeSpot(me.Position, size: 6f);
        if (spot is null)
        {
            return; // No world, or no free spot.
        }

        RhResult<object> car = _context.Change.SpawnVehicle("car", spot.Value);
        _context.Say.ToMe(car.Value is GameObject body
            ? $"{body.name} is here."
            : $"No car: {car.Problem}");
        #endregion
    }

    public void PlaySound()
    {
        #region toolbox-sound
        var file = _context.Assets.ResolveModuleAssetPath(ModInfo.Id, "siren.ogg");
        RhTripod? tripod = _context.Tripods.Alive.FirstOrDefault();
        if (tripod is null)
        {
            return;
        }

        RhResult<IRhPlayingSound> sound = _context.Sound.PlayOn(file, tripod, reach: 200f, loop: true);
        if (sound.Ok)
        {
            IRhPlayingSound playing = sound.Value;
            _context.Timers.In(10, () => playing.Stop());
        }
        #endregion
    }

    public void UseTimers()
    {
        #region toolbox-timers
        IDisposable reminder = _context.Timers.Every(60, () => _context.Say.ToMe("One more minute."), untilWorldLeft: true);
        _context.Timers.In(600, () => reminder.Dispose(), untilWorldLeft: true);
        #endregion
    }

    public void UseAnotherThread()
    {
        #region toolbox-next-frame
        Task.Run(() =>
        {
            long sum = Enumerable.Range(1, 1_000_000).Sum(n => (long)n); // slow work, without the game
            _context.Timers.NextFrame(() => _context.Say.ToMe($"The sum is {sum}."));
        });
        #endregion
    }

    public void AskForProblem()
    {
        #region toolbox-problem
        IRhToolGroup group = _context.Change;
        string? disabledReason = group.Problem;
        if (disabledReason is not null)
        {
            _context.Say.ToMe(disabledReason);
        }
        #endregion
    }

    public void UseComponent()
    {
        #region toolbox-component
        foreach (RhTripod tripod in _context.Tripods.Alive)
        {
            if (tripod.Component is TripodAIController controller && controller != null)
            {
                _context.Say.ToMe(controller.gameObject.name);
            }
        }
        #endregion
    }
}
