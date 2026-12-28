using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.SafeHttp;

/// <summary>The connect-time guard, below the URL rules: requests go straight to the handler.</summary>
public sealed class SafeConnectorTests
{
    private static IPAddress[] Ips(params string[] a) => FakeDnsResolver.Ips(a);

    public static TheoryData<string[], int, bool, string[]> AllowedCases() => new()
    {
        { ["8.8.8.8", "10.0.0.1"], 443, false, ["8.8.8.8"] },
        { ["10.0.0.1", "::1", "fd00::1"], 443, false, [] },
        { ["2606:4700:4700::1111", "::ffff:127.0.0.1"], 80, false, ["2606:4700:4700::1111"] },
        { ["8.8.8.8", "2606:4700:4700::1111", "1.1.1.1"], 80, false, ["8.8.8.8", "2606:4700:4700::1111", "1.1.1.1"] },
        { ["8.8.8.8"], 8080, false, [] },
        { ["127.0.0.1"], 5000, false, [] },
        { ["127.0.0.1"], 5000, true, ["127.0.0.1"] },
        { ["10.0.0.1", "127.0.0.1"], 5000, true, ["127.0.0.1"] },
    };

    [Theory]
    [MemberData(nameof(AllowedCases))]
    public void Allowed_keeps_only_allowed_addresses_in_resolver_order(
        string[] candidates, int port, bool allowLoopback, string[] expected) =>
        Assert.Equal(
            expected.Select(IPAddress.Parse),
            SafeConnector.Allowed(Ips(candidates), port, allowLoopback));

    [Fact]
    public async Task Private_address_is_refused_and_nothing_is_reached()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("127.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: false));

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, $"http://feed.test:{server.Port}/"));

        Assert.IsType<SafeHttpBlockedException>(e.InnerException);
        Assert.Equal(0, server.Requests);
        Assert.Equal(1, resolver.Calls);
    }

    [Fact]
    public async Task Dns_rebinding_is_caught_because_each_connection_resolves_and_checks_its_own_address()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("127.0.0.1"), Ips("10.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        using var first = await GetAsync(invoker, $"http://feed.test:{server.Port}/");
        Assert.True(first.IsSuccessStatusCode);

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, $"http://feed.test:{server.Port}/"));
        Assert.IsType<SafeHttpBlockedException>(e.InnerException);
        Assert.Equal(2, resolver.Calls);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Mixed_answer_connects_only_to_the_allowed_address()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("10.0.0.1", "192.168.1.1", "127.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        using var response = await GetAsync(invoker, $"http://feed.test:{server.Port}/");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Trailing_dot_is_trimmed_before_resolving()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("127.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        using var response = await GetAsync(invoker, $"http://feed.test.:{server.Port}/");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal("feed.test", resolver.LastHost);
    }

    [Fact]
    public async Task All_blocked_answer_is_refused()
    {
        var resolver = new FakeDnsResolver(Ips("10.0.0.1", "169.254.169.254"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, "http://feed.test/"));

        Assert.IsType<SafeHttpBlockedException>(e.InnerException);
    }

    [Fact]
    public async Task Falls_back_to_the_next_allowed_address_when_one_fails()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("::1", "127.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        using var response = await GetAsync(invoker, $"http://feed.test:{server.Port}/");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(1, server.Requests);
        Assert.Equal(1, resolver.Calls);
    }

    [Fact]
    public async Task Tries_at_most_three_addresses()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("::1", "::1", "::1", "127.0.0.1"));
        using var invoker = Invoker(new SafeConnector(resolver, allowLoopback: true));

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, $"http://feed.test:{server.Port}/"));

        Assert.Contains(Chain(e), x => x is SocketException);
        Assert.Equal(0, server.Requests);
    }

    [Fact]
    public async Task Cap_counts_attempts_not_candidates()
    {
        var attempts = 0;
        var resolver = new FakeDnsResolver(Ips("8.8.8.8", "1.1.1.1", "9.9.9.9", "4.4.4.4", "8.8.4.4"));
        var connector = new SafeConnector(resolver, allowLoopback: false, (_, _, _) =>
        {
            Interlocked.Increment(ref attempts);
            return ValueTask.FromException(new SocketException((int)SocketError.ConnectionRefused));
        });
        using var invoker = Invoker(connector);

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, "http://feed.test/"));

        Assert.Contains(Chain(e), x => x is SocketException);
        Assert.Equal(SafeConnector.MaxConnectAttempts, attempts);
    }

    [Fact]
    public async Task An_attempt_that_times_out_moves_on_to_the_next_address()
    {
        await using var server = await StartOkServerAsync();
        var resolver = new FakeDnsResolver(Ips("8.8.8.8", "127.0.0.1"));
        var connector = new SafeConnector(resolver, allowLoopback: true, async (socket, endpoint, ct) =>
        {
            if (endpoint.Address.Equals(IPAddress.Parse("8.8.8.8")))
            {
                await Task.Delay(Timeout.Infinite, ct); // a black hole: only the attempt timeout ends it
            }

            await socket.ConnectAsync(new IPEndPoint(IPAddress.Loopback, server.Port), ct);
        }, attemptTimeout: TimeSpan.FromMilliseconds(200));
        using var invoker = Invoker(connector);

        using var response = await GetAsync(invoker, "http://feed.test/");

        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(1, server.Requests);
    }

    [Fact]
    public async Task Every_attempt_timing_out_is_a_timeout()
    {
        var attempts = 0;
        var resolver = new FakeDnsResolver(Ips("8.8.8.8", "1.1.1.1", "9.9.9.9", "4.4.4.4"));
        var connector = new SafeConnector(resolver, allowLoopback: false, async (_, _, ct) =>
        {
            Interlocked.Increment(ref attempts);
            await Task.Delay(Timeout.Infinite, ct);
        }, attemptTimeout: TimeSpan.FromMilliseconds(100));
        using var invoker = Invoker(connector);

        var e = await Assert.ThrowsAsync<HttpRequestException>(() => GetAsync(invoker, "http://feed.test/"));

        Assert.Contains(Chain(e), x => x is TimeoutException);
        Assert.Equal(SafeConnector.MaxConnectAttempts, attempts);
    }

    private static Task<LocalHttpServer> StartOkServerAsync() =>
        LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx =>
        {
            ctx.Response.Headers.Connection = "close"; // forces a new connection per request
            await ctx.Response.WriteAsync("ok");
        }));

    private static HttpMessageInvoker Invoker(SafeConnector connector) => new(SafeConnector.CreateHandler(connector));

    private static Task<HttpResponseMessage> GetAsync(HttpMessageInvoker invoker, string url) =>
        invoker.SendAsync(new HttpRequestMessage(HttpMethod.Get, url), TestContext.Current.CancellationToken);

    private static IEnumerable<Exception> Chain(Exception e)
    {
        for (Exception? x = e; x is not null; x = x.InnerException)
        {
            yield return x;
        }
    }
}
