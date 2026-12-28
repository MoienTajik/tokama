using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Auth;

/// <summary>
/// A session check that could not be done (the database is down, for example), kept on the request. The Auth slice
/// records it and the pipeline turns it into an error.
/// </summary>
public static class SessionCheck
{
    private static readonly object _key = new();

    public static void Fail(HttpContext context, Exception failure)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Items[_key] = failure;
    }

    public static Exception? Failure(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Items.TryGetValue(_key, out var failure) ? (Exception?)failure : null;
    }
}
