using System.Diagnostics;
using System.Text.Encodings.Web;
using Tokama.Features.Updates;

namespace Tokama.Tests.Features.Updates;

/// <summary>What the page makes of a release's text, which is untrusted.</summary>
public sealed class ReleaseNotesTests
{
    private const string _repo = "https://github.com/MojtabaTajik/tokama";

    [Theory]
    [InlineData("## New", "<h3 class=\"updates__notes-title\">New</h3>")]
    [InlineData("## New\n### Feeds\n#### RSS\n# Top",
        "<h3 class=\"updates__notes-title\">New</h3><h4 class=\"updates__notes-subtitle\">Feeds</h4><h4 class=\"updates__notes-subtitle\">RSS</h4><h3 class=\"updates__notes-title\">Top</h3>")]
    [InlineData("one\ntwo\n\nthree", "<p class=\"updates__notes-text\">one\ntwo</p><p class=\"updates__notes-text\">three</p>")]
    [InlineData("- a\n* b\n  goes on\n\n+ c\nafter",
        "<ul class=\"updates__notes-list\"><li>a</li><li>b\ngoes on</li><li>c</li></ul><p class=\"updates__notes-text\">after</p>")]
    [InlineData("- a\n  - deeper", "<ul class=\"updates__notes-list\"><li>a</li><li>deeper</li></ul>")]
    [InlineData("a **bold `x`** word", "<p class=\"updates__notes-text\">a <strong>bold <code>x</code></strong> word</p>")]
    [InlineData("`**<b>**` and `` a`b ``", "<p class=\"updates__notes-text\"><code>**<b>**</code> and <code>a`b</code></p>")]
    [InlineData("```sh\nsudo <x>\n\n  - no list **here**\n```",
        "<pre class=\"updates__notes-code\"><code>sudo <x>\n\n  - no list **here**</code></pre>")]
    [InlineData("[**the** guide](" + _repo + "/blob/main/docs/install.md#update)",
        "<p class=\"updates__notes-text\"><a href=\"" + _repo + "/blob/main/docs/install.md#update\" rel=\"noopener noreferrer\"><strong>the</strong> guide</a></p>")]
    // A fence under a nested bullet is indented further than at the top.
    [InlineData("- a\n  - b\n\n      ```sh\n      docker compose stop\n      docker compose up -d\n      ```",
        "<ul class=\"updates__notes-list\"><li>a</li><li>b</li></ul><pre class=\"updates__notes-code\"><code>docker compose stop\ndocker compose up -d</code></pre>")]
    public void Each_element(string notes, string html) => Assert.Equal(html, Inner(notes));

    // On the HTML as it is sent: decoded, a tag and its encoded text look the same.
    [Theory]
    [InlineData("`<b>`", "<p class=\"updates__notes-text\"><code>&lt;b&gt;</code></p>")]
    [InlineData("```\n<b>\n```", "<pre class=\"updates__notes-code\"><code>&lt;b&gt;</code></pre>")]
    public void Code_is_encoded(string notes, string html) =>
        Assert.Equal($"<div class=\"updates__notes\">{html}</div>", Raw(notes));

    [Theory]
    [InlineData(_repo)]
    [InlineData(_repo + "/releases")]
    [InlineData("https://tokama.ai")]
    [InlineData("https://tokama.ai/install.sh?a=1")]
    public void A_link_to_our_own_pages_is_a_link(string address) =>
        Assert.Contains($"<a href=\"{address}\" rel=\"noopener noreferrer\">here</a>", Inner($"[here]({address})"), StringComparison.Ordinal);

