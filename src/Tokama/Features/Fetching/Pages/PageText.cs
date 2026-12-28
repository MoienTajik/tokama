using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser.Tokens;
using Tokama.Shared.Text;

namespace Tokama.Features.Fetching.Pages;

/// <param name="Text">The main text, cleaned like <c>items.text</c>. Empty when the page has none or is too broken.</param>
/// <param name="Paywalled">The page says that it is not free to read.</param>
internal sealed record PageContent(string Text, bool Paywalled);

/// <summary>
/// The main text of an article page: the paragraphs of its longest <c>article</c>, else of <c>main</c>, else of the page.
/// One pass, no tree, and what is kept does not grow with the page.
/// </summary>
internal static partial class PageText
{
    public const int MaxChars = 3_000; // as much as a digest reads of an item

    private const int _readBytes = 2 * 1024 * 1024;

    private static readonly string[] _attributes = ["type"];

    public static PageContent Read(ReadOnlyMemory<byte> body, string? contentType)
    {
        var charset = MediaTypeHeaderValue.TryParse(contentType, out var type) ? type.CharSet?.Trim('"') : null;
        var page = HtmlTokens.Read(body[..Math.Min(body.Length, _readBytes)], _attributes, text: true, () => new Visitor(), charset);
        return page is null
            ? new("", false)
            : new(DbText.Clean(HtmlText.CleanText(page.Main(), MaxChars)) ?? "", page.Paywalled);
    }

    [GeneratedRegex("\"isAccessibleForFree\"\\s*:\\s*\"?false", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotFree();

    private sealed class Visitor : IHtmlVisitor
    {
        private readonly Part _body = new();
        private readonly Part _main = new();
        private Part _article = new(); // the open one
        private Part _longest = new();
        private int _articles;
        private int _mains;
        private string? _skipped; // the element whose whole content is left out
        private int _skippedDepth;
        private bool _inText;
        private bool _inScript;
        private bool _jsonLd;

        public bool Paywalled { get; private set; }

        public string Main()
        {
            Close();
            return (_longest.Length > 0 ? _longest : _main.Length > 0 ? _main : _body).ToString();
        }

        public void Start(HtmlTagToken tag)
        {
            var name = tag.Name;
            _inScript = _jsonLd = false; // no tag comes out of a script, so an open one has ended (in a drawing without an end tag)
            if (name == "script")
            {
                // Looked at also inside a part that is left out: a paywall mark can stand in a footer.
                _jsonLd = "application/ld+json".Equals(HtmlTokens.Value(tag, "type")?.Trim(), StringComparison.OrdinalIgnoreCase);
                _inScript = true;
                return;
            }

            if (_skipped is not null)
            {
                // A drawing that closes itself has no end tag to count.
                _skippedDepth += name == _skipped && !(name == "svg" && tag.IsSelfClosing) ? 1 : 0;
                return;
            }

            switch (name)
            {
                case "svg" when tag.IsSelfClosing:
                    break;
                case "noscript" or "template" or "svg" or "iframe" or "nav" or "footer" or "aside" or "form" or "button" or "select" or "dialog":
                case "header" when _articles == 0 && _mains == 0:
                    Skip(name);
                    break;
                case "article":
                    _inText = false;
                    _articles++;
                    break;
                case "main":
                    _inText = false;
                    _mains++;
                    break;
                case "p" or "li" or "blockquote" or "pre":
                    Add(" ");
                    _inText = true;
                    break;
                case "br":
                    Add(" ");
                    break;
                default:
                    _inText &= !IsBlock(name);
                    break;
            }
        }

        public void End(string name)
        {
            _inScript = _jsonLd = false;
            if (_skipped is not null)
            {
                if (name == _skipped && --_skippedDepth == 0)
                {
                    _skipped = null;
                }

                return;
            }

            switch (name)
            {
                case "article" when _articles > 0:
                    _inText = false;
                    if (--_articles == 0)
                    {
                        Close();
                    }

                    break;
                case "main" when _mains > 0:
                    _inText = false;
                    _mains--;
                    break;
                case "p" or "li" or "blockquote" or "pre":
                    _inText = false;
                    break;
                default:
                    _inText &= !IsBlock(name);
                    break;
            }
        }

        public void Text(string text)
        {
            if (_jsonLd)
            {
                Paywalled |= NotFree().IsMatch(text);
            }
            else if (!_inScript && _skipped is null && _inText)
            {
                Add(text);
            }
        }

        private static bool IsBlock(string name) => name is "div" or "section" or "ul" or "ol" or "dl" or "dt" or "dd" or "table" or "tr"
            or "td" or "th" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "figure" or "figcaption" or "hr" or "address" or "details"
            or "summary" or "fieldset" or "header" or "body";

        private void Skip(string name)
        {
            // These stand inside a line, and the paragraph goes on after them. The others end it.
            _inText &= name is "svg" or "button" or "select" or "iframe" or "noscript" or "template";
            _skipped = name;
            _skippedDepth = 1;
        }

        private void Add(string text)
        {
            _body.Add(text);
            if (_mains > 0)
            {
                _main.Add(text);
            }

            if (_articles > 0)
            {
                _article.Add(text);
            }
        }

        private void Close()
        {
            if (_article.Length > _longest.Length)
            {
                _longest = _article;
            }

            _article = new Part();
        }
    }

    /// <summary>The start of a text, and the length of all of it.</summary>
    private sealed class Part
    {
        private const int _kept = 20_000;

        private readonly StringBuilder _text = new();

        public long Length { get; private set; }

        public void Add(string text)
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                Length += text.Length;
            }

            if (_text.Length < _kept)
            {
                _text.Append(text, 0, Math.Min(text.Length, _kept - _text.Length));
            }
        }

        public override string ToString() => _text.ToString();
    }
}
