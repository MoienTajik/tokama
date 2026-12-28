namespace Tokama.Shared.Secrets;

/// <summary>Protects a secret that is stored, with the key ring in the data folder.</summary>
public interface ISecretProtector
{
    /// <param name="name">A constant of <see cref="SecretNames"/>, never a value built from input.</param>
    /// <param name="secret">The secret as text.</param>
    byte[] Protect(string name, string secret);

    /// <param name="name">The name that <paramref name="stored"/> was protected with.</param>
    /// <param name="stored">What <see cref="Protect"/> returned.</param>
    /// <exception cref="SecretUnreadableException">The bytes can't be read, for whatever reason.</exception>
    string Unprotect(string name, byte[] stored);
}
