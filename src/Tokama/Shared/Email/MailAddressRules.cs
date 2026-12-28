using System.Buffers;

namespace Tokama.Shared.Email;

/// <summary>The addresses Tokama stores and writes to: plain ASCII, one <c>@</c>, nothing that means something in a header.</summary>
public static class MailAddressRules
{
    private static readonly SearchValues<char> _refused = SearchValues.Create(" <>()[],;:\\\"");

    public static bool IsValid(string? address)
    {
        if (address is null || address.Length > 254 || address.AsSpan().ContainsAny(_refused)
            || address.AsSpan().ContainsAnyExceptInRange((char)0x20, (char)0x7E))
        {
            return false;
        }

        var at = address.IndexOf('@', StringComparison.Ordinal);
        return at > 0 && at < address.Length - 1 && address.IndexOf('@', at + 1) < 0;
    }
}
