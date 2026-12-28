using System.Collections;
using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Tokama.Shared.Web.Styling;

namespace Tokama.Shared.Web;

/// <summary>
/// Cookies on http and https. Every cookie is marked <c>Secure</c> exactly when the request is https
/// (<see cref="RequestScheme"/>). The session, antiforgery, TempData, known-browser and theme cookies also carry the <c>__Host-</c> prefix
/// then: the app and its options use the plain names, and only the browser sees the prefixed ones. The app reads only
/// the names of the request's own scheme, spelled exactly, so a cookie set over http is never taken on https. Any other
/// spelling of these names is dropped: ASP.NET Core finds a cookie without regard to case. One name for both would
/// not work: a browser does not let an http page replace a <c>Secure</c> cookie of the same name.
/// </summary>
public static class SchemeCookies
{
    public const string Session = "tokama";

    public const string Antiforgery = "tokama-csrf";

    public const string TempData = "tokama-temp";

    /// <summary>See <c>KnownBrowserCookie</c>.</summary>
    public const string KnownBrowser = "tokama-known";

    private const string _hostPrefix = "__Host-";

    private static readonly string[] _prefixedOnHttps = [Session, Antiforgery, TempData, KnownBrowser, ThemeCookie.Name];

    /// <summary>For the cookie policy: the flag, and the name the browser sees, of every cookie the app writes.</summary>
    public static CookiePolicyOptions Policy() => new()
    {
        MinimumSameSitePolicy = SameSiteMode.Unspecified,
        OnAppendCookie = context =>
        {
            var https = RequestScheme.IsHttps(context.Context.Request);
            context.CookieOptions.Secure = https;
            context.CookieName = NameFor(context.CookieName, https);
        },
        OnDeleteCookie = context =>
        {
            var https = RequestScheme.IsHttps(context.Context.Request);
            context.CookieOptions.Secure = https;
            context.CookieName = NameFor(context.CookieName, https);
        },
    };

    /// <summary>Middleware for the way in: the rest of the request sees the cookies of its own scheme, under the plain names.</summary>
    public static Task ReadOwnNamesOnly(HttpContext context, RequestDelegate next)
    {
        Rewrite(context);
        return next(context);
    }

    private static string NameFor(string name, bool https) =>
        https && IsOurs(name, StringComparison.Ordinal) ? _hostPrefix + name : name;

    // The name itself, or a chunk of a long cookie: the name, C and a number.
    private static bool IsOurs(ReadOnlySpan<char> name, StringComparison comparison)
    {
        foreach (var own in _prefixedOnHttps)
        {
            if (name.StartsWith(own, comparison))
            {
                var rest = name[own.Length..];
                if (rest.IsEmpty || (rest is [_, _, ..] && rest[..1].Equals("C", comparison) && !rest[1..].ContainsAnyExceptInRange('0', '9')))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void Rewrite(HttpContext context)
    {
        var sent = context.Request.Cookies;
        if (!sent.Keys.Any(IsOursInAnySpelling))
        {
            return;
        }

        var https = RequestScheme.IsHttps(context.Request);
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in sent)
        {
            if (!IsOursInAnySpelling(name))
            {
                seen[name] = value;
            }
            else if (!https && IsOurs(name, StringComparison.Ordinal))
            {
                seen[name] = value;
            }
            else if (https && name.StartsWith(_hostPrefix, StringComparison.Ordinal)
                && IsOurs(name.AsSpan(_hostPrefix.Length), StringComparison.Ordinal))
            {
                seen[name[_hostPrefix.Length..]] = value;
            }
        }

        context.Features.Set<IRequestCookiesFeature>(new RequestCookiesFeature(new Cookies(seen)));
    }

    // With or without the prefix, in any letter case.
    private static bool IsOursInAnySpelling(string name)
    {
        var bare = name.AsSpan();
        if (bare.StartsWith(_hostPrefix, StringComparison.OrdinalIgnoreCase))
        {
            bare = bare[_hostPrefix.Length..];
        }

        return IsOurs(bare, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class Cookies(Dictionary<string, string> cookies) : IRequestCookieCollection
    {
        public int Count => cookies.Count;

        public ICollection<string> Keys => cookies.Keys;

        public string? this[string key] => cookies.GetValueOrDefault(key);

        public bool ContainsKey(string key) => cookies.ContainsKey(key);

        public bool TryGetValue(string key, [NotNullWhen(true)] out string? value) => cookies.TryGetValue(key, out value);

        public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => cookies.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
