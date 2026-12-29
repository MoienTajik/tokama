using Tokama.Shared.Scheduling;

namespace Tokama.Features.Schedules;

/// <summary>
/// The words about the next digest that are this page's own. The day wording is <see cref="TimeText"/>, shared
/// with the other pages. No zone name appears: the page's top card names it.
/// </summary>
internal static class NextDigestText
{
    public const string TimeDue = "Due now";

    /// <summary>The time on its own line (<c>Tomorrow at 07:00</c>), or <c>Due now</c> when it has come.</summary>
    public static string Box(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        due <= now ? TimeDue : TimeText.When(due, now, timeZone, standalone: true);

    /// <summary>The time inside a sentence (<c>tomorrow at 07:00</c>), or <c>due now</c> when it has come.</summary>
    public static string Sentence(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        due <= now ? "due now" : TimeText.When(due, now, timeZone);

    /// <summary>The line for a schedule that is not saved yet.</summary>
    public static string Unsaved(DateTimeOffset due, DateTimeOffset now, string timeZone) =>
        $"Next digest: {TimeText.When(due, now, timeZone)}, once you save.";
}
