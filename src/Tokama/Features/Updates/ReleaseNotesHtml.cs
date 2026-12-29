using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;

namespace Tokama.Features.Updates;

/// <summary>
/// The parsed release text as elements. Every piece of the text goes in as text, which is encoded when it is written.
/// Built here and not in the view, where the view's own indentation would become part of the text.
/// </summary>
internal static class ReleaseNotesHtml
{
    public static IHtmlContent Render(string notes)
    {
        var root = Element("div", "updates__notes");
        foreach (var block in ReleaseNotes.Parse(notes))
        {
            root.InnerHtml.AppendHtml(Block(block));
        }

        return root;
    }

    private static TagBuilder Block(NotesBlock block)
    {
        switch (block)
        {
            case NotesHeading heading:
                return Filled(
                    heading.Sub ? Element("h4", "updates__notes-subtitle") : Element("h3", "updates__notes-title"),
                    heading.Content);
            case NotesList list:
                var bullets = Element("ul", "updates__notes-list");
                foreach (var item in list.Items)
                {
                    bullets.InnerHtml.AppendHtml(Filled(new TagBuilder("li"), item));
                }

                return bullets;
            case NotesCodeBlock code:
                var pre = Element("pre", "updates__notes-code");
                pre.InnerHtml.AppendHtml(Code(code.Code));
                return pre;
            default:
                return Filled(Element("p", "updates__notes-text"), ((NotesParagraph)block).Content);
        }
    }

    private static TagBuilder Filled(TagBuilder element, IReadOnlyList<NotesInline> content)
    {
        foreach (var inline in content)
        {
            switch (inline)
            {
                case NotesCode code:
                    element.InnerHtml.AppendHtml(Code(code.Code));
                    break;
                case NotesStrong strong:
                    element.InnerHtml.AppendHtml(Filled(new TagBuilder("strong"), strong.Content));
                    break;
                case NotesLink link:
                    var a = new TagBuilder("a");
                    a.Attributes["href"] = link.Address;
                    a.Attributes["rel"] = "noopener noreferrer";
                    element.InnerHtml.AppendHtml(Filled(a, link.Content));
                    break;
                default:
                    element.InnerHtml.Append(((NotesText)inline).Text);
                    break;
            }
        }

        return element;
    }

    private static TagBuilder Code(string text)
    {
        var code = new TagBuilder("code");
        code.InnerHtml.Append(text);
        return code;
    }

    private static TagBuilder Element(string tag, string name)
    {
        var element = new TagBuilder(tag);
        element.AddCssClass(name);
        return element;
    }
}
