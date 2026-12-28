using System.Globalization;
using Tokama.Shared.Text;

namespace Tokama.Features.DigestPage;

/// <summary>
/// <c>?wait=</c>, which <c>POST /digests/run-now</c> adds when a run must wait: seconds, at most a day. Anyone can write
/// it into an address, so it only ever disables a button for one view.
/// </summary>
internal static class RunNowWait
{
    private const int _maxSeconds = 24 * 3600;

    /// <summary><see cref="WaitText"/> for 1 second to a day; null for anything else.</summary>
    public static string? Text(string? wait) =>
        int.TryParse(wait, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 1 and <= _maxSeconds
            ? WaitText.For(TimeSpan.FromSeconds(seconds))
            : null;
}
