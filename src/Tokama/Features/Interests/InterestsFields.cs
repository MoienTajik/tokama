using Tokama.Shared.Interests;
using Tokama.Shared.Text;

namespace Tokama.Features.Interests;

/// <summary>
/// The rules of the form's fields. Errors are keyed by element id. What the parser reads is asked of the parser; its
/// patterns are never copied here.
/// </summary>
internal static class InterestsFields
{
    private const string _noTopicName = "Give this topic a name.";
    private const string _noTabName = "Give this tab a name.";
    private const string _marker = "Leave out “Production stack:”. Products go under “Products you use”.";

    /// <summary>The cleaned value is what is checked, drawn and written.</summary>
    public static InterestsDocument Clean(InterestsDocument document) => new(
        Box(document.About),
        Line(document.Stack),
        [.. document.Tabs.Select(tab => new InterestsTab(Line(tab.Label), [.. tab.Topics.Select(row => new InterestsTopicRow(
            Line(row.Name), row.Weight is "high" or "low" ? row.Weight : "med", Line(row.Details)))]))],
        Box(document.Skip),
        Box(document.WorthReading),
        Box(document.Preferences));

    private static string Line(string value) =>
        PlainText.Trim(value.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' '));

    private static string Box(string value) => string.Join('\n', value
        .Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n')
        .Select(line => line.TrimEnd(' ', '\t'))).Trim('\n');

    /// <summary>One error per field, the first that fits. What only a save asks for is in <see cref="Check"/>.</summary>
    public static Dictionary<string, string> Errors(InterestsDocument document)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string key, string? error)
        {
            if (error is not null)
            {
                errors.Add(key, error);
            }
        }

        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < document.Tabs.Count; i++)
        {
            var tab = document.Tabs[i];
            var id = $"tab-{i + 1}";
            Add(id, TabNameError(tab.Label, labels));
            labels.TryAdd(tab.Label, tab.Label);
            for (var j = 0; j < tab.Topics.Count; j++)
            {
                var row = tab.Topics[j];
                if (!row.IsBlank)
                {
                    Add($"{id}-topic-{j + 1}", TopicNameError(row));
                    Add($"{id}-topic-{j + 1}-details", HasMarker(row.Details) ? _marker : null);
                }
            }
        }

        Add("about", BoxError(document.About));
        Add("skip", BoxError(document.Skip));
        Add("worth-reading", BoxError(document.WorthReading));
        Add("preferences", BoxError(document.Preferences));
        Add("stack", StackError(document.Stack));
        return errors;
    }

    /// <summary>
    /// Everything a save refuses at once: the fields' errors and the parser's problems with the written
    /// <paramref name="text"/>. A problem without a field is returned on its own.
    /// </summary>
    public static (Dictionary<string, string> Errors, List<string> Problems) Check(InterestsDocument document, string text)
    {
        var errors = Errors(document);
        var problems = new List<string>();
        for (var i = 0; i < document.Tabs.Count; i++)
        {
            if (document.Tabs[i].Topics.All(r => r.IsBlank))
            {
                errors.TryAdd($"tab-{i + 1}", "Add a topic to this tab, or remove the tab.");
            }
        }

        // Every name is read once: a post can hold many names that appear twice.
        var rows = document.Tabs
            .SelectMany((tab, i) => tab.Topics.Select((row, j) => (Name: ReadName(row.Name), Id: $"tab-{i + 1}-topic-{j + 1}")))
            .Where(row => row.Name is not null)
            .ToLookup(row => row.Name!, row => row.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var problem in InterestsParser.Parse(text).Problems)
        {
            switch (problem.Kind)
            {
                case InterestProblem.DuplicateTopic:
                    foreach (var id in rows[problem.Subject!])
                    {
                        errors.TryAdd(id, problem.Message);
                    }

                    break;
                case InterestProblem.StackMissing:
                    errors.TryAdd("stack", $"“{problem.Subject}” needs to know what you use. List your products here, for example: iPhone, Windows 11.");
                    break;
                case InterestProblem.NoTopics:
                    // With a tab on the form, that tab is marked already.
                    if (document.Tabs.Count == 0)
                    {
                        problems.Add("Add at least one topic.");
                    }

                    break;
                default:
                    problems.Add(problem.Message);
                    break;
            }
        }

        return (errors, problems);
    }

    private static string? ReadName(string name) =>
        InterestsParser.Parse($"- [high] {name}").Topics is [var topic] ? topic.Name : null;

    private static bool HasMarker(string value) => value.Contains(InterestsParser.StackMarker, StringComparison.Ordinal);

    private static string? TabNameError(string label, Dictionary<string, string> earlier)
    {
        var read = InterestsParser.Parse($"### {label}\n- [high] x").Groups is [var group] ? group.Label : null;
        return read is null ? _noTabName
            : PlainText.Length(label) > InterestsParser.MaxTabChars ? $"A tab name can have at most {InterestsParser.MaxTabChars} characters."
            : HasMarker(label) ? _marker
            : read != label ? $"Tokama would read this name as “{read}”. Use that, or reword it."
            : earlier.TryGetValue(label, out var first) ? $"You already have a tab called “{first}”."
            : null;
    }

    private static string? TopicNameError(InterestsTopicRow row)
    {
        var name = row.Name;
        // The colon between name and details is the form's: "Production stack" would become the list of products.
        if (row.Details.Length > 0 && HasMarker(name + ":"))
        {
            return _marker;
        }

        if (name.Length == 0)
        {
            return _noTopicName;
        }

        if (name.Contains(':', StringComparison.Ordinal))
        {
            return "A topic name can’t have a colon. Put the rest in “What you want from it”.";
        }

        var read = ReadName(name);
        return read is null ? _noTopicName
            : read != name ? $"Tokama would read this name as “{read}”. Use that, or reword it."
            : null;
    }

    private static string? BoxError(string value) =>
        HasMarker(value) ? _marker
        : value.Split('\n').Any(InterestsParser.IsHeadingOrTopic) ? "One line here starts like a heading or a topic. Reword that line."
        : null;

    private static string? StackError(string stack)
    {
        if (HasMarker(stack))
        {
            return _marker;
        }

        // The parser stops reading the products at a full stop followed by a space.
        for (var i = 0; i < stack.Length - 1; i++)
        {
            if (stack[i] == '.' && PlainText.IsSpace(stack[i + 1]))
            {
                return "List the products with commas, without full stops.";
            }
        }

        return null;
    }
}
