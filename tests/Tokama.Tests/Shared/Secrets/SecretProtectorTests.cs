using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Secrets;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Secrets;

public sealed class SecretProtectorTests(TestDb db) : IClassFixture<TestDb>
{
    private const string _secret = "sk-test-" + "Qm4vJ8-0123456789-Zt7wXc2p";

    [Fact]
    public async Task A_stored_secret_is_read_by_another_host_on_the_same_folder_and_does_not_show_in_the_bytes()
    {
        await using var first = new TokamaWebFactory(db.ConnectionString);
        var stored = Protector(first).Protect(SecretNames.ApiKey, _secret);
        await using var second = new TokamaWebFactory(db.ConnectionString);

        Assert.Equal(_secret, Protector(first).Unprotect(SecretNames.ApiKey, stored));
        Assert.Equal(_secret, Protector(second).Unprotect(SecretNames.ApiKey, stored));
        var bytes = Encoding.Latin1.GetString(stored);
        Assert.DoesNotContain(_secret, bytes, StringComparison.Ordinal);
        Assert.DoesNotContain(_secret[..6], bytes, StringComparison.Ordinal);
        Assert.DoesNotContain(_secret[^6..], bytes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whatever_makes_the_bytes_unreadable_gives_the_same_exception()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        var protector = Protector(factory);
        var stored = protector.Protect(SecretNames.ApiKey, _secret);
        var folder = Directory.CreateTempSubdirectory("tokama-test-");
        try
        {
            await using var lostKeys = new TokamaWebFactory(
                db.ConnectionString, new Dictionary<string, string?> { ["Shared:DataFolder"] = folder.FullName });

            // The header, the key id, the middle and the authentication tag.
            foreach (var at in new[] { 0, 5, stored.Length / 2, stored.Length - 1 })
            {
                var changed = (byte[])stored.Clone();
                changed[at] ^= 1;
                AssertUnreadable(() => protector.Unprotect(SecretNames.ApiKey, changed));
            }

            AssertUnreadable(() => protector.Unprotect(SecretNames.ApiKey, stored[..^1]));
            AssertUnreadable(() => protector.Unprotect(SecretNames.ApiKey, stored[..10]));
            AssertUnreadable(() => protector.Unprotect(SecretNames.ApiKey, []));
            AssertUnreadable(() => protector.Unprotect(SecretNames.MailPassword, stored));
            AssertUnreadable(() => Protector(lostKeys).Unprotect(SecretNames.ApiKey, stored));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static ISecretProtector Protector(TokamaWebFactory factory) => factory.Services.GetRequiredService<ISecretProtector>();

    private static void AssertUnreadable(Func<string> read)
    {
        var failure = Assert.Throws<SecretUnreadableException>(read);
        Assert.Equal("A stored secret can't be read.", failure.Message);
        Assert.Null(failure.InnerException);
    }
}
