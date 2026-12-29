using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime.InteropTypes;
using OpenRH.API.Diagnostics;
using OpenRH.API.Toolbox;

namespace OpenRH.Game;

/// <summary>
/// Every question to the game goes through here, each with its own name. When a game update breaks one, that one
/// answers "not known" from then on, with one line in the log, and all others go on.
/// </summary>
internal static class Ask
{
    private const string OtherThread = "This only works on the game's main thread; use context.Timers.NextFrame to get there";

    private static readonly HashSet<string> Told = new();
    private static readonly HashSet<string> Broken = new();
    private static IRhLogger? _logger;
    private static int _mainThread;

    public static void Begin(IRhLogger logger) => (_logger, _mainThread) = (logger, Environment.CurrentManagedThreadId);

    /// <summary>The lambda must hold the game's calls itself: it is compiled when it runs, so a missing class is caught here.</summary>
    public static T For<T>(string what, Func<T> question, T otherwise)
    {
        if (!IsUsable(what))
        {
            return otherwise;
        }

        try
        {
            return question();
        }
        catch (Exception ex)
        {
            Failed(what, ex);
            return otherwise;
        }
    }

    public static RhResult Do(string what, Func<RhResult> action)
    {
        if (WhyNot(what) is { } reason)
        {
            return RhResult.Failed(reason);
        }

        try
        {
            return action();
        }
        catch (Exception ex)
        {
            Failed(what, ex);
            return RhResult.Failed($"The game could not do it: {FirstLine(ex)}");
        }
    }

    public static RhResult<T> Do<T>(string what, Func<RhResult<T>> action) where T : class
    {
        if (WhyNot(what) is { } reason)
        {
            return RhResult<T>.Failed(reason);
        }

        try
        {
            return action();
        }
        catch (Exception ex)
        {
            Failed(what, ex);
            return RhResult<T>.Failed($"The game could not do it: {FirstLine(ex)}");
        }
    }

    public static void Once(string what, string message)
    {
        lock (Told)
        {
            if (!Told.Add(what))
            {
                return;
            }
        }

        _logger?.Warn(message);
    }

    private static bool IsUsable(string what) => WhyNot(what) is null;

    private static string? WhyNot(string what)
    {
        if (Environment.CurrentManagedThreadId != _mainThread)
        {
            Once("thread " + what, $"{what}: {OtherThread}.");

            return OtherThread;
        }

        return Broken.Contains(what) ? "A game update changed this part of the game" : null;
    }

    private static void Failed(string what, Exception ex)
    {
        // These do not go away until the game or OpenRH is updated.
        if (ex is MissingMemberException or TypeLoadException or TypeInitializationException or FileNotFoundException or BadImageFormatException)
        {
            Broken.Add(what);
        }

        Once(what, $"{what} did not work: {ex}");
    }

    // The game's own exceptions carry their whole stack in the message.
    private static string FirstLine(Exception ex) => ex.Message.Split('\n')[0].Trim();
}

internal static class Convert
{
    public static UnityEngine.Vector3 ToUnity(this System.Numerics.Vector3 v) => new(v.X, v.Y, v.Z);

    public static System.Numerics.Vector3 ToNumerics(this UnityEngine.Vector3 v) => new(v.x, v.y, v.z);

    public static bool IsFinite(this System.Numerics.Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    /// <summary>Reads each one on its own, so one that is half torn down does not hide the others.</summary>
    public static IReadOnlyList<TOut> ReadAll<TIn, TOut>(string what, IEnumerable<TIn> sources, Func<TIn, TOut> read) where TOut : class
    {
        var all = new List<TOut>();
        foreach (var source in sources)
        {
            if (Ask.For<TOut?>(what, () => read(source), null) is { } one)
            {
                all.Add(one);
            }
        }

        return all;
    }

    /// <summary>The game's lists come out as interfaces that C# cannot walk through.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static IEnumerable<T> Walk<T>(Il2CppSystem.Collections.Generic.List<T>? list) where T : Il2CppObjectBase
    {
        for (var i = 0; list is not null && i < list.Count; i++)
        {
            if (list[i] is { } item)
            {
                yield return item;
            }
        }
    }
}
