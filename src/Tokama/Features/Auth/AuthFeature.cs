using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Auth;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Auth;

/// <summary>
/// Setup, sign-in with the one password, sessions and sign-out everywhere. Auth is the only writer of
/// <c>account</c>, <c>users</c> and (until a Profiles slice exists) <c>profiles</c>. No ASP.NET Core Identity tables.
/// </summary>
public sealed class AuthFeature : IFeature
{
    private static readonly TimeSpan _sessionLife = TimeSpan.FromDays(30);

    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.AddNavLink("Account", "/settings/account", 50, NavArea.Settings, "user");

        var services = context.Services;

        // The clock comes from DI, so tests can move it.
        services.AddOptions<CookieAuthenticationOptions>(AuthSchemes.Cookie)
            .Configure<TimeProvider>((options, clock) =>
            {
                options.TimeProvider = clock;
                options.ExpireTimeSpan = _sessionLife;
                options.SlidingExpiration = true;

                // Set on the existing Events object: a new one would drop the 401/403 events of Shared.
                options.Events.OnValidatePrincipal = async validate =>
                {
                    try
                    {
                        await validate.HttpContext.RequestServices.GetRequiredService<SessionValidator>().ValidateAsync(validate);
                    }
                    // A cancellation that is not the reader closing the connection is a failure like any other.
                    catch (Exception failure) when (failure is not OperationCanceledException || !validate.HttpContext.RequestAborted.IsCancellationRequested)
                    {
                        // Nobody is signed in for this request. The cookie stays: the session itself may be fine.
                        validate.RejectPrincipal();
                        SessionCheck.Fail(validate.HttpContext, failure);
                    }
                };
            });

        services.AddScoped<SessionValidator>();
        services.AddPasswordHasher();
        services.AddSingleton<SignInTries>();
        services.AddSingleton<KnownBrowserCookie>();
        services.AddScoped<PasswordReset>();
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        AuthEndpoints.Map(endpoints);
    }
}
