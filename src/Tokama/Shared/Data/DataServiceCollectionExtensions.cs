using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Hosting;
using Tokama.Shared.Versioning;

namespace Tokama.Shared.Data;

public static class DataServiceCollectionExtensions
{
    /// <summary>
    /// Registers the database, <c>tokama.db</c> in the data folder: <see cref="TokamaDbContext"/> with its factory,
    /// <see cref="WorkClaimer"/> and the start-up that makes the file and brings it up to this version. Safe to call more
    /// than once. There is no setting for the database.
    /// </summary>
    public static IServiceCollection AddTokamaData(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(DatabaseFile)))
        {
            return services;
        }

        services.AddSingleton(sp => new DatabaseFile(
            sp.GetRequiredService<DataFolder>().Root,
            // Plain options, without the app's logger: what EF Core logs about a failure holds SQL and paths.
            connectionString => new TokamaDbContext(
                new DbContextOptionsBuilder<TokamaDbContext>().UseTokamaSqlite(connectionString).Options),
            sp.GetRequiredService<AppVersion>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<ILogger<DatabaseFile>>()));
        services.AddSingleton(sp => new DatabaseCopies(sp.GetRequiredService<DataFolder>().Root));
        services.AddSingleton(sp => new DatabaseRestore(
            sp.GetRequiredService<DataFolder>().Root,
            sp.GetRequiredService<DatabaseCopies>(),
            sp.GetRequiredService<TimeProvider>()));
        services.AddHostedService<DatabaseStartup>();
        services.AddDbContextFactory<TokamaDbContext>((sp, options) =>
            options.UseTokamaSqlite(DatabaseFile.ConnectionString(sp.GetRequiredService<DatabaseFile>().Live)));
        services.AddSingleton<WorkClaimer>();
        return services;
    }
}
