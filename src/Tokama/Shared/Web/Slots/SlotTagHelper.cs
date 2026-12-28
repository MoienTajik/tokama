using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Logging;

namespace Tokama.Shared.Web.Slots;

/// <summary>
/// <c>&lt;tk-slot name="layout.banner" /&gt;</c>: renders every view component registered for the slot, in order,
/// with no wrapper element. Renders nothing when there are none. Renders nothing on a 5xx response.
/// For a request that is not signed in, only the components registered with <c>signedOutToo</c> run: the check is here,
/// so no component's own mistake can show the owner's data on a public page.
/// A component that throws is logged and skipped.
/// </summary>
[HtmlTargetElement("tk-slot", Attributes = "name", TagStructure = TagStructure.WithoutEndTag)]
public sealed partial class SlotTagHelper(
    PageSlotRegistry registry, IViewComponentHelper components, ILogger<SlotTagHelper> logger) : TagHelper
{
    public string Name { get; set; } = "";

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        output.TagName = null;
        if (ViewContext.HttpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError)
        {
            output.SuppressOutput();
            return;
        }

        var signedIn = ViewContext.HttpContext.User.Identity?.IsAuthenticated == true;
        Type[] types = [.. registry.ComponentsFor(Name).Where(type => signedIn || registry.IsForSignedOutToo(Name, type))];
        if (types.Length == 0)
        {
            output.SuppressOutput();
            return;
        }

        ((IViewContextAware)components).Contextualize(ViewContext);
        foreach (var type in types)
        {
            try
            {
                output.Content.AppendHtml(await components.InvokeAsync(type));
            }
#pragma warning disable CA1031 // Slots are optional UI: one feature's bug must not fail other slices' pages.
            catch (Exception ex) when (ex is not OperationCanceledException)
#pragma warning restore CA1031
            {
                LogSlotComponentFailed(logger, ex, type.FullName, Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Slot component {Component} failed in slot '{Slot}'; nothing was rendered for it.")]
    private static partial void LogSlotComponentFailed(ILogger logger, Exception exception, string? component, string slot);
}
