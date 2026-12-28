using System.Globalization;

namespace Tokama.Shared.Web;

/// <summary>
/// A form carries the time the server drew it, so that a press that comes too soon after can be ignored: after a page
/// has moved, the second tap of a double tap lands on whatever is under the finger now. Nobody reads a new
/// page that fast.
/// </summary>
public static class PageTime
{
    /// <summary>The wait before a press counts that does something the reader cannot take back.</summary>
    public static readonly TimeSpan DoubleTap = TimeSpan.FromSeconds(1);

    /// <summary>The value of the form's hidden field: now, in Unix milliseconds.</summary>
    public static long Drawn(TimeProvider clock) => clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>
    /// Whether the posted page time is at least <paramref name="wait"/> old; null when nothing readable was posted. Plain
    /// milliseconds: a made-up number must not overflow a <see cref="TimeSpan"/>.
    /// </summary>
    public static bool? Waited(TimeProvider clock, string? posted, TimeSpan wait) =>
        long.TryParse(posted, NumberStyles.None, CultureInfo.InvariantCulture, out var at)
            ? Drawn(clock) - at >= wait.TotalMilliseconds
            : null;
}
