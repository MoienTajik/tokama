using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Web;

/// <summary>
/// The error page's "Try again" address: the one the reader asked for. It is request data used as an <c>href</c>, so it
/// is always a path on this site.
/// </summary>
internal static class TryAgainHref
{
    public static string For(HttpContext context)
    {
        // The exception handler replaces the path only; the query is still the reader's.
        if (context.Features.Get<IExceptionHandlerPathFeature>() is { } failed)
        {
            return Build(context.Request.PathBase + new PathString(failed.Path), context.Request.QueryString.Value);
        }

        if (context.Features.Get<IStatusCodeReExecuteFeature>() is { } reExecuted)
        {
            return Build(
                new PathString(reExecuted.OriginalPathBase) + new PathString(reExecuted.OriginalPath),
                reExecuted.OriginalQueryString);
        }

        return Build(context.Request.PathBase + context.Request.Path, context.Request.QueryString.Value);
    }

    internal static string Build(PathString path, string? query)
    {
        var local = path.ToUriComponent();

        return LocalPath.IsLocal(local) ? local + query : "/";
    }
}
