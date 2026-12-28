using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Tokama.Shared.Web;

namespace Tokama.Shared.Auth;

/// <summary>
/// Marks a browser that signed in before, so that it keeps its own sign-in tries. Its value is a random id under its
/// own protection purpose: it signs nobody in and says nothing about the person. It stays after signing out and after
/// a password reset. It lives here because a slice may not read cookies.
/// </summary>
public sealed class KnownBrowserCookie(IDataProtectionProvider protection)
{
    private const int _idBytes = 16;

    private static readonly TimeSpan _lifetime = TimeSpan.FromDays(400);

    private readonly IDataProtector _protector = protection.CreateProtector("Tokama.KnownBrowser.v1");

    /// <summary>The browser's id, or null when it has no cookie that this installation made.</summary>
    public Guid? Read(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Request.Cookies[SchemeCookies.KnownBrowser] is not { } value)
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(Convert.FromBase64String(value)) is { Length: _idBytes } id ? new Guid(id) : null;
        }
        catch (Exception failure) when (failure is CryptographicException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Called at each correct password: a new id, for 400 days. A copy of the cookie taken before then has tries of its
    /// own, so whoever holds it cannot use up this browser's.
    /// </summary>
    public void Renew(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var id = RandomNumberGenerator.GetBytes(_idBytes);
        context.Response.Cookies.Append(
            SchemeCookies.KnownBrowser,
            Convert.ToBase64String(_protector.Protect(id)),
            new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = _lifetime, IsEssential = true });
    }
}
