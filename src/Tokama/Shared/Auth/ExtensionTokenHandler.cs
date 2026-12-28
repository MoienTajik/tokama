using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Tokama.Shared.Auth;

/// <summary>
/// <c>Authorization: Bearer &lt;token&gt;</c>. The principal is signed in and has no claim. Without a known token there
/// is no result, so the challenge answers 401. It never redirects.
/// </summary>
internal sealed class ExtensionTokenHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IExtensionTokenCheck check)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private const string _prefix = "Bearer ";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(_prefix, StringComparison.OrdinalIgnoreCase)
            || !await check.IsValidAsync(header[_prefix.Length..], Context.RequestAborted))
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }
}
