using System.Globalization;

namespace Trax.Scheduler.Services.Text;

/// <summary>
/// A count with its noun, singular for one and plural otherwise: <c>1 run</c>, <c>3 runs</c>.
/// Messages say this rather than <c>3 run(s)</c>.
/// </summary>
internal static class Plural
{
    /// <summary>The count, a space, and <paramref name="one"/> when it is 1, else <paramref name="many"/>.</summary>
    public static string Of(long count, string one, string many) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? one : many)}");
}
