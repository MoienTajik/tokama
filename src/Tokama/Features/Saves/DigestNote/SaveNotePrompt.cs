using System.Text;
using Tokama.Shared.Ai;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Saves.DigestNote;

/// <summary>
/// What the model reads about one saved page. The system prompt is <c>SaveNotePrompt.md</c>. The user message holds the
/// kind, the title and the text, and nothing else: no address, no interests, no ids.
/// </summary>
internal static class SaveNotePrompt
{
    private const string _resource = "Tokama.Features.Saves.DigestNote.SaveNotePrompt.md";

    /// <summary>
    /// The most the text takes in the message, escapes included: twice the save's own cap, which ordinary text stays
    /// under. A page of emoji or of <c>&lt;</c> is cut, so that it cannot make a call many times as dear.
    /// </summary>
    public const int MaxTextJsonChars = 200_000;

    public static string System { get; } = ReadSystem();

    public static string BuildUser(SaveKind kind, string title, string text) =>
        $"<kind>\n{(kind == SaveKind.Video ? "video" : "page")}\n</kind>\n\n"
        + $"<title>\n{PromptText.Json(title)}\n</title>\n\n"
        + $"<text>\n{PromptText.Json(PromptText.CutToJsonLength(text, MaxTextJsonChars))}\n</text>\n";

    private static string ReadSystem()
    {
        using var stream = typeof(SaveNotePrompt).Assembly.GetManifestResourceStream(_resource)
            ?? throw new InvalidOperationException($"The embedded resource {_resource} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
