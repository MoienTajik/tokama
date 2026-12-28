using Microsoft.Extensions.Options;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Hosting;

public sealed class DataFolderTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _unwritable =
        "Tokama can't write to its data folder. Check the volume and that user 1654 owns it.";

    private const UnixFileMode _ownerFolder = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [Fact]
    public async Task The_key_folder_and_its_files_are_open_to_the_apps_user_only()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes.");
            return;
        }

        var folder = Directory.CreateTempSubdirectory("tokama-test-");
        try
        {
            var root = Path.Combine(folder.FullName, "not-there-yet");
            await using var factory = new TokamaWebFactory(
                db.ConnectionString, new Dictionary<string, string?> { ["Shared:DataFolder"] = root });

            // The start alone makes the folder and the first key.
            _ = factory.Services;

            var keys = Path.Combine(root, "keys");
            Assert.Equal(_ownerFolder, File.GetUnixFileMode(keys));
            var files = Directory.GetFiles(keys);
            Assert.NotEmpty(files);
            foreach (var file in files)
            {
                Assert.EndsWith(".xml", file, StringComparison.Ordinal);
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
            }
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("read-only")]
    [InlineData("a file")]
    [InlineData("open to others")]
    [InlineData("in the app")]
    public async Task A_folder_that_will_not_do_stops_the_start_with_a_fixed_message(string fault)
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes.");
            return;
        }

        var folder = Directory.CreateTempSubdirectory("tokama-test-");
        var root = folder.FullName;
        var expected = _unwritable;
        try
        {
            switch (fault)
            {
                case "read-only":
                    File.SetUnixFileMode(root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                    break;
                case "a file":
                    root = Path.Combine(root, "file");
                    await File.WriteAllTextAsync(root, "", TestContext.Current.CancellationToken);
                    break;
                case "open to others":
                    Directory.CreateDirectory(Path.Combine(root, "keys"), _ownerFolder);
                    File.SetUnixFileMode(Path.Combine(root, "keys"), _ownerFolder | UnixFileMode.OtherRead);
                    expected = "The keys folder in Tokama's data folder is open to other users. Make it private: chmod 700 on "
                        + "that folder. If the disk doesn't keep such rights, as a network share or a Windows folder doesn't, use a "
                        + "Docker volume instead.";
                    break;
                default:
                    root = Path.Combine(AppContext.BaseDirectory, Path.GetFileName(root));
                    expected = "Tokama's data folder can't be inside the app's own files. Set Shared:DataFolder to another folder.";
                    break;
            }

            using var host = TestHosts.BuildDigest(db.ConnectionString, new Dictionary<string, string?> { ["Shared:DataFolder"] = root });

            var failure = await Assert.ThrowsAsync<OptionsValidationException>(
                () => host.StartAsync(TestContext.Current.CancellationToken));

            Assert.Equal(expected, failure.Message);
            Assert.Null(failure.InnerException);
            if (fault == "in the app")
            {
                Assert.False(Directory.Exists(root));
            }
        }
        finally
        {
            File.SetUnixFileMode(folder.FullName, _ownerFolder);
            folder.Delete(recursive: true);
        }
    }
}
