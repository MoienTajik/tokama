using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Tags;
using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Features.Tags;

/// <summary>
/// Not a test of the code and never part of a normal run: it calls the feeds of the starter file. The workflow
/// <c>starter-feeds.yml</c> runs it. <c>STARTER_TAGS_BASE</c> is the path of the file as it was before a pull request,
/// <c>STARTER_TAGS_REPORT</c> the path to write the lines to.
/// </summary>
public sealed class StarterFeedsAnswer
{
    [Fact(Explicit = true)]
    public async Task Every_new_feed_of_the_starter_file_answers()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var file = typeof(TagCatalog).Assembly.GetManifestResourceStream("Tokama.Features.Tags.starter-tags.json")!;
        using var bytes = new MemoryStream();
        await file.CopyToAsync(bytes, ct);
        var basePath = Environment.GetEnvironmentVariable("STARTER_TAGS_BASE");
        var older = string.IsNullOrEmpty(basePath) ? (ReadOnlyMemory<byte>?)null : await File.ReadAllBytesAsync(basePath, ct);
        await using var services = new ServiceCollection().AddLogging().AddSafeHttp().BuildServiceProvider();
        var http = services.GetRequiredService<SafeHttpClient>();
        var lines = new List<string>();

        var passed = await StarterFeedCheck.RunAsync(
            bytes.ToArray(), older, (url, token) => http.GetAsync(url, StarterFeedCheck.Request, token), TimeSpan.FromSeconds(10),
            lines.Add, ct);

        // The runner shows no output of a test that passes, so the workflow prints this file.
        if (Environment.GetEnvironmentVariable("STARTER_TAGS_REPORT") is { Length: > 0 } report)
        {
            await File.WriteAllLinesAsync(report, lines, ct);
        }

        Assert.True(passed, "Not every new feed answers:\n" + string.Join('\n', lines));
    }
}
