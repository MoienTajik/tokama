using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>
/// Owner: ApiKeys. One row, or none while no key is saved.
/// </summary>
public sealed class ApiKey
{
    public short Id { get; set; } = 1;

    public string Provider { get; set; } = "";

    public string Model { get; set; } = "";

    /// <summary>The key as <c>ISecretProtector</c> stores it, under <c>SecretNames.ApiKey</c>.</summary>
    public byte[] Ciphertext { get; set; } = [];

    public string Last4 { get; set; } = "";

    public ApiKeyStatus Status { get; set; }

    /// <summary>Why the key is invalid. Null while <see cref="Status"/> is valid; set whenever it is invalid.</summary>
    public ApiKeyInvalidReason? InvalidReason { get; set; }

    public DateTimeOffset CheckedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public enum ApiKeyStatus
{
    Valid,
    Invalid,
}

public enum ApiKeyInvalidReason
{
    /// <summary>The provider refused the key.</summary>
    Refused,

    /// <summary>Tokama cannot decrypt its stored copy. The fault is not the key's.</summary>
    Unreadable,
}

internal sealed class ApiKeyConfiguration : IEntityTypeConfiguration<ApiKey>
{
    public void Configure(EntityTypeBuilder<ApiKey> builder)
    {
        builder.ToTable("api_keys", table => table.HasCheckConstraint("ck_api_keys_one_row", "id = 1"));
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
    }
}
