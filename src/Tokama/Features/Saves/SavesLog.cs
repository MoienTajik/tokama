using Microsoft.Extensions.Logging;

namespace Tokama.Features.Saves;

/// <summary>Ids only: never the URL, the title, the text or the token.</summary>
internal static partial class SavesLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "Saved {SaveId}")]
    public static partial void Saved(ILogger logger, long saveId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Undid save {SaveId}")]
    public static partial void Undone(ILogger logger, long saveId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No note for save {SaveId}: {ErrorKind}")]
    public static partial void NoteFailed(this ILogger logger, long saveId, string errorKind);

    [LoggerMessage(Level = LogLevel.Error, Message = "Note run for save {SaveId} crashed: {Failure}\n{Stack}")]
    public static partial void NoteCrashed(this ILogger logger, long saveId, string failure, string? stack);
}
