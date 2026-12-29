using System.Collections.Frozen;
using System.Reflection;

namespace Tokama.Shared.Web.Slots;

/// <summary>
/// The named places where a feature can add UI to a page it does not own (see <c>FeatureContext.AddSlot</c>).
/// Add a constant only in the PR that renders it with <c>&lt;tk-slot name="…" /&gt;</c>.
/// </summary>
public static class PageSlots
{
    /// <summary>
    /// Rendered by <c>_Layout.cshtml</c> between the header and <c>&lt;main&gt;</c>, on every page that uses the layout,
    /// except on 5xx responses. A banner component centres itself in <c>--width-page</c> with the page gutter and sets
    /// its own spacing.
    /// </summary>
    public const string LayoutBanner = "layout.banner";

    /// <summary>
    /// Rendered by <c>_Layout.cshtml</c> at the right end of the header bar, after the page's own header actions, on
    /// every page that uses the layout, except on 5xx responses.
    /// A component here is one control of at most 44 px.
    /// </summary>
    public const string LayoutHeaderEnd = "layout.header-end";

    /// <summary>
    /// Rendered by the <c>/feeds</c> page: on the first run above the add box, otherwise below it. Not rendered
    /// while the page asks which of several feeds to add.
    /// </summary>
    public const string FeedsTop = "feeds.top";

    /// <summary>
    /// Rendered by <c>/today</c> after the panels, on every state. The feature that drives the feedback buttons
    /// renders its script and antiforgery token here. With nothing registered, <c>/today</c> renders no feedback
    /// buttons.
    /// </summary>
    public const string TodayFeedback = "today.feedback";

    /// <summary>
    /// Rendered by <c>/today</c> under the digest: after the last pick and before the page's closing lines, or after the
    /// message of a digest without picks.
    /// </summary>
    public const string TodaySaved = "today.saved";

    /// <summary>
    /// Rendered by <c>/today</c> on every state: above the head of a digest, under a run's notice, and above the text of
    /// a state without a digest. A component here is one inline notice without spacing of its own.
    /// </summary>
    public const string TodayNotice = "today.notice";

    /// <summary>
    /// Rendered by <c>/today</c> under the head of a digest. A component here is one card or one notice without spacing
    /// of its own.
    /// </summary>
    public const string TodayOffer = "today.offer";

    /// <summary>
    /// Rendered by the Saved pages between the tabs "Saved" and "Archive". A component here is one <c>tabs__link</c>.
    /// </summary>
    public const string SavedTabs = "saved.tabs";

    /// <summary>
    /// Rendered by <c>/today</c> between the last pick and <see cref="TodaySaved"/>, only for a digest with picks. A
    /// component here is one card or one notice without spacing of its own.
    /// </summary>
    public const string TodayTune = "today.tune";

    /// <summary>
    /// Rendered by <c>/settings/api-key</c> under its spend line, in the list of facts on the working card. A component
    /// here is one list item (<c>li</c>).
    /// </summary>
    public const string ApiKeySpend = "api-key.spend";

    /// <summary>
    /// Rendered by <c>/settings/schedule</c> in its top card, under the line "Next digest". A component here is one
    /// <c>p.next</c> line.
    /// </summary>
    public const string ScheduleNext = "schedule.next";

    /// <summary>
    /// Rendered by <c>/settings/schedule</c> under the digest card. A component here is one card with its own forms. With
    /// one registered, the page's words also speak of a weekly book.
    /// </summary>
    public const string ScheduleCards = "schedule.cards";

    internal static FrozenSet<string> All { get; } = typeof(PageSlots)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .Select(f => (string)f.GetRawConstantValue()!)
        .ToFrozenSet(StringComparer.Ordinal);
}
