namespace Tokama.Shared.SafeHttp;

/// <summary>Thrown at connect time when no resolved address is allowed. Always caught by <see cref="SafeHttpClient"/>.</summary>
public sealed class SafeHttpBlockedException : Exception
{
    public SafeHttpBlockedException()
    {
    }

    public SafeHttpBlockedException(string message) : base(message)
    {
    }

    public SafeHttpBlockedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
