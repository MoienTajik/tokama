namespace Tokama.Features.Saves;

/// <summary>The body of <c>POST /api/saves</c>. A page sends <c>Text</c>, a video sends <c>Segments</c>.</summary>
internal sealed record SaveRequest(
    string? Url = null, string? Title = null, string? Kind = null, string? Text = null, IReadOnlyList<SaveSegment?>? Segments = null);

/// <param name="T">Whole seconds from the start of the video.</param>
internal sealed record SaveSegment(int? T = null, string? Text = null);
