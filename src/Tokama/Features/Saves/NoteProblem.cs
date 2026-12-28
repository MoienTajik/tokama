using Tokama.Shared.Ai;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Saves;

/// <summary>The reader's API key as it is now, never the key itself.</summary>
public sealed record ReaderKey(ApiKeyStatus Status, ApiKeyInvalidReason? Reason);

/// <summary>
/// Why a note is not there, in the reader’s words, and where to go about it. Never raw error text. The key as it is now
/// comes first: without a working one nothing else helps, and no note can be asked for. The one reason that wins over it
/// is a text that Tokama no longer has, which is true whatever the key is.
/// </summary>
/// <param name="Reason">What follows "No summary: "; null when the cause the note failed with is gone.</param>
public sealed record NoteProblem(string? Reason, string? LinkText = null, string? Href = null, bool KeyWorks = true)
{
    private const string _key = "/settings/api-key";
    private const string _replace = "Replace your API key";
    private const string _refused = "Anthropic refused your API key.";
    private const string _unreadable = "your saved API key needs saving again.";

    /// <summary><paramref name="key"/> is null when the reader has none saved.</summary>
    public static NoteProblem For(string? errorKind, ReaderKey? key) => key switch
    {
        _ when errorKind == SaveDigestNote.TextRemoved => new("Tokama no longer has this page’s text."),
        null => new("Tokama has no API key of yours.", "Add your API key", _key, KeyWorks: false),
        { Status: ApiKeyStatus.Invalid, Reason: ApiKeyInvalidReason.Unreadable } =>
            new(_unreadable, _replace, _key, KeyWorks: false),
        { Status: ApiKeyStatus.Invalid } => new(_refused, _replace, _key, KeyWorks: false),
        _ => WithAWorkingKey(errorKind),
    };

    private static NoteProblem WithAWorkingKey(string? errorKind) => errorKind switch
    {
        AiErrorKinds.NoKey or AiErrorKinds.KeyInvalid or AiErrorKinds.KeyUnreadable => new(Reason: null),
        AiErrorKinds.ModelUnavailable => new(_unreadable, _replace, _key),
        AiErrorKinds.AiPermissionDenied =>
            new("your API key isn’t allowed to use the model Tokama works with.", "Open API key settings", _key),
        AiErrorKinds.AiQuotaExhausted => new("your Anthropic account is out of credit or at its spending limit."),
        AiErrorKinds.AiRateLimited => new("Anthropic is limiting requests on your API key right now."),
        AiErrorKinds.AiOverloaded or AiErrorKinds.AiError or AiErrorKinds.Timeout => new("Anthropic was too busy to answer."),
        AiErrorKinds.AiRefused => new("the model declined to summarize this page."),
        AiErrorKinds.BadModelAnswer or AiErrorKinds.AnswerTruncated =>
            new("the answer didn’t pass Tokama’s checks, so it was thrown away."),
        _ => new("something went wrong on Tokama’s side."),
    };
}
