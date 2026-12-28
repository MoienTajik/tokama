using Tokama.Shared.Email;

namespace Tokama.Features.Notifications;

/// <summary>Whether email works, for the card's chip and the notices.</summary>
internal static class MailHealth
{
    /// <summary>True while the last failure is later than the last email that went out.</summary>
    public static bool IsFailing(MailAccountInfo account) =>
        account.LastFailedAt is { } failed && (account.LastSentAt is not { } sent || failed > sent);
}
