using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Tokama.Features.Notifications;
using Tokama.Shared.Email;
using Tokama.Tests.Fakes;
using Tokama.Tests.Features.Digests;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Notifications;

/// <summary>Sending email, by a host that runs.</summary>
public sealed class NotificationHostTests(TestDb db, DatabaseFixture databases) : IClassFixture<TestDb>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_worker_of_a_running_host_sends_what_is_due()
    {
        await using var own = new TestDb(databases);
        await own.InitializeAsync();
        var clock = new FakeTimeProvider(NotificationHarness.Now);
        using var smtp = new FakeSmtp();
        await TestMail.ConnectAsync(own, smtp.Port);
        using var host = TestHosts.BuildDigest(
            own.ConnectionString,
            new Dictionary<string, string?>
            {
                ["Digests:Enabled"] = "false",
                ["ApiKeys:Enabled"] = "false",
                ["Pruning:Enabled"] = "false",
                ["Saves:Enabled"] = "false",
                ["Books:Enabled"] = "false",
            },
            builder => builder.Services.AddSingleton<TimeProvider>(clock));
        await host.StartAsync(Ct);

        var world = await DigestWorld.CreateAsync(own, key: false);
        var due = await NotificationHarness.OkAsync(world, clock.GetUtcNow(), "Due");
        for (var i = 0; i < 600 && smtp.Messages.Count == 0; i++)
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            await Task.Delay(TimeSpan.FromMilliseconds(50), Ct);
        }

        await host.StopAsync(Ct);
        Assert.Equal("Your Tokama digest is ready", Assert.Single(smtp.Messages).Subject);
        Assert.Equal(due, Assert.Single(await NotificationHarness.RowsAsync(own)).DigestId);
    }

    [Fact]
    public async Task With_the_features_off_nothing_can_send()
    {
        using var host = TestHosts.BuildDigest(db.ConnectionString, new Dictionary<string, string?>
        {
            ["Notifications:Enabled"] = "false",
            ["Books:Enabled"] = "false",
        });

        await host.StartAsync(Ct);
        await host.StopAsync(Ct);

        Assert.Null(host.Services.GetService<IEmailSender>());
        Assert.Empty(host.Services.GetServices<IHostedService>().OfType<NotificationWorker>());
    }
}
