using System.Net;
using System.Text;
using System.Text.Json;

namespace Tokama.Tests.Shared.Ai;

/// <summary>A recorded HTTP response: <c>Fixtures/&lt;name&gt;.json</c> with status, headers, body and an optional expectation.</summary>
public sealed record RecordedFixture(int Status, IReadOnlyDictionary<string, string> Headers, string Body, JsonElement? Expect)
{
    public static RecordedFixture Load(string directory, string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, name + ".json")));
        var root = doc.RootElement;
        var headers = root.GetProperty("headers").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        JsonElement? expect = root.TryGetProperty("expect", out var e) ? e.Clone() : null;
        return new RecordedFixture(root.GetProperty("status").GetInt32(), headers, root.GetProperty("body").GetRawText(), expect);
    }
}

/// <summary>One thing the stub does when a request arrives.</summary>
public sealed record StubStep(string? FixtureName, bool Network, bool Hang)
{
    /// <summary>A response the test built, used instead of <see cref="FixtureName"/>.</summary>
    public RecordedFixture? Inline { get; init; }

    /// <summary>Runs after the request is recorded and before it is answered: move a clock, change a row.</summary>
    public Func<Task>? Before { get; init; }

    public static StubStep Respond(string fixture) => new(fixture, false, false);

    /// <summary>Fails like a dropped connection.</summary>
    public static StubStep NetworkFailure() => new(null, true, false);

    /// <summary>Never answers; ends when the request is cancelled.</summary>
    public static StubStep HangUntilCancelled() => new(null, false, true);
}

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>
/// The primary handler of the provider's named client: serves a queue of steps (the last one repeats) and records each
/// request. Nothing here can reach the network.
/// </summary>
public sealed class RecordedHttpHandler(string fixtureDirectory, IEnumerable<StubStep> steps) : HttpMessageHandler
{
    private readonly Queue<StubStep> _steps = new(steps);
    private readonly List<RecordedRequest> _requests = [];
    private readonly Lock _lock = new();

    public IReadOnlyList<RecordedRequest> Requests
    {
        get
        {
            lock (_lock)
            {
                return [.. _requests];
            }
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        StubStep step;
        lock (_lock)
        {
            _requests.Add(new RecordedRequest(request.Method, request.RequestUri!, headers, body));
            step = _steps.Count > 1 ? _steps.Dequeue() : _steps.Peek();
        }

        if (step.Before is not null)
        {
            await step.Before();
        }

        if (step.Network)
        {
            throw new HttpRequestException("stub: connection refused");
        }

        if (step.Hang)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        var fixture = step.Inline ?? RecordedFixture.Load(fixtureDirectory, step.FixtureName!);
        var response = new HttpResponseMessage((HttpStatusCode)fixture.Status)
        {
            Content = new StringContent(fixture.Body, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in fixture.Headers)
        {
            response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }
}
