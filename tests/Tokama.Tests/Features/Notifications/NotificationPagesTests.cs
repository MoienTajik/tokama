using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Notifications;

public sealed partial class NotificationPagesTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _settings = "/settings/notifications";
    private const string _checked = "name=\"digestReady\" value=\"true\" checked=\"checked\"";
    private const string _unchecked = "name=\"digestReady\" value=\"true\">";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_setting_saves_the_choice()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        await TestMail.ConnectAsync(db);
        var userId = TestOwner.Id;
        using var client = SignedIn(factory, userId);

        var first = await client.GetStringAsync(_settings, Ct);
        Assert.Contains(_checked, first, StringComparison.Ordinal);
        Assert.Null(await RowAsync(userId));

        var off = await SaveAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, off.StatusCode);
        var saved = off.Headers.Location!.OriginalString;
        var row = await RowAsync(userId);
        Assert.False(row!.DigestReady);
        var page = await client.GetStringAsync(saved, Ct);
        Assert.Contains(_unchecked, page, StringComparison.Ordinal);
        Assert.Contains("Saved. No more digest emails.", page, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.Redirect, (await SaveAsync(client, ("digestReady", "true"))).StatusCode);
        var on = await RowAsync(userId);
        Assert.True(on!.DigestReady);
        Assert.Contains("when a digest is ready.", await client.GetStringAsync(saved, Ct), StringComparison.Ordinal);

        factory.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.DoesNotContain("Saved.", await client.GetStringAsync(saved, Ct), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("true", "on")]
    [InlineData("true", "off")]
    [InlineData("true", "never")]
    [InlineData("false", "on")]
    public async Task The_settings_page_names_the_book_only_for_a_reader_who_has_it(string feature, string book)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        await using var host = factory.WithWebHostBuilder(b => b.UseSetting("Books:Enabled", feature));
        await TestMail.ConnectAsync(db);
        var userId = TestOwner.Id;
        if (book != "never")
        {
            await using var context = db.NewContext();
            context.BookSettings.Add(new BookSettings
            {
                UserId = userId,
                Enabled = book == "on",
                DayOfWeek = 7,
                LocalTime = new TimeOnly(7, 0),
                Minimum = 5,
                NextAt = book == "on" ? DateTimeOffset.UnixEpoch : null,
            });
            await context.SaveChangesAsync(Ct);
        }

        using var client = host.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");

        var settings = await client.GetStringAsync(_settings, Ct);

        Assert.Equal((feature, book) == ("true", "on"), settings.Contains("weekly book", StringComparison.Ordinal));
        Assert.Contains(
            (feature, book) == ("true", "on") ? "Email me when a digest or my weekly book is ready" : "Email me when a digest is ready",
            settings, StringComparison.Ordinal);

        using var saved = await SaveAsync(client);
        Assert.Contains(
            (feature, book) == ("true", "on") ? "Saved. No more emails when a digest or your weekly book is ready." : "Saved. No more digest emails.",
            await saved.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_post_without_antiforgery_or_with_a_value_that_is_not_a_bool_saves_nothing()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var userId = TestOwner.Id;
        using var client = SignedIn(factory, userId);

        var noToken = await client.PostAsync(_settings, Form(), Ct);
        var notABool = await SaveAsync(client, ("digestReady", "maybe"));

        Assert.Equal(HttpStatusCode.BadRequest, noToken.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, notABool.StatusCode);
        Assert.Null(await RowAsync(userId));
    }

    private static HttpClient SignedIn(TokamaWebFactory factory, long userId)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        return client;
    }

    private static FormUrlEncodedContent Form(params (string Name, string Value)[] fields) =>
        new(fields.Select(f => new KeyValuePair<string, string>(f.Name, f.Value)));

    /// <summary>Posts the settings form with the antiforgery token of a fresh GET.</summary>
    private static async Task<HttpResponseMessage> SaveAsync(HttpClient client, params (string Name, string Value)[] fields)
    {
        var token = AntiforgeryRegex().Match(await client.GetStringAsync(_settings, Ct)).Groups[1].Value;
        Assert.NotEmpty(token);
        return await client.PostAsync(_settings, Form([.. fields, ("__RequestVerificationToken", token)]), Ct);
    }

    private async Task SeedSettingAsync(long userId)
    {
        await using var context = db.NewContext();
        context.NotificationSettings.Add(new NotificationSetting
        {
            UserId = userId,
            DigestReady = true,
            UpdatedAt = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync(Ct);
    }

    private async Task<NotificationSetting?> RowAsync(long userId)
    {
        await using var context = db.NewContext();
        return await context.NotificationSettings.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == userId, Ct);
    }

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex AntiforgeryRegex();
}
