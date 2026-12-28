using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Tokama.Shared.Data;

public static class DataServiceCollectionExtensions
{
    public const string ConnectionStringName = "Tokama";

    /// <summary>
    /// Registers the database: one <see cref="NpgsqlDataSource"/>, <see cref="TokamaDbContext"/> with its factory and
    /// <see cref="WorkClaimer"/>. The connection string (<c>ConnectionStrings:Tokama</c>) is validated at host start: it must be set, it must parse, and outside
    /// Development it must not turn on <c>Include Error Detail</c>. Safe to call more than once. This registration never runs migrations; they run as the migrations bundle in the deploy's pre-deploy step.
    /// There is no statement timeout: pages and workers share these connections, and pruning, a claim or the save of a
    /// digest may take long.
    /// </summary>
    public static IServiceCollection AddTokamaData(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(NpgsqlDataSource)))
        {
            return services;
        }

        services.AddOptions<DatabaseOptions>()
            .Configure<IConfiguration>((options, configuration) =>
                options.ConnectionString = configuration.GetConnectionString(ConnectionStringName) ?? "")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.ConnectionString),
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not set.")
            .Validate(
                options => string.IsNullOrWhiteSpace(options.ConnectionString) || TokamaConnectionString.TryParse(options.ConnectionString, out _),
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' {TokamaConnectionString.Malformed}")
            .Validate<IHostEnvironment>(
                (options, environment) => environment.IsDevelopment() || !IncludesErrorDetail(options.ConnectionString),
                $"Connection string 'ConnectionStrings:{ConnectionStringName}' must not set 'Include Error Detail' outside Development: it writes row values into exception messages and logs.")
            .ValidateOnStart();
        services.AddSingleton(sp => NpgsqlDataSource.Create(
            TokamaConnectionString.Normalize(sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString)));
        services.AddDbContextFactory<TokamaDbContext>((sp, options) =>
            options.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>()).UseSnakeCaseNamingConvention());
        services.AddSingleton<WorkClaimer>();
        return services;
    }

    /// <summary>
    /// The value Npgsql itself will use. The builder accepts any letter case of <c>Include Error Detail</c> and
    /// <c>IncludeErrorDetail</c>. A malformed string gives false here and the validator before this one reports it.
    /// All validators run even when an earlier one fails, so this must not throw.
    /// </summary>
    private static bool IncludesErrorDetail(string connectionString) =>
        !string.IsNullOrWhiteSpace(connectionString)
        && TokamaConnectionString.TryParse(connectionString, out var builder)
        && builder.IncludeErrorDetail;
}
