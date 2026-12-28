using System.Net;
using Tokama.Shared.Ai;
using Tokama.Shared.Data.Entities;
using Tokama.Tests.Features.Digests;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Features.ApiKeys;

/// <summary>The key ring is lost, as when the keys folder is gone and the database is not.</summary>
public sealed class KeyRingLossTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _key = "sk-ant-api03-" + "CCCCCCCCCCCCCCCCCCCCCCCCCCCCCCCC-7b3e";

    [Fact]
    public async Task The_next_digest_fails_the_page_asks_for_the_key_again_and_saving_it_works()
    {
        var ct = TestContext.Current.CancellationToken;
        var world = await DigestWorld.CreateAsync(db);
        await world.FourItemsAsync();
        Directory.Delete(Path.Combine(TestDataFolder.For(db.ConnectionString), "keys"), recursive: true);
        using var digest = DigestHarness.Create(db, []);

        await digest.RunAsync();

        Assert.Empty(digest.Handler.Requests);
        var failed = await world.DigestAsync();
        Assert.Equal((DigestStatus.Failed, AiErrorKinds.KeyUnreadable), (failed.Status, failed.ErrorKind));

        await using var web = ApiKeyWebHarness.Create(db, [StubStep.Respond("keycheck-ok")]);
        using var client = web.Client(follow: false);
        var stopped = await ApiKeyWebHarness.TextAsync(await client.GetAsync(ApiKeyWebHarness.Page, ct));
        var saved = await ApiKeyWebHarness.PostSaveAsync(client, _key);

        Assert.Contains("Save your key again", stopped, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        var row = await ApiKeyRows.ReadAsync(db);
        Assert.Equal((ApiKeyStatus.Valid, (ApiKeyInvalidReason?)null), (row!.Status, row.InvalidReason));
    }
}
