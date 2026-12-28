using Microsoft.AspNetCore.Http;
using Tokama.Features.Feeds.Opml;

namespace Tokama.Features.Feeds;

/// <summary><c>GET /feeds/export.opml</c>: the followed feeds as one OPML 2.0 file. Needs a signed-in user (the fallback policy).</summary>
internal static class ExportEndpoint
{
    public static async Task<IResult> HandleAsync(FeedStore store, TimeProvider time, CancellationToken ct)
    {
        var rows = await store.ExportRowsAsync(ct);
        return Results.File(OpmlWriter.Write(rows, time.GetUtcNow()), "text/x-opml; charset=utf-8", "tokama-feeds.opml");
    }
}
