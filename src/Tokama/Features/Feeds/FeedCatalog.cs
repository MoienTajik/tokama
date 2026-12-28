using Microsoft.Extensions.Options;
using Tokama.Shared.Feeds;
using Tokama.Shared.Text;

namespace Tokama.Features.Feeds;

internal sealed class FeedCatalog(FeedStore store, IOptions<FeedsOptions> options) : IFeedCatalog
{
    public int Max => options.Value.Max;

    public Task<bool> FollowAsync(IReadOnlyCollection<Uri> feedUrls, CancellationToken ct) =>
        store.FollowAsync([.. feedUrls.Select(CanonicalUrl.ForFeed).Distinct(StringComparer.Ordinal)], ct);
}
