using Microsoft.Extensions.Options;

namespace Tokama.Features.Fetching;

/// <summary>
/// At most one request at a time to a host, and at least <see cref="FetchingOptions.MinHostGap"/> between the end of one
/// and the start of the next. A feed of a busy host is not waited for: it gets a later time, behind the feeds of that
/// host that were given one before. In-process: the app is one process, and after a restart the times are in the
/// feeds' rows. The table grows by one entry per host of a feed or a page and is never pruned.
/// <para>Pages take turns here too, after the feeds: see <see cref="TryEnterForPage"/>.</para>
/// </summary>
internal sealed class HostThrottle(TimeProvider time, IOptions<FetchingOptions> options)
{
    private static readonly TimeSpan _step = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan _claimedWithin = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, Host> _hosts = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly TimeProvider _time = time;

    /// <summary>The host's turn, or null when another fetch has it.</summary>
    /// <param name="host">The host name.</param>
    /// <param name="again">With null only: when to try again, 5 seconds or more from now.</param>
    public Turn? TryEnter(string host, out DateTimeOffset again)
    {
        lock (_lock)
        {
            var state = Of(host);
            var now = _time.GetUtcNow();
            if (state.Busy)
            {
                again = state.LastBack = (state.LastBack > now ? state.LastBack : now) + _step;
                return null;
            }

            again = default;
            return Enter(state, now);
        }
    }

    /// <summary>
    /// The host's turn for an article page, or null while a feed has the host or waits for it. It never moves the time of
    /// a feed: a page is given back without a place in any line.
    /// </summary>
    public Turn? TryEnterForPage(string host)
    {
        lock (_lock)
        {
            var state = Of(host);

            // LastBack is the time of the last feed that went back; it is claimed within one poll of it.
            var now = _time.GetUtcNow();
            return state.Busy || state.LastBack + _claimedWithin > now ? null : Enter(state, now);
        }
    }

    // "host." is the host "host".
    private Host Of(string host)
    {
        var name = host.TrimEnd('.');
        if (!_hosts.TryGetValue(name, out var state))
        {
            _hosts.Add(name, state = new Host());
        }

        return state;
    }

    private Turn Enter(Host state, DateTimeOffset now)
    {
        state.Busy = true;
        var free = state.LastEnd + options.Value.MinHostGap;
        return new Turn(this, state, free > now ? free - now : TimeSpan.Zero);
    }

    internal sealed class Host
    {
        public bool Busy { get; set; }

        public DateTimeOffset LastEnd { get; set; }

        public DateTimeOffset LastBack { get; set; }
    }

    /// <summary>One fetch of a host. Disposing it ends the turn.</summary>
    internal sealed class Turn(HostThrottle owner, Host host, TimeSpan wait) : IDisposable
    {
        /// <summary>What is left of the gap: the request waits this long.</summary>
        public TimeSpan Wait { get; } = wait;

        public void Dispose()
        {
            lock (owner._lock)
            {
                host.LastEnd = owner._time.GetUtcNow();
                host.Busy = false;
            }
        }
    }
}
