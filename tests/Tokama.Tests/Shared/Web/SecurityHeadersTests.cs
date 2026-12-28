using System.Net;
using Tokama.Features.ApiKeys;
using Tokama.Features.Auth;
using Tokama.Features.Saves;
using Tokama.Tests.ErrorProbe;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Web;

/// <summary>The headers that every response carries, outside Development.</summary>
public sealed class SecurityHeadersTests(TestDb db) : IClassFixture<TestDb>
{
    [Theory]
    [InlineData("GET", "/signin", HttpStatusCode.OK)]
    [InlineData("GET", "/", HttpStatusCode.Redirect)]
    [InlineData("GET", "/health", HttpStatusCode.OK)]
    [InlineData("DELETE", "/api/saves/1", HttpStatusCode.Unauthorized)]
    [InlineData("GET", "/no-such-page", HttpStatusCode.NotFound)]
    [InlineData("GET", "/probe/fail", HttpStatusCode.InternalServerError)]
    public async Task A_page_an_api_answer_and_an_error_carry_the_security_headers(
        string method, string path, HttpStatusCode status)
    {
        await using var app = await TestHosts.StartWebAsync(
            "Production", db.ConnectionString, null, new AuthFeature(), new ApiKeysFeature(), new SavesFeature(), new ErrorProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);
        client.DefaultRequestHeaders.Remove(TestAuthHandler.HeaderName);
        if (path == "/probe/fail")
        {
            client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        }

        using var request = new HttpRequestMessage(new HttpMethod(method), path);

        using var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        string Header(string name) => string.Join('|', response.Headers.GetValues(name));
        Assert.False(response.Headers.Contains("Strict-Transport-Security")); // that is for the proxy that ends TLS
        Assert.Equal("nosniff", Header("X-Content-Type-Options"));
        Assert.Equal("strict-origin-when-cross-origin", Header("Referrer-Policy"));
        Assert.Equal("camera=(), microphone=(), geolocation=()", Header("Permissions-Policy"));
        Assert.StartsWith("default-src 'none'; ", Header("Content-Security-Policy"), StringComparison.Ordinal);
    }
}
