using Tokama.Shared.Data.Entities;
using Tokama.Shared.Email;

namespace Tokama.Features.Notifications;

/// <summary>The mail account form. A handler parameter only; never a bound property of the page.</summary>
public sealed class MailForm
{
    public string? Kind { get; set; }

    /// <summary>iCloud and Gmail: the one address.</summary>
    public string? Address { get; set; }

    public string? Password { get; set; }

    public string? Host { get; set; }

    public string? Port { get; set; }

    public string? Security { get; set; }

    public string? User { get; set; }

    public string? From { get; set; }

    public string? To { get; set; }

    /// <summary>The address the owner opens Tokama at.</summary>
    public string? Origin { get; set; }

    /// <summary>A handler's argument is logged at Trace level with <c>ToString()</c>, and this one holds a password.</summary>
    public override string ToString() => nameof(MailForm);
}

/// <summary>What the form shows. It has no password: the saved one and the typed one never go back to the page.</summary>
public sealed record MailFields(
    MailKind Kind, string Address = "", string Host = "", string Port = "587", string Security = "starttls", string User = "",
    string From = "", string To = "", string Origin = "");

/// <summary>A form that passed its checks.</summary>
/// <param name="Password">Null on a change that keeps the stored one, and for a server without sign-in.</param>
internal sealed record MailCandidate(
    MailKind Kind, string Host, int Port, MailSecurity Security, string? UserName, string? Password, bool KeepsPassword,
    string From, string To, string Origin)
{
    public override string ToString() => nameof(MailCandidate);
}

/// <summary>Checks the form. The server is the only validator: the form has <c>novalidate</c>.</summary>
internal static class MailFormReader
{
    /// <summary>Apple's and Google's own submission servers, both with STARTTLS on 587.</summary>
    private const int _presetPort = 587;
    private static readonly string[] _inPageOrder = ["address", "host", "port", "user", "password", "from", "to", "origin"];

    public static MailKind? Kind(string? value) => value switch
    {
        "icloud" => MailKind.Icloud,
        "gmail" => MailKind.Gmail,
        "other" => MailKind.Other,
        _ => null,
    };

    public static string Name(MailKind kind) => kind switch
    {
        MailKind.Icloud => "icloud",
        MailKind.Gmail => "gmail",
        _ => "other",
    };

    private static string PresetHost(MailKind kind) => kind == MailKind.Icloud ? "smtp.mail.me.com" : "smtp.gmail.com";

    public static MailFields Fields(MailKind kind, MailForm form) => new(
        kind, form.Address?.Trim() ?? "", form.Host?.Trim() ?? "", form.Port?.Trim() ?? "", form.Security ?? "starttls",
        form.User?.Trim() ?? "", form.From?.Trim() ?? "", form.To?.Trim() ?? "", form.Origin?.Trim() ?? "");

    /// <summary>The form of a stored account.</summary>
    public static MailFields Fields(MailAccountInfo account) => new(
        account.Kind, account.FromAddress, account.Host, account.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
        account.Security.ToString().ToLowerInvariant(), account.UserName ?? "", account.FromAddress, account.ToAddress,
        account.SiteAddress);

    /// <summary>The wrong field that comes first on the page, which gets the focus.</summary>
    public static string? FirstInvalid(IReadOnlyDictionary<string, string> errors) =>
        _inPageOrder.FirstOrDefault(errors.ContainsKey);

    /// <summary>
    /// Null when a field is wrong; <paramref name="errors"/> then has a sentence for each, by field name. For iCloud and
    /// Gmail the server, port and security are ours, whatever was posted.
    /// </summary>
    /// <param name="stored">The connected account, whose password an empty field may keep.</param>
    /// <param name="requestOrigin">The address of this very post, for a browser without the script.</param>
    public static MailCandidate? Read(
        MailKind kind, MailForm form, MailAccountInfo? stored, string requestOrigin, Dictionary<string, string> errors)
    {
        var fields = Fields(kind, form);
        var password = string.IsNullOrEmpty(form.Password) ? null : form.Password;
        // The form of a new account has the address for links in a hidden field, which a script fills.
        var origin = stored is null
            ? SiteAddress.Read(fields.Origin) ?? SiteAddress.Read(requestOrigin)
            : SiteAddress.Read(fields.Origin);
        if (origin is null)
        {
            errors["origin"] = MailWords.OriginError;
        }

        string host, from, to;
        string? user;
        int port;
        MailSecurity security;
        if (kind == MailKind.Other)
        {
            host = fields.Host;
            if (!IsHost(host))
            {
                errors["host"] = MailWords.HostError;
            }

            if (!int.TryParse(fields.Port, System.Globalization.NumberStyles.None, null, out port) || port is < 1 or > 65535)
            {
                errors["port"] = MailWords.PortError;
            }

            MailSecurity? chosen = fields.Security switch
            {
                "starttls" => MailSecurity.Starttls,
                "tls" => MailSecurity.Tls,
                "none" => MailSecurity.None,
                _ => null,
            };
            security = chosen ?? MailSecurity.Starttls;
            if (chosen is null)
            {
                errors["security"] = MailWords.Unexpected;
            }

            user = fields.User.Length == 0 ? null : fields.User;
            (from, to) = (fields.From, fields.To);
            if (!MailAddressRules.IsValid(from))
            {
                errors["from"] = MailWords.AddressError;
            }

            if (!MailAddressRules.IsValid(to))
            {
                errors["to"] = MailWords.AddressError;
            }
        }
        else
        {
            (host, port, security) = (PresetHost(kind), _presetPort, MailSecurity.Starttls);
            user = from = to = fields.Address;
            // Google shows its app password in groups.
            if (kind == MailKind.Gmail)
            {
                password = password?.Replace(" ", "", StringComparison.Ordinal);
                password = string.IsNullOrEmpty(password) ? null : password;
            }

            if (!MailAddressRules.IsValid(fields.Address))
            {
                errors["address"] = MailWords.AddressError;
            }
        }

        var keeps = false;
        if (user is null)
        {
            if (password is not null)
            {
                errors["user"] = MailWords.UserMissing;
            }
        }
        else if (password is null)
        {
            keeps = Keeps(stored, user, host, port, security);
            if (!keeps)
            {
                errors["password"] = MailWords.MissingPassword(kind, stored);
            }
        }

        return errors.Count > 0 ? null : new MailCandidate(kind, host, port, security, user, password, keeps, from, to, origin!);
    }

    /// <summary>Whether an empty password field would keep the stored one for what the form shows.</summary>
    public static bool Keeps(MailAccountInfo stored, MailFields form) =>
        form.Kind == MailKind.Other
            ? int.TryParse(form.Port, out var port) && string.Equals(form.Security, stored.Security.ToString(), StringComparison.OrdinalIgnoreCase)
                && Keeps(stored, form.User, form.Host, port, stored.Security)
            : Keeps(stored, form.Address, PresetHost(form.Kind), _presetPort, MailSecurity.Starttls);

    private static bool Keeps(MailAccountInfo? stored, string user, string host, int port, MailSecurity security) =>
        stored is { UserName: not null } && stored.UserName == user && stored.Host == host && stored.Port == port
            && stored.Security == security;

    private static bool IsHost(string host) =>
        host.Length is > 0 and <= 253
        && (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out _) || Uri.CheckHostName(host) == UriHostNameType.Dns);
}
