using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Tokama.Shared.Hosting;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Probe;

namespace Tokama.Tests.Shared.Hosting;

public sealed class FeatureTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly Dictionary<string, string?> _probeOff = new() { ["Probe:Enabled"] = "false" };

    [Fact]
    public async Task Endpoint_needs_a_signed_in_user_and_reads_the_user_id()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());
        using var anonymous = TestHosts.Client(app);
        using var signedIn = TestHosts.Client(app, signedIn: true);

        var denied = await anonymous.GetAsync("/probe/whoami", TestContext.Current.CancellationToken);
        var allowed = await signedIn.GetAsync("/probe/whoami", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(TestOwner.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), await allowed.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Disabled_feature_has_no_endpoint_and_no_workers()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, _probeOff, new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.GetAsync("/probe/whoami", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(app.Services.GetRequiredService<FeatureSet>().IsEnabled("Probe"));
        Assert.Empty(app.Services.GetServices<IHostedService>().OfType<ProbeWorker>());
    }

    [Fact]
    public async Task Disabling_a_feature_removes_its_pages()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Auth:Enabled"] = "false" });
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/signin", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Antiforgery_form_renders_over_https()
    {
        await using var app = await TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature());
        using var client = TestHosts.Client(app, signedIn: true);

        var response = await client.GetAsync("/probe/form", TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<form method=\"post\">", html, StringComparison.Ordinal);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("__Host-tokama-csrf=", StringComparison.Ordinal) && c.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("0")]
    public async Task Enabled_value_that_is_not_true_or_false_stops_startup(string value)
    {
        var config = new Dictionary<string, string?> { ["Probe:Enabled"] = value };

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            TestHosts.StartWebAsync(db.ConnectionString, config, new ProbeFeature()));

        Assert.Contains("Probe:Enabled", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Listing_a_feature_twice_fails_at_startup()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TestHosts.StartWebAsync(db.ConnectionString, null, new ProbeFeature(), new ProbeFeature()).GetAwaiter().GetResult());

        Assert.Contains("Probe", ex.Message, StringComparison.Ordinal);
    }
}
