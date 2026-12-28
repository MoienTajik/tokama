namespace Tokama.Shared.Text;

/// <summary>How long a text takes to read.</summary>
internal static class ReadingTime
{
    private const int _wordsPerMinute = 230;
    private const int _wideCharactersPerMinute = 500;

    /// <summary>
    /// Words and wide characters each at their own speed, rounded up once. Chinese and Japanese put no space between
    /// words, so counting words alone would give a fraction of the time.
    /// </summary>
    public static int Minutes(string text)
    {
        var words = text.Length == 0 ? 0 : text.AsSpan().Count(' ') + 1;
        var wide = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            // Hiragana and Katakana, the Han blocks, and Hangul syllables.
            if (rune.Value is (>= 0x3040 and <= 0x30FF) or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF)
                or (>= 0xAC00 and <= 0xD7AF) or (>= 0x20000 and <= 0x2FFFF))
            {
                wide++;
            }
        }

        const long by = (long)_wordsPerMinute * _wideCharactersPerMinute;
        var time = ((long)words * _wideCharactersPerMinute) + ((long)wide * _wordsPerMinute);
        return (int)Math.Max(1, (time + by - 1) / by);
    }
}
