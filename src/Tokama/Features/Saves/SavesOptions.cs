using System.ComponentModel.DataAnnotations;

namespace Tokama.Features.Saves;

/// <summary>Section <c>Saves</c>.</summary>
public sealed class SavesOptions
{
    [Range(1, 100)]
    public int MaxTokens { get; set; } = 5;

    /// <summary>Model calls for notes in 24 hours. A save beyond it waits for its note.</summary>
    [Range(1, 1000)]
    public int NotesPerDay { get; set; } = 30;

    /// <summary>Requests to the save endpoints per client address in one minute.</summary>
    [Range(1, 100_000)]
    public int RequestsPerMinute { get; set; } = 120;
}
