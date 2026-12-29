using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Features.Digests;

/// <summary>
/// A database per test, not per class: one poll of the worker claims every due schedule of the database, so tests must
/// not see each other's rows.
/// </summary>
public abstract class DigestTestBase(DatabaseFixture databases) : IAsyncLifetime
{
    protected TestDb Db { get; } = new(databases);

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => Db.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        GC.SuppressFinalize(this);
    }
}
