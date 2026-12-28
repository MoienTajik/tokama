using Tokama.Shared.Versioning;
using Tokama.Tests.Architecture;

namespace Tokama.Tests.Shared.Versioning;

public sealed class SourceRepoTests
{
    [Fact]
    public void The_links_lead_to_the_repo_and_its_releases()
    {
        var version = AppVersion.Parse("1.4.2")!;

        Assert.Equal("https://github.com/MojtabaTajik/tokama", SourceRepo.Url);
        Assert.Equal("https://api.github.com/repos/MojtabaTajik/tokama/releases/latest", SourceRepo.LatestReleaseApiUrl);
        Assert.Equal("https://github.com/MojtabaTajik/tokama/releases/tag/v1.4.2", SourceRepo.ReleaseUrl(version));
        Assert.Equal(
            "https://github.com/MojtabaTajik/tokama/releases/download/v1.4.2/save-to-tokama.zip",
            SourceRepo.ExtensionZipUrl(version));
    }

    [Fact]
    public void No_other_source_file_names_github()
    {
        var src = Path.Combine(ArchitectureTests.FindRepositoryRoot(), "src");
        string[] scanned = [".cs", ".cshtml", ".js"];

        var naming = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories)
            .Where(f => scanned.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .Select(f => Path.GetRelativePath(src, f).Replace('\\', '/'))
            .Where(f => f.Split('/') is not [_, "bin" or "obj", ..])
            .Where(f => File.ReadAllText(Path.Combine(src, f)).Contains("github.com", StringComparison.OrdinalIgnoreCase));

        Assert.Equal(["Tokama/Shared/Versioning/SourceRepo.cs"], naming);
    }
}
