using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace Tokama.Tests.Features.Saves;

/// <summary>
/// What goes to the Chrome Web Store: the zip that <c>.github/scripts/package-extension.sh</c> builds.
/// </summary>
public sealed class ExtensionPackageTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("tokama-extension-");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Zip => Path.Combine(_folder.FullName, "extension.zip");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task The_zip_holds_the_extension_as_it_is_and_nothing_else()
    {
        var (exit, output) = await PackageAsync($"extension-v{Version()}");

        Assert.True(exit == 0, output);
        var root = ExtensionFiles.Path("");
        var expected = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file))
            .Where(file => file is not "README.md" && Path.GetFileName(file) is not ".DS_Store")
            .Order(StringComparer.Ordinal);
        await using var zip = await ZipFile.OpenReadAsync(Zip, Ct);
        // A file that is here but not in the zip is a new one that git does not track yet.
        Assert.Equal(expected, zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        foreach (var entry in zip.Entries)
        {
            using var content = new MemoryStream();
            await using (var stream = await entry.OpenAsync(Ct))
            {
                await stream.CopyToAsync(content, Ct);
            }

            Assert.Equal(await File.ReadAllBytesAsync(ExtensionFiles.Path(entry.FullName), Ct), content.ToArray());
        }
    }

    [Fact]
    public async Task A_tag_that_is_not_the_manifests_version_makes_no_zip()
    {
        var (exit, output) = await PackageAsync($"extension-v{Version()}.1");

        Assert.NotEqual(0, exit);
        Assert.Contains("does not match the version", output, StringComparison.Ordinal);
        Assert.False(File.Exists(Zip));
    }

    private static string Version()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(ExtensionFiles.Path("manifest.json")));
        return manifest.RootElement.GetProperty("version").GetString()!;
    }

    private async Task<(int Exit, string Output)> PackageAsync(string tag)
    {
        var script = ExtensionFiles.Path("../.github/scripts/package-extension.sh");
        using var process = Process.Start(new ProcessStartInfo("bash", [script, tag, Zip])
        {
            WorkingDirectory = ExtensionFiles.Path(".."),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        var output = process.StandardOutput.ReadToEndAsync(Ct);
        var errors = process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return (process.ExitCode, await output + await errors);
    }
}
