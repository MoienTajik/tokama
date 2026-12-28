using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;
using Tokama.Shared.Web.Styling;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.Web;

public sealed partial class StyleBundleTests(TestDb db) : IClassFixture<TestDb>
{
    private static readonly StyleFile[] _files =
    [
        new("Styles/Features/Appearance/appearance.css", ".appearance { }"),
        new("Styles/Shared/Components/Card/card.css", ".card { }"),
        new("Styles/Shared/Base/reset.css", "* { }"),
        new("Styles/Shared/Tokens/Themes/light.css", ":root[data-theme=\"light\"] { --color-bg: LIGHT; }"),
        new("Styles/Shared/Tokens/Themes/dark.css", ":root, :root[data-theme=\"dark\"] { --color-bg: DARK; }"),
        new("Styles/Shared/Tokens/tokens.css", ":root { --space-1: 2px; }"),
    ];

    [Fact]
    public void Layers_are_declared_first_and_files_follow_in_layer_order()
    {
        var css = StyleBundle.Compose(_files, _ => true).Css;

        Assert.StartsWith("@layer tokens, base, components, features;\n", css, StringComparison.Ordinal);
        var token = css.IndexOf("--space-1", StringComparison.Ordinal);
        var theme = css.IndexOf("--color-bg: DARK", StringComparison.Ordinal);
        var baseRule = css.IndexOf("* { }", StringComparison.Ordinal);
        var component = css.IndexOf(".card", StringComparison.Ordinal);
        var feature = css.IndexOf(".appearance", StringComparison.Ordinal);
        Assert.True(token < theme && theme < baseRule && baseRule < component && component < feature);
    }

    [Fact]
    public void Disabled_feature_is_left_out_and_enabled_feature_is_in()
    {
        var on = StyleBundle.Compose(_files, name => name == "Appearance").Css;
        var off = StyleBundle.Compose(_files, _ => false).Css;

        Assert.Contains(".appearance", on, StringComparison.Ordinal);
        Assert.DoesNotContain(".appearance", off, StringComparison.Ordinal);
        Assert.Contains(".card", off, StringComparison.Ordinal);
    }

    [Fact]
    public void System_block_follows_the_light_values_when_the_device_prefers_light()
    {
        var css = StyleBundle.Compose(_files, _ => true).Css;

        Assert.Contains(
            "@media (prefers-color-scheme: light) {\n:root[data-theme=\"system\"], :root:not([data-theme])",
            css,
            StringComparison.Ordinal);
        Assert.Equal(2, Regex.Count(css, "--color-bg: LIGHT"));   // the light theme and the system block
        Assert.True(css.IndexOf("system: Styles/Shared/Tokens/Themes/light.css", StringComparison.Ordinal)
            > css.IndexOf("--color-bg: DARK", StringComparison.Ordinal));
    }

    [Fact]
    public void Themes_list_system_first_then_the_theme_files()
    {
        Assert.Equal(["system", "dark", "light"], StyleBundle.Compose(_files, _ => true).Themes);
    }

    [Fact]
    public void Bundle_without_a_light_theme_has_no_system_block()
    {
        var css = StyleBundle.Compose([.. _files.Where(f => !f.Path.EndsWith("light.css", StringComparison.Ordinal))], _ => true).Css;

        Assert.DoesNotContain("prefers-color-scheme", css, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Styles/stray.css")]
    [InlineData("Styles/Shared/Tokens/Deep/x.css")]
    [InlineData("Styles/Shared/Base/Deep/x.css")]
    [InlineData("Styles/Features/x.css")]
    public void Path_outside_the_styles_tree_throws(string path)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => StyleBundle.Compose([new StyleFile(path, "")], _ => true));

        Assert.Contains(path, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Hash_is_16_lowercase_hex_and_follows_the_content()
    {
        var a = StyleBundle.Compose(_files, _ => true);
        var same = StyleBundle.Compose([.. _files], _ => true);
        var changed = StyleBundle.Compose([.. _files.Select(f => f.Path.EndsWith("card.css", StringComparison.Ordinal) ? f with { Css = ".cards { }" } : f)], _ => true);

        Assert.Matches("^[0-9a-f]{16}$", a.Hash);
        Assert.Equal(a.Hash, same.Hash);
        Assert.NotEqual(a.Hash, changed.Hash);
        Assert.Equal($"/styles/{a.Hash}/app.css", a.Href);
    }

    [Fact]
    public async Task A_page_links_one_stylesheet_and_it_is_served_anonymously_and_cached()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var (href, _) = await GetBundleAsync(client);
        var response = await client.GetAsync(href, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/css", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("public, max-age=31536000, immutable", response.Headers.CacheControl?.ToString());
        Assert.Contains("Accept-Encoding", response.Headers.Vary);
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task Compressed_response_decodes_to_the_plain_bundle(string coding)
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        var (href, _) = await GetBundleAsync(client);

        var plain = await client.GetStringAsync(href, TestContext.Current.CancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Get, href);
        request.Headers.TryAddWithoutValidation("Accept-Encoding", coding);
        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);
        await using var body = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
        await using Stream decoder = coding == "br" ? new BrotliStream(body, CompressionMode.Decompress) : new GZipStream(body, CompressionMode.Decompress);
        using var reader = new StreamReader(decoder);

        Assert.Equal(coding, Assert.Single(response.Content.Headers.ContentEncoding));
        Assert.Equal(plain, await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Refused_encoding_gets_the_plain_bundle()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();
        var (href, _) = await GetBundleAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Get, href);
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "br;q=0, gzip;q=0");

        var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Empty(response.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task Wrong_hash_gives_404()
    {
        await using var factory = new TokamaWebFactory(db.ConnectionString);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/styles/0000000000000000/app.css", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Disabled_feature_leaves_its_rules_out_of_the_bundle()
    {
        await using var on = new TokamaWebFactory(db.ConnectionString);
        await using var off = new TokamaWebFactory(db.ConnectionString, new Dictionary<string, string?> { ["Auth:Enabled"] = "false" });
        using var onClient = on.CreateClient();
        using var offClient = off.CreateClient();

        var (onHref, onCss) = await GetBundleAsync(onClient);
        var (offHref, offCss) = await GetBundleAsync(offClient, "/no-such-page");

        Assert.Contains(".auth__card", onCss, StringComparison.Ordinal);
        Assert.DoesNotContain(".auth__card", offCss, StringComparison.Ordinal);
        Assert.NotEqual(onHref, offHref);
    }

    private static async Task<(string Href, string Css)> GetBundleAsync(HttpClient client, string page = "/signin")
    {
        using var response = await client.GetAsync(page, TestContext.Current.CancellationToken);
        var html = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var links = BundleLinkRegex().Matches(html);
        var href = Assert.Single(links).Groups[1].Value;
        Assert.Single(StylesheetLinkRegex().Matches(html));
        return (href, await client.GetStringAsync(href, TestContext.Current.CancellationToken));
    }

    [GeneratedRegex("href=\"(/styles/[0-9a-f]{16}/app\\.css)\"")]
    private static partial Regex BundleLinkRegex();

    [GeneratedRegex("rel=\"stylesheet\"")]
    private static partial Regex StylesheetLinkRegex();
}
