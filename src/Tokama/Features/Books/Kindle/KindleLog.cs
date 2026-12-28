using Microsoft.Extensions.Logging;
using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Books.Kindle;

/// <summary>Ids and safe codes only: never an address, a title or a file name.</summary>
internal static partial class KindleLog
{
    [LoggerMessage(Level = LogLevel.Information, Message =
        "Book send {SendId} ({Kind}, user {UserId}, book {BookId}) is {Status}: attempt {Attempts}, error {ErrorName}")]
    public static partial void Saved(
        this ILogger logger, long sendId, BookSendKind kind, long userId, long? bookId, BookSendStatus status, int attempts,
        string? errorName);

    [LoggerMessage(Level = LogLevel.Error, Message = "Book send {SendId} could not be built: {Failure}\n{Stack}")]
    public static partial void BuildFailed(this ILogger logger, long sendId, string failure, string? stack);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Book send {SendId}: the claim was lost, the result is dropped")]
    public static partial void LeaseLost(this ILogger logger, long sendId);
}
