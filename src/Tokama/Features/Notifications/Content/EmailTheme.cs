namespace Tokama.Features.Notifications.Content;

/// <summary>
/// Every colour of an email: the fixed light palette of docs/design/AppEmail.dc.html. Mail clients drop stylesheets and
/// tokens, so the values are written into each element.
/// </summary>
internal static class EmailTheme
{
    public const string Page = "#F4F6FA";
    public const string Card = "#FFFFFF";
    public const string Border = "#DCE2EA";
    public const string Title = "#0B0F17";
    public const string BodyText = "#2F3B4D";
    public const string Footer = "#566273";
    public const string FooterLink = "#1A4FE0";
    public const string Brand = "#1F5BFF";
    public const string ButtonText = "#FFFFFF";
    public const string Rank = "#B93C0A";
    public const string Font = "-apple-system, 'Segoe UI', Roboto, Helvetica, Arial, sans-serif";
}
