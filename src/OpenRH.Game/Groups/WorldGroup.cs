using Il2Cpp;
using Il2CppEnviro;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPolymindGames.WorldManagement;
using Il2CppWOTW.NPC;
using OpenRH.API.Toolbox;
using UnityEngine;

namespace OpenRH.Game.Groups;

internal sealed class WorldGroup : IRhWorld
{
    /// <summary>All layers except "Ignore Raycast".</summary>
    private const int SolidLayers = -5;
    private const float StepUp = 2f;
    private const int MostHits = 2048;

    private readonly SessionGroup _session;
    private Il2CppStructArray<RaycastHit>? _hits;
    private CloudsDrifter? _sky;
    private float _lookForSkyAt;

    public WorldGroup(SessionGroup session) => _session = session;

    public string? Problem => _session.IsWorldReady ? null : "Start or load a game first";

    public float? Hour => Ask.For("hour", static () => Clock() is { } clock ? clock.Hour + clock.Minute / 60f : (float?)null, null);

    public RhDayPart? DayPart => Ask.For("part of the day", static () => Clock() is { } clock
        ? clock.TimeOfDay switch
        {
            TimeOfDay.Morning => RhDayPart.Morning,
            TimeOfDay.Afternoon => RhDayPart.Afternoon,
            TimeOfDay.Evening => RhDayPart.Evening,
            _ => RhDayPart.Night
        }
        : (RhDayPart?)null, null);

    public bool IsNight => DayPart == RhDayPart.Night;

    public int? DaysSurvived => Ask.For("days survived",
        static () => EnviroManager.instance != null ? EnviroManager.instance.dayssurvived : (int?)null, null);

    public RhWeather? Weather => Ask.For("weather", () =>
    {
        if (Sky() is not { } sky)
        {
            return null;
        }

        var clouds = sky.syncedToPreset switch
        {
            CloudsDrifter.Preset.Sparse => RhSky.Sparse,
            CloudsDrifter.Preset.Cloudy => RhSky.Cloudy,
            CloudsDrifter.Preset.Stormy => RhSky.Stormy,
            _ => RhSky.Overcast
        };
        var falling = CloudsDrifter.CurrentPrecipitation switch
        {
            CloudsDrifter.PrecipitationType.None => RhPrecipitation.None,
            CloudsDrifter.PrecipitationType.RainLight => RhPrecipitation.LightRain,
            CloudsDrifter.PrecipitationType.RainMedium => RhPrecipitation.Rain,
            CloudsDrifter.PrecipitationType.RainHeavy => RhPrecipitation.HeavyRain,
            CloudsDrifter.PrecipitationType.Snow0 => RhPrecipitation.Snow0,
            CloudsDrifter.PrecipitationType.Snow1 => RhPrecipitation.Snow1,
            CloudsDrifter.PrecipitationType.Snow2 => RhPrecipitation.Snow2,
            CloudsDrifter.PrecipitationType.Snow3 => RhPrecipitation.Snow3,
            CloudsDrifter.PrecipitationType.Snow4 => RhPrecipitation.Snow4,
            _ => RhPrecipitation.Blizzard
        };
        return new RhWeather(clouds, falling);
    }, null);

    public System.Numerics.Vector3? Waypoint => Ask.For("waypoint",
        static () => WotWMinimapRouting.TryGetDestination(out var place) ? place.ToNumerics() : (System.Numerics.Vector3?)null, null);

    public float? LandHeight(System.Numerics.Vector3 place) => !place.IsFinite() ? null : Ask.For("land height",
        () => TripodArrivalFX.TryTerrainHeightOnly(place.ToUnity(), out var height) ? height : (float?)null, null);

    public System.Numerics.Vector3? Ground(System.Numerics.Vector3 place, float depth) => !place.IsFinite() || !(depth > 0f) ? null : Ask.For("ground",
        () => TryGround(place.ToUnity(), StepUp, Math.Min(depth, 5000f), out var hit) ? hit.point.ToNumerics() : (System.Numerics.Vector3?)null, null);

    public System.Numerics.Vector3? FreeSpot(System.Numerics.Vector3 near, float size, float within) => !near.IsFinite() ? null : Ask.For("free spot", () =>
    {
        var centre = near.ToUnity();
        size = float.IsFinite(size) ? Math.Clamp(size, 0.5f, 30f) : 3f;
        within = float.IsFinite(within) ? Math.Clamp(within, 0f, 200f) : 30f;
        foreach (var (x, z) in FreeSpots.Around(size, within))
        {
            if (IsFree(centre + new Vector3(x, 0f, z), size, out var spot))
            {
                return spot.ToNumerics();
            }
        }

        return (System.Numerics.Vector3?)null;
    }, null);

    internal static TimeManager? Clock()
    {
        var clock = World.Instance?.Time?.TryCast<TimeManager>();
        return clock != null ? clock : null;
    }

    private CloudsDrifter? Sky()
    {
        if (_sky != null)
        {
            return _sky;
        }

        _sky = CloudsDrifter.SaveServerInstance;
        if (_sky == null && Time.unscaledTime >= _lookForSkyAt)
        {
            // Guests may not have it there. The search goes through the whole scene, so not every time.
            _lookForSkyAt = Time.unscaledTime + 5f;
            _sky = UnityEngine.Object.FindFirstObjectByType<CloudsDrifter>();
        }

        return _sky != null ? _sky : null;
    }

    private bool IsFree(Vector3 point, float size, out Vector3 spot)
    {
        spot = default;
        if (!TryGround(point, 3f, 8f, out var middle) || middle.normal.y < 0.8f)
        {
            return false;
        }

        var half = size / 2f;
        var (lowest, highest) = (middle.point.y, middle.point.y);
        for (var i = 0; i < 4; i++)
        {
            var corner = point + new Vector3(i % 2 == 0 ? -half : half, 0f, i < 2 ? -half : half);
            if (!TryGround(corner, 3f, 8f, out var hit))
            {
                return false;
            }

            (lowest, highest) = (Math.Min(lowest, hit.point.y), Math.Max(highest, hit.point.y));
        }

        if (highest - lowest > size * 0.25f)
        {
            return false;
        }

        // A little above the ground, because kerbs and stones do not matter.
        spot = new Vector3(middle.point.x, highest, middle.point.z);
        var box = new Vector3(half, Math.Max(size, 2f) / 2f, half);
        return !Physics.CheckBox(spot + Vector3.up * (0.5f + box.y), box, Quaternion.identity, SolidLayers, QueryTriggerInteraction.Ignore);
    }

    /// <summary>The highest solid thing below, but nothing that can move, such as a car or a person.</summary>
    private bool TryGround(Vector3 point, float up, float down, out RaycastHit ground)
    {
        _hits ??= new Il2CppStructArray<RaycastHit>(32);
        int count;

        // The hits come in no order, so a full list may lack the highest one.
        while ((count = Physics.RaycastNonAlloc(point + Vector3.up * up, Vector3.down, _hits, up + down, SolidLayers, QueryTriggerInteraction.Ignore)) == _hits.Length
            && count < MostHits)
        {
            _hits = new Il2CppStructArray<RaycastHit>(count * 4);
        }

        var found = false;
        ground = default;
        for (var i = 0; i < count; i++)
        {
            var hit = _hits[i];
            if ((!found || hit.distance < ground.distance) && hit.rigidbody == null && hit.collider.TryCast<CharacterController>() == null)
            {
                (ground, found) = (hit, true);
            }
        }

        return found;
    }
}
