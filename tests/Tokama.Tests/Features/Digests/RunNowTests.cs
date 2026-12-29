using System.Globalization;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.ApiKeys;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Digests;

/// <summary>
/// <c>POST /digests/run-now</c> on the real web host. Every outcome is a 303 to a page that can show it, but a press
/// that comes too soon is a 204: the page stays.
/// </summary>
public sealed class RunNowTests(DatabaseFixture databases) : DigestTestBase(databases)
{
    private static readonly DateTimeOffset _now = new(2026, 12, 21, 12, 0, 0, TimeSpan.Zero);

    /// <param name="drawnMsAgo">How long before the post the page with the button was drawn; null posts no page time.</param>
    /// <param name="drawnText">Posted as the page time instead.</param>
    private static async Task<HttpResponseMessage> PostAsync(
        TokamaWebFactory factory, bool token = true, int? drawnMsAgo = 60_000, string? drawnText = null)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        List<KeyValuePair<string, string>> form = [];
        if (token)
        {
            form.Add(new("__RequestVerificationToken", await ApiKeyWebHarness.TokenAsync(client)));
        }

        if (drawnText is not null)
        {
            form.Add(new("drawn", drawnText));
        }
        else if (drawnMsAgo is { } ago)
        {
            var at = factory.Clock.GetUtcNow().AddMilliseconds(-ago);
            form.Add(new("drawn", at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)));
        }

        return await client.PostAsync("/digests/run-now", new FormUrlEncodedContent(form), Ct);
    }

    private static void AssertRedirect(string location, HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal(location, response.Headers.Location?.OriginalString);
    }

    private async Task<DigestWorld> WorldAsync(string name = "reader", DateTimeOffset? nextDueAt = null)
    {
        var world = await DigestWorld.CreateAsync(Db, name, feeds: false, key: false);
        await world.SqlAsync($"UPDATE schedules SET next_due_at = {nextDueAt ?? _now.AddHours(5)}");
        return world;
    }

    [Theory]
    [InlineData(5, 0)] // a later slot is pulled forward to now
    [InlineData(-1, -1)] // an overdue row keeps its place in the queue
    public async Task Run_now_makes_the_schedule_due(int dueInHours, int expectedHours)
    {
        var world = await WorldAsync(nextDueAt: _now.AddHours(dueInHours));
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        AssertRedirect("/today", await PostAsync(factory));

        var schedule = await world.ScheduleAsync();
        Assert.Equal((_now.AddHours(expectedHours), _now, null), (schedule.NextDueAt, schedule.RunNowAt, schedule.LockedUntil));
    }

    [Theory]
    [InlineData(DigestStatus.Ok, 4, "/today?wait=360", false)]
    [InlineData(DigestStatus.Failed, 4, "/today?wait=360", false)]
    [InlineData(DigestStatus.Running, 12, "/today", false)]
    [InlineData(DigestStatus.Running, 20, "/today", false)] // the last moment of its lease
    [InlineData(DigestStatus.Running, 21, "/today", true)] // left by a dead worker
    [InlineData(DigestStatus.Ok, 10, "/today", true)]
    [InlineData(DigestStatus.Skipped, 2, "/today", true)] // it called no model
    public async Task A_recent_or_running_digest_decides_the_answer(DigestStatus status, int minutesAgo, string location, bool queued)
    {
        var world = await WorldAsync();
        await world.EarlierDigestAsync(_now.AddMinutes(-minutesAgo), status);
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        AssertRedirect(location, await PostAsync(factory));

        Assert.Equal(queued ? _now : null, (await world.ScheduleAsync()).RunNowAt);
    }

    // Once a day leaves Run now 4 runs, four times a day leaves it 1.
    [Theory]
    [InlineData(1, 0, 3, "/today")]
    [InlineData(1, 0, 4, "/today?wait=75600")] // until the oldest of the four is a day old
    [InlineData(4, 4, 0, "/today")]
    [InlineData(4, 0, 1, "/today?wait=85200")]
    [InlineData(1, 5, 0, "/today")]
    [InlineData(1, 6, 0, "/today?wait=64800")] // the limit of all runs
    public async Task Run_now_leaves_the_scheduled_runs_their_part_of_the_day(int times, int scheduled, int byHand, string location)
    {
        var world = await WorldAsync();
        string[] slots = ["07:00", "10:00", "13:00", "16:00"];
        await world.EditScheduleAsync(s => s.Times = [.. slots[..times].Select(t => TimeOnly.Parse(t, CultureInfo.InvariantCulture))]);
        for (var i = 0; i < scheduled; i++)
        {
            await world.EarlierDigestAsync(_now.AddHours(-i - 1));
        }

        for (var i = 0; i < byHand; i++)
        {
            var id = await world.EarlierDigestAsync(_now.AddHours(-i) - TimeSpan.FromMinutes(i == 0 ? 20 : 0));
            await world.SqlAsync($"UPDATE digests SET trigger = 'manual' WHERE id = {id}");
        }

        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        AssertRedirect(location, await PostAsync(factory));

        Assert.Equal(location == "/today" ? _now : null, (await world.ScheduleAsync()).RunNowAt);
    }

    [Theory]
    [InlineData(DigestStatus.Failed, "key_invalid", 30, ApiKeyStatus.Valid, "/today", true)]
    [InlineData(DigestStatus.Failed, "key_unreadable", 30, ApiKeyStatus.Valid, "/today", true)]
    [InlineData(DigestStatus.Failed, "model_unavailable", 30, ApiKeyStatus.Valid, "/today", true)]
    [InlineData(DigestStatus.Failed, "key_invalid", -30, ApiKeyStatus.Valid, "/today?wait=540", false)] // no newer key
    [InlineData(DigestStatus.Failed, "key_invalid", 30, ApiKeyStatus.Invalid, "/today?wait=540", false)]
    [InlineData(DigestStatus.Failed, "ai_overloaded", 30, ApiKeyStatus.Valid, "/today?wait=540", false)] // not the key's fault
    [InlineData(DigestStatus.Ok, null, 30, ApiKeyStatus.Valid, "/today?wait=540", false)] // it paid for a digest
    public async Task A_run_that_failed_on_a_replaced_key_starts_no_cooldown(
        DigestStatus status, string? kind, int keySavedSecondsAfter, ApiKeyStatus keyStatus, string location, bool queued)
    {
        var world = await WorldAsync();
        var started = _now.AddMinutes(-1);
        await world.EarlierDigestAsync(started, status, kind);
        var saved = started.AddSeconds(keySavedSecondsAfter);
        await using (var context = Db.NewContext())
        {
            context.ApiKeys.Add(new ApiKey
            {
                Provider = "anthropic",
                Model = DigestWorld.Model,
                Ciphertext = [1],
                Last4 = "abcd",
                Status = keyStatus,
                InvalidReason = keyStatus == ApiKeyStatus.Invalid ? ApiKeyInvalidReason.Refused : null,
                CheckedAt = saved,
                UpdatedAt = saved,
            });
            await context.SaveChangesAsync(Ct);
        }

        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        AssertRedirect(location, await PostAsync(factory));

        Assert.Equal(queued ? _now : null, (await world.ScheduleAsync()).RunNowAt);
    }

    [Theory]
    [InlineData(999, null, HttpStatusCode.NoContent, false)] // the second tap of a double tap: the page stays
    [InlineData(1000, null, HttpStatusCode.SeeOther, true)]
    [InlineData(null, null, HttpStatusCode.SeeOther, false)] // no page time: the page is drawn again
    [InlineData(null, "soon", HttpStatusCode.SeeOther, false)]
    public async Task A_press_counts_a_second_after_the_page_was_drawn(
        int? milliseconds, string? text, HttpStatusCode expected, bool queued)
    {
        var world = await WorldAsync();
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        var response = await PostAsync(factory, drawnMsAgo: milliseconds, drawnText: text);

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(expected == HttpStatusCode.SeeOther ? "/today" : null, response.Headers.Location?.OriginalString);
        Assert.Equal(queued ? _now : null, (await world.ScheduleAsync()).RunNowAt);
    }

    // The first press is held after its checks and before its write: a second press has to wait for it.
    [Fact]
    public async Task Two_presses_at_once_start_one_run()
    {
        // Feeds and a key, no items: each run is skipped and stored. One that stops at the setup would be stored only once.
        var world = await DigestWorld.CreateAsync(Db, "twice");
        await world.EditScheduleAsync(s => s.NextDueAt = _now.AddHours(5));
        var held = new HeldStatement(sql => sql.StartsWith("UPDATE schedules", StringComparison.Ordinal));
        await using var factory = new TokamaWebFactory(
            Db.ConnectionString, clockStart: _now, testServices: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(held)));
        _ = factory.Services; // started before a press is held
        held.Armed = true;

        var first = PostAsync(factory);
        await held.ReachedAsync();
        var second = PostAsync(factory);
        await Db.WaitForWritersAsync(1, second);
        held.Release();

        Assert.All(await Task.WhenAll(first, second), response => AssertRedirect("/today", response));
        using var worker = DigestHarness.Create(Db, [], clock: new FakeTimeProvider(_now));
        await worker.RunAsync();
        await worker.RunAsync();

        Assert.Single(await world.DigestsAsync());
    }

    // The worker is held after it has read what asked for the run, and before it takes the request: a press has to
    // wait, or the worker would take the press away without a run of its own.
    [Fact]
    public async Task A_press_while_a_run_is_being_started_waits_for_it()
    {
        var world = await DigestWorld.CreateAsync(Db, "starting");
        await world.EditScheduleAsync(s => s.NextDueAt = _now.AddMinutes(-1));
        var held = new HeldStatement(sql => sql.StartsWith("UPDATE digests", StringComparison.Ordinal));
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);
        _ = factory.Services;
        using var worker = DigestHarness.Create(Db, [], clock: new FakeTimeProvider(_now), services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(held)));
        held.Armed = true;

        var run = worker.RunAsync();
        await held.ReachedAsync();
        var press = PostAsync(factory);
        await Db.WaitForWritersAsync(1, press);
        held.Release();

        await run;
        AssertRedirect("/today", await press);
    }

    // The worker is held after the digest is stored and before the schedule moves on: a save of the schedule has to
    // wait, so the lease that was checked for the digest still holds.
    [Fact]
    public async Task The_schedule_cannot_be_saved_while_a_digest_is_being_stored()
    {
        var world = await DigestWorld.CreateAsync(Db, "storing");
        await world.EditScheduleAsync(s => s.NextDueAt = _now.AddMinutes(-1));
        var held = new HeldStatement(sql => sql.StartsWith("UPDATE schedules", StringComparison.Ordinal)
            && sql.Contains("SET next_due_at", StringComparison.Ordinal));
        using var worker = DigestHarness.Create(Db, [], clock: new FakeTimeProvider(_now), services: s => s.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(held)));
        held.Armed = true;

        var run = worker.RunAsync();
        await held.ReachedAsync();
        var save = Task.Run(() => world.EditScheduleAsync(s => s.LockedUntil = null), Ct);
        await Db.WaitForWritersAsync(1, save);
        held.Release();

        await Task.WhenAll(run, save);
        Assert.Single(await world.DigestsAsync());
    }

    [Fact]
    public async Task Without_a_schedule_the_user_is_sent_to_set_one()
    {
        var world = await WorldAsync();
        await world.SqlAsync($"DELETE FROM schedules");
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        AssertRedirect("/settings/schedule", await PostAsync(factory));
    }

    [Fact]
    public async Task A_post_without_a_token_or_a_user_changes_nothing()
    {
        var world = await WorldAsync();
        await using var factory = new TokamaWebFactory(Db.ConnectionString, clockStart: _now);

        var withoutToken = await PostAsync(factory, token: false);
        var anonymous = await factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false })
            .PostAsync("/digests/run-now", new FormUrlEncodedContent([]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, withoutToken.StatusCode);
        Assert.NotEqual(HttpStatusCode.SeeOther, anonymous.StatusCode);
        Assert.Null((await world.ScheduleAsync()).RunNowAt);
    }
}
