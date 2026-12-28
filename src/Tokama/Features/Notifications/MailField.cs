using Tokama.Shared.Data.Entities;

namespace Tokama.Features.Notifications;

/// <summary>One field of the mail form.</summary>
/// <param name="AppPasswordFor">iCloud or Gmail: the line under the field says where the app password is made.</param>
public sealed record MailField(
    string Name, string Label, string Value, IReadOnlyDictionary<string, string> Errors, string Type = "text",
    string? Placeholder = null, string? Help = null, MailKind? AppPasswordFor = null);
