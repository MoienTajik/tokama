using System.Text.RegularExpressions;
using Tokama.Tests.Architecture;

namespace Tokama.Tests.Shared.Hosting;

/// <summary><c>docs/install.md</c> quotes messages of the app. A changed message must change the guide too.</summary>
public sealed partial class InstallGuideTests
{
    [Fact]
    public void Every_message_in_the_guide_is_one_the_app_says()
    {
        var root = ArchitectureTests.FindRepositoryRoot();
        var guide = File.ReadAllText(Path.Combine(root, "docs", "install.md"));
        var table = guide[guide.IndexOf("| The log says |", StringComparison.Ordinal)..guide.IndexOf("## What leaves", StringComparison.Ordinal)];
        var messages = FirstCell().Matches(table).Select(m => m.Groups[1].Value).ToList();
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src", "Tokama"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).ToList();

        Assert.Equal(6, messages.Count);
        Assert.All(messages, message => Assert.Contains(sources, source => source.Contains(message, StringComparison.Ordinal)));
    }

    [GeneratedRegex(@"^\| `([^`]+)` \|", RegexOptions.Multiline)]
    private static partial Regex FirstCell();
}
