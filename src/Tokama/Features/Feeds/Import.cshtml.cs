using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tokama.Features.Feeds.Opml;

namespace Tokama.Features.Feeds;

/// <summary>What an import did, for the result page.</summary>
public sealed record ImportResult(ImportCounts Counts, IReadOnlyList<string> Invalid, bool Truncated);

// The request is capped well below the framework default; the handler then enforces the file's own limit.
[RequestSizeLimit(2 * 1024 * 1024)]
[RequestFormLimits(MultipartBodyLengthLimit = 2 * 1024 * 1024)]
public sealed partial class ImportModel(
    FeedStore store, IOptions<FeedsOptions> options, ILogger<ImportModel> logger)
    : PageModel
{
    public string? FileError { get; private set; }

    /// <summary>Set after an import: the page shows it in place of the form. Rendered in the response, never redirected to.</summary>
    public ImportResult? Result { get; private set; }

    public int Max => options.Value.Max;

    public async Task<IActionResult> OnPostAsync(IFormFile? file, CancellationToken ct)
    {
        if (file is null || file.Length == 0)
        {
            FileError = "Choose the OPML file to import.";
            return Page();
        }

        if (file.Length > FeedsLimits.OpmlMaxBytes)
        {
            FileError = "This file is larger than 1 MB. Export fewer feeds at a time, or remove the ones you don’t read.";
            return Page();
        }

        OpmlReadResult read;
        await using (var stream = file.OpenReadStream())
        {
            read = OpmlReader.Read(stream);
        }

        if (!read.Readable)
        {
            FileError = "Tokama can’t read this file. Check that it is the OPML file your reader exported.";
            return Page();
        }

        if (read.Addresses.Count == 0)
        {
            FileError = "This file has no feeds in it. Check that it is the OPML file your reader exported.";
            return Page();
        }

        var classified = OpmlReader.Classify(read.Addresses);
        var counts = await store.ImportAsync(classified.Feeds, ct);
        LogImport(logger, counts.Added, counts.Already, counts.OverCap);
        Result = new ImportResult(counts, classified.Invalid, read.Truncated);
        return Page();
    }

    // Numbers only: an address can hold a secret. The line is for finding abuse of the import.
    [LoggerMessage(Level = LogLevel.Information, Message = "Feed import: {Added} added, {Already} already followed, {OverCap} over the cap")]
    private static partial void LogImport(ILogger logger, int added, int already, int overCap);
}
