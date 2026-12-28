using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tokama.Shared.Data;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

/// <summary>Against the real database: the codes are the provider's own.</summary>
public sealed class DbErrorsTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task A_second_row_with_one_key_is_a_unique_violation_also_inside_a_failed_save()
    {
        await using var context = db.NewContext();
        await context.Database.ExecuteSqlRawAsync("CREATE TABLE one_key (id bigint PRIMARY KEY)", TestContext.Current.CancellationToken);
        await context.Database.ExecuteSqlRawAsync("INSERT INTO one_key VALUES (1)", TestContext.Current.CancellationToken);

        var direct = await Assert.ThrowsAnyAsync<Exception>(
            () => context.Database.ExecuteSqlRawAsync("INSERT INTO one_key VALUES (1)", TestContext.Current.CancellationToken));

        foreach (var error in new[] { direct, new DbUpdateException("save", direct) })
        {
            Assert.True(DbErrors.IsUniqueViolation(error));
            Assert.True(DbErrors.IsRefused(error));
            Assert.Equal("23505", DbErrors.Code(error));
        }
    }

    /// <summary>As EF hands on a deadlock in <c>SaveChanges</c>: it is found, and it is not refused data.</summary>
    [Fact]
    public void A_database_error_is_found_however_deep_it_is_wrapped()
    {
        var deadlock = new PostgresException("deadlock detected", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
        var wrapped = new InvalidOperationException("transient", new DbUpdateException("save", deadlock));

        Assert.Equal(PostgresErrorCodes.DeadlockDetected, DbErrors.Code(wrapped));
        Assert.False(DbErrors.IsRefused(wrapped));
        Assert.False(DbErrors.IsUniqueViolation(wrapped));
    }

    [Fact]
    public async Task Other_refused_data_is_no_unique_violation_and_another_error_is_neither()
    {
        await using var context = db.NewContext();
        await context.Database.ExecuteSqlRawAsync("CREATE TABLE no_null (id bigint NOT NULL)", TestContext.Current.CancellationToken);
        var refused = await Assert.ThrowsAnyAsync<Exception>(
            () => context.Database.ExecuteSqlRawAsync("INSERT INTO no_null VALUES (NULL)", TestContext.Current.CancellationToken));
        var other = new TimeoutException();

        Assert.False(DbErrors.IsUniqueViolation(refused));
        Assert.True(DbErrors.IsRefused(refused));
        Assert.False(DbErrors.IsUniqueViolation(other));
        Assert.False(DbErrors.IsRefused(other));
        Assert.Equal("", DbErrors.Code(other));
    }
}
