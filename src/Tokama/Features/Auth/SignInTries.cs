namespace Tokama.Features.Auth;

/// <summary>
/// How often a password may be tried. A try is taken before the password is checked and given back when it was right:
/// counting only the failures afterwards would let many guesses at the same moment through. A try counts for 15
/// minutes. A browser that signed in before has its own tries, so that strangers cannot lock the person out. Kept in
/// memory: one process serves everything, and a restart forgets.
/// </summary>
public sealed class SignInTries(TimeProvider time)
{
    public const int PerKnownBrowser = 10;
    public const int PerAddress = 5;
    public const int AllStrangers = 30;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly Lock _lock = new();

    // At most 30 of strangers and 10 for each browser that the app gave a cookie, so this stays small.
    private readonly List<Try> _tries = [];

    /// <param name="knownBrowser">The id from the known-browser cookie, or null for a stranger.</param>
    /// <param name="address">The partition of the client address, for a stranger.</param>
    public Try? Take(Guid? knownBrowser, string address, out TimeSpan wait)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            wait = WaitLocked(knownBrowser, address, now);
            if (wait > TimeSpan.Zero)
            {
                return null;
            }

            var taken = new Try(knownBrowser, knownBrowser is null ? address : null, now);
            _tries.Add(taken);
            return taken;
        }
    }

    /// <summary>How long until a try is free again; zero when one is free now. It takes nothing.</summary>
    public TimeSpan Wait(Guid? knownBrowser, string address)
    {
        lock (_lock)
        {
            return WaitLocked(knownBrowser, address, time.GetUtcNow());
        }
    }

    /// <summary>The password was right, so the try did not count.</summary>
    public void GiveBack(Try taken)
    {
        lock (_lock)
        {
            _tries.Remove(taken);
        }
    }

    private TimeSpan WaitLocked(Guid? knownBrowser, string address, DateTimeOffset now)
    {
        _tries.RemoveAll(t => t.At <= now - Window);
        if (knownBrowser is { } browser)
        {
            return Full(t => t.Browser == browser, PerKnownBrowser, now);
        }

        var own = Full(t => t.Address == address, PerAddress, now);
        var all = Full(t => t.Browser is null, AllStrangers, now);
        return own > all ? own : all;
    }

    // The list is in the order of the tries, so room appears when the oldest one of a full bucket ends.
    private TimeSpan Full(Func<Try, bool> inBucket, int limit, DateTimeOffset now)
    {
        var count = 0;
        DateTimeOffset oldest = default;
        foreach (var t in _tries)
        {
            if (inBucket(t) && count++ == 0)
            {
                oldest = t.At;
            }
        }

        return count < limit ? TimeSpan.Zero : oldest + Window - now;
    }

    /// <summary>One try. It is a class, so that giving it back removes exactly this one.</summary>
    public sealed class Try(Guid? browser, string? address, DateTimeOffset at)
    {
        public Guid? Browser { get; } = browser;

        public string? Address { get; } = address;

        public DateTimeOffset At { get; } = at;
    }
}
