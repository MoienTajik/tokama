using System.Net;
using System.Text.RegularExpressions;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Drives the sign-in and setup forms the way a browser does, one hop at a time. The client must keep cookies and must not
/// follow redirects (<see cref="TokamaWebFactory.CreateSignInClient"/> or <see cref="TestHosts.Browser"/>).
/// </summary>
public static partial class SignInTestClient
{
    /// <summary>A session cookie for the one person in the client's jar (<see cref="TestSignIn.Cookie"/>).</summary>
    public static async Task SignInAsAsync(HttpClient client)
    {
        using var response = await client.GetAsync(TestCookieSignIn.Path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    /// <summary>
    /// Gets <paramref name="path"/> (<c>/signin</c> or <c>/setup</c>, a query allowed) and posts its form with the
    /// antiforgery token.
    /// </summary>
    public static async Task<HttpResponseMessage> SubmitAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        var ct = TestContext.Current.CancellationToken;
        using var page = await client.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        return await PostFormAsync(client, path, await page.Content.ReadAsStringAsync(ct), fields);
    }

    /// <summary>Posts a form with the antiforgery token that <paramref name="pageHtml"/> carries.</summary>
    public static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, string pageHtml, params (string Name, string Value)[] fields)
    {
        var form = new List<KeyValuePair<string, string>> { new("__RequestVerificationToken", Token(pageHtml)) };
        form.AddRange(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));
        using var content = new FormUrlEncodedContent(form);
        return await client.PostAsync(path, content, TestContext.Current.CancellationToken);
    }

    /// <summary>The antiforgery token of the form on <paramref name="path"/>. The antiforgery cookie lands in the client's jar.</summary>
    public static async Task<string> AntiforgeryTokenAsync(HttpClient client, string path)
    {
        var ct = TestContext.Current.CancellationToken;
        using var page = await client.GetAsync(path, ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        return Token(await page.Content.ReadAsStringAsync(ct));
    }

    public static string Token(string html)
    {
        var match = TokenField().Match(html);
        Assert.True(match.Success, "The page has no antiforgery token.");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    public static string Location(HttpResponseMessage response) =>
        response.Headers.Location?.OriginalString ?? throw new InvalidOperationException($"No Location header (status {(int)response.StatusCode}).");

    /// <summary>True when the response asks the browser to delete the named cookie.</summary>
    public static bool DeletesCookie(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues("Set-Cookie", out var values)
        && values.Any(v => v.StartsWith(name + "=;", StringComparison.Ordinal) && v.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    [GeneratedRegex("<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"", RegexOptions.None, 5000)]
    private static partial Regex TokenField();
}
