using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Tokama.Shared.Data;

/// <summary>
/// Takes the folder lock and prepares the database before any other hosted service starts, and holds the lock until
/// the host has stopped. A failure stops the start.
/// </summary>
public sealed partial class DatabaseStartup(DatabaseFile database, ILogger<DatabaseStartup> logger)
    : IHostedLifecycleService, IDisposable
{
    private DataFolderLock? _lock;

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        _lock = DataFolderLock.Take(database.Root);
        var prepared = false;
        try
        {
            if (await database.PrepareAsync(cancellationToken) is { } copy)
            {
                LogUpdated(logger, copy);
            }

            prepared = true;
        }
        finally
        {
            // A start that fails never reaches StoppedAsync.
            if (!prepared)
            {
                Dispose();
            }
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        // Every hosted service has stopped. Closing the pooled connections puts everything into the one file.
        using (var connection = new SqliteConnection(DatabaseFile.ConnectionString(database.Live)))
        {
            SqliteConnection.ClearPool(connection);
        }

        Dispose();
        return Task.CompletedTask;
    }

    public void Dispose()
    {
        _lock?.Dispose();
        _lock = null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The database was updated. The copy from before is backups/{Copy}")]
    private static partial void LogUpdated(ILogger logger, string copy);
}
