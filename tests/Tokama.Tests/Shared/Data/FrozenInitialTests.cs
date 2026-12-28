using System.Security.Cryptography;
using System.Text;

namespace Tokama.Tests.Shared.Data;

/// <summary>
/// The first migration is frozen: somebody's database was made by it. A migration that already ran is not run again, so
/// a change to it reaches no existing database. A change of the schema is a new migration.
/// </summary>
public sealed class FrozenInitialTests
{
    // The model snapshot is not here: every new migration rewrites it.
    [Theory]
    [InlineData("_Initial.cs", "0559520eb8e2d2022cb82695223a8ccab1d4cc70209af86c38d785236e49486c")]
    [InlineData("_Initial.Designer.cs", "d4b99b1411e324f4846fb78ab5946948b54a235a51e7e67a750cc2c324d275ff")]
    public void The_first_migration_is_as_it_was_released(string ending, string hash)
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Tokama.sln")))
        {
            folder = folder.Parent;
        }

        var file = Assert.Single(
            Directory.GetFiles(Path.Combine(folder!.FullName, "src", "Tokama", "Shared", "Data", "Migrations")),
            path => path.EndsWith(ending, StringComparison.Ordinal));
        var text = File.ReadAllText(file).ReplaceLineEndings("\n");

        Assert.True(
            hash == Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text))),
            $"{Path.GetFileName(file)} is frozen. Put it back as it was and add a migration.");
    }
}
