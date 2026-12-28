using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Field;

/// <summary>
/// <c>&lt;tk-field label="…" for="id" help="…" error="…"&gt;&lt;input class="field__control" …&gt;&lt;/tk-field&gt;</c>.
/// An error replaces the help. An error that needs markup, such as a link, is <c>error-content</c>. The page author puts <c>aria-describedby</c> (<c>{for}-help</c> or <c>{for}-error</c>)
/// and <c>aria-invalid</c> on the input.
/// </summary>
[HtmlTargetElement("tk-field")]
public sealed class FieldTagHelper : TagHelper
{
    public string Label { get; set; } = "";

    [HtmlAttributeName("for")]
    public string For { get; set; } = "";

    public string? Help { get; set; }

    /// <summary>
    /// The field's message. A page that a POST draws again with an error shows it: the first control with
    /// <c>aria-invalid="true"</c> has <c>autofocus</c>, which the page author writes on the control. When the error is a
    /// notice and no control is marked, the notice stands in a wrapper with <c>tabindex="-1" autofocus</c>. Exactly one
    /// element of the page has <c>autofocus</c>. When the error belongs to a group of controls, the group's
    /// <c>fieldset</c> takes the focus, with <c>tabindex="-1"</c>. Such a form posts to an address without a <c>#fragment</c>: Chromium
    /// ignores <c>autofocus</c> on an address that has one.
    /// </summary>
    public string? Error { get; set; }

    public IHtmlContent? ErrorContent { get; set; }

    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (string.IsNullOrEmpty(Label) || string.IsNullOrEmpty(For))
        {
            throw new InvalidOperationException("<tk-field> needs a label and a for attribute.");
        }

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", "field");

        var label = new TagBuilder("label");
        label.AddCssClass("field__label");
        label.Attributes["for"] = For;
        label.InnerHtml.Append(Label);
        output.PreContent.AppendHtml(label);

        if (ErrorContent is not null || !string.IsNullOrEmpty(Error))
        {
            var error = new TagBuilder("p");
            error.AddCssClass("field__error");
            error.Attributes["id"] = $"{For}-error";
            error.Attributes["role"] = "alert";
            error.InnerHtml.AppendHtml(Icons.Svg("circle-x", "field__icon"));
            var message = new TagBuilder("span");
            if (ErrorContent is not null)
            {
                message.InnerHtml.AppendHtml(ErrorContent);
            }
            else
            {
                message.InnerHtml.Append(Error!);
            }

            error.InnerHtml.AppendHtml(message);
            output.PostContent.AppendHtml(error);
        }
        else if (!string.IsNullOrEmpty(Help))
        {
            var help = new TagBuilder("p");
            help.AddCssClass("field__help");
            help.Attributes["id"] = $"{For}-help";
            help.InnerHtml.Append(Help);
            output.PostContent.AppendHtml(help);
        }
    }
}
