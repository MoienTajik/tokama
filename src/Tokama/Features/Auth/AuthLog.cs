using Microsoft.Extensions.Logging;

namespace Tokama.Features.Auth;

/// <summary>Never logged: a password, its hash or its length, cookie values and the posted form.</summary>
internal static partial class AuthLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Signed in")]
    public static partial void SignedIn(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Setup done")]
    public static partial void SetUp(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A sign-in with a wrong password was refused")]
    public static partial void PasswordRefused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "All sessions ended")]
    public static partial void SessionsRevoked(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "The password was changed")]
    public static partial void PasswordChanged(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A password change with a wrong current password was refused")]
    public static partial void PasswordChangeRefused(ILogger logger);
}
