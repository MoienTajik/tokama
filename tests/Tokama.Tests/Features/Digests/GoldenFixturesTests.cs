using System.Text.Json;
using Tokama.Features.Digests.Validation;
using Tokama.Shared.Ai.Answers;
using Tokama.Shared.Interests;

namespace Tokama.Tests.Features.Digests;

/// <summary>
/// Replays recorded model answers through the validator and compares with what each one expects. A fixture is one
/// JSON file in <c>Fixtures/Golden</c> (raw archives go in <c>Golden/raw/</c> and are not read):
/// <code>
/// {
///   "interests": "&lt;interests text&gt;",
///   "items": [{"id": "101", "title": "...", "summary": "..."}],
///   "answer": "&lt;the model's raw answer text&gt;",
///   "expected": {"accepted": ["101"], "rejections": {"quote_not_found": 2}}
/// }
/// </code>
/// Extra item fields (source, published) are ignored; a missing title or summary is empty.
/// </summary>
public sealed class GoldenFixturesTests
{
    [Fact]
    public void Every_golden_fixture_gives_its_expected_result()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "Features", "Digests", "Fixtures", "Golden");
        if (!Directory.Exists(dir))
        {
            return;
        }

        var files = Directory.GetFiles(dir, "*.json", SearchOption.TopDirectoryOnly);
        Array.Sort(files, StringComparer.Ordinal);
        foreach (var file in files)
        {
            var name = Path.GetFileName(file);
            using var fixture = JsonDocument.Parse(File.ReadAllText(file));
            var root = fixture.RootElement;

            var items = new Dictionary<string, WindowItem>(StringComparer.Ordinal);
            foreach (var item in root.GetProperty("items").EnumerateArray())
            {
                items[item.GetProperty("id").GetString()!] = new WindowItem(
                    item.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "",
                    item.TryGetProperty("summary", out var s) ? s.GetString() ?? "" : "");
            }

            var interests = InterestsParser.Parse(root.GetProperty("interests").GetString() ?? "");
            using var answer = AnswerParser.Extract(root.GetProperty("answer").GetString() ?? "", "picks");
            var result = PickValidator.Validate(answer, items, interests);

            var expected = root.GetProperty("expected");
            Assert.True(
                expected.GetProperty("accepted").EnumerateArray().Select(e => e.GetString()).SequenceEqual(result.Picks.Select(p => p.Id)),
                $"{name}: accepted ids are {string.Join(',', result.Picks.Select(p => p.Id))}");

            var expectedCounts = expected.GetProperty("rejections").EnumerateObject()
                .ToDictionary(p => p.Name, p => p.Value.GetInt32(), StringComparer.Ordinal);
            var actualCounts = result.Rejections.GroupBy(r => r.Kind, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            Assert.True(
                expectedCounts.OrderBy(k => k.Key, StringComparer.Ordinal).SequenceEqual(actualCounts.OrderBy(k => k.Key, StringComparer.Ordinal)),
                $"{name}: rejections are {string.Join(',', actualCounts.Select(k => $"{k.Key}={k.Value}"))}");
        }
    }
}
