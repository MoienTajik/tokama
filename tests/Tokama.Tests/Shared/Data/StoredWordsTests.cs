using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Tokama.Features.Books;
using Tokama.Features.Saves.DigestNote;
using Tokama.Shared.Data;

namespace Tokama.Tests.Shared.Data;

/// <summary>
/// Rows hold words that are made from C# names. A rename changes such a word without a change of the schema, so no
/// migration appears, and the rows of an existing database can no longer be read.
/// </summary>
public sealed class StoredWordsTests
{
    private const string _advice =
        "Stored words changed. For a new value, add its word here. For a renamed or removed one, add a migration that "
        + "changes the rows, or keep the word.";

    [Fact]
    public void Every_enum_and_json_column_is_stored_in_the_words_it_was_released_with()
    {
        const string released = """
            api_keys.invalid_reason is one of refused unreadable
            api_keys.status is one of invalid valid
            book_exclusions.kind is one of pick save
            book_sends.kind is one of again book
            book_sends.status is one of failed pending sent
            book_settings.last_skipped_reason is one of own picks text
            book_sources.kind is one of pick save
            books.status is one of failed ready writing
            digests.status is one of failed ok running skipped
            digests.tabs has key label
            digests.trigger is one of manual schedule
            extension_tokens.browser is one of brave chrome chromium edge opera vivaldi
            extension_tokens.system is one of chrome_os linux mac_os windows
            feed_icons.format is one of ico jpeg png
            feedback_events.action is one of click mark_read mark_unread not_interested should_have_picked undo undo_should_have_picked worth_it
            feedback_events.reason is one of already_knew duplicate off_topic shallow
            feeds.status is one of active failing gone
            item_pages.state is one of failed kept paywalled refused short skipped
            mail_account.kind is one of gmail icloud other
            mail_account.security is one of none starttls tls
            notifications.kind is one of book_ready digest_failed digest_ready key_invalid
            notifications.status is one of cancelled failed pending sent
            pick_states.rating is one of not_interested worth_it
            pick_states.reason is one of already_knew duplicate off_topic shallow
            picks.also_covered has source title url
            picks.weight is one of exceptional high low med
            save_digest_notes.status is one of failed ok pending
            save_digest_notes.verdict is one of read summary
            saves.kind is one of page video
            """;
        using var db = new TokamaDbContext(
            new DbContextOptionsBuilder<TokamaDbContext>().UseTokamaSqlite("Data Source=unused").Options);
        var lines = new List<string>();
        foreach (var entity in db.Model.GetEntityTypes())
        {
            var table = entity.GetTableName();
            lines.AddRange(entity.GetProperties().Select(p => EnumWords($"{table}.{p.GetColumnName()}", p)).OfType<string>());
            foreach (var complex in entity.GetComplexProperties())
            {
                var column = $"{table}.{complex.ComplexType.GetContainerColumnName()}";
                var members = complex.ComplexType.GetProperties().ToList();
                lines.Add($"{column} has {string.Join(' ', members.Select(p => p.GetJsonPropertyName()).Order(StringComparer.Ordinal))}");
                lines.AddRange(members.Select(p => EnumWords($"{column}.{p.GetJsonPropertyName()}", p)).OfType<string>());
            }
        }

        var stored = string.Join('\n', lines.Order(StringComparer.Ordinal));

        Assert.True(released.ReplaceLineEndings("\n") == stored, $"{_advice} The model stores:\n{stored}");
    }

    // books.content is written and read by the names of BookContent's own properties.
    [Fact]
    public void A_book_is_stored_under_the_names_it_was_released_with()
    {
        const string released =
            """{"chapters":[{"title":"t","words":1,"blocks":[{"text":"a","sources":[2]},{"quote":"q","source":3,"seconds":4}],"full":[{"source":5,"why":"w"}],"checked":true}],"leftOut":6}""";
        var book = new BookContent(
            [new BookChapter("t", 1, [new BookBlock("a", [2]), new BookBlock(Quote: "q", Source: 3, Seconds: 4)], [new BookFurther(5, "w")], true)],
            6);

        Assert.True(released == book.ToJson(), $"{_advice} A book is now stored as:\n{book.ToJson()}");
        Assert.Equal(released, BookContent.Parse(released).ToJson());
    }

    [Fact]
    public void The_points_of_a_note_are_stored_under_the_names_they_were_released_with()
    {
        var stored = JsonSerializer.Serialize(new[] { new SavePoint("p", "q") });

        Assert.True("""[{"point":"p","quote":"q"}]""" == stored, $"{_advice} The points are now stored as:\n{stored}");
    }

    private static string? EnumWords(string name, IProperty property)
    {
        var type = property.GetElementType()?.ClrType ?? property.ClrType;
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (!type.IsEnum)
        {
            return null;
        }

        var converter = property.GetElementType()?.GetValueConverter() ?? property.GetValueConverter();
        var words = Enum.GetValues(type).Cast<object>()
            .Select(v => converter?.ConvertToProvider(v)?.ToString() ?? Convert.ToInt64(v, null).ToString(null as IFormatProvider))
            .Order(StringComparer.Ordinal);
        return $"{name} is one of {string.Join(' ', words)}";
    }
}
