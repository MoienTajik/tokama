using System.Data.Common;
using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Data;
using Tokama.Tests.Features.ApiKeys;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Digests;

/// <summary>A transaction is a write lock on a database with one writer, so a press that does nothing begins none.</summary>
public sealed class RunNowTransactionTests(TestDb db) : IClassFixture<TestDb>
{
    private sealed class Transactions : DbTransactionInterceptor
    {
        public int Started { get; private set; }

        public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(
            DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result,
            CancellationToken cancellationToken = default)
        {
            Started++;
            return ValueTask.FromResult(result);
        }
    }

    [Theory]
    [InlineData(200, HttpStatusCode.NoContent, 0)] // the second tap of a double tap
    [InlineData(null, HttpStatusCode.SeeOther, 0)] // no page time: the page is drawn again
    [InlineData(60_000, HttpStatusCode.SeeOther, 1)] // a real press
    public async Task Only_a_press_that_can_start_a_run_begins_a_transaction(int? drawnMsAgo, HttpStatusCode status, int started)
    {
        var ct = TestContext.Current.CancellationToken;
        var transactions = new Transactions();
        await using var factory = new TokamaWebFactory(db.ConnectionString, testServices: services =>
            services.ConfigureDbContext<TokamaDbContext>(options => options.AddInterceptors(transactions)));
        factory.ClientOptions.AllowAutoRedirect = false;
        using var client = factory.CreateSignedInClient();
        List<KeyValuePair<string, string>> form = [new("__RequestVerificationToken", await ApiKeyWebHarness.TokenAsync(client))];
        if (drawnMsAgo is { } ago)
        {
            var at = factory.Clock.GetUtcNow().AddMilliseconds(-ago);
            form.Add(new("drawn", at.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)));
        }

        var before = transactions.Started;
        using var response = await client.PostAsync("/digests/run-now", new FormUrlEncodedContent(form), ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal(started, transactions.Started - before);
    }
}
