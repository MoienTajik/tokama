using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Tokama.Shared.Web.Components.Icon;

namespace Tokama.Shared.Web.Components.Notice;

/// <summary>
/// <c>&lt;tk-notice kind="ok" [block="true"] [title="…"]&gt;Text&lt;tk-notice-actions&gt;…&lt;/tk-notice-actions&gt;&lt;/tk-notice&gt;</c>.
/// Kinds: ok, info (role <c>status</c>), warn, danger (role <c>alert</c>). Inline by default; <c>block</c> is a banner.
/// </summary>
[HtmlTargetElement("tk-notice")]
public sealed class NoticeTagHelper : TagHelper
{
    public string Kind { get; set; } = "";

    public bool Block { get; set; }

    public string? Title { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);

        var (icon, role) = Kind switch
        {
            "ok" => ("circle-check", "status"),
            "info" => ("info", "status"),
            "warn" => ("alert-triangle", "alert"),
            "danger" => ("circle-x", "alert"),
            _ => throw new InvalidOperationException($"<tk-notice> kind must be ok, info, warn or danger, but is '{Kind}'."),
        };

        if (!Block && !string.IsNullOrEmpty(Title))
        {
            throw new InvalidOperationException("<tk-notice> title needs block=\"true\": an inline notice has no title.");
        }

        // The child <tk-notice-actions> copies its content into the holder (the same way <option> finds its <select>).
        var actions = new NoticeActionsHolder();
        context.Items[typeof(NoticeTagHelper)] = actions;
        var text = await output.GetChildContentAsync();

        output.TagName = "div";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("class", Block ? $"notice notice--{Kind} notice--block" : $"notice notice--{Kind}");
        output.Attributes.SetAttribute("role", role);
        output.Content.Clear();
        output.Content.AppendHtml(Icons.Svg(icon, "notice__icon"));

        var body = new TagBuilder("div");
        body.AddCssClass("notice__body");
        if (!string.IsNullOrEmpty(Title))
        {
            var title = new TagBuilder("p");
            title.AddCssClass("notice__title");
            title.InnerHtml.Append(Title);
            body.InnerHtml.AppendHtml(title);
        }

        var textElement = new TagBuilder("div");
        textElement.AddCssClass("notice__text");
        textElement.InnerHtml.AppendHtml(text);
        body.InnerHtml.AppendHtml(textElement);

        if (actions.Content is not null)
        {
            var actionsElement = new TagBuilder("div");
            actionsElement.AddCssClass("notice__actions");
            actionsElement.InnerHtml.AppendHtml(actions.Content);
            body.InnerHtml.AppendHtml(actionsElement);
        }

        output.Content.AppendHtml(body);
    }
}
