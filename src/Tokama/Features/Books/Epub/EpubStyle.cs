namespace Tokama.Features.Books.Epub;

/// <summary>
/// The e-book's stylesheet. It is no style of the website, so it is not in <c>Styles/</c>, where it would join the site's
/// bundle.
/// </summary>
internal static class EpubStyle
{
    public static byte[] Css { get; } =
        """
        /* Tokama weekly book. No colour, no body font, size, line height or page margin:
           the reader's own settings apply, and every rule holds on e-ink and in a dark page. */
        h1 { font-family: sans-serif; font-size: 1.5em; line-height: 1.2; margin: 0.3em 0 1em; text-align: left; page-break-after: avoid; }
        h2 { font-family: sans-serif; font-size: 1em; margin: 0 0 0.6em; page-break-after: avoid; }
        p { margin: 0 0 0.9em; text-align: left; }
        .k { font-family: sans-serif; font-size: 0.75em; font-weight: bold; letter-spacing: 0.06em; text-transform: uppercase; margin: 2em 0 0; page-break-after: avoid; }
        .lead { font-size: 1.1em; }
        .m, .from { font-family: sans-serif; font-size: 0.8em; }
        sup { line-height: 0; font-size: 0.75em; }
        sup a { font-family: sans-serif; text-decoration: none; padding: 0 0.2em; }
        blockquote { margin: 1em 0 0.3em; padding: 0.1em 0 0.1em 0.9em; border-left: 0.25em solid; font-style: italic; page-break-inside: avoid; }
        blockquote p { margin: 0; }
        .from { margin: 0 0 1.2em 1.15em; }
        .box { border: 1px solid; padding: 0.8em 0.9em 0.1em; margin: 1.6em 0; font-family: sans-serif; font-size: 0.88em; page-break-inside: avoid; }
        .src { font-family: sans-serif; font-size: 0.8em; padding-left: 1.6em; }
        .src li { margin-bottom: 0.4em; }
        .cover { text-align: center; margin: 0; }
        .cover img { max-width: 100%; max-height: 100%; }
        .title { margin: 18% 0 0; }
        .title h1 { font-size: 2.2em; line-height: 1.1; margin: 0.3em 0 0.6em; }
        .title .m { margin: 0 0 2.5em; }

        """u8.ToArray();
}
