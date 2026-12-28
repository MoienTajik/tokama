using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Tokama.Shared.Auth;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.Probe;

/// <summary>A test-only feature: one endpoint that needs a user, and one worker for each of two roles.</summary>
public sealed class ProbeFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        context.AddWorker<ProbeWorker>();
        // B before A: registration order differs from alphabetical order.
        context.AddSlot<ProbeSlotBViewComponent>(PageSlots.LayoutBanner);
        context.AddSlot<ProbeSlotAViewComponent>(PageSlots.LayoutBanner);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/probe/whoami", (ICurrentUser user) => user.UserId);
        endpoints.MapPost("/probe/throw", () => { throw new InvalidOperationException("probe failure"); });
        endpoints.MapGet("/probe/form", (HttpContext context, IAntiforgery antiforgery) =>
        {
            var tokens = antiforgery.GetAndStoreTokens(context);
            return Results.Content(
                $"<form method=\"post\"><input type=\"hidden\" name=\"{tokens.FormFieldName}\" value=\"{tokens.RequestToken}\"></form>",
                "text/html");
        });
        endpoints.MapGet("/probe/cacheable", (HttpResponse response) =>
        {
            response.Headers.CacheControl = "public, max-age=60";
            return "cacheable";
        });
        endpoints.MapGet("/probe/cacheable-not-found", (HttpResponse response) =>
        {
            response.Headers.CacheControl = "public, max-age=60";
            return Results.NotFound();
        });

        // Under /api: an anonymous caller gets 401, as in a real feature.
        endpoints.MapGet("/api/probe/me", (ICurrentUser user) => user.UserId);
        endpoints.MapPost("/api/probe/post", () => "posted").RequireAntiforgery();
    }
}

public sealed class ProbeWorker : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.CompletedTask;
}

public sealed class ProbeSlotBViewComponent : ViewComponent
{
    public IViewComponentResult Invoke() => Content("probe-slot-b");
}

public sealed class ProbeSlotAViewComponent : ViewComponent
{
    public IViewComponentResult Invoke() => Content("probe-slot-a");
}

/// <summary>Not registered by <see cref="ProbeFeature"/>; tests register it to prove a failing component is skipped.</summary>
public sealed class ProbeSlotThrowsViewComponent : ViewComponent
{
    public IViewComponentResult Invoke() => Content(Fail());

    private static string Fail() => throw new InvalidOperationException("probe slot failure");
}