    [Theory]
    [InlineData("javascript:alert`1`")]
    [InlineData("JavaScript:void")]
    [InlineData("data:text/html,<script>")]
    [InlineData("http://tokama.ai/")]
    [InlineData("//tokama.ai/")]
    [InlineData("/settings/account")]
    [InlineData("HTTPS://tokama.ai/")]
    [InlineData("https://TOKAMA.AI/")]
    [InlineData("https://www.tokama.ai/")]
    [InlineData("https://tokama.ai./")]
    [InlineData("https://tokama.ai.evil.example/")]
    [InlineData("https://eviltokama.ai/")]
    [InlineData("https://tokama.ai:8443/")]
    [InlineData("https://tokama.ai:443/")]
    [InlineData("https://tokama.ai@evil.example/")]
    [InlineData("https://user@tokama.ai/")]
    [InlineData("https://@tokama.ai/")]
    [InlineData("https://tokama.ai@tokama.ai/")]
    [InlineData("https://tokama.ai:x@tokama.ai/")]
    [InlineData("https://github.com@github.com/MojtabaTajik/tokama")]
    [InlineData("https://xn--tkama-9ta.ai/")]
    [InlineData("https://tоkama.ai/")] // a Cyrillic o
    [InlineData("https://evil.example\\@tokama.ai/")]
    [InlineData("https://github.com/")]
    [InlineData("https://github.com/other/repo")]
    [InlineData("https://github.com/MojtabaTajik/tokama-evil")]
    [InlineData("https://github.com/mojtabatajik/tokama")]
    [InlineData("https://github.com@evil.example/MojtabaTajik/tokama")]
    [InlineData("https://github.com.evil.example/MojtabaTajik/tokama")]
    [InlineData(_repo + "/../../evil/repo")]
    [InlineData(_repo + "/%2e%2e/%2e%2e/evil")]
    [InlineData(_repo + "%2f..%2fevil")]
    public void Any_other_link_shows_its_text_and_its_address_as_text(string address)
    {
        var html = Inner($"[here]({address})");

        Assert.DoesNotContain("<a ", html, StringComparison.Ordinal);
        Assert.Equal($"<p class=\"updates__notes-text\">here ({address})</p>", html);
    }

    [Theory]
    [InlineData("<script>alert(1)</script>")]
    [InlineData("<a href=\"https://evil.example\">b</a> <img src=x onerror=alert(1)>")]
    [InlineData("![logo](https://evil.example/x.png)")]
    [InlineData("![ours](https://tokama.ai/x.png)")]
    [InlineData("| a | b |\n|---|---|\n| 1 | 2 |")]
    [InlineData("1. first\n2. second")]
    [InlineData("> quoted")]
    [InlineData("<https://evil.example> https://tokama.ai")]
    [InlineData("**open and `never closed")]
    [InlineData("a ** b ** c, ****, ***x***, __init__")]
    [InlineData("```\nnever closed")]
    [InlineData("[no end](https://tokama.ai [a](b c) [](x) [x]() [x] (y)")]
    public void Everything_else_is_the_text_it_is(string notes) =>
        Assert.Equal($"<p class=\"updates__notes-text\">{notes}</p>", Inner(notes));

    [Theory]
    [InlineData("**a **b** c**", "**a <strong>b</strong> c**")]
    [InlineData("[[a](b)](c)", "[a (b)](c)")]
    [InlineData("[![badge](https://evil.example/i.png)](https://tokama.ai)", "[![badge](https://evil.example/i.png)](https://tokama.ai)")]
    public void Nested_marks_stay_flat(string notes, string shown) =>
        Assert.Equal($"<p class=\"updates__notes-text\">{shown}</p>", Inner(notes));

