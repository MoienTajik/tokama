using System.Globalization;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Tokama.Shared.Web;

/// <summary>
/// A response to a path under <c>/api</c> is a status code and no body of ours: it never goes through the status-code
/// pages, and an exception does not reach the exception handler, which would answer with the HTML error page. Every
/// one of them names the <see cref="ApiLevel"/>.
/// </summary>
internal sealed partial class ApiRepliesMiddleware(RequestDelegate next, ILogger<ApiRepliesMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/api"))
        {
            await next(context);
            return;
        }

        // Set when the response starts: a refusal and a cleared failure answer have it too.
        context.Response.OnStarting(
            static state =>
            {
                ((HttpResponse)state).Headers[ApiLevel.Header] = ApiLevel.Current.ToString(CultureInfo.InvariantCulture);
                return Task.CompletedTask;
            },
            context.Response);

        if (context.Features.Get<IStatusCodePagesFeature>() is { } statusPages)
        {
            statusPages.Enabled = false;
        }

        try
        {
            await next(context);
        }
        // A cancellation is left alone only when the caller closed the connection.
        catch (Exception failure) when (
            (failure is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested) && !context.Response.HasStarted)
        {
            LogRequestFailed(logger, failure);
            context.Response.Clear();
            context.Response.StatusCode = failure is BadHttpRequestException bad ? bad.StatusCode : StatusCodes.Status500InternalServerError;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "A request under /api failed")]
    private static partial void LogRequestFailed(ILogger logger, Exception exception);
}
