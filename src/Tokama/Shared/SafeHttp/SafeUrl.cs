namespace Tokama.Shared.SafeHttp;

/// <summary>
/// True when SafeHttpClient would not refuse this address before connecting: http or https, no user info, port 80 or
/// 443, not a private, loopback or internal host. It reads the address only and resolves nothing, so it is not a
/// guard. SafeHttpClient checks again on every request, redirect and DNS answer.
/// </summary>
public static class SafeUrl
{
    public static bool IsFetchable(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        return UrlRules.Check(url, allowLoopback: false) is null;
    }
}
