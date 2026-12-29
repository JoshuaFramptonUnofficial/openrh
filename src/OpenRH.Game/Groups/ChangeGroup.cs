using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPolymindGames.InventorySystem;
using Il2CppWotW.Mods;
using OpenRH.API.Toolbox;
using UnityEngine;

namespace OpenRH.Game.Groups;

/// <summary>
/// Goes through the calls the game made for its Lua scripts. Unlike the developer menu's, their code does not end
/// the achievements of the world.
/// </summary>
internal sealed class ChangeGroup : IRhChange
{
    private static readonly string[] OwnVehicles = { "m1", "bradley", "humvee", "maxxpro", "apache", "blackhawk", "littlebird", "car" };

    private readonly SessionGroup _session;
    private readonly WorldGroup _world;
    private IReadOnlyList<string>? _items;

    public ChangeGroup(SessionGroup session, WorldGroup world) => (_session, _world) = (session, world);

    public string? Problem => _session.WhyNotChange();

    public RhResult SetHour(float hour) => float.IsFinite(hour) && hour is >= 0f and <= 24f
        ? RunAdminTool("set_hour", string.Empty, hour)
        : RhResult.Failed("The hour must be from 0 to 24");

    public RhResult SetSky(RhSky sky) => Enum.IsDefined(sky)
        ? RunAdminTool("weather", sky.ToString().ToLowerInvariant())
        : RhResult.Failed("There is no such sky");

    public RhResult SetPrecipitation(RhPrecipitation precipitation) => precipitation switch
    {
        RhPrecipitation.Blizzard => RhResult.Failed("Only the game itself can make a blizzard"),
        RhPrecipitation.LightRain => RunAdminTool("precipitation", "rainlight"),
        RhPrecipitation.Rain => RunAdminTool("precipitation", "rainmedium"),
        RhPrecipitation.HeavyRain => RunAdminTool("precipitation", "rainheavy"),
        _ when Enum.IsDefined(precipitation) => RunAdminTool("precipitation", precipitation.ToString().ToLowerInvariant()),
        _ => RhResult.Failed("There is no such weather")
    };

    public RhResult SetWeatherAutomatic() => RunAdminTool("weather_auto");

    public IReadOnlyList<string> VehicleKinds => OwnVehicles.Concat(ModIds("vehicle", static m => m.contentId)).ToArray();

    public RhResult<object> SpawnVehicle(string kind, System.Numerics.Vector3 place, float heading, bool withCrew) => Spawn("vehicle", place, heading, () =>
    {
        kind = kind?.Trim() ?? string.Empty;
        string text;
        GameObject? made;
        var index = kind.Length == 0 ? -1 : WotWDevCheatNet.ModMilitaryIndex1118(kind);
        if (index >= 0)
        {
            made = WotWDevCheatNet.ServerSpawnMilitaryForMod1118(index, place.ToUnity(), heading, withCrew, out text);
        }
        else if (TryCarNumber(kind, out var pick))
        {
            made = WotWDevCheatNet.ServerSpawnCarForMod1118(pick, place.ToUnity(), heading, out text);
        }
        else if (kind.Contains(':'))
        {
            text = $"The game did not make {kind}";
            var car = VehicleModRegistry.Spawn(kind, OnGround(place), Quaternion.Euler(0f, heading, 0f), null);
            made = car != null ? car.gameObject : null;
        }
        else
        {
            return RhResult<object>.Failed($"There is no vehicle named '{kind}'");
        }

        return made != null ? RhResult<object>.Done(made) : RhResult<object>.Failed(text);
    });

    public IReadOnlyList<string> CreatureKinds => ModIds("creature", static m => string.IsNullOrWhiteSpace(m.creatureId) ? m.contentId : m.creatureId);

    public RhResult<object> SpawnCreature(string kind, System.Numerics.Vector3 place, float heading) => Spawn("creature", place, heading, () =>
    {
        if (string.IsNullOrWhiteSpace(kind))
        {
            return RhResult<object>.Failed("Which creature?");
        }

        var creature = CreatureModRegistry.Spawn(kind.Trim(), OnGround(place), Quaternion.Euler(0f, heading, 0f));
        return creature != null ? RhResult<object>.Done(creature.gameObject) : RhResult<object>.Failed($"The game did not make {kind}");
    });

