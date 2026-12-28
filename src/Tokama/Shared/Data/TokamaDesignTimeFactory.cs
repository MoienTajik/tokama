using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Tokama.Shared.Data;

/// <summary>
/// Used by <c>dotnet ef</c> and by the migrations bundle (<c>/app/efbundle</c>) that runs at deploy. Adding or scripting
/// a migration makes no connection, so the local fallback is enough there. The bundle needs a real connection string:
/// the image has no shell to expand a variable, so the factory reads <c>ConnectionStrings__Migrations</c> itself.
/// The bundle refuses a string that sets <c>Include Error Detail</c>, in every environment.
/// </summary>
internal sealed class TokamaDesignTimeFactory : IDesignTimeDbContextFactory<TokamaDbContext>
{
    private const string _fallback = "Host=localhost;Database=tokama;Username=postgres;Password=postgres";
    private const string _migrationsSubject =
        "The migrations connection string (ConnectionStrings__Migrations, else ConnectionStrings__Tokama)";

    public TokamaDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<TokamaDbContext>()
            .UseNpgsql(MigrationsConnectionString(Environment.GetEnvironmentVariable))
            .UseSnakeCaseNamingConvention()
            .Options;
        return new TokamaDbContext(options);
    }

    /// <summary>
    /// The string the bundle uses: resolved, parsed, refused when it sets <c>Include Error Detail</c> (in every
    /// environment: a migration can fail on existing rows and print them to the deploy log), then normalized.
    /// </summary>
    internal static string MigrationsConnectionString(Func<string, string?> environment)
    {
        var connectionString = ResolveConnectionString(environment);
        if (!TokamaConnectionString.TryParse(connectionString, out var builder))
        {
            throw new InvalidOperationException($"{_migrationsSubject} {TokamaConnectionString.Malformed}");
        }

        if (builder.IncludeErrorDetail)
        {
            throw new InvalidOperationException(
                $"{_migrationsSubject} must not set 'Include Error Detail': it writes row values into exception messages and the deploy log.");
        }

        return TokamaConnectionString.Normalize(connectionString);
    }

    /// <summary>
    /// The first non-blank of <c>ConnectionStrings__Migrations</c> (the schema owner's role) and
    /// <c>ConnectionStrings__Tokama</c>, otherwise the local fallback.
    /// </summary>
    internal static string ResolveConnectionString(Func<string, string?> environment)
    {
        foreach (var name in (ReadOnlySpan<string>)["ConnectionStrings__Migrations", "ConnectionStrings__Tokama"])
        {
            if (environment(name) is { } value && !string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return _fallback;
    }
}
