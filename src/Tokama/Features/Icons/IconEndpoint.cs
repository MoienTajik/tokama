using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Icons;

/// <summary>
/// A stored icon. Every stored icon can be loaded: a pick can belong to a feed that is no longer followed, and a site's
/// icon is public. The bytes come from outside, so the type is one of three constants and the response is sandboxed.
/// </summary>
internal static class IconEndpoint
{
    public static async Task<IResult> HandleAsync(long feedId, string version, TokamaDbContext db, HttpContext context, CancellationToken ct)
    {
        var icon = await db.FeedIcons.AsNoTracking()
            .Where(i => i.FeedId == feedId && i.Version == version)
            .Select(i => new { i.Content, i.Format })
            .SingleOrDefaultAsync(ct);
        if (icon is not { Content: { } content, Format: { } format })
        {
            return Results.NotFound();
        }

        // Private keeps it out of shared caches. A new icon has a new address.
        context.Response.Headers.CacheControl = "private, max-age=31536000, immutable";
        context.Response.Headers["Cross-Origin-Resource-Policy"] = "same-origin";
        return Results.Bytes(content, format switch
        {
            FeedIconFormat.Png => "image/png",
            FeedIconFormat.Ico => "image/x-icon",
            FeedIconFormat.Jpeg => "image/jpeg",
            _ => throw new InvalidOperationException("Unknown icon format."),
        });
    }
}
