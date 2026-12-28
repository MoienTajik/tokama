namespace Tokama.Features.Books.Kindle;

/// <summary>What the "Send to Kindle" card shows.</summary>
/// <param name="Address">Where the books go; null: not set up.</param>
/// <param name="Typed">The text in the address field.</param>
/// <param name="Changing">Set up, and the reader changes the address.</param>
/// <param name="Refused">The typed text is not a Kindle address.</param>
public sealed record KindleCard(string? Sender, string? Address, bool HasBook, string Typed, bool Changing, bool Refused)
{
    /// <summary>Amazon's help names it for the approved senders. It needs a sign-in there.</summary>
    public const string AmazonSettings = "https://www.amazon.com/mn/dcw/myx.html/ref=kinw_myk_redirect#/home/settings/payment";

    public bool Form => Address is null || Changing;
}
