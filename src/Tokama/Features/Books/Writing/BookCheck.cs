using System.Text.Json;
using Tokama.Shared.Ai.Answers;
using Tokama.Shared.Text;

namespace Tokama.Features.Books.Writing;

/// <summary>
/// The answer of the fact check, applied to a chapter that passed the code checks. Code believes a flag only when
/// its claim stands word for word in the paragraph. The paragraph then takes the corrected text, or goes. Quotes are
/// not touched: they were compared with their source already.
/// </summary>
internal static class BookCheck
{
    /// <summary>From this many paragraphs, a chapter with more than half of them flagged is left out whole.</summary>
    private const int _paragraphsForHalfRule = 4;

    /// <returns>Read is false when the answer cannot be used. Chapter is null when the chapter is left out.</returns>
    public static (bool Read, BookChapter? Chapter) Apply(string answer, BookDraft draft, OutlineChapter plan)
    {
        using var document = BookAnswer.Parse(answer, "flags");
        if (document is null)
        {
            return (false, null);
        }

        var blocks = draft.Chapter.Blocks;

        // The places of the paragraphs: a flag's "n" counts these only, from 1.
        var places = Enumerable.Range(0, blocks.Count).Where(i => blocks[i].Text is not null).ToList();
        var changes = new Dictionary<int, BookBlock?>(); // null: the paragraph goes
        foreach (var flag in JsonText.GetProperty(document.RootElement, "flags")!.Value.EnumerateArray())
        {
            if (BookAnswer.Number(flag, "n") is { } n && n >= 1 && n <= places.Count && !changes.ContainsKey(places[n - 1])
                && JsonText.TryGetString(flag, "claim", out var claim)
                && QuoteMatcher.QuoteFound("", blocks[places[n - 1]].Text!, claim))
            {
                changes.Add(places[n - 1], Corrected(flag, blocks[places[n - 1]], plan));
            }
        }

        if (places.Count >= _paragraphsForHalfRule && changes.Count * 2 > places.Count)
        {
            return (true, null);
        }

        List<BookBlock> kept = [.. blocks.Select((b, i) => changes.TryGetValue(i, out var changed) ? changed : b).OfType<BookBlock>()];
        return (true, BookAnswer.Stands(kept, draft.Asked) ? draft.Chapter with { Blocks = kept, Words = BookAnswer.Words(kept) } : null);
    }

    /// <returns>The paragraph with the corrected text and the sources it had; null when the text does not pass.</returns>
    private static BookBlock? Corrected(JsonElement flag, BookBlock block, OutlineChapter plan)
    {
        // Not BookAnswer.Clean: it cuts a long text and adds "…". Here a long text is refused.
        var text = JsonText.TryGetString(flag, "text", out var raw) ? HtmlText.CleanText(raw, int.MaxValue) : "";
        var sources = plan.Pieces.Where(p => block.Sources!.Contains(p.Number)).ToList();
        return text.Length > 0
            && PlainText.Length(text) <= BookAnswer.MaxText
            && BookNumbers.AllIn(text, sources)
            && TextNorm.Norm(text) != TextNorm.Norm(block.Text!)
                ? block with { Text = text }
                : null;
    }
}
