using Microsoft.AspNetCore.DataProtection;
using Tokama.Shared.Secrets;

namespace Tokama.Tests.Infrastructure;

/// <summary>The protector of the test hosts on one database, for rows that a test writes itself.</summary>
public static class TestSecrets
{
    public static ISecretProtector For(string connectionString)
    {
        var keys = Path.Combine(TestDataFolder.For(connectionString), "keys");
        if (!OperatingSystem.IsWindows())
        {
            // As the app makes it: a host refuses a key folder that is open to others.
            Directory.CreateDirectory(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        return new SecretProtector(DataProtectionProvider.Create(new DirectoryInfo(keys), builder => builder.SetApplicationName("tokama")));
    }
}
