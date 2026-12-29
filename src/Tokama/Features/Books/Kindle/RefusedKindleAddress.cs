namespace Tokama.Features.Books.Kindle;

/// <summary>
/// What the reader typed as a Kindle address and Tokama refused, from the post to the page it redirects to. It waits here
/// because TempData holds flags only, never a reader's text. One person per installation, so one value is enough.
/// </summary>
public sealed class RefusedKindleAddress
{
    private const int _longest = 320;
    private string _typed = "";

    public void Keep(string? typed) =>
        Interlocked.Exchange(ref _typed, typed is null ? "" : typed[..Math.Min(typed.Length, _longest)]);

    /// <summary>Once: the next call gets an empty text.</summary>
    public string Take() => Interlocked.Exchange(ref _typed, "");
}
