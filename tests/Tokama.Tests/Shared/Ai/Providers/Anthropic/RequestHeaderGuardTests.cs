using System.Net;
using System.Net.Http.Headers;
using Tokama.Shared.Ai.Providers.Anthropic;

namespace Tokama.Tests.Shared.Ai.Providers.Anthropic;

public sealed class RequestHeaderGuardTests
{
    private sealed class Inner : HttpMessageHandler
    {
        public HttpRequestMessage? Seen { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen = request;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    private static HttpRequestMessage Request(Action<HttpRequestHeaders>? change = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "https://api.anthropic.com/v1/messages");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer k");
        request.Headers.TryAddWithoutValidation("anthropic-version", "2026-10-21");
        change?.Invoke(request.Headers);
        return request;
    }

    private static (HttpMessageInvoker Invoker, Inner Inner) Build()
    {
        var inner = new Inner();
        return (new HttpMessageInvoker(new RequestHeaderGuard { InnerHandler = inner }), inner);
    }

    [Fact]
    public async Task Only_authorization_version_and_the_fixed_user_agent_reach_the_inner_handler()
    {
        var (invoker, inner) = Build();
        var request = Request(h =>
        {
            h.TryAddWithoutValidation("User-Agent", "x/1");
            h.TryAddWithoutValidation("X-Stainless-Arch", "arm64");
            h.TryAddWithoutValidation("x-stainless-retry-count", "1");
            h.TryAddWithoutValidation("anthropic-beta", "server-side-fallback-2026-07-01");
            h.TryAddWithoutValidation("x-custom", "1");
        });

        await invoker.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(
            ["anthropic-version", "Authorization", "User-Agent"],
            inner.Seen!.Headers.Select(h => h.Key).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal("tokama/1.0", Assert.Single(inner.Seen.Headers.GetValues("User-Agent")));
    }

    [Theory]
    [InlineData("anthropic-version", "2023-06-01")]
    [InlineData("Authorization", "Basic x")]
    public async Task A_wrong_version_or_authorization_throws_without_sending(string header, string value)
    {
        var (invoker, inner) = Build();
        var request = Request(h =>
        {
            h.Remove(header);
            h.TryAddWithoutValidation(header, value);
        });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Null(inner.Seen);
        Assert.DoesNotContain(value, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_missing_authorization_throws_without_sending()
    {
        var (invoker, inner) = Build();
        var request = Request(h => h.Remove("Authorization"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => invoker.SendAsync(request, TestContext.Current.CancellationToken));

        Assert.Null(inner.Seen);
    }
}
