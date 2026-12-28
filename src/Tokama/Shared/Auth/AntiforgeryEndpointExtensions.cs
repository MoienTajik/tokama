using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Tokama.Shared.Auth;

public static class AntiforgeryEndpointExtensions
{
    /// <summary>
    /// Validates the antiforgery token before a minimal endpoint runs and answers 400 when it is missing or wrong.
    /// The metadata of <c>RequireAntiforgeryTokenAttribute</c> is added too, but metadata alone validates nothing.
    /// </summary>
    public static RouteHandlerBuilder RequireAntiforgery(this RouteHandlerBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.WithMetadata(new RequireAntiforgeryTokenAttribute());
        return builder.AddEndpointFilter(async (context, next) =>
        {
            // The antiforgery middleware validates an endpoint that carries the metadata above and records the result;
            // reading the form again after a failure would throw. Without the middleware's result, validate here.
            if (context.HttpContext.Features.Get<IAntiforgeryValidationFeature>() is { } validated)
            {
                return validated.IsValid ? await next(context) : Results.BadRequest();
            }

            // A defence that is never reached while UseAntiforgery runs first; it keeps a host without that middleware safe.
            try
            {
                await context.HttpContext.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context.HttpContext);
            }
            catch (AntiforgeryValidationException)
            {
                return Results.BadRequest();
            }

            return await next(context);
        });
    }
}
