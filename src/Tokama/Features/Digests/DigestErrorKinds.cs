using Tokama.Shared.Ai;

namespace Tokama.Features.Digests;

/// <summary>
/// The values of <c>digests.error_kind</c> that only a digest has; the others are in <see cref="AiErrorKinds"/>. They
/// are a stored contract: the pages and the notification texts key off these strings. <c>no_interests</c>,
/// <c>no_feeds</c>, <c>no_new_items</c> and <c>run_limit</c> go with status <c>skipped</c>, as
/// <c>no_key</c> does.
/// </summary>
public static class DigestErrorKinds
{
    public const string NoInterests = "no_interests";
    public const string NoFeeds = "no_feeds";
    public const string NoNewItems = "no_new_items";
    public const string RunLimit = "run_limit";

    public const string WindowTooLarge = "window_too_large";
    public const string StoppedAfterAbandoned = "stopped_after_abandoned";
    public const string InternalError = "internal_error";

    /// <summary>A provider failure in a digest run. A window that does not fit the model has a kind of its own.</summary>
    public static string From(AiException e) => e is AiContextTooLongException ? WindowTooLarge : AiErrorKinds.From(e);
}
