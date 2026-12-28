using System.Net;
using System.Text.RegularExpressions;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Submits a form of a received page as a browser does: to the form's own <c>action</c>, or to the address of that page
/// when it has none, with the antiforgery token the form itself carries. A test that posts to a hard-coded address
/// cannot see a form that posts to the wrong one.
/// </summary>
internal static partial class RenderedForm
{
    /// <summary>The form is the one that holds the control named <paramref name="control"/>.</summary>
    public static async Task<HttpResponseMessage> SubmitAsync(
        HttpClient client, HttpResponseMessage page, string control, params (string Name, string Value)[] fields)
    {
        var html = await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var form = Assert.Single(Form().Matches(html), m => m.Value.Contains($"name=\"{control}\"", StringComparison.Ordinal));
        var address = page.RequestMessage!.RequestUri!;
        var action = Action().Match(form.Groups["tag"].Value);
        var target = action.Success ? new Uri(address, WebUtility.HtmlDecode(action.Groups[1].Value)) : address;
        return await SignInTestClient.PostFormAsync(client, target.PathAndQuery, form.Value, fields);
    }

    [GeneratedRegex("(?<tag><form\\b[^>]*>).*?</form>", RegexOptions.Singleline, 5000)]
    private static partial Regex Form();

    [GeneratedRegex("\\saction=\"([^\"]*)\"", RegexOptions.None, 5000)]
    private static partial Regex Action();
}
