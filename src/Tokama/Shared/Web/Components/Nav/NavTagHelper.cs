using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Auth;
using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Nav;

/// <summary>
/// <c>&lt;tk-nav area="Main" /&gt;</c>: the links features registered for that area.
/// <list type="bullet">
/// <item><c>Main</c>: <c>&lt;nav class="nav"&gt;</c> with the Main links, then the Settings link (the first link of
/// the Settings area; current when any Settings link is). The nav also renders when this is its only link.</item>
/// <item><c>Settings</c>: <c>&lt;nav class="subnav"&gt;</c>, the settings menu. A link with an <see cref="INavFlag"/> shows
/// the amber dot (<c>subnav__flag</c>) when the flag is raised; only a signed-in request asks.</item>
/// </list>
/// With an <see cref="INavNotice"/> for the signed-in user, <c>Main</c> shows a chip before the Settings link and a dot
/// on it, and <c>Settings</c> the version beside the link to the notice's page.
/// Renders nothing when there is nothing to show.
/// </summary>
[HtmlTargetElement("tk-nav", Attributes = "area", TagStructure = TagStructure.WithoutEndTag)]
public sealed class NavTagHelper(NavLinks links, IEnumerable<INavNotice> notices) : TagHelper
{
    public NavArea Area { get; set; }

    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var path = ViewContext.HttpContext.Request.Path.Value ?? "/";
        var shown = links.For(Area);
        var settings = Area == NavArea.Main ? links.For(NavArea.Settings) : [];
        if (shown.Count + settings.Count == 0)
        {
            output.SuppressOutput();
            return;
        }

        var (block, label) = Area == NavArea.Main ? ("nav", "Main") : ("subnav", "Settings");
        output.TagName = "nav";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", block);
        output.Attributes.SetAttribute("aria-label", label);

        var services = ViewContext.HttpContext.RequestServices;
        var ct = ViewContext.HttpContext.RequestAborted;
        var user = services.GetRequiredService<ICurrentUser>();
        var notice = user.IsAuthenticated ? await NoticeAsync(ct) : null;
        foreach (var link in shown)
        {
            var raised = false;
            if (link.Flag is not null && user.IsAuthenticated)
            {
                var flag = (INavFlag)services.GetRequiredService(link.Flag);
                raised = await flag.IsRaisedAsync(ct);
            }

            var anchor = Anchor(link, path, block, raised: raised);
            if (Area == NavArea.Settings && link.Href == notice?.Href)
            {
                anchor.InnerHtml.AppendHtml(Span("chip chip--ok subnav__count", notice.Version));
            }

            output.Content.AppendHtml(anchor);
        }

        if (settings.Count > 0)
        {
            var current = settings.Any(l => NavLinks.IsCurrent(path, l.Href));
            var entry = new NavLink("Settings", settings[0].Href, 0, NavArea.Main, "settings");
            var end = Anchor(entry, path, block, end: true, current: current);
            if (notice is not null)
            {
                var chip = new TagBuilder("a");
                chip.AddCssClass("chip chip--ok nav__update");
                chip.Attributes["href"] = notice.Href;
                // Just above the phone width only "Update" fits (nav.css); the label keeps the version for a screen reader.
                chip.Attributes["aria-label"] = $"Update: {notice.Version}";
                // One element around both parts: the chip is a flex box and would put its gap before the colon.
                var words = new TagBuilder("span");
                words.InnerHtml.Append("Update").AppendHtml(Span("nav__update-version", $": {notice.Version}"));
                chip.InnerHtml.AppendHtml(words);
                output.Content.AppendHtml(chip);

                var dot = Span("nav__dot", "");
                dot.Attributes["aria-hidden"] = "true";
                end.InnerHtml.AppendHtml(dot);
                end.InnerHtml.AppendHtml(Span("u-visually-hidden", ", an update is ready"));
            }

            output.Content.AppendHtml(end);
        }
    }

    private async Task<NavNotice?> NoticeAsync(CancellationToken ct)
    {
        foreach (var source in notices)
        {
            if (await source.CurrentAsync(ct) is { } notice)
            {
                return notice;
            }
        }

        return null;
    }

    private static TagBuilder Span(string cssClass, string text)
    {
        var span = new TagBuilder("span");
        span.AddCssClass(cssClass);
        span.InnerHtml.Append(text);
        return span;
    }

    private static TagBuilder Anchor(NavLink link, string path, string block, bool end = false, bool? current = null, bool raised = false)
    {
        var anchor = new TagBuilder("a");
        anchor.AddCssClass($"{block}__link");
        if (end)
        {
            anchor.AddCssClass($"{block}__link--end");
        }

        anchor.Attributes["href"] = link.Href;
        if (current ?? NavLinks.IsCurrent(path, link.Href))
        {
            anchor.Attributes["aria-current"] = "page";
        }

        anchor.InnerHtml.AppendHtml(Icons.Svg(link.Icon!, $"{block}__icon"));
        var span = new TagBuilder("span");
        span.InnerHtml.Append(link.Label);
        anchor.InnerHtml.AppendHtml(span);
        if (raised)
        {
            var hidden = new TagBuilder("span");
            hidden.AddCssClass("u-visually-hidden");
            hidden.InnerHtml.Append("needs attention");
            var dot = new TagBuilder("span");
            dot.AddCssClass($"{block}__flag");
            dot.InnerHtml.AppendHtml(hidden);
            anchor.InnerHtml.AppendHtml(dot);
        }

        return anchor;
    }
}