    [Theory]
    [InlineData("*")]
    [InlineData("**")]
    [InlineData("** a")]
    [InlineData("[")]
    [InlineData("[a](")]
    [InlineData("`")]
    [InlineData("`a``")]
    [InlineData("```\n")]
    [InlineData("```x\n````\n")]
    [InlineData("- [`**")]
    [InlineData("#")]
    public void Four_thousand_characters_of_marks_take_no_time(string piece)
    {
        var notes = string.Concat(Enumerable.Repeat(piece, 4000 / piece.Length));
        var watch = Stopwatch.StartNew();

        for (var i = 0; i < 20; i++)
        {
            Inner(notes);
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public void The_text_of_release_1_0_0()
    {
        const string notes = """
            This is the first release of Tokama. It reads your RSS feeds, ranks what is new against a plain list of what you care about, and puts the picks on one page. You run it yourself, on your own machine, and each installation is for one person.

            ## Install

            You need Docker with Compose and an API key from Anthropic. On Windows, run this in WSL.

            ```sh
            curl -fsSL https://tokama.ai/install.sh | sh
            ```

            The script makes a folder called `tokama`, starts Tokama and tells you where to open it. Open it right away and choose your password, because until you do, anyone who can open the page can choose it.

            Don't run this on a server that the internet can reach. The [install guide](https://github.com/MojtabaTajik/tokama/blob/main/docs/install.md) has separate steps for that, and the same steps by hand if you don't like piping a script into your shell.

            ## What it does

            - It writes a digest on your schedule. Every pick says why it matters to you and quotes its source, and code checks the quote word for word.
            - The browser extension saves the page you're on, and you get a short note about it. It isn't in the Chrome Web Store yet, so for now you load it from `save-to-tokama.zip` below.
            - Once a week it can make a book from what you marked "Worth it". Download it or have it sent to your Kindle.
            - Digests can also come by email, through your own mail account.
            - It can read feeds from your own network after you allow the address.
            - It copies your data every night, and there is a command to put a copy back.

            ## What leaves your machine

            The texts of your feeds and your list of interests go to Anthropic, which does the ranking and writing. You pay for that through your own API key.

            Once a day, Tokama asks GitHub whether there is a new version. You can turn that off on the About page.

            If something doesn't work, please [open an issue](https://github.com/MojtabaTajik/tokama/issues).
            """;

        Assert.Equal(
            """
            <p class="updates__notes-text">This is the first release of Tokama. It reads your RSS feeds, ranks what is new against a plain list of what you care about, and puts the picks on one page. You run it yourself, on your own machine, and each installation is for one person.</p><h3 class="updates__notes-title">Install</h3><p class="updates__notes-text">You need Docker with Compose and an API key from Anthropic. On Windows, run this in WSL.</p><pre class="updates__notes-code"><code>curl -fsSL https://tokama.ai/install.sh | sh</code></pre><p class="updates__notes-text">The script makes a folder called <code>tokama</code>, starts Tokama and tells you where to open it. Open it right away and choose your password, because until you do, anyone who can open the page can choose it.</p><p class="updates__notes-text">Don't run this on a server that the internet can reach. The <a href="https://github.com/MojtabaTajik/tokama/blob/main/docs/install.md" rel="noopener noreferrer">install guide</a> has separate steps for that, and the same steps by hand if you don't like piping a script into your shell.</p><h3 class="updates__notes-title">What it does</h3><ul class="updates__notes-list"><li>It writes a digest on your schedule. Every pick says why it matters to you and quotes its source, and code checks the quote word for word.</li><li>The browser extension saves the page you're on, and you get a short note about it. It isn't in the Chrome Web Store yet, so for now you load it from <code>save-to-tokama.zip</code> below.</li><li>Once a week it can make a book from what you marked "Worth it". Download it or have it sent to your Kindle.</li><li>Digests can also come by email, through your own mail account.</li><li>It can read feeds from your own network after you allow the address.</li><li>It copies your data every night, and there is a command to put a copy back.</li></ul><h3 class="updates__notes-title">What leaves your machine</h3><p class="updates__notes-text">The texts of your feeds and your list of interests go to Anthropic, which does the ranking and writing. You pay for that through your own API key.</p><p class="updates__notes-text">Once a day, Tokama asks GitHub whether there is a new version. You can turn that off on the About page.</p><p class="updates__notes-text">If something doesn't work, please <a href="https://github.com/MojtabaTajik/tokama/issues" rel="noopener noreferrer">open an issue</a>.</p>
            """,
            Inner(notes));
    }

    /// <summary>The elements inside the notes' block, with the text decoded so that it reads as on the page.</summary>
    private static string Inner(string notes)
    {
        var html = Raw(notes);
        const string start = "<div class=\"updates__notes\">";
        Assert.StartsWith(start, html, StringComparison.Ordinal);
        return System.Net.WebUtility.HtmlDecode(html[start.Length..^"</div>".Length]);
    }

    private static string Raw(string notes)
    {
        using var writer = new StringWriter();
        ReleaseNotesHtml.Render(notes).WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }
}
