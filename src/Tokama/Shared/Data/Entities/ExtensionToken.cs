using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Tokama.Shared.Data.Entities;

/// <summary>The browsers that Tokama names. Another one has no name (null).</summary>
public enum ExtensionBrowser
{
    Edge,
    Brave,
    Opera,
    Vivaldi,
    Chrome,
    Chromium,
}

/// <summary>The operating systems that Tokama names. Another one has no name (null).</summary>
public enum ExtensionSystem
{
    MacOs,
    Windows,
    Linux,
    ChromeOs,
}

/// <summary>
/// Owner: Saves. A sign-in secret of the browser extension: only the hash is stored, and <c>tokama_digest</c> has no
/// right on this table.
/// </summary>
public sealed class ExtensionToken
{
    public long Id { get; set; }

    /// <summary>SHA-256 of the token text. It changes once, when an extension connects.</summary>
    public byte[] TokenHash { get; set; } = [];

    /// <summary>The account's <c>session_stamp</c> when the token was made. It works only while both are equal.</summary>
    public required string SessionStamp { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// When an extension traded the text of the settings page for the code it keeps. Null until then: such a code only
    /// connects, and only for a short time.
    /// </summary>
    public DateTimeOffset? ConnectedAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    /// <summary>What the extension said on Connect. Never its text: only a name of the list.</summary>
    public ExtensionBrowser? Browser { get; set; }

    public ExtensionSystem? System { get; set; }
}

internal sealed class ExtensionTokenConfiguration : IEntityTypeConfiguration<ExtensionToken>
{
    public void Configure(EntityTypeBuilder<ExtensionToken> builder)
    {
        builder.ToTable("extension_tokens");
        builder.HasIndex(x => x.TokenHash).IsUnique();
    }
}
