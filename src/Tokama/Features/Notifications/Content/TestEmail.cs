namespace Tokama.Features.Notifications.Content;

/// <summary>The email that proves an account works. Its button shows whether the address for links is right.</summary>
internal static class TestEmail
{
    public static Email For(Uri site) => new(
        "A test from Tokama",
        "A test from Tokama",
        "This is a test from Tokama. Your mail account works.",
        [],
        "Open Tokama",
        site,
        "");
}
