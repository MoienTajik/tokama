using System.Text.RegularExpressions;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Saves;

/// <summary>A signed-in reader of the pages, with the real session cookie, and rows written straight into the tables.</summary>
internal static partial class SavesPageKit
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<HttpClient> ReaderAsync(SaveHarness h)
    {
        var session = h.Factory.CreateSignInClient();
        await SignInTestClient.SignInAsAsync(session);
        return session;
    }

    public static async Task<string> GetAsync(HttpClient session, string path) => await session.GetStringAsync(path, Ct);

    public static async Task<long> SeedAsync(
        TestDb db, string title, DateTimeOffset at, string? url = null, bool text = true,
        SaveKind kind = SaveKind.Page, bool archived = false)
    {
        url ??= "https://slowmiles.example/" + Guid.NewGuid().ToString("N");
        await using var context = db.NewContext();
        var save = new Save
        {
            Url = url,
            CanonicalUrl = url,
            Title = title,
            Kind = kind,
            ReadMinutes = (short)(text ? 7 : 0),
            SavedAt = at,
            ArchivedAt = archived ? at : null,
        };
        context.Saves.Add(save);
        await context.SaveChangesAsync(Ct);
        if (text)
        {
            context.SaveTexts.Add(new SaveText { SaveId = save.Id, Text = "the saved text" });
            await context.SaveChangesAsync(Ct);
        }

        return save.Id;
    }

    /// <summary>The titles of the rows, in the order shown, without their markup.</summary>
    public static string[] Titles(string html) =>
        [.. Title().Matches(html).Select(m => Tag().Replace(m.Groups[1].Value, "").Trim())];

    [GeneratedRegex("""<h2 class="saves__title">(.*?)</h2>""", RegexOptions.Singleline)]
    private static partial Regex Title();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tag();
}
