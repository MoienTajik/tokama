namespace Tokama.Shared.Secrets;

/// <summary>
/// A stored secret can't be read: the key ring is another one, or the bytes are not what was stored. It says no more
/// than that, and carries no inner exception.
/// </summary>
public sealed class SecretUnreadableException : Exception
{
    public SecretUnreadableException()
        : base("A stored secret can't be read.")
    {
    }
}
