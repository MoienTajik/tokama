using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Tokama.Shared.Web.Styling;

internal static class StyleBundleEndpoint
{
    /// <summary>
    /// Serves the bundle at <c>/styles/{hash}/app.css</c>. The three encodings are made once, so a request costs
    /// nothing. Any other hash is a 404: the URL of an old bundle stays in the browser cache, not on the server.
    /// </summary>
    internal static void MapStyleBundle(this IEndpointRouteBuilder app)
    {
        var bundle = app.ServiceProvider.GetRequiredService<StyleBundle>();
        var plain = Encoding.UTF8.GetBytes(bundle.Css);
        var gzip = Compress(plain, stream => new GZipStream(stream, CompressionLevel.SmallestSize, leaveOpen: true));
        var brotli = Compress(plain, stream => new BrotliStream(stream, CompressionLevel.SmallestSize, leaveOpen: true));

        app.MapGet("/styles/{hash}/app.css", (HttpContext context, string hash) =>
        {
            if (!string.Equals(hash, bundle.Hash, StringComparison.Ordinal))
            {
                return Results.NotFound();
            }

            var accepted = context.Request.GetTypedHeaders().AcceptEncoding;
            var (body, encoding) =
                Accepts(accepted, "br") ? (brotli, "br") :
                Accepts(accepted, "gzip") ? (gzip, "gzip") :
                (plain, null);

            var headers = context.Response.Headers;
            headers.CacheControl = "public, max-age=31536000, immutable";
            headers.Vary = "Accept-Encoding";
            if (encoding is not null)
            {
                headers.ContentEncoding = encoding;
            }

            return Results.Bytes(body, "text/css; charset=utf-8");
        }).AllowAnonymous().ShortCircuit(); // answered by routing itself, like a static file: no session check, no rate limit
    }

    private static bool Accepts(IList<StringWithQualityHeaderValue> accepted, string coding) =>
        accepted.Any(a => a.Value.Equals(coding, StringComparison.OrdinalIgnoreCase) && (a.Quality ?? 1) > 0);

    private static byte[] Compress(byte[] bytes, Func<Stream, Stream> wrap)
    {
        using var output = new MemoryStream();
        using (var compressor = wrap(output))
        {
            compressor.Write(bytes);
        }

        return output.ToArray();
    }
}
