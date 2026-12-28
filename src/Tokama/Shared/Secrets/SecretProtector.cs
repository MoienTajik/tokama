using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace Tokama.Shared.Secrets;

/// <summary><see cref="ISecretProtector"/> over Data Protection. It logs nothing.</summary>
internal sealed class SecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    public byte[] Protect(string name, string secret) => For(name).Protect(Encoding.UTF8.GetBytes(secret));

    public string Unprotect(string name, byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var protector = For(name);
        try
        {
            return Encoding.UTF8.GetString(protector.Unprotect(stored));
        }
        catch (CryptographicException)
        {
            throw new SecretUnreadableException();
        }
    }

    private IDataProtector For(string name) => provider.CreateProtector("Tokama.Secrets.v1", name);
}
