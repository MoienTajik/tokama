namespace Tokama.Features.Notifications;

/// <summary>What the page calls the emails that one choice turns on and off. Without the weekly book, it doesn't name it.</summary>
internal sealed record EmailWords(string Label, string Help, string On, string Off)
{
    public static EmailWords For(bool books) => books ? _both : _digest;

    private static readonly EmailWords _digest = new(
        "Email me when a digest is ready",
        "A short email with the headline and the top three picks.",
        "Saved. You’ll get an email when a digest is ready.",
        "Saved. No more digest emails.");

    private static readonly EmailWords _both = new(
        "Email me when a digest or my weekly book is ready",
        "A short email: a digest’s headline and top three picks, or the book’s title and length.",
        "Saved. You’ll get an email when a digest or your weekly book is ready.",
        "Saved. No more emails when a digest or your weekly book is ready.");
}
