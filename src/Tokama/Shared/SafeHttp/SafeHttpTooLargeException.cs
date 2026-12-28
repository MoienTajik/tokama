namespace Tokama.Shared.SafeHttp;

/// <summary>Thrown when a body passes the size limit. Always caught by <see cref="SafeHttpClient"/>.</summary>
public sealed class SafeHttpTooLargeException : Exception
{
    public SafeHttpTooLargeException()
    {
    }

    public SafeHttpTooLargeException(string message) : base(message)
    {
    }

    public SafeHttpTooLargeException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
