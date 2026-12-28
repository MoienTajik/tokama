namespace Tokama.Features.DigestPage;

/// <param name="Card">The pick.</param>
/// <param name="InOwnTab">The topic chip is left out inside its own topic's tab.</param>
/// <param name="Feedback">Whether the buttons render.</param>
/// <param name="NextBook">Whether "Worth it" puts this pick in the reader's next book.</param>
public sealed record PickModel(PickCard Card, bool InOwnTab, bool Feedback, bool NextBook);

/// <param name="FormClass">The layout of the form in its place.</param>
/// <param name="ButtonClass">The size and weight of the button.</param>
/// <param name="Label">The words on the button.</param>
/// <param name="Primary">The play icon of the first run.</param>
/// <param name="Sentence">The words before the button, at the end of a digest.</param>
/// <param name="Link">A quieter link after the button.</param>
/// <param name="WaitText">How long until the next run may start.</param>
/// <param name="Waiting">A request is still waiting for a worker.</param>
public sealed record RunNowModel(
    string FormClass,
    string ButtonClass,
    string Label,
    bool Primary,
    string? Sentence,
    StateLink? Link,
    string? WaitText,
    bool Waiting);
