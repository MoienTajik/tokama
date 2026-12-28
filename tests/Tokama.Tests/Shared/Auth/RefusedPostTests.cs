using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Auth;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Auth;

/// <summary>
/// A request that changes something and that another site could send: no antiforgery token. It is refused, and it is the
/// sender's fault, so it must not fill the error log. Every endpoint and page, with every unsafe method.
/// </summary>
public sealed partial class RefusedPostTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly string[] _unsafe = ["POST", "PUT", "PATCH", "DELETE"];

    /// <summary>
    /// The page that skips the check: the error page only shows the answer to a refused post.
    /// <c>AnonymousEndpointTests</c> pins this list.
    /// </summary>
    private static readonly string[] _unchecked = ["error/{code:int?}"];

    [Fact]
    public async Task Every_unsafe_request_without_a_token_is_refused_and_logs_no_error()
    {
        var ct = TestContext.Current.CancellationToken;
        var asked = new ConcurrentBag<string>();
        // In Development, where the framework would throw for a form it cannot bind.
        await using var factory = new TokamaWebFactory(
            db.ConnectionString,
            testServices: services =>
            {
                var real = services.Single(d => d.ServiceType == typeof(IAntiforgery));
                services.Replace(ServiceDescriptor.Singleton<IAntiforgery>(provider =>
                    new Watched((IAntiforgery)ActivatorUtilities.CreateInstance(provider, real.ImplementationType!), asked)));
            });
        // No redirect is followed: an answer is what the server said to this request.
        using var client = factory.CreateSignInClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        var policies = factory.Services.GetRequiredService<IAuthorizationPolicyProvider>();

        // What each path takes, from every endpoint on it: the method and the refusal it must answer with.
        var paths = new Dictionary<string, Dictionary<string, HttpStatusCode>>(StringComparer.Ordinal);
        var json = new HashSet<string>(StringComparer.Ordinal);
        foreach (var endpoint in factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            var route = endpoint.RoutePattern.RawText!.TrimStart('/');
            // The health check and the anonymous 404 take every method and change nothing.
            if (route is "health" or "{**path}" || _unchecked.Contains(route))
            {
                continue;
            }

            var path = "/" + RouteValue().Replace(route, "1");
            if (!paths.TryGetValue(path, out var takes))
            {
                paths.Add(path, takes = new(StringComparer.Ordinal));
            }

            if (endpoint.Metadata.GetMetadata<PageActionDescriptor>() is not null)
            {
                // Razor Pages looks at the token before it looks for a handler, so a page refuses all four. Setup and
                // sign-in send a signed-in visitor to the start page instead of the error, and still run no handler.
                foreach (var method in _unsafe)
                {
                    takes[method] = route is "setup" or "signin" ? HttpStatusCode.Redirect : HttpStatusCode.BadRequest;
                }

                continue;
            }

            if (endpoint.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("application/json") == true)
            {
                json.Add(path);
            }

            // A policy that names no scheme takes the session cookie, and then the antiforgery check answers. One that
            // names only other schemes never sees the cookie, so the sender is not signed in.
            var policy = await AuthorizationPolicy.CombineAsync(
                policies, endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(), endpoint.Metadata.GetOrderedMetadata<AuthorizationPolicy>());
            var takesCookie = policy is not { AuthenticationSchemes.Count: > 0 }
                || policy.AuthenticationSchemes.Contains(AuthSchemes.Cookie);
            foreach (var method in endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Intersect(_unsafe) ?? _unsafe)
            {
                takes[method] = takesCookie ? HttpStatusCode.BadRequest : HttpStatusCode.Unauthorized;
            }
        }

        // A control: a walker that finds nothing, or only one kind, would pass.
        Assert.Equal(HttpStatusCode.BadRequest, paths["/settings/account/signout-all"]["POST"]);
        Assert.Equal(HttpStatusCode.BadRequest, paths["/api/feedback"]["POST"]);
        Assert.Equal(HttpStatusCode.Unauthorized, paths["/api/saves/1"]["DELETE"]);

        var wrong = new List<string>();
        foreach (var (path, takes) in paths)
        {
            foreach (var method in _unsafe)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path)
                {
                    Content = json.Contains(path) ? JsonContent.Create(new { }) : new FormUrlEncodedContent([new("theme", "light")]),
                };
                asked.Clear();
                using var response = await client.SendAsync(request, ct);

                if (!takes.TryGetValue(method, out var refusal))
                {
                    // Nothing on this path takes the method.
                    if (response.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed))
                    {
                        wrong.Add($"{method} {path} answered {(int)response.StatusCode}, no endpoint takes it");
                    }
                }
                else if (response.StatusCode != refusal)
                {
                    wrong.Add($"{method} {path} answered {(int)response.StatusCode}, not {(int)refusal}");
                }
                else if (refusal != HttpStatusCode.Unauthorized && asked.IsEmpty)
                {
                    // A 400 alone can come from binding or from the handler, and a redirect from anywhere.
                    wrong.Add($"{method} {path} was refused without a look at the token");
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
        Assert.DoesNotContain(factory.Logs.Levels, level => level >= LogLevel.Error);
    }

    [GeneratedRegex(@"\{[^}]+\}", RegexOptions.None, 1000)]
    private static partial Regex RouteValue();

    /// <summary>The real service; it notes each request whose token was checked.</summary>
    private sealed class Watched(IAntiforgery real, ConcurrentBag<string> asked) : IAntiforgery
    {
        public Task ValidateRequestAsync(HttpContext httpContext)
        {
            asked.Add(httpContext.Request.Path);
            return real.ValidateRequestAsync(httpContext);
        }

        public AntiforgeryTokenSet GetAndStoreTokens(HttpContext httpContext) => real.GetAndStoreTokens(httpContext);

        public AntiforgeryTokenSet GetTokens(HttpContext httpContext) => real.GetTokens(httpContext);

        public Task<bool> IsRequestValidAsync(HttpContext httpContext) => real.IsRequestValidAsync(httpContext);

        public void SetCookieTokenAndHeader(HttpContext httpContext) => real.SetCookieTokenAndHeader(httpContext);
    }
}
