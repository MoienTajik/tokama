namespace Tokama.Tests.Infrastructure;

/// <summary>How a test web host signs people in.</summary>
public enum TestSignIn
{
    /// <summary>The header <c>X-Test-Signed-In</c> (<see cref="TestAuthHandler"/>). The default.</summary>
    Header,

    /// <summary>
    /// The real cookie scheme and no test scheme. A test gets a session cookie for any user from
    /// <see cref="TestCookieSignIn"/>.
    /// </summary>
    Cookie,
}
