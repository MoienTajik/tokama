using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Ai;
using Tokama.Shared.Data;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Secrets;

namespace Tokama.Features.ApiKeys;

/// <summary>
/// The <see cref="IApiKeySource"/> for the saved key. It decrypts on every call and keeps nothing.
/// </summary>
internal sealed partial class ApiKeySource(
    TokamaDbContext db, ISecretProtector secrets, TimeProvider time, ILogger<ApiKeySource> logger) : IApiKeySource
{
    private const long _maxTicks = 3_155_378_975_999_999_999L;

    public async Task<ResolvedApiKey?> GetAsync(CancellationToken ct)
    {
        var row = await db.ApiKeys.AsNoTracking()
            .Select(k => new { k.Provider, k.Model, k.Ciphertext, k.Status, k.CheckedAt })
            .SingleOrDefaultAsync(ct);
        if (row is not { Status: ApiKeyStatus.Valid })
        {
            return null;
        }

        string key;
        try
        {
            key = secrets.Unprotect(SecretNames.ApiKey, row.Ciphertext);
        }
        catch (SecretUnreadableException)
        {
            LogUndecryptable(logger);
            await MarkUnreadableAsync(row.Ciphertext, ct);
            throw;
        }

        return new ResolvedApiKey(
            row.Provider, row.Model, key, row.CheckedAt.UtcTicks.ToString(CultureInfo.InvariantCulture));
    }

    public async Task MarkRefusedAsync(ResolvedApiKey key, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (!long.TryParse(key.Stamp, NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || ticks is < 0 or > _maxTicks)
        {
            return;
        }

        var checkedAt = new DateTimeOffset(ticks, TimeSpan.Zero);
        var now = time.GetUtcNow();
        var rows = await db.ApiKeys
            .Where(k => k.Status == ApiKeyStatus.Valid && k.CheckedAt == checkedAt)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(k => k.Status, ApiKeyStatus.Invalid)
                    .SetProperty(k => k.InvalidReason, ApiKeyInvalidReason.Refused)
                    .SetProperty(k => k.UpdatedAt, now),
                ct);
        if (rows > 0)
        {
            LogMarkedRefused(logger);
        }
    }

    /// <summary>Only the row that was read: a key saved meanwhile is not touched.</summary>
    private async Task MarkUnreadableAsync(byte[] ciphertext, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var rows = await db.ApiKeys
            .Where(k => k.Status == ApiKeyStatus.Valid && k.Ciphertext == ciphertext)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(k => k.Status, ApiKeyStatus.Invalid)
                    .SetProperty(k => k.InvalidReason, ApiKeyInvalidReason.Unreadable)
                    .SetProperty(k => k.UpdatedAt, now),
                ct);
        if (rows > 0)
        {
            LogMarkedUnreadable(logger);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The API key could not be decrypted")]
    private static partial void LogUndecryptable(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The API key is marked refused")]
    private static partial void LogMarkedRefused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The API key is marked unreadable")]
    private static partial void LogMarkedUnreadable(ILogger logger);
}
