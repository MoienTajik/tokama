using System.Text;
using System.Text.RegularExpressions;

namespace Tokama.Features.Books.Kindle;

/// <summary>Only <c>local@kindle.com</c>. The reader's approval at Amazon is the proof that it is theirs.</summary>
public static partial class KindleAddress
{
    /// <summary>The address as it is stored; null when it is not a Kindle address.</summary>
    public static string? Read(string? typed)
    {
        // ASCII first: lower-casing turns the Kelvin sign into a k.
        var address = typed?.Trim();
        return address is not null && Ascii.IsValid(address) && Allowed().IsMatch(address = address.ToLowerInvariant()) ? address : null;
    }

    // \z, not $: $ also matches before a trailing newline.
    [GeneratedRegex(@"^[a-z0-9._+-]{1,64}@kindle\.com\z")]
    private static partial Regex Allowed();
}
