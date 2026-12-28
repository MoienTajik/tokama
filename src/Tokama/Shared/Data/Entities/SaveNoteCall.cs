using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Saves. One model call for a save's note, for the limit of calls in 24 hours. It points at no save: deleting
/// one gives no call back. Older rows are deleted with the next call.
/// </summary>
public sealed class SaveNoteCall
{
    public long Id { get; set; }

    public DateTimeOffset CalledAt { get; set; }
}

internal sealed class SaveNoteCallConfiguration : IEntityTypeConfiguration<SaveNoteCall>
{
    public void Configure(EntityTypeBuilder<SaveNoteCall> builder) => builder.ToTable("save_note_calls");
}
