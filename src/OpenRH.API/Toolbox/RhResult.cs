namespace OpenRH.API.Toolbox;

/// <summary>
/// The answer of a call that may not work: <c>if (!context.Change.SetHour(21).Ok) ...</c>. Such calls never
/// throw; <see cref="Problem"/> says what was in the way.
/// </summary>
/// <param name="Problem">Why it did not work, in words for the player, or null when it did.</param>
public readonly record struct RhResult(string? Problem)
{
    /// <summary>True when it worked.</summary>
    public bool Ok => Problem is null;

    /// <summary>It worked.</summary>
    public static RhResult Done => default;

    /// <summary>It did not work.</summary>
    public static RhResult Failed(string problem) => new(string.IsNullOrWhiteSpace(problem) ? "It did not work" : problem);
}

/// <summary>Like <see cref="RhResult"/>, for a call that also gives something back.</summary>
/// <param name="Value">What it gives back, or null when it did not work.</param>
/// <param name="Problem">Why it did not work, in words for the player, or null when it did.</param>
/// <typeparam name="T">What it gives back.</typeparam>
public readonly record struct RhResult<T>(T? Value, string? Problem) where T : class
{
    /// <summary>True when it worked. <see cref="Value"/> is then not null.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNullWhen(true, nameof(Value))]
    public bool Ok => Problem is null && Value is not null;

    /// <summary>It worked.</summary>
    public static RhResult<T> Done(T value) => new(value, null);

    /// <summary>It did not work.</summary>
    public static RhResult<T> Failed(string problem) => new(null, RhResult.Failed(problem).Problem);
}
