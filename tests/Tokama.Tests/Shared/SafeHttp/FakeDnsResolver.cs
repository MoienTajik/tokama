using System.Net;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Shared.SafeHttp;

/// <summary>Returns the queued answers in order (the last one repeats) and counts calls.</summary>
internal sealed class FakeDnsResolver(params IPAddress[][] answers) : IDnsResolver
{
    private int _calls;

    public string? LastHost { get; private set; }

    public int Calls => Volatile.Read(ref _calls);

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
    {
        LastHost = host;
        var index = Interlocked.Increment(ref _calls) - 1;
        return Task.FromResult(answers[Math.Min(index, answers.Length - 1)]);
    }

    public static IPAddress[] Ips(params string[] addresses) => [.. addresses.Select(IPAddress.Parse)];
}
