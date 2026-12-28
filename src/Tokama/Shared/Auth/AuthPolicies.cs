namespace Tokama.Shared.Auth;

public static class AuthPolicies
{
    /// <summary>A user signed in by an extension token. The session cookie does not satisfy it.</summary>
    public const string ExtensionToken = "ExtensionToken";
}
