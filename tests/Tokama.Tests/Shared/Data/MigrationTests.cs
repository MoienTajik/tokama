using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tokama.Shared.Data;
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

    [Theory]
    [InlineData("migrations", "tokama", "migrations")]
    [InlineData(null, "tokama", "tokama")]
    [InlineData("  ", "tokama", "tokama")]
    [InlineData("migrations", null, "migrations")]
    [InlineData(null, null, "Host=localhost;Database=tokama;Username=postgres;Password=postgres")]
    [InlineData("", " ", "Host=localhost;Database=tokama;Username=postgres;Password=postgres")]
    public void Design_time_connection_string_prefers_the_migrations_variable(string? migrations, string? tokama, string expected)
    {
        var environment = new Dictionary<string, string?>
        {
            ["ConnectionStrings__Migrations"] = migrations,
            ["ConnectionStrings__Tokama"] = tokama,
        };

        Assert.Equal(expected, TokamaDesignTimeFactory.ResolveConnectionString(name => environment[name]));
    }

    private const string _errorDetailRefused =
        "must not set 'Include Error Detail': it writes row values into exception messages and the deploy log.";
    private const string _malformedRefused =
        "is malformed. Its text is not logged: check the variable for an unquoted ';' or '=' in a value.";

    [Theory]
    [InlineData("Host=h;Password=Zq7MarkA;Include Error Detail=true", null, _errorDetailRefused)]
    [InlineData(null, "Host=h;Password=Zq7MarkA;Include Error Detail=true", _errorDetailRefused)]
    [InlineData("Host=h;Password=Zq7MarkA;Zq7MarkB=Zq7MarkC", "Host=h", _malformedRefused)]
    [InlineData("Host=h;Password=Zq7MarkA;Include Error Detail=false", null, null)]
    public void Migrations_connection_string_refuses_error_detail_and_hides_a_malformed_string(
        string? migrations, string? tokama, string? refusal)
    {
        var environment = new Dictionary<string, string?>
        {
            ["ConnectionStrings__Migrations"] = migrations,
            ["ConnectionStrings__Tokama"] = tokama,
        };
        string Resolve() => TokamaDesignTimeFactory.MigrationsConnectionString(name => environment[name]);

        if (refusal is null)
        {
            var builder = new NpgsqlConnectionStringBuilder(Resolve());
            Assert.False(builder.IncludeErrorDetail);
            Assert.Equal(GssEncryptionMode.Disable, builder.GssEncryptionMode);
            Assert.DoesNotContain("statement_timeout", builder.Options ?? "", StringComparison.Ordinal); // a migration may run long
            return;
        }

        var ex = Assert.Throws<InvalidOperationException>(Resolve);
        Assert.Equal(
            "The migrations connection string (ConnectionStrings__Migrations, else ConnectionStrings__Tokama) " + refusal,
            ex.Message);
        Assert.Null(ex.InnerException);
        Assert.DoesNotContain("Zq7Mark", ex.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
