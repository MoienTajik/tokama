namespace Tokama.Shared.Email;

/// <summary>Why an email wasn't sent, as it is stored and logged.</summary>
public static class EmailErrors
{
    public const string Unreachable = "unreachable";
    public const string Timeout = "timeout";
    public const string NoStartTls = "no_starttls";
    public const string Certificate = "certificate";
    public const string SignInRefused = "sign_in_refused";
    public const string SenderRefused = "sender_refused";
    public const string RecipientRefused = "recipient_refused";
    public const string Refused = "refused";
    public const string AddressNotAllowed = "address_not_allowed";
    public const string PasswordUnreadable = "password_unreadable";

    /// <summary>All of the message was written and no answer came: the server may have it, so it isn't sent again.</summary>
    public const string Unclear = "unclear";

    /// <summary>No mail account is connected.</summary>
    public const string NoAccount = "no_account";

    /// <summary>A fault of Tokama's own.</summary>
    public const string Internal = "internal";

    /// <summary>Only from a test that keeps the stored password: there is none, or it belongs to another server.</summary>
    public const string PasswordNeeded = "password_needed";
}
