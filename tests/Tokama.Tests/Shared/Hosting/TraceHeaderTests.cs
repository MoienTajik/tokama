using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Hosting;

/// <summary>Hosts set a no-output propagator, so no HTTP client of the process sends trace headers to the sites it calls.</summary>
// The propagator is one per process, and every host another test builds sets it: that can happen between the control's
// set and its request. So this class runs with no other test beside it.
[Collection("ProcessEnvironment")]
public sealed class TraceHeaderTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly string[] _traceHeaders = ["traceparent", "tracestate", "baggage"];

    [Fact]
    public async Task An_outgoing_request_carries_no_trace_headers_after_a_host_is_built()
    {
        await using var server = await LocalHttpServer.StartAsync(app =>
            app.MapGet("/headers", (HttpRequest request) => string.Join(',', _traceHeaders.Where(h => request.Headers.ContainsKey(h)))));
        using var activity = new Activity("trace-header-test").Start();
        activity.AddBaggage("probe", "1");

        // The control: with the default propagator the harness does see the headers, so an empty result means something.
        DistributedContextPropagator.Current = DistributedContextPropagator.CreateDefaultPropagator();
        var before = await GetHeadersAsync(server);
        Assert.Contains("traceparent", before, StringComparison.Ordinal);

        using var host = TestHosts.BuildFetcher(db.ConnectionString);
        var after = await GetHeadersAsync(server);

        Assert.Equal("", after);
    }

    private static async Task<string> GetHeadersAsync(LocalHttpServer server)
    {
        // A handler created now: the propagator in force at this moment is the one it uses.
        using var client = new HttpClient(new SocketsHttpHandler());
        return await client.GetStringAsync(server.Url("/headers"), TestContext.Current.CancellationToken);
    }
}
