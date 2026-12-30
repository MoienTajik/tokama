using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Nav;

/// <summary>
/// <c>&lt;tk-nav-notice /&gt;</c>: the version or the update button again, for the top bar of a phone, where the navigation
/// is the tab bar. <c>nav.css</c> shows exactly one of the two copies at every width. Renders nothing without a notice.
/// </summary>
[HtmlTargetElement("tk-nav-notice", TagStructure = TagStructure.WithoutEndTag)]
public sealed class NavNoticeTagHelper(IEnumerable<INavNotice> notices) : TagHelper
{
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var http = ViewContext.HttpContext;
        if (http.User.Identity?.IsAuthenticated != true || await FirstAsync(notices, http.RequestAborted) is not { } notice)
        {
            output.SuppressOutput();
            return;
        }

        var link = Link(notice);
        link.AddCssClass(notice.IsNewer ? "nav__update--bar" : "nav__version--bar");
        output.TagName = null;
        output.Content.AppendHtml(link);
    }

    internal static async Task<NavNotice?> FirstAsync(IEnumerable<INavNotice> notices, CancellationToken ct)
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

    /// <summary>The update button for a newer version, else the running version in small text.</summary>
    internal static TagBuilder Link(NavNotice notice) => notice.IsNewer ? Button(notice) : Version(notice);

    private static TagBuilder Version(NavNotice notice)
    {
        var link = new TagBuilder("a");
        link.AddCssClass("nav__version");
        link.Attributes["href"] = notice.Href;
        link.Attributes["aria-label"] = $"Tokama {notice.Version}, about";
        link.InnerHtml.Append(notice.Version);
        return link;
    }

    private static TagBuilder Button(NavNotice notice)
    {
        var button = new TagBuilder("a");
        button.AddCssClass("chip nav__update");
        button.Attributes["href"] = notice.Href;
        // Where only "Update" fits (nav.css), the label keeps the version for a screen reader.
        button.Attributes["aria-label"] = $"Update to {notice.Version}";
        button.InnerHtml.AppendHtml(Icons.Svg("arrow-up", "icon--sm"));
        var version = new TagBuilder("span");
        version.AddCssClass("nav__update-version");
        version.InnerHtml.Append($" to {notice.Version}");
        // One element around both parts: the chip is a flex box and would put its gap between the words.
        var words = new TagBuilder("span");
        words.InnerHtml.Append("Update").AppendHtml(version);
        button.InnerHtml.AppendHtml(words);
        return button;
    }
}
