using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Hosting;

// The namespace's last segment is the feature name (see FeatureContext.Name).
namespace Tokama.Tests.ShellFlagProbe;

/// <summary>
/// A test-only feature that sets one shell flag (<c>ShellFlags</c>) on every Razor page, so a test can render a
/// real page, such as <c>/settings/notifications</c>, as a moment page or as signed out.
/// </summary>
public sealed class ShellFlagProbeFeature(string flag) : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.Services.Configure<MvcOptions>(o => o.Filters.Add(new ShellFlagFilter(flag)));
    }
}

internal sealed class ShellFlagFilter(string flag) : IPageFilter
{
    public void OnPageHandlerSelected(PageHandlerSelectedContext context)
    {
    }

    public void OnPageHandlerExecuting(PageHandlerExecutingContext context) =>
        ((PageModel)context.HandlerInstance).ViewData[flag] = true;

    public void OnPageHandlerExecuted(PageHandlerExecutedContext context)
    {
    }
}
