using System.Text.RegularExpressions;
using System.Web;
using ArchUnitNET.xUnitV3;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.WebUtilities;
using Tokama.Shared.Hosting;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;

namespace Tokama.Tests.Architecture;

/// <summary>
/// A slice takes request data through binding only (handler parameters, bound properties, body types), where
/// <c>ProfileIdGuardTests</c> reads every name. These tests fail when a type under <c>Tokama.Features</c> reads the
/// request by hand: the query, a form, the cookies or the route values as a collection, the body as JSON or as a pipe,
/// or the raw query string and the helpers that parse a URL. Code that must do one of these lives in <c>Shared</c>
/// (the theme cookie, the error page), and a new reader there needs a security review. Not seen: <c>Request.Headers</c>,
/// <c>Request.Body</c> read as a stream, <c>TryUpdateModelAsync</c>, and a URL or path string that a slice splits
/// itself (<c>Request.Path</c>). Those are for review.
/// </summary>
public sealed class RequestReadTests
{
    private static readonly string[] _forbidden =
    [
        "Microsoft.AspNetCore.Http.IQueryCollection",
        "Microsoft.AspNetCore.Http.IFormCollection",
        "Microsoft.AspNetCore.Http.IRequestCookieCollection",
        "Microsoft.AspNetCore.Http.HttpRequestJsonExtensions",
        "Microsoft.AspNetCore.Routing.RouteValueDictionary",
        "Microsoft.AspNetCore.Routing.RouteData",
        "Microsoft.AspNetCore.Routing.RoutingHttpContextExtensions",
        "System.IO.Pipelines.PipeReader",
        "Microsoft.AspNetCore.Http.QueryString",
        "Microsoft.AspNetCore.Http.Features.IHttpRequestFeature",
        "Microsoft.AspNetCore.Http.Extensions.UriHelper",
        "Microsoft.AspNetCore.WebUtilities.QueryHelpers",
        "System.Web.HttpUtility",
    ];

    private static readonly ArchUnitNET.Domain.Architecture _arch = new ArchLoader().LoadAssemblies(
        typeof(TokamaHost).Assembly,
        typeof(RequestReadTests).Assembly).Build();

    [global::Xunit.Fact]
    public void No_slice_reads_the_request_by_hand() => Check(@"^Tokama\.Features\.");

    [global::Xunit.Fact]
    public void Each_way_to_read_the_request_by_hand_is_reported()
    {
        var failure = global::Xunit.Assert.Throws<FailedArchRuleException>(() => Check(@"^Tokama\.Tests\.Architecture\.RequestReadTests\+Probes$"));

        global::Xunit.Assert.All(_forbidden,
            type => global::Xunit.Assert.Contains(type, failure.Message, StringComparison.Ordinal));
    }

    private static void Check(string typesNamed) =>
        Types().That().HaveFullNameMatching(typesNamed)
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching($"^({string.Join('|', _forbidden.Select(Regex.Escape))})$")
            .Check(_arch);

    /// <summary>One read per forbidden type, written as a slice would write it.</summary>
    private static class Probes
    {
        public static string? Query(HttpContext context) => context.Request.Query["profileId"];

        public static string? Form(HttpContext context) => context.Request.Form["profileId"];

        public static async Task<string?> FormAsync(HttpContext context) => (await context.Request.ReadFormAsync())["profileId"];

        public static string? Cookie(HttpRequest request) => request.Cookies["profileId"];

        public static ValueTask<long> JsonAsync(HttpContext context) => context.Request.ReadFromJsonAsync<long>();

        public static object? RouteValue(HttpContext context) => context.Request.RouteValues["profileId"];

        public static object? RouteData(HttpContext context) => context.GetRouteData().Values["profileId"];

        public static object? RouteValueByName(HttpContext context) => context.GetRouteValue("profileId");

        public static void Pipe(HttpContext context) => context.Request.BodyReader.CancelPendingRead();

        public static string? RawQuery(HttpContext context) => context.Request.QueryString.Value;

        public static string RawQueryFeature(HttpContext context) => context.Features.Get<IHttpRequestFeature>()!.QueryString;

        public static string Url(HttpContext context) => context.Request.GetDisplayUrl();

        public static int Parsed(string query) => QueryHelpers.ParseQuery(query).Count;

        public static int ParsedLegacy(string query) => HttpUtility.ParseQueryString(query).Count;
    }
}
