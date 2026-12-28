using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Tokama.Shared.Web.Components.Field;
using Tokama.Shared.Web.Components.Mascot;
using Tokama.Shared.Web.Components.Notice;

namespace Tokama.Tests.Shared.Web;

/// <summary>Direct runs of the tag helpers that build markup from parameters: what they render, not how.</summary>
public sealed class ComponentTagHelperTests
{
    private const string _warnIcon =
        "<svg aria-hidden=\"true\" class=\"icon notice__icon\" focusable=\"false\" viewBox=\"0 0 24 24\">"
        + "<path d=\"m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3\"/><path d=\"M12 9v4\"/><path d=\"M12 17h.01\"/></svg>";

    [Fact]
    public async Task Block_notice_renders_exactly_the_designed_markup()
    {
        var html = await RenderNoticeAsync(
            new NoticeTagHelper { Kind = "warn", Block = true, Title = "Check <this>" },
            "Your key <strong>expired</strong>.",
            "<button class=\"button button--sm\">Replace</button>");

        Assert.Equal(
            "<div class=\"notice notice--warn notice--block\" role=\"alert\">" + _warnIcon
            + "<div class=\"notice__body\"><p class=\"notice__title\">Check &lt;this&gt;</p>"
            + "<div class=\"notice__text\">Your key <strong>expired</strong>.</div>"
            + "<div class=\"notice__actions\"><button class=\"button button--sm\">Replace</button></div></div></div>",
            html);
    }

    [Fact]
    public async Task Inline_notice_with_a_title_throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderNoticeAsync(new NoticeTagHelper { Kind = "ok", Title = "T" }, "x", null));
    }

    [Theory]
    [InlineData("ok", "status")]
    [InlineData("info", "status")]
    [InlineData("warn", "alert")]
    [InlineData("danger", "alert")]
    public async Task Notice_role_depends_on_its_kind(string kind, string role)
    {
        var html = await RenderNoticeAsync(new NoticeTagHelper { Kind = kind }, "Saved", null);

        Assert.Contains($"class=\"notice notice--{kind}\" role=\"{role}\"", html, StringComparison.Ordinal);
        Assert.DoesNotContain("notice__title", html, StringComparison.Ordinal);
        Assert.DoesNotContain("notice__actions", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Notice_with_an_unknown_kind_throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderNoticeAsync(new NoticeTagHelper { Kind = "none" }, "x", null));
    }

    [Fact]
    public void Field_error_replaces_the_help_and_carries_an_icon()
    {
        var html = Render(new FieldTagHelper { Label = "Feed", For = "feed", Help = "An RSS address.", Error = "Not a feed." });

        Assert.DoesNotContain("field__help", html, StringComparison.Ordinal);
        Assert.DoesNotContain("An RSS address.", html, StringComparison.Ordinal);
        Assert.Contains("id=\"feed-error\"", html, StringComparison.Ordinal);
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
        Assert.Contains("class=\"icon field__icon\"", html, StringComparison.Ordinal);
        Assert.Contains("<span>Not a feed.</span>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Field_without_an_error_shows_the_help()
    {
        var html = Render(new FieldTagHelper { Label = "Feed", For = "feed", Help = "An RSS address." });

        Assert.Contains("<p class=\"field__help\" id=\"feed-help\">An RSS address.</p>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("field__error", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "class=\"mascot\"")]
    [InlineData("auth__mascot", "class=\"mascot auth__mascot\"")]
    public void Mascot_is_an_image_of_the_svg_file_with_the_callers_class(string? cls, string expected)
    {
        var html = Render(new MascotTagHelper { Class = cls });

        Assert.Contains(expected, html, StringComparison.Ordinal);
        Assert.Contains("src=\"/_content/Tokama/shared/mascot.svg\"", html, StringComparison.Ordinal);
        Assert.Contains("alt=\"\"", html, StringComparison.Ordinal);
    }

    private static string Render(TagHelper helper)
    {
        var context = new TagHelperContext([], new Dictionary<object, object>(), "id");
        var output = new TagHelperOutput(
            "tk-field", [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));
        helper.Process(context, output);
        return Write(output);
    }

    /// <summary>Runs the notice with child content that mimics Razor: the text, and a <c>tk-notice-actions</c> child.</summary>
    private static async Task<string> RenderNoticeAsync(NoticeTagHelper helper, string text, string? actions)
    {
        var items = new Dictionary<object, object>();
        var context = new TagHelperContext([], items, "id");
        var output = new TagHelperOutput("tk-notice", [], async (_, _) =>
        {
            if (actions is not null)
            {
                var child = new TagHelperContext([], new Dictionary<object, object>(items), "child");
                var childOutput = new TagHelperOutput("tk-notice-actions", [], (_, _) =>
                    Task.FromResult<TagHelperContent>(new DefaultTagHelperContent().AppendHtml(actions)));
                await new NoticeActionsTagHelper().ProcessAsync(child, childOutput);
            }

            var content = new DefaultTagHelperContent();
            content.AppendHtml(text);
            return content;
        });
        await helper.ProcessAsync(context, output);
        return Write(output);
    }

    private static string Write(TagHelperOutput output)
    {
        using var writer = new StringWriter();
        output.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }
}
