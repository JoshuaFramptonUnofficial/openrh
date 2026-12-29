using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppWotW.Save;
using OpenRH.API.Events;
using OpenRH.API.Toolbox;
using OpenRH.Game.Groups;
using UnityEngine;

namespace OpenRH.Game.Events;

internal sealed class GameDetails : IGameDetails
{
    private const float SecondsBetweenRaySearches = 2f;

    private object? _raySearch;

    /// <summary>On its own and made late: without one of these classes, only this question fails.</summary>
    private sealed class RaySearch
    {
        public readonly List<(HeatRay Ray, TripodAIController Tripod)> Rays = new();
        public float Next;
    }

    public bool IsLoadingSave => Ask.For("loading a save", static () => SaveManager.IsLoading, false) || IsRestoring;

    public bool IsRestoring => Ask.For("restoring a save", static () => SaveManager.Instance != null && SaveManager.Instance.IsRestoring, false);

    public bool WasRestoredCompletely => !Ask.For("restored completely", static () => SaveManager.RestoreIncomplete, true);

    public bool? IsLocalDead => Ask.For("this player is dead",
        static () => PlayersGroup.LocalSource() is { } player ? player.SbIsDead30 : (bool?)null, null);

    public float? LocalHealth => Ask.For("this player's health",
        static () => PlayersGroup.LocalSource() is { } player && player.healthManager != null ? player.healthManager.Health : (float?)null, null);

    public bool IsRising(RhTripod tripod) => Ask.For("tripod is rising",
        () => tripod.Component is TripodAIController controller && controller != null && controller.RiseTripod, false);

    public object? VehicleOf(RhPlayer player) => Ask.For<object?>("vehicle of a player",
        () => player.Component is PlayerAssignment source && source != null && PlayersGroup.Body(source) is { } body
            ? PlayersGroup.VehicleOf(body, player.IsLocal).Vehicle
            : null, null);

    public IReadOnlyList<RayState> Rays() => Ask.For<IReadOnlyList<RayState>>("heat rays", () =>
    {
        var search = (RaySearch)(_raySearch ??= new RaySearch());
        if (Time.unscaledTime >= search.Next)
        {
            search.Next = Time.unscaledTime + SecondsBetweenRaySearches;
            search.Rays.Clear();
            foreach (var tripod in TripodsGroup.Sources())
            {
                Il2CppArrayBase<HeatRay> found = tripod.GetComponentsInChildren<HeatRay>(true);
                foreach (var ray in found)
                {
                    search.Rays.Add((ray, tripod));
                }
            }
        }

        return search.Rays
            .Where(static r => r.Ray != null && r.Tripod != null)
            .Select(static r => new RayState(r.Tripod.netId, r.Ray.left, r.Ray.BeamVisiblyFiring))
            .ToArray();
    }, Array.Empty<RayState>());

    public IReadOnlyList<NewsState> News() => Ask.For<IReadOnlyList<NewsState>>("world news", static () =>
    {
        var reports = WotWWorldEvents.s_mirror;
        if (reports is null || reports.Count == 0)
        {
            reports = WotWWorldEvents.s_server;
        }

        var news = new List<NewsState>();
        for (var i = 0; reports is not null && i < reports.Count; i++)
        {
            var report = reports[i];
            news.Add(new NewsState(report.id, report.revision, KindOf(report.kind), report.pos.ToNumerics(), report.place ?? string.Empty, report.count));
        }

        return news;
    }, Array.Empty<NewsState>());

    private static RhNewsKind KindOf(WotWWorldEventKind kind) => kind switch
    {
        WotWWorldEventKind.Capture => RhNewsKind.Capture,
        WotWWorldEventKind.Collapse => RhNewsKind.Collapse,
        WotWWorldEventKind.TripodDown => RhNewsKind.TripodDown,
        WotWWorldEventKind.CrashSite => RhNewsKind.CrashSite,
        WotWWorldEventKind.ConvoyLost => RhNewsKind.ConvoyLost,
        WotWWorldEventKind.MilitaryLoss => RhNewsKind.MilitaryLoss,
        WotWWorldEventKind.Sighting => RhNewsKind.Sighting,
        WotWWorldEventKind.Arrival => RhNewsKind.Arrival,
        WotWWorldEventKind.MassCasualty => RhNewsKind.MassCasualty,
        WotWWorldEventKind.PlayerLost => RhNewsKind.PlayerLost,
        _ => RhNewsKind.Other
    };
}
