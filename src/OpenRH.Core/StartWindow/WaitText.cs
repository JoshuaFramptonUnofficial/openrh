using System.Globalization;

namespace OpenRH.Core.StartWindow;

/// <summary>What the window says. <paramref name="Fraction"/> is null when there is no true figure to show.</summary>
internal sealed record WaitText(string Title, string Explanation, string Progress, double? Fraction)
{
    public const string Reassurance = "The game has not crashed, even if Windows says it is not responding. Please do not close it.";

    public static WaitText For(UnpackProgress? unpacking)
    {
        if (unpacking is null)
        {
            return new WaitText("Loading your mods", "With a big mod this can take a minute or two.", string.Empty, null);
        }

        const string title = "Unpacking a mod";
        const string explanation = "Only needed once for each version. It can take a minute or two.";
        if (unpacking.Total is not { } total || total <= 0 || unpacking.Written > total)
        {
            var soFar = unpacking.Written > 0 ? $"{Size(unpacking.Written, unpacking.Written)} so far" : string.Empty;
            return new WaitText(title, explanation, soFar, null);
        }

        // Rounded down, so it never claims more than there is.
        var percent = unpacking.Written * 100 / total;
        var amount = $"{Number(unpacking.Written, total)} of {Size(total, total)}";
        return new WaitText(title, explanation, $"{percent}% ({amount})", (double)unpacking.Written / total);
    }

    public static string Elapsed(long milliseconds) => $"{Math.Max(0, milliseconds) / 1000} s since the start";

    private static string Size(long bytes, long scale) => $"{Number(bytes, scale)} {(IsLarge(scale) ? "GB" : "MB")}";

    private static string Number(long bytes, long scale) =>
        IsLarge(scale)
            ? (bytes / 1e9).ToString("0.0", CultureInfo.InvariantCulture)
            : (bytes / 1_000_000).ToString(CultureInfo.InvariantCulture);

    private static bool IsLarge(long bytes) => bytes >= 1_000_000_000;
}
