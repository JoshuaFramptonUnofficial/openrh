namespace OpenRH.Game;

/// <summary>Where to look for a free spot: rings around the middle, the nearest first.</summary>
internal static class FreeSpots
{
    private const int MostRings = 8;

    public static IEnumerable<(float X, float Z)> Around(float size, float within)
    {
        yield return (0f, 0f);
        var step = Math.Max(size * 0.75f, within / MostRings);
        for (var ring = 1; ring * step <= within * 1.0001f; ring++)
        {
            var radius = Math.Min(ring * step, within);
            var count = Math.Clamp((int)(2f * MathF.PI * radius / Math.Max(size, 1f)), 6, 12);
            for (var i = 0; i < count; i++)
            {
                var angle = 2f * MathF.PI * i / count;
                yield return (radius * MathF.Sin(angle), radius * MathF.Cos(angle));
            }
        }
    }
}
