using Tokama.Shared.Data.Entities;
using Tokama.Shared.Text;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>What the notes on saves cost, on <c>/settings/api-key</c> through the real web host.</summary>
public sealed class NoteSpendTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _line = "Summaries of your saved pages cost";

    private static readonly DateTimeOffset _now = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(0, 0, 12, null)]
    [InlineData(0.214, 0, 12, "about $0.21 so far in December")]
    [InlineData(0.214, 1.5, 12, "about $0.21 so far in December, and $1.50 in November")]
    [InlineData(0, 1.5, 12, "about $1.50 in November, and nothing yet in December")]
    [InlineData(0.001, 0.2, 1, "less than $0.01 so far in January, and $0.20 in December")]
    public void The_line_names_the_months_that_cost_something(double thisMonth, double lastMonth, int month, string? spent) =>
        Assert.Equal(
            spent is null ? null : $"{_line} {spent}.",
            MonthSpend.Line(_line, (decimal)thisMonth, (decimal)lastMonth, new DateTimeOffset(2027, month, 1, 0, 0, 0, TimeSpan.Zero)));

    private async Task KeyAsync()
    {
        await using var context = db.NewContext();
        context.ApiKeys.Add(new ApiKey
        {
            Provider = "anthropic",
            Model = "claude-sonnet-5-6",
            Ciphertext = [1],
            Last4 = "abcd",
            Status = ApiKeyStatus.Valid,
            CheckedAt = _now,
            UpdatedAt = _now,
        });
        await context.SaveChangesAsync(Ct);
    }

    private async Task NotesAsync(params (SaveNoteStatus Status, DateTimeOffset Written, decimal Cost)[] notes)
    {
        await using var context = db.NewContext();
        foreach (var (status, written, cost) in notes)
        {
            var url = $"https://example.test/{Guid.NewGuid():N}";
            var save = new Save { Url = url, CanonicalUrl = url, Title = "t", SavedAt = written };
            context.Saves.Add(save);
            await context.SaveChangesAsync(Ct);
            context.SaveDigestNotes.Add(new SaveDigestNote { SaveId = save.Id, Status = status, WrittenAt = written, CostUsd = cost });
        }

        await context.SaveChangesAsync(Ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_page_sums_the_notes_of_both_months_while_saves_is_on(bool saves)
    {
        var november = new DateTimeOffset(2026, 11, 30, 23, 59, 0, TimeSpan.Zero);
        await KeyAsync();
        await using var factory = new TokamaWebFactory(
            db.ConnectionString, new Dictionary<string, string?> { ["Saves:Enabled"] = saves ? "true" : "false" }, clockStart: _now);
        using var client = factory.CreateSignedInClient();

        Assert.DoesNotContain(_line, await client.GetStringAsync("/settings/api-key", Ct), StringComparison.Ordinal);
        await NotesAsync(
            (SaveNoteStatus.Ok, _now, 0.20m), (SaveNoteStatus.Failed, _now.AddDays(-1), 0.05m),
            (SaveNoteStatus.Ok, november, 0.40m), (SaveNoteStatus.Ok, november.AddMonths(-1), 9m));
        var page = await client.GetStringAsync("/settings/api-key", Ct);

        Assert.Equal(
            saves,
            page.Contains($"<li>{_line} about $0.25 so far in December, and $0.40 in November.</li>", StringComparison.Ordinal));
        Assert.Equal(saves, page.Contains(_line, StringComparison.Ordinal));
    }
}
