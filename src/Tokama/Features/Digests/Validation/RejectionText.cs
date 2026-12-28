using System.Globalization;
using Tokama.Shared.Text;

namespace Tokama.Features.Digests.Validation;

public static class RejectionText
{
    private const int _lineChars = 300;

    /// <summary>
    /// One line per rejection for the repair prompt. The lines contain model text (rule names, quotes), so the
    /// caller escapes them when it builds the prompt.
    /// </summary>
    public static IReadOnlyList<string> For(ValidationResult result) =>
        result.Rejections
            .Select(r => PlainText.Take(
                string.Create(CultureInfo.InvariantCulture, $"pick {r.Index} ({r.ItemId}) REJECTED: {r.Message}")
                    .Replace('\r', ' ').Replace('\n', ' '),
                _lineChars))
            .ToList();
}
