using System.Text.Json;
using System.Text.RegularExpressions;
using Tokama.Shared.Text;

namespace Tokama.Shared.Ai.Answers;

public static partial class AnswerParser
{
    [GeneratedRegex(@"```(?:json)?(?>\s*)(.*?)```", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex Fence();

    /// <summary>
    /// Finds the JSON object with a list named <paramref name="list"/> in the model's text: the whole text, the first code fence, then
    /// the span from the first <c>{</c> to the last <c>}</c>. The caller owns and disposes the returned document.
    /// </summary>
    /// <exception cref="BadModelAnswerException">No candidate is an object with that array.</exception>
    public static JsonDocument Extract(string text, string list)
    {
        foreach (var candidate in Candidates(text))
        {
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(candidate);
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException)
            {
                // ArgumentException: the candidate holds a lone surrogate, which cannot become UTF-8.
                continue;
            }

            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && JsonText.GetProperty(root, list) is { ValueKind: JsonValueKind.Array })
            {
                return doc;
            }

            doc.Dispose();
        }

        throw new BadModelAnswerException();
    }

    private static IEnumerable<string> Candidates(string text)
    {
        yield return PlainText.Trim(text);

        var fence = Fence().Match(text);
        if (fence.Success)
        {
            yield return PlainText.Trim(fence.Groups[1].Value);
        }

        var open = text.IndexOf('{', StringComparison.Ordinal);
        var close = text.LastIndexOf('}');
        if (open >= 0 && open < close)
        {
            yield return text[open..(close + 1)];
        }
    }
}
