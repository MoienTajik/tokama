using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Tokama.Shared.Hosting;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.ErrorProbe;

/// <summary>A test-only feature: endpoints that answer a given status with no body, or throw.</summary>
public sealed class ErrorProbeFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/probe/status/{code:int}", (int code) => Results.StatusCode(code));
        endpoints.MapGet("/probe/status-open/{code:int}", (int code) => Results.StatusCode(code)).AllowAnonymous();
        endpoints.MapGet("/probe/fail", IResult () => throw new InvalidOperationException("secret-detail"));
        endpoints.MapGet("/api/probe/too-large", IResult () => throw new BadHttpRequestException("secret-detail", 413));
        endpoints.MapGet("/api/probe/header-then-fail", IResult (HttpResponse response) =>
        {
            response.Headers["X-Probe"] = "set-before-the-failure";
            response.Cookies.Append("probe", "set-before-the-failure");
            throw new InvalidOperationException("secret-detail");
        });
        endpoints.MapGet("/api/probe/fail", IResult () => throw new InvalidOperationException("secret-detail"));
    }
}
