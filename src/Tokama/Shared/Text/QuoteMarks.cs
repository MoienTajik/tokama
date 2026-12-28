namespace Tokama.Shared.Text;

/// <summary>Quote marks around a quote that a page shows.</summary>
internal static class QuoteMarks
{
    private static readonly (char Open, char Close)[] _pairs = [('"', '"'), ('“', '”'), ('\'', '\''), ('‘', '’')];

    /// <summary>
    /// The view adds the quote marks, so a pair the model already wrote around the whole quote is dropped. Any other
    /// mark is part of the article's words and stays.
    /// </summary>
    public static string Unquoted(string quote)
    {
        if (quote.Length < 2)
        {
            return quote;
        }

        foreach (var (open, close) in _pairs)
        {
            if (quote[0] != open || quote[^1] != close)
            {
                continue;
            }

            for (var i = 1; i < quote.Length - 1; i++)
            {
                var apostrophe = quote[i] is '\'' or '’' && char.IsLetterOrDigit(quote[i - 1]) && char.IsLetterOrDigit(quote[i + 1]);
                if ((quote[i] == open || quote[i] == close) && !apostrophe)
                {
                    return quote;
                }
            }

            return quote[1..^1];
        }

        return quote;
    }
}
