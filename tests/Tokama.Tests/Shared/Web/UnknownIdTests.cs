using System.Net;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Web;

/// <summary>An old tab posts the id of a row that is gone: the answer says that nothing was removed.</summary>
public sealed class UnknownIdTests(TestDb db) : IClassFixture<TestDb>
{
    [Theory]
    [InlineData("/feeds", "feedId")]
    [InlineData("/settings/extension", "browserId")]
    [InlineData("/saved/next-book", "id", "kind", "Save", "drawn", "0")]
    public async Task Removing_what_is_not_there_is_not_found(string page, string idName, params string[] others)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateSignedInClient();
        var fields = others.Chunk(2).Select(pair => (pair[0], pair[1])).Append((idName, "987654321")).ToArray();

        using var response = await SignInTestClient.PostFormAsync(
            client, page + "?handler=remove", await client.GetStringAsync(page, TestContext.Current.CancellationToken), fields);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
