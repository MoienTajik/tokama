using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using MimeKit;
using Tokama.Features.Notifications;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Fakes;
using Tokama.Tests.Features.Digests;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Features.Notifications;

/// <summary>
/// The real digest host, with a <see cref="FakeSmtp"/> behind the mail account. It is never started: a test runs one
/// pass itself. The clock stands at <see cref="DigestHarness.Now"/>.
/// </summary>
internal sealed class NotificationHarness : IDisposable
{
    private readonly IHost _host;
    private readonly bool _ownsSmtp;

    private NotificationHarness(IHost host, FakeSmtp smtp, bool ownsSmtp, CapturingLoggerProvider logs, FakeTimeProvider clock)
    {
        _host = host;
        _ownsSmtp = ownsSmtp;
        Smtp = smtp;
        Logs = logs;
        Clock = clock;
    }

    public static DateTimeOffset Now => DigestHarness.Now;

    public FakeSmtp Smtp { get; }

    /// <summary>The emails whose end the server got, the refused ones too.</summary>
    public IReadOnlyList<MimeMessage> Sent => Smtp.Messages;

    public CapturingLoggerProvider Logs { get; }

    public FakeTimeProvider Clock { get; }

    /// <summary>Connects the mail account of the database to <paramref name="smtp"/>, or to a server of its own.</summary>
    public static NotificationHarness Create(
        TestDb db, FakeSmtp? smtp = null, Dictionary<string, string?>? settings = null, string to = TestMail.To)
    {
        var clock = new FakeTimeProvider(Now);
        var owns = smtp is null;
        smtp ??= new FakeSmtp();
        TestMail.ConnectAsync(db, smtp.Port, to).GetAwaiter().GetResult();
        var logs = new CapturingLoggerProvider();
        var host = TestHosts.BuildDigest(db.ConnectionString, settings, builder =>
        {
            builder.Logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs);
            builder.Services.AddSingleton<TimeProvider>(clock);
        });
        return new NotificationHarness(host, smtp, owns, logs, clock);
    }

    /// <summary>A plain text body with one kind of line end.</summary>
    public static string Text(MimeMessage message) => message.TextBody!.ReplaceLineEndings("\n");

    /// <summary>One pass of the worker.</summary>
    public async Task<bool> RunAsync()
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<NotificationRunner>()
            .RunAsync(TestContext.Current.CancellationToken);
    }

    public void Dispose()
    {
        _host.Dispose();
        if (_ownsSmtp)
        {
            Smtp.Dispose();
        }
    }

    /// <summary>
    /// Starts each piece of work while a row that is not committed holds the key it wants, waits until all of them wait
    /// for that row, and drops it.
    /// </summary>
    public static async Task BehindAsync(TestDb db, Action<TokamaDbContext> hold, params Func<Task>[] work)
    {
        var ct = TestContext.Current.CancellationToken;
        Task[] started;
        await using (var holder = db.NewContext())
        await using (var held = await holder.Database.BeginTransactionAsync(ct))
        {
            hold(holder);
            await holder.SaveChangesAsync(ct);
            started = [.. work.Select(w => w())];
            await using var watch = db.NewContext();
            var since = TimeProvider.System.GetTimestamp();
            while (await watch.Database
                       .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock'")
                       .SingleAsync(ct) < work.Length)
            {
                Assert.True(TimeProvider.System.GetElapsedTime(since) < TimeSpan.FromSeconds(30), "They never waited.");
                await Task.Delay(20, ct);
            }

            await held.RollbackAsync(ct);
        }

        await Task.WhenAll(started);
    }

    /// <summary>An <c>ok</c> digest that finished at <paramref name="at"/>, with one pick for each title.</summary>
    public static async Task<long> OkAsync(DigestWorld world, DateTimeOffset at, params string[] titles) =>
        await world.EarlierDigestAsync(at, picks: [.. titles.Select(Pick)]);

    public static Task<long> FailedAsync(DigestWorld world, DateTimeOffset at, string errorKind = "ai_error") =>
        world.EarlierDigestAsync(at, DigestStatus.Failed, errorKind);

    public static async Task<List<Notification>> RowsAsync(TestDb db)
    {
        await using var context = db.NewContext();
        return await context.Notifications.AsNoTracking().OrderBy(n => n.Id).ToListAsync(TestContext.Current.CancellationToken);
    }

    private static Pick Pick(string title) => new()
    {
        Tab = "ai",
        Rule = "Machine learning",
        Weight = PickWeight.High,
        Summary = "A summary.",
        Why = "A reason.",
        Evidence = ["a quote"],
        Title = title,
        SourceTitle = "A source",
        PublishedAt = Now.AddHours(-2),
    };
}
