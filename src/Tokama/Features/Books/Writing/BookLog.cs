using Microsoft.Extensions.Logging;

namespace Tokama.Features.Books.Writing;

/// <summary>Ids and fixed codes only: no title, no text.</summary>
internal static partial class BookLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Book {BookId} of user {UserId} failed: {Problem}")]
    public static partial void BookFailed(this ILogger logger, long userId, long bookId, string problem);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Chapter {Chapter} of book {BookId} of user {UserId} was not checked: {Problem}")]
    public static partial void ChapterNotChecked(this ILogger logger, long userId, long bookId, int chapter, string problem);

    [LoggerMessage(Level = LogLevel.Information, Message = "The book run of user {UserId} lost its claim and stored nothing")]
    public static partial void ClaimLost(this ILogger logger, long userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The book run of user {UserId} crashed: {Failure}\n{Stack}")]
    public static partial void BookCrashed(this ILogger logger, long userId, string failure, string? stack);
}
