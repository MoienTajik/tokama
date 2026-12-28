using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Features.Auth;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// Signs a request in from the header <c>X-Test-Signed-In: 1</c> with the same claims as production and the stamp of the
/// template database. Without the header the request stays anonymous.
/// </summary>
public sealed class TestAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";
    public const string HeaderName = "X-Test-Signed-In";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.ContainsKey(HeaderName))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var ticket = new AuthenticationTicket(SessionClaims.Create(TestAccount.Stamp), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