    public RhResult SpawnTripod(System.Numerics.Vector3 place, float heading) => At("spawn_tripod_at", place, heading);

    public RhResult SpawnSoldier(System.Numerics.Vector3 place, float heading) => At("soldier", place, heading);

    // They do not change while the game runs. Empty when asked too early, so only a full list is kept.
    public IReadOnlyList<string> ItemNames => _items ?? Ask.For<IReadOnlyList<string>>("item names", () =>
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = ItemDefinition.Definitions;
        for (var i = 0; items is not null && i < items.Length; i++)
        {
            if (items[i] is { } item && item != null && !string.IsNullOrWhiteSpace(item.Name))
            {
                names.Add(item.Name);
            }
        }

        var list = names.ToArray();
        _items = list.Length > 0 ? list : null;
        return list;
    }, Array.Empty<string>());

    public RhResult DropItem(string name, System.Numerics.Vector3 place, int count)
    {
        if (string.IsNullOrWhiteSpace(name) || count is < 1 or > 999 || !place.IsFinite())
        {
            return RhResult.Failed("An item needs its name, a place, and a number from 1 to 999");
        }

        return RunAdminTool("drop_item", name.Trim(), count, place.X, place.Y, place.Z);
    }

    public RhResult RunAdminTool(string action, string text = "", params double[] numbers) => Problem is { } problem
        ? RhResult.Failed(problem)
        : string.IsNullOrWhiteSpace(action)
            ? RhResult.Failed("Which action?")
            : Ask.Do("admin " + action, () =>
            {
                var given = new Il2CppStructArray<double>(numbers ?? Array.Empty<double>());
                return WotWDevCheatNet.ServerAdminForMod1118(action.Trim(), text ?? string.Empty, given, out var reply)
                    ? RhResult.Done
                    : RhResult.Failed(reply ?? string.Empty);
            });

    private RhResult At(string action, System.Numerics.Vector3 place, float heading) => place.IsFinite() && float.IsFinite(heading)
        ? RunAdminTool(action, string.Empty, place.X, place.Y, place.Z, heading)
        : RhResult.Failed("That is no place");

    private RhResult<object> Spawn(string what, System.Numerics.Vector3 place, float heading, Func<RhResult<object>> spawn) => Problem is { } problem
        ? RhResult<object>.Failed(problem)
        : place.IsFinite() && float.IsFinite(heading)
            ? Ask.Do("spawn " + what, spawn)
            : RhResult<object>.Failed("That is no place");

    // The game does this itself for its own vehicles, but not for the ones of mods.
    private Vector3 OnGround(System.Numerics.Vector3 place) => (((IRhWorld)_world).Ground(place) ?? place).ToUnity();

    private static bool TryCarNumber(string kind, out int pick)
    {
        pick = -1;
        if (kind.Equals("car", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!kind.StartsWith("car:", StringComparison.OrdinalIgnoreCase) || !int.TryParse(kind.AsSpan(4), out var number) || number < 1)
        {
            return false;
        }

        pick = number - 1;
        return true;
    }

    private static IReadOnlyList<string> ModIds(string slot, Func<ModManifest, string?> id) => Ask.For<IReadOnlyList<string>>(slot + " mods", () =>
    {
        var entries = TripodModRegistry.Entries?.TryCast<Il2CppSystem.Collections.Generic.List<ModEntry>>() ?? TripodModRegistry.entries;
        return Convert.Walk(entries)
            .Where(e => e.IsValid && e.Manifest is { } m && string.Equals(m.slot, slot, StringComparison.OrdinalIgnoreCase) && TripodModRegistry.IsEnabled(m.id))
            .Select(e => id(e.Manifest) ?? string.Empty)
            .Where(static s => s.Length > 0)
            .ToArray();
    }, Array.Empty<string>());
}
