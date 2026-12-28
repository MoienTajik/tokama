using Tokama.Shared.Web;

namespace Tokama.Features.Auth;

/// <summary>Where to go after sign-in. A redirect uses only <c>LocalRedirect</c>.</summary>
internal static class ReturnPath
{
    private const int _maxLength = 200;

    /// <summary>Where a sign-in without a return path ends.</summary>
    public const string AfterSignIn = "/today";

    /// <summary>The path when it is a local path of at most 200 characters, otherwise null.</summary>
    public static string? Clean(string? path) =>
        path is { Length: <= _maxLength } && LocalPath.IsLocal(path) ? path : null;
}
