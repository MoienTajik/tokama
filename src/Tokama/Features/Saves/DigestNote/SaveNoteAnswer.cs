using System.Text.Json;
using System.Text.Json.Serialization;
using Tokama.Shared.Ai.Answers;
using Tokama.Shared.Data.Entities;
using Tokama.Shared.Text;

namespace Tokama.Features.Saves.DigestNote;

public sealed record SavePoint(
    [property: JsonPropertyName("point")] string Point,
    [property: JsonPropertyName("quote")] string Quote);

/// <summary>The model's answer after the checks: cleaned fields only.</summary>
internal sealed record SaveNoteAnswer(string Summary, IReadOnlyList<SavePoint> Points, SaveVerdict Verdict, string Why)
{
    private const int _maxPoints = 5;

    /// <returns>
    /// null when there is no object, no summary, no point whose quote is in <paramref name="text"/>, or another verdict.
    /// </returns>
    public static SaveNoteAnswer? Read(string answer, string text)
    {
        JsonDocument document;
        try
        {
            document = AnswerParser.Extract(answer, "points");
        }
        catch (BadModelAnswerException)
        {
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            var summary = Clean(root, "summary", 400);
            SaveVerdict? verdict = JsonText.TryGetString(root, "verdict", out var word)
                ? word switch
                {
                    "read" => SaveVerdict.Read,
                    "summary" => SaveVerdict.Summary,
                    _ => null,
                }
                : null;
            var points = new List<SavePoint>();
            foreach (var element in JsonText.GetProperty(root, "points")!.Value.EnumerateArray())
            {
                // The same rule as the evidence quote of a pick.
                var point = Clean(element, "point", 200);
                if (point.Length > 0
                    && JsonText.TryGetString(element, "quote", out var quote)
                    && TextNorm.IsEvidenceText(TextNorm.EdgeTrim(quote))
                    && QuoteMatcher.QuoteFound("", text, quote))
                {
                    points.Add(new SavePoint(point, HtmlText.CleanText(quote, 300)));
                }

                if (points.Count == _maxPoints)
                {
                    break;
                }
            }

            return summary.Length == 0 || verdict is null || points.Count == 0
                ? null
                : new SaveNoteAnswer(summary, points, verdict.Value, Clean(root, "why", 200));
        }
    }

    private static string Clean(JsonElement element, string name, int limit) =>
        JsonText.TryGetString(element, name, out var value) ? HtmlText.CleanText(value, limit) : "";
}
