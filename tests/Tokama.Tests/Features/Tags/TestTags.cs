using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Tags;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Tags;

/// <summary>Starter tags made up for a test, in place of the list that ships with the app.</summary>
internal static class TestTags
{
    public static TagEntry Tag(string key, string label, string topics = "", params string[] feeds) =>
        new(key, label, "About " + label, topics, feeds.Length > 0 ? feeds : [$"https://{key}.example/feed"]);

    /// <summary>For <c>testServices</c>. The list is read at the host's first use of it, so a test may still add to it.</summary>
    public static Action<IServiceCollection> Catalog(IReadOnlyList<TagEntry> tags) =>
        services => services.AddSingleton(_ => new TagCatalog(tags));

    /// <summary>The row of a chosen tag. The table is one for the whole database.</summary>
    public static async Task ChooseAsync(TestDb db, params string[] keys)
    {
        await using var context = db.NewContext();
        context.ChosenTags.AddRange(keys.Select(k => new ChosenTag { Key = k, ChosenAt = DateTimeOffset.UnixEpoch }));
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
    }
}
