namespace Tokama.Shared.Web;

/// <summary>
/// The rule for a path that a redirect may use: a path on this site. The same rule as <c>IUrlHelper.IsLocalUrl</c>
/// without its <c>~/</c> form, as a plain string check, so that a slice needs neither <c>HttpContext</c> routing data
/// nor an <c>ActionContext</c> to apply it. A path that fails is dropped by the caller, never repaired.
/// </summary>
public static class LocalPath
{
    /// <summary>True for <c>/</c> or <c>/x…</c> with no control character, and not <c>//x</c> or <c>/\x</c>.</summary>
    public static bool IsLocal(string? path)
    {
        if (string.IsNullOrEmpty(path) || path[0] != '/')
        {
            return false;
        }

        if (path.Length == 1)
        {
            return true;
        }

        return path[1] is not ('/' or '\\') && !path.Any(char.IsControl);
    }
}
