using Microsoft.Extensions.Logging;

namespace Tokama.Features.Auth;

/// <summary>Never logged: a password, its hash or its length, cookie values and the posted form.</summary>
internal static partial class AuthLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} signed in")]
    public static partial void SignedIn(ILogger logger, long userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Setup done for user {UserId}")]
    public static partial void SetUp(ILogger logger, long userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A sign-in with a wrong password was refused")]
    public static partial void PasswordRefused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "All sessions of user {UserId} ended")]
    public static partial void SessionsRevoked(ILogger logger, long userId);

    [LoggerMessage(Level = LogLevel.Information, Message = "User {UserId} changed the password")]
    public static partial void PasswordChanged(ILogger logger, long userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A password change with a wrong current password was refused")]
    public static partial void PasswordChangeRefused(ILogger logger);
}
