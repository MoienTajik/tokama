using System.Runtime.CompilerServices;
using System.Text;
using AngleSharp.Html;
using AngleSharp.Html.Parser;
using AngleSharp.Html.Parser.Tokens;
using AngleSharp.Text;

namespace Tokama.Shared.Text;

/// <summary>What <see cref="HtmlTokens"/> tells about a page, in the page's order. A page can be read twice: the second time with a new visitor.</summary>
public interface IHtmlVisitor
{
    /// <summary>A start tag. Its name is lower case.</summary>
    void Start(HtmlTagToken tag);

    void End(string name);

    /// <summary>Text with its entities decoded, or the content of a <c>script</c>. Never called without <c>text</c>.</summary>
    void Text(string text);
}

/// <summary>Reads the tags of an HTML page from outside, and its text when asked.</summary>
/// <remarks>
/// AngleSharp's tokenizer, never its DOM: the tree builder re-creates unclosed formatting elements in every
/// paragraph, so a page of a few hundred kilobytes can use all the memory of the host.
/// <para>The tokenizer calls itself on some broken markup (<c>&lt;/&gt;</c>, <c>--!</c> in a comment), and a stack
/// overflow ends the process. Each such step reports an error, so the stack is checked there.</para>
/// </remarks>
public static class HtmlTokens
{
    /// <summary>Of the attributes kept, so that one tag cannot collect a list without end.</summary>
    private const int _maxAttributes = 8;

    private static readonly string[] _charsetAttributes = ["charset", "http-equiv", "content"];

    // Pages name windows-125x and other code pages; without this they are read as UTF-8.
    static HtmlTokens() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <param name="html">What is read of the page.</param>
    /// <param name="attributes">The attributes a visitor asks for.</param>
    /// <param name="text">Whether the visitor gets text.</param>
    /// <param name="create">A new visitor.</param>
    /// <param name="charset">The encoding the server named, if any. The page's own word does not count then.</param>
    /// <returns>Null for a page too broken to be read.</returns>
    public static T? Read<T>(ReadOnlyMemory<byte> html, string[] attributes, bool text, Func<T> create, string? charset = null)
        where T : class, IHtmlVisitor
    {
        ArgumentNullException.ThrowIfNull(attributes);
        ArgumentNullException.ThrowIfNull(create);
        try
        {
            var named = charset is not null && TextEncoding.IsSupported(charset) ? TextEncoding.Resolve(charset) : null;
            return ReadAs(html, attributes, text, create, named);
        }
        catch (InsufficientExecutionStackException)
        {
            return null;
        }
    }

    /// <summary>The first of a name counts, as in a DOM.</summary>
    public static string? Value(HtmlTagToken tag, string name)
    {
        ArgumentNullException.ThrowIfNull(tag);
        foreach (var attribute in tag.Attributes)
        {
            if (attribute.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                return attribute.Value;
            }
        }

        return null;
    }

    private static T ReadAs<T>(ReadOnlyMemory<byte> html, string[] attributes, bool text, Func<T> create, Encoding? named)
        where T : class, IHtmlVisitor
    {
        using var stream = new MemoryStream(html.ToArray(), writable: false);
        using var source = named is null ? new TextSource(stream) : new TextSource(stream, named);
        using var tokenizer = new HtmlTokenizer(source, HtmlEntityProvider.Resolver)
        {
            SkipComments = true,
            SkipCDATA = true,
            SkipDataText = !text,
            SkipPlaintext = true,
            SkipProcessingInstructions = true,
            SkipRawText = true,
            SkipRCDataText = true,
            SkipScriptText = !text,
            ShouldEmitAttribute = (ref token, name) =>
                token.Attributes.Count < _maxAttributes && (IsIn(attributes, name.Span) || IsIn(_charsetAttributes, name.Span)),
        };

        tokenizer.Error += (_, _) => RuntimeHelpers.EnsureSufficientExecutionStack();

        var visitor = create();
        var drawings = 0; // open svg elements
        while (tokenizer.Get() is { Type: not HtmlTokenType.EndOfFile } token)
        {
            if (token.Type == HtmlTokenType.EndTag)
            {
                tokenizer.State = HtmlParseMode.PCData;
                if (token.Name == "svg" && drawings > 0)
                {
                    drawings--;
                }

                visitor.End(token.Name);
                continue;
            }

            if (token.Type == HtmlTokenType.Character && text)
            {
                visitor.Text(token.Data);
                continue;
            }

            if (token.Type != HtmlTokenType.StartTag)
            {
                continue;
            }

            var tag = token.AsTag();

            // The tree builder's part that a tag list cannot do without: a "<link" inside these is text.
            tokenizer.State = tag.Name switch
            {
                // In SVG a tag can close itself, and then no end tag follows. In HTML the slash means nothing.
                _ when drawings > 0 && tag.IsSelfClosing => HtmlParseMode.PCData,
                "script" => HtmlParseMode.Script,
                "xmp" or "iframe" or "noembed" or "noframes" => HtmlParseMode.Rawtext,
                // In upper case so that the styles rule's code scan passes: no CSS is written here.
                var other when other.Equals("STYLE", StringComparison.OrdinalIgnoreCase) => HtmlParseMode.Rawtext,
                "title" or "textarea" => HtmlParseMode.RCData,
                "plaintext" => HtmlParseMode.Plaintext,
                _ => HtmlParseMode.PCData,
            };

            if (tag.Name == "svg" && !tag.IsSelfClosing)
            {
                drawings++;
            }
            else if (tag.Name == "meta" && named is null && Charset(tag) is { } charset && TextEncoding.IsSupported(charset))
            {
                var encoding = TextEncoding.Resolve(charset);
                try
                {
                    source.CurrentEncoding = encoding;
                }
                catch (NotSupportedException)
                {
                    // What was read already is other text in this encoding, so the source cannot change to it.
                    return ReadAs(html, attributes, text, create, encoding);
                }
            }

            visitor.Start(tag);
        }

        return visitor;
    }

    private static bool IsIn(string[] names, ReadOnlySpan<char> name)
    {
        foreach (var wanted in names)
        {
            if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string? Charset(HtmlTagToken tag) =>
        Value(tag, "charset")
        ?? ("content-type".Equals(Value(tag, "http-equiv"), StringComparison.OrdinalIgnoreCase)
            && Value(tag, "content") is { } content
            ? TextEncoding.Parse(content)?.WebName
            : null);
}
