using OpenRH.API;
using OpenRH.API.Diagnostics;
using OpenRH.API.Toolbox;
using OpenRH.Game.Events;
using OpenRH.Game.Groups;
using UnityEngine;

[assembly: RequiresOpenRh(OpenRhVersion.CurrentString)]

namespace OpenRH.Game;

/// <summary>Fills the toolbox and sends the events. Everything in here may break with a game update without harming the loader.</summary>
[OpenRhModule("openrh.game", "OpenRH Toolbox", OpenRhVersion.CurrentString, "OpenRH Contributors")]
public sealed class GameModule : OpenRhModule
{
    private IRhLogger _logger = null!;
    private EventPoller _poller = null!;
    private SoundGroup? _sound;

    public override void OnInitialize(IRhContext context)
    {
        _logger = context.CreateLogger("OpenRH.Game");
        Ask.Begin(_logger);
        if (context is not IRhToolboxHost { Toolbox: { } toolbox })
        {
            throw new NotSupportedException("This loader keeps its toolbox in a way this part does not know.");
        }

        var session = new SessionGroup();
        var world = new WorldGroup(session);
        Attach(toolbox, "session", () => session);
        Attach(toolbox, "players", () => new PlayersGroup(session));
        Attach(toolbox, "tripods", () => new TripodsGroup(session));
        Attach(toolbox, "aliens", () => new AliensGroup(session));
        Attach(toolbox, "world", () => world);
        Attach(toolbox, "change", () => new ChangeGroup(session, world));
        Attach(toolbox, "say", () => new SayGroup(session));
        Attach(toolbox, "sound", () => _sound = new SoundGroup(_logger));
        _poller = new EventPoller(context, new GameDetails());
    }

    public override void OnUpdate()
    {
        _sound?.Frame();
        _poller.Frame(Time.unscaledTimeAsDouble);
    }

    private void Attach(RhToolbox toolbox, string name, Func<IRhToolGroup> make)
    {
        try
        {
            toolbox.Attach(make());
        }
        catch (Exception ex)
        {
            _logger.Error($"The toolbox has no '{name}': {ex}");
        }
    }
}
