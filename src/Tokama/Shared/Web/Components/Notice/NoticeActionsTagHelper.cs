using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace Tokama.Shared.Web.Components.Notice;

/// <summary>Where <see cref="NoticeActionsTagHelper"/> leaves its content for the parent notice.</summary>
internal sealed class NoticeActionsHolder
{
    public IHtmlContent? Content { get; set; }
}

/// <summary>The buttons of a notice: <c>&lt;tk-notice-actions&gt;&lt;button class="button button--sm"&gt;Undo&lt;/button&gt;&lt;/tk-notice-actions&gt;</c>.</summary>
[HtmlTargetElement("tk-notice-actions", ParentTag = "tk-notice")]
public sealed class NoticeActionsTagHelper : TagHelper
{
    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(output);

        if (context.Items.TryGetValue(typeof(NoticeTagHelper), out var holder) && holder is NoticeActionsHolder target)
        {
            target.Content = await output.GetChildContentAsync();
        }

        output.SuppressOutput();
    }
}
