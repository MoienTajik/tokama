using System.Text;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Favicon;

/// <summary>
/// <c>&lt;tk-favicon src="@address" name="@name" size="lg" /&gt;</c>: a site's icon on a small tile. Without an address,
/// the first letter or digit of the name, or the <c>rss</c> icon. Both are decoration: the name stands next to it.
/// </summary>
[HtmlTargetElement("tk-favicon", Attributes = "name", TagStructure = TagStructure.WithoutEndTag)]
public sealed class FaviconTagHelper : TagHelper
{
    /// <summary>Null or empty when there is no stored icon: Razor hands a null expression to a string attribute as "".</summary>
    public string? Src { get; set; }

    public string Name { get; set; } = "";

    /// <summary><c>lg</c> for the 20 px tile; without it 16 px.</summary>
    public string? Size { get; set; }

    [HtmlAttributeName("class")]
    public string? Class { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);

        var large = Size == "lg";
        var letterTile = string.IsNullOrEmpty(Src);
        var tile = new TagBuilder(letterTile ? "span" : "img");
        if (!string.IsNullOrWhiteSpace(Class))
        {
            tile.AddCssClass(Class);
        }

        if (large)
        {
            tile.AddCssClass("favicon--lg");
        }

        if (letterTile)
        {
            tile.AddCssClass("favicon--letter");
            tile.Attributes["aria-hidden"] = "true";
            if (Letter(Name) is { } letter)
            {
                tile.InnerHtml.Append(letter);
            }
            else
            {
                tile.InnerHtml.AppendHtml(Icons.Svg("rss", "favicon__icon"));
            }
        }
        else
        {
            var side = large ? "20" : "16";
            tile.TagRenderMode = TagRenderMode.SelfClosing;
            tile.Attributes["src"] = Src;
            tile.Attributes["width"] = side;
            tile.Attributes["height"] = side;
            tile.Attributes["alt"] = "";
            tile.Attributes["loading"] = "lazy";
            tile.Attributes["decoding"] = "async";
        }

        tile.AddCssClass("favicon");
        output.TagName = null;
        output.Content.SetHtmlContent(tile);
    }

    // The name is site text. By Rune, so that a letter outside the first plane stays whole.
    private static string? Letter(string? name)
    {
        foreach (var rune in (name ?? "").EnumerateRunes())
        {
            if (Rune.IsLetterOrDigit(rune))
            {
                return Rune.ToUpperInvariant(rune).ToString();
            }
        }

        return null;
    }
}
