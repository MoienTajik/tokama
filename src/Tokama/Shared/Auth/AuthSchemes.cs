namespace Tokama.Shared.Auth;

public static class AuthSchemes
{
    /// <summary>The cookie scheme of a signed-in user (cookie <c>__Host-tokama</c>).</summary>
    public const string Cookie = "tokama";

    /// <summary>The bearer token of the browser extension. It opens only the endpoints that name its policy.</summary>
    public const string ExtensionToken = "tokama-extension";
}
