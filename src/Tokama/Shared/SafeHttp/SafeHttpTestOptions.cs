namespace Tokama.Shared.SafeHttp;

/// <summary>
/// Test-only switch. Internal with an init-only property, registered only with its default, and never bound to
/// configuration, so only the test assembly can turn it on.
/// </summary>
internal sealed class SafeHttpTestOptions
{
    /// <summary>Lets loopback IP literals (any port) through the address and port rules. Names such as localhost stay blocked.</summary>
    public bool AllowLoopbackForTests { get; init; }

    /// <summary>Where a connection that passed every rule really goes, so that a test can play a home network on loopback.</summary>
    public Func<System.Net.IPEndPoint, System.Net.IPEndPoint>? RouteForTests { get; init; }
}
