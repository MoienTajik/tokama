using System.Net;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;

namespace Tokama.Tests.Shared.Auth;

public sealed class AntiforgeryHelperTests(TestDb db) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_minimal_endpoint_with_RequireAntiforgery_answers_400_without_the_header_token()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());
        using var client = TestHosts.Browser(app);
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        var token = SignInTestClient.Token(await client.GetStringAsync("/probe/form", Ct));

        using var without = await client.PostAsync("/api/probe/post", null, Ct);
        using var wrong = await Post(client, "not-the-token");
        using var right = await Post(client, token);

        Assert.Equal(HttpStatusCode.BadRequest, without.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.Equal("posted", await right.Content.ReadAsStringAsync(Ct));
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/probe/post");
        request.Headers.Add("RequestVerificationToken", token);
        return client.SendAsync(request, Ct);
    }
}
