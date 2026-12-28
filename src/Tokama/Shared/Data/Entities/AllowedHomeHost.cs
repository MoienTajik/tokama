using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: Feeds; Fetching reads it through <see cref="Feed.AllowedHomeHostId"/>. A host and port on the owner's own
/// network that the owner allowed Tokama to read a feed from. A row alone lets nothing through: only a feed that links
/// to it is read with its permission, and the address guard judges where the name leads every time.
/// </summary>
public sealed class AllowedHomeHost
{
    public long Id { get; set; }

    /// <summary>A name or address in the form the address guard writes it: lower case, no brackets.</summary>
    public string Host { get; set; } = "";

    public int Port { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class AllowedHomeHostConfiguration : IEntityTypeConfiguration<AllowedHomeHost>
{
    public void Configure(EntityTypeBuilder<AllowedHomeHost> builder)
    {
        builder.ToTable("allowed_home_hosts", table => table.HasCheckConstraint("ck_allowed_home_hosts_port", "port BETWEEN 1 AND 65535"));
        builder.HasIndex(x => new { x.Host, x.Port }).IsUnique();
    }
}
