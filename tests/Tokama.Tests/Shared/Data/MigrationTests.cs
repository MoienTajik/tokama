using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Data;

public sealed class MigrationTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Migrated_database_matches_the_model()
    {
        await using var context = db.NewContext();

        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("Read", "read")]
    [InlineData("AlreadyKnew", "already_knew")]
    [InlineData("NotWorthIt", "not_worth_it")]
    [InlineData("a", "a")]
    public void Enums_are_stored_as_snake_case(string name, string expected) =>
        Assert.Equal(expected, Tokama.Shared.Data.SnakeCaseEnumConverter.ToSnake(name));
}
