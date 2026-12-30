using Tokama.Shared.Ai;

namespace Tokama.Features.ApiKeys;

/// <param name="CheckedAt">The row's <c>checked_at</c>: it names the key that was tested.</param>
public sealed record RememberedCheck(DateTimeOffset CheckedAt, KeyCheck Outcome, DateTimeOffset At);

/// <summary>
/// What the last "Check again" said, so that a later page does not contradict it. In memory only: after a restart the
/// page knows what the database knows. It never holds the key.
/// </summary>
public sealed class LastKeyCheck(TimeProvider time)
{
    private volatile RememberedCheck? _last;

    public RememberedCheck? For(DateTimeOffset checkedAt) => _last is { } last && last.CheckedAt == checkedAt ? last : null;

    /// <summary>No clear answer says nothing, and a refused key is marked on its row: neither replaces what is known.</summary>
    public void Remember(DateTimeOffset checkedAt, KeyCheck outcome)
    {
        if (outcome is not (KeyCheck.Unknown or KeyCheck.Refused))
        {
            _last = new RememberedCheck(checkedAt, outcome, time.GetUtcNow());
        }
    }
}
