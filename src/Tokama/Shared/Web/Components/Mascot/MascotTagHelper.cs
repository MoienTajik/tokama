using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Tokama.Shared.Web.Components.Mascot;

/// <summary>
/// <c>&lt;tk-mascot [class="auth__mascot"] /&gt;</c>: the lizard head as an image of
/// <c>wwwroot/shared/mascot.svg</c>. The art has colours of its own that no theme changes, so it is a file, not
/// inline SVG. Moment pages only, one per screen.
/// The mascot faces right and is never mirrored: place it at the left of, or left-aligned above, the content.
/// </summary>
[HtmlTargetElement("tk-mascot", TagStructure = TagStructure.WithoutEndTag)]
public sealed class MascotTagHelper : TagHelper
{
    [HtmlAttributeName("class")]
    public string? Class { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var img = new TagBuilder("img") { TagRenderMode = TagRenderMode.SelfClosing };
        img.AddCssClass("mascot");
        if (!string.IsNullOrWhiteSpace(Class))
        {
            img.AddCssClass(Class);
        }

        img.Attributes["src"] = "/_content/Tokama/shared/mascot.svg";
        img.Attributes["alt"] = "";
        img.Attributes["width"] = "128";
        img.Attributes["height"] = "129";
        output.TagName = null;
        output.Content.SetHtmlContent(img);
    }
}
