using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Tokama.Shared.Web.Components.Icon;

/// <summary>
/// <c>&lt;tk-icon name="check" class="button__icon" /&gt;</c>: an inline SVG that takes the text colour. The optional
/// <c>class</c> is added to the SVG (a size such as <c>icon--sm</c>, or the element class of the component that holds it).
/// An unknown name throws.
/// </summary>
[HtmlTargetElement("tk-icon", Attributes = "name", TagStructure = TagStructure.WithoutEndTag)]
public sealed class IconTagHelper : TagHelper
{
    public string Name { get; set; } = "";

    [HtmlAttributeName("class")]
    public string? Class { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        output.TagName = null;
        output.Content.SetHtmlContent(Icons.Svg(Name, string.IsNullOrWhiteSpace(Class) ? null : Class));
    }
}
