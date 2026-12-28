namespace Tokama.Features.Interests;

/// <summary>
/// What the page's form posts, from either view. An empty field arrives as null. The lists have no initial value: with
/// one, model binding leaves them empty and says nothing. An index in the post without its fields binds as a null entry.
/// </summary>
public sealed class InterestsPost
{
    /// <summary>The version the page was drawn from; 0 when nothing was saved. Only a GET, a restore and a conflict give a new one.</summary>
    public long Base { get; set; }

    /// <summary>"Restore previous" was pressed again after the page asked: what is typed may go.</summary>
    public bool Discard { get; set; }

    /// <summary>When the server drew this form, in Unix milliseconds. A text, like <see cref="Asked"/>.</summary>
    public string? Drawn { get; set; }

    /// <summary>"form", or the text view. Never guessed from the fields that are there.</summary>
    public string? View { get; set; }

    /// <summary>
    /// When the server drew the question this page shows, in Unix milliseconds. Only a page that asks posts it. A text,
    /// so that a made-up value is read as none.
    /// </summary>
    public string? Asked { get; set; }

    public string? Text { get; set; }

    public string? About { get; set; }

    public string? Stack { get; set; }

    public IReadOnlyList<TabFields>? Tabs { get; set; }

    public string? Skip { get; set; }

    public string? WorthReading { get; set; }

    public string? Preferences { get; set; }

    /// <summary>The posted form, cleaned.</summary>
    public InterestsDocument Document() => InterestsFields.Clean(new(
        About ?? "",
        Stack ?? "",
        [.. (Tabs ?? []).OfType<TabFields>().Select(tab => new InterestsTab(tab.Label ?? "",
            [.. (tab.Topics ?? []).OfType<TopicFields>().Select(row => new InterestsTopicRow(row.Name ?? "", row.Weight ?? "", row.Details ?? ""))]))],
        Skip ?? "",
        WorthReading ?? "",
        Preferences ?? ""));
}

public sealed class TabFields
{
    public string? Label { get; set; }

    public IReadOnlyList<TopicFields>? Topics { get; set; }
}

public sealed class TopicFields
{
    public string? Name { get; set; }

    public string? Weight { get; set; }

    public string? Details { get; set; }
}
