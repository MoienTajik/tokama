using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.SafeHttp;

public sealed class SafeHttpClientTests
{
    private const int _mib = 1024 * 1024;
    private static readonly SafeRequestOptions _defaults = new();

    private static Task<SafeResponse> Get(SafeHttpClient client, Uri url, SafeRequestOptions? options = null) =>
        client.GetAsync(url, options ?? _defaults, TestContext.Current.CancellationToken);

    [Fact]
    public async Task Success_returns_every_field()
    {
        HeaderDictionary? seen = null;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/feed", async ctx =>
        {
            seen = new HeaderDictionary(ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value));
            ctx.Response.Headers.ETag = "\"v1\"";
            ctx.Response.Headers.LastModified = "Mon, 01 Jan 2024 00:00:00 GMT";
            ctx.Response.Headers.CacheControl = "max-age=60";
            ctx.Response.Headers.RetryAfter = "120";
            ctx.Response.ContentType = "application/rss+xml; charset=utf-8";
            await ctx.Response.WriteAsync("<rss/>");
        }));
        var client = SafeHttpHarness.Create();

        var r = await Get(client, server.Url("/feed"), new SafeRequestOptions { Accept = "application/rss+xml" });

        Assert.True(r.IsSuccess);
        Assert.Null(r.Error);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(0, r.Redirects);
        Assert.Equal(server.Url("/feed"), r.FinalUrl);
        Assert.Equal("\"v1\"", r.ETag);
        Assert.Equal(new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero), r.LastModified);
        Assert.Equal("application/rss+xml; charset=utf-8", r.ContentType);
        Assert.Equal("max-age=60", r.CacheControl);
        Assert.Equal(TimeSpan.FromSeconds(120), r.RetryAfter);
        Assert.Equal("<rss/>", System.Text.Encoding.UTF8.GetString(r.Body.Span));
        Assert.Equal($"Tokama/1.0 (+{Tokama.Shared.Versioning.SourceRepo.Url})", seen!["User-Agent"].ToString());
        Assert.Equal("application/rss+xml", seen["Accept"].ToString());
    }

    [Fact]
    public async Task Conditional_get_sends_both_headers_and_returns_304_without_a_body()
    {
        HeaderDictionary? seen = null;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", ctx =>
        {
            seen = new HeaderDictionary(ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value));
            ctx.Response.StatusCode = 304;
            return Task.CompletedTask;
        }));
        var since = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero);

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"),
            new SafeRequestOptions { IfNoneMatch = "\"v1\"", IfModifiedSince = since });

        Assert.Equal(HttpStatusCode.NotModified, r.StatusCode);
        Assert.Null(r.Error);
        Assert.True(r.Body.IsEmpty);
        Assert.Equal("\"v1\"", seen!["If-None-Match"].ToString());
        Assert.Equal("Mon, 01 Jan 2024 00:00:00 GMT", seen["If-Modified-Since"].ToString());
    }

    [Fact]
    public async Task Trace_headers_of_the_current_activity_are_not_sent()
    {
        HeaderDictionary? seen = null;
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", ctx =>
        {
            seen = new HeaderDictionary(ctx.Request.Headers.ToDictionary(h => h.Key, h => h.Value));
            return Task.CompletedTask;
        }));
        using var activity = new Activity("incoming-request");
        activity.TraceStateString = "vendor=secret";
        activity.AddBaggage("user", "42");
        activity.Start();

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.True(r.IsSuccess);
        Assert.NotNull(Activity.Current);
        foreach (var name in (string[])["traceparent", "tracestate", "baggage", "Request-Id", "Correlation-Context"])
        {
            Assert.False(seen!.ContainsKey(name), name);
        }
    }

    [Fact]
    public async Task A_304_that_advertises_a_large_content_length_is_not_too_large()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", ctx =>
        {
            ctx.Response.StatusCode = 304;
            ctx.Response.ContentLength = 6 * _mib;
            return Task.CompletedTask;
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(HttpStatusCode.NotModified, r.StatusCode);
        Assert.Null(r.Error);
    }

    [Theory]
    [InlineData(301)]
    [InlineData(302)]
    [InlineData(303)]
    [InlineData(307)]
    [InlineData(308)]
    public async Task Redirect_codes_are_followed(int status)
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/start", ctx => { ctx.Response.StatusCode = status; ctx.Response.Headers.Location = "/end"; return Task.CompletedTask; });
            app.MapGet("/end", () => "end");
        });

        var r = await Get(SafeHttpHarness.Create(), server.Url("/start"));

        Assert.True(r.IsSuccess);
        Assert.Equal(server.Url("/end"), r.FinalUrl);
        Assert.Equal(1, r.Redirects);
    }

    [Theory]
    [InlineData(5, null, 5)]
    [InlineData(6, SafeHttpError.TooManyRedirects, 5)]
    public async Task Redirect_hops_are_limited(int start, SafeHttpError? error, int redirects)
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/hop/{n:int}", (int n, HttpContext ctx) =>
            {
                if (n == 0)
                {
                    return Results.Ok("end");
                }

                ctx.Response.StatusCode = 302;
                ctx.Response.Headers.Location = $"/hop/{n - 1}";
                return Results.Empty;
            }));

        var r = await Get(SafeHttpHarness.Create(), server.Url($"/hop/{start}"));

        Assert.Equal(error, r.Error);
        Assert.Equal(redirects, r.Redirects);
    }

    [Theory]
    [InlineData("../b/target", "/b/target")]
    [InlineData("/target", "/target")]
    [InlineData("target?x=1#frag", "/a/target?x=1")]
    [InlineData("//127.0.0.1:{port}/target", "/target")]
    public async Task Relative_location_resolves_against_the_current_url_and_drops_the_fragment(string location, string expected)
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/a/redir", ctx =>
            {
                ctx.Response.StatusCode = 302;
                ctx.Response.Headers.Location = ctx.Request.Query["to"].ToString();
                return Task.CompletedTask;
            });
            app.MapFallback(() => "ok");
        });
        var to = Uri.EscapeDataString(location.Replace("{port}", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

        var r = await Get(SafeHttpHarness.Create(), server.Url($"/a/redir?to={to}"));

        Assert.True(r.IsSuccess);
        Assert.Equal(expected, r.FinalUrl.PathAndQuery);
        Assert.Equal("", r.FinalUrl.Fragment);
    }

    [Theory]
    [InlineData("http://169.254.169.254/latest/meta-data/")]
    [InlineData("http://10.0.0.1/")]
    [InlineData("http://localhost:{port}/")]
    [InlineData("http://[::ffff:10.0.0.1]/")]
    public async Task Redirect_to_a_blocked_target_is_refused(string location)
    {
        await using var server = await RedirectServer(location);
        var target = new Uri(location.Replace("{port}", server.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(SafeHttpError.Blocked, r.Error);
        Assert.Equal(target, r.FinalUrl);
        Assert.Null(r.StatusCode);
    }

    [Fact]
    public async Task A_redirect_that_the_caller_does_not_follow_gets_no_request()
    {
        var asked = new List<string>();
        await using var server = await LocalHttpServer.StartAsync(app =>
        {
            app.MapGet("/start", () => Results.Redirect("/next"));
            app.MapGet("/next", () => Results.Redirect("/end"));
            app.MapGet("/end", () => { asked.Add("end"); return "end"; });
        });
        var options = new SafeRequestOptions { Follow = next => { asked.Add(next.AbsolutePath); return next.AbsolutePath != "/end"; } };

        var r = await Get(SafeHttpHarness.Create(), server.Url("/start"), options);

        Assert.Equal(SafeHttpError.Blocked, r.Error);
        Assert.Equal(server.Url("/end"), r.FinalUrl);
        Assert.Equal(["/next", "/end"], asked); // not for the first address
    }

    [Theory]
    [InlineData("ftp://example.com/")]
    [InlineData("")]
    public async Task Redirect_with_a_bad_or_missing_location_is_invalid(string location)
    {
        await using var server = await RedirectServer(location);

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(SafeHttpError.InvalidUrl, r.Error);
    }

    [Theory]
    [InlineData("http://127.0.0.1/")]
    [InlineData("http://[::ffff:127.0.0.1]/")]
    [InlineData("http://2130706433/")]
    public async Task Public_url_redirecting_to_loopback_is_refused_with_the_guard_on(string location)
    {
        var stub = new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Found);
            response.Headers.Location = new Uri(location);
            return response;
        });
        var client = SafeHttpHarness.Create(allowLoopback: false, resolver: null, stub: stub);

        var r = await Get(client, new Uri("https://feed.example/"));

        Assert.Equal(SafeHttpError.Blocked, r.Error);
        Assert.Equal(1, stub.Requests);
    }

    [Fact]
    public async Task Loopback_server_is_unreachable_with_the_guard_on()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", () => "ok"));

        var r = await Get(SafeHttpHarness.Create(allowLoopback: false), server.Url("/"));

        Assert.Equal(SafeHttpError.Blocked, r.Error);
        Assert.Equal(0, server.Requests);
    }

    [Theory]
    [InlineData(6 * _mib, true, SafeHttpError.TooLarge)]
    [InlineData(6 * _mib, false, SafeHttpError.TooLarge)]
    [InlineData(5 * _mib, false, null)]
    [InlineData(5 * _mib, true, null)]
    [InlineData(5 * _mib + 1, false, SafeHttpError.TooLarge)]
    [InlineData(5 * _mib + 1, true, SafeHttpError.TooLarge)]
    public async Task Body_size_is_limited(int size, bool chunked, SafeHttpError? error)
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx =>
        {
            if (!chunked)
            {
                ctx.Response.ContentLength = size;
            }

            var chunk = new byte[64 * 1024];
            for (var sent = 0; sent < size; sent += chunk.Length)
            {
                await ctx.Response.Body.WriteAsync(chunk.AsMemory(0, Math.Min(chunk.Length, size - sent)));
            }
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(error, r.Error);
        if (error is null)
        {
            Assert.Equal(size, r.Body.Length);
        }
    }

    [Fact]
    public async Task Gzip_bomb_stops_at_the_limit()
    {
        var bomb = Gzip(new byte[6 * _mib]);
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx =>
        {
            ctx.Response.Headers.ContentEncoding = "gzip";
            await ctx.Response.Body.WriteAsync(bomb);
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(SafeHttpError.TooLarge, r.Error);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("deflate")]
    [InlineData("br")]
    public async Task Corrupt_compressed_body_is_a_network_error_not_an_exception(string encoding)
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx =>
        {
            ctx.Response.Headers.ContentEncoding = encoding;
            await ctx.Response.WriteAsync("this is plain text, not compressed data");
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal(SafeHttpError.Network, r.Error);
        Assert.Null(r.StatusCode);
    }

    [Fact]
    public async Task Small_gzip_body_is_decompressed()
    {
        var body = Gzip("hello feed"u8.ToArray());
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx =>
        {
            ctx.Response.Headers.ContentEncoding = "gzip";
            await ctx.Response.Body.WriteAsync(body);
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"));

        Assert.Equal("hello feed", System.Text.Encoding.UTF8.GetString(r.Body.Span));
    }

    [Fact]
    public async Task A_server_that_never_answers_times_out()
    {
        await using var server = await HangingServer();
        var stopwatch = Stopwatch.StartNew();

        var r = await Get(SafeHttpHarness.Create(), server.Url("/"), new SafeRequestOptions { Timeout = TimeSpan.FromSeconds(1) });

        Assert.Equal(SafeHttpError.Timeout, r.Error);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"took {stopwatch.Elapsed}");
    }

    [Fact]
    public async Task Caller_cancellation_is_not_a_timeout()
    {
        await using var server = await HangingServer();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => SafeHttpHarness.Create().GetAsync(server.Url("/"), _defaults, cts.Token));
    }

    [Fact]
    public async Task Connection_refused_is_a_network_error()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var r = await Get(SafeHttpHarness.Create(), new Uri($"http://127.0.0.1:{port}/"));

        Assert.Equal(SafeHttpError.Network, r.Error);
    }

    [Fact]
    public async Task Bad_arguments_are_refused()
    {
        var client = SafeHttpHarness.Create();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Get(client, new Uri("http://example.com/"), new SafeRequestOptions { Timeout = TimeSpan.Zero }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => Get(client, new Uri("http://example.com/"), new SafeRequestOptions { MaxBodyBytes = 0 }));
        var relative = await Get(client, new Uri("/feed.xml", UriKind.Relative));
        Assert.Equal(SafeHttpError.InvalidUrl, relative.Error);
    }

    // A chain is the statuses of the hops. The server answers /s with hop 0, /a with hop 1, /b with hop 2, and a hop with a
    // 3xx status redirects to the next path. The last entry is the final answer. "target" is the path PermanentUrl names.
    [Theory]
    [InlineData("301,200", "/a")]
    [InlineData("301,308,200", "/b")]
    [InlineData("301,302,200", "/a")]
    [InlineData("302,301,200", null)]
    [InlineData("308,200", "/a")]
    [InlineData("302,200", null)]
    [InlineData("200", null)]
    [InlineData("301,404", "/a")]
    public async Task PermanentUrl_is_the_target_of_the_leading_301_and_308_hops(string chain, string? target)
    {
        var statuses = chain.Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        string[] paths = ["s", "a", "b", "c"];
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/{name}", (string name, HttpContext ctx) =>
        {
            var hop = Array.IndexOf(paths, name);
            ctx.Response.StatusCode = statuses[hop];
            if (hop < statuses.Length - 1)
            {
                ctx.Response.Headers.Location = "/" + paths[hop + 1];
            }
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/s"));

        Assert.Equal(target is null ? null : server.Url(target), r.PermanentUrl);
    }

    [Fact]
    public async Task PermanentUrl_is_null_on_a_failure()
    {
        await using var server = await LocalHttpServer.StartAsync(app => app.MapGet("/s", ctx =>
        {
            ctx.Response.StatusCode = 301;
            ctx.Response.Headers.Location = "http://10.0.0.1/x";
            return Task.CompletedTask;
        }));

        var r = await Get(SafeHttpHarness.Create(), server.Url("/s"));

        Assert.Equal(SafeHttpError.Blocked, r.Error);
        Assert.Null(r.PermanentUrl);
    }

    private static Task<LocalHttpServer> RedirectServer(string location) =>
        LocalHttpServer.StartAsync(app => app.MapGet("/", ctx =>
        {
            ctx.Response.StatusCode = 302;
            if (location.Length > 0)
            {
                ctx.Response.Headers.Location = location.Replace("{port}", ctx.Request.Host.Port?.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
            }

            return Task.CompletedTask;
        }));

    private static Task<LocalHttpServer> HangingServer() =>
        LocalHttpServer.StartAsync(app => app.MapGet("/", async ctx => await Task.Delay(Timeout.Infinite, ctx.RequestAborted)));

    private static byte[] Gzip(byte[] data)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.SmallestSize))
        {
            gzip.Write(data);
        }

        return output.ToArray();
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        private int _requests;

        public int Requests => Volatile.Read(ref _requests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _requests);
            return Task.FromResult(respond(request));
        }
    }
}
