using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Tokama.Shared.Data;

/// <summary>
/// Describes a table that holds claimable work. Every identifier must match <c>^[a-z_][a-z0-9_]*$</c>.
/// </summary>
/// <param name="Table">Table name.</param>
/// <param name="KeyColumn">bigint key column.</param>
/// <param name="DueColumn">timestamptz column: the row is claimable when it is at or before now.</param>
/// <param name="LeaseColumn">timestamptz column: the row is claimable when it is null or before now.</param>
/// <param name="TrustedSqlFilter">
/// An extra SQL condition that is pasted into the query as text. It must be a compile-time constant and must never be
/// built from data (user input, configuration, database values).
/// </param>
public sealed partial record ClaimSpec(string Table, string KeyColumn, string DueColumn, string LeaseColumn, string? TrustedSqlFilter = null)
{
    public string Table { get; } = Check(Table);

    public string KeyColumn { get; } = Check(KeyColumn);

    public string DueColumn { get; } = Check(DueColumn);

    public string LeaseColumn { get; } = Check(LeaseColumn);

    private static string Check(string identifier) =>
        Identifier().IsMatch(identifier)
            ? identifier
            : throw new ArgumentException($"'{identifier}' is not a valid SQL identifier.", nameof(identifier));

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex Identifier();
}

public readonly record struct WorkClaim(long Id, DateTimeOffset LeaseUntil);

/// <summary>
/// Claims due rows with one <c>UPDATE</c> and a lease, so two workers never get the same row.
/// The lease is only a claim, not a lock: when the work is done, save it with
/// <c>... WHERE {Key} = @id AND {Lease} = @leaseUntil</c> and discard the result when 0 rows are updated
/// (the lease expired and another worker may own the row now).
/// </summary>
public sealed class WorkClaimer(IDbContextFactory<TokamaDbContext> contexts, TimeProvider time)
{
    public async Task<IReadOnlyList<WorkClaim>> ClaimAsync(ClaimSpec spec, int limit, TimeSpan lease, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var now = time.GetDbNow();
        var until = now + lease;
        var filter = spec.TrustedSqlFilter is null ? "" : $" AND ({spec.TrustedSqlFilter})";
#pragma warning disable EF1002 // Identifiers are validated by ClaimSpec; TrustedSqlFilter is a constant fragment by contract.
        await using var db = await contexts.CreateDbContextAsync(ct);
        var ids = await db.Database.SqlQueryRaw<long>(
            $$"""
            UPDATE {{spec.Table}} SET {{spec.LeaseColumn}} = {0}
            WHERE {{spec.KeyColumn}} IN (
              SELECT {{spec.KeyColumn}} FROM {{spec.Table}}
              WHERE {{spec.DueColumn}} <= {1} AND ({{spec.LeaseColumn}} IS NULL OR {{spec.LeaseColumn}} < {1}){{filter}}
              ORDER BY {{spec.DueColumn}} LIMIT {2}{{RowLock.SkipLocked}})
            RETURNING {{spec.KeyColumn}} AS "Value"
            """, until, now, limit).ToListAsync(ct);
#pragma warning restore EF1002
        return ids.ConvertAll(id => new WorkClaim(id, until));
    }
}
