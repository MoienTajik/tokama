using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Data;
using Tokama.Shared.Hosting;

namespace Tokama.Features.Saves.DigestNote;

/// <summary>
/// Marks the saves that a digest is near for, or has come for, and writes their notes, two at a time. A digest that is
/// being made is not near: a save made during its run waits for the next one. An archived save is not marked. It reads
/// <c>digests</c> and <c>schedules</c> and writes neither. It claims no more notes than <see cref="NoteBudget"/> has
/// calls free, the oldest save first.
/// </summary>
internal sealed class SaveNoteWorker(
    WorkClaimer claimer, IServiceScopeFactory scopes, TimeProvider time, ILogger<SaveNoteWorker> logger)
    : LoopWorker(scopes, time, logger)
{
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    /// <summary>How long before a scheduled digest its notes are written.</summary>
    private static readonly TimeSpan _headStart = TimeSpan.FromMinutes(10);

    private static readonly ClaimSpec _claim = new("save_digest_notes", "save_id", "due_at", "locked_until");

    private readonly IServiceScopeFactory _scopes = scopes;
    private readonly TimeProvider _time = time;
    private readonly ILogger _logger = logger;

    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(15);

    protected override async Task<bool> RunOnceAsync(IServiceProvider services, CancellationToken ct) =>
        await RunDueAsync(ct) > 0;

    /// <summary>One pass: marks, claims and writes to the end.</summary>
    /// <returns>The number of notes claimed.</returns>
    internal async Task<int> RunDueAsync(CancellationToken stopping)
    {
        await MarkDueAsync(stopping);
        int free;
        await using (var scope = _scopes.CreateAsyncScope())
        {
            free = await scope.ServiceProvider.GetRequiredService<NoteBudget>().FreeAsync(stopping);
        }

        if (free == 0)
        {
            return 0;
        }

        // A claim makes at most one call and this is the only worker, so the limit cannot be passed.
        var claims = await claimer.ClaimAsync(_claim, Math.Min(2, free), Lease, stopping);
        await Task.WhenAll(claims.Select(claim => RunAsync(claim, stopping)));
        return claims.Count;
    }

    private async Task MarkDueAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TokamaDbContext>();
        var now = _time.GetUtcNow();
        var soon = now + _headStart;
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO save_digest_notes (save_id, status, due_at)
            SELECT s.id, 'pending', s.saved_at
            FROM saves s
            JOIN save_texts t ON t.save_id = s.id
            WHERE s.archived_at IS NULL
              AND NOT EXISTS (SELECT 1 FROM save_digest_notes n WHERE n.save_id = s.id)
              AND (EXISTS (SELECT 1 FROM digests d WHERE d.status = 'ok' AND d.started_at >= s.saved_at)
                OR EXISTS (SELECT 1 FROM schedules c
                           WHERE c.next_due_at <= {soon} AND (c.locked_until IS NULL OR c.locked_until <= {now})))
            ON CONFLICT DO NOTHING
            """,
            ct);
    }

    private async Task RunAsync(WorkClaim claim, CancellationToken stopping)
    {
        try
        {
            // A scope each: two runs never share a DbContext.
            await using var scope = _scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<SaveNoteRun>().RunAsync(claim, stopping);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            // Shutdown: the note is claimed again after the lease.
        }
#pragma warning disable CA1031 // One note's failure must not end the pass. The lease and the attempt count bound it.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            // The type and the stack only: a database message can quote the row.
            var failure = ex.GetType().Name;
            _logger.NoteCrashed(claim.Id, failure, ex.StackTrace);
        }
    }
}
