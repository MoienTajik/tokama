using Tokama.Shared.SafeHttp;

namespace Tokama.Tests.Shared.SafeHttp;

public sealed class UrlRulesTests
{
    private const SafeHttpError _blocked = SafeHttpError.Blocked;
    private const SafeHttpError _invalid = SafeHttpError.InvalidUrl;

    public static TheoryData<string, bool, SafeHttpError?> Cases() => new()
    {
        // IP literals in every spelling.
        { "http://2130706433/", false, _blocked },
        { "http://0x7f.0.0.1/", false, _blocked },
        { "http://017700000001/", false, _blocked },
        { "http://0x7f000001/", false, _blocked },
        { "http://127.1/", false, _blocked },
        { "http://0/", false, _blocked },
        { "http://[::ffff:127.0.0.1]/", false, _blocked },
        { "http://[0:0:0:0:0:ffff:7f00:1]/", false, _blocked },
        { "http://127.0.0.1./", false, _blocked },
        { "http://[::127.0.0.1]/", false, _blocked },
        { "http://169.254.169.254/latest/meta-data/", false, _blocked },
        { "http://[fd00::1]/", false, _blocked },
        { "http://[fe80::1]/", false, _blocked },
        { "http://[fe80::1%25eth0]/", false, _invalid },
        // Names.
        { "http://localhost/", false, _blocked },
        { "http://LOCALHOST/", false, _blocked },
        { "http://localhost./", false, _blocked },
        { "http://\uFF4C\uFF4F\uFF43\uFF41\uFF4C\uFF48\uFF4F\uFF53\uFF54/", false, _blocked },
        { "http://a.localhost/", false, _blocked },
        { "http://printer.local/", false, _blocked },
        { "http://x.railway.internal/", false, _blocked },
        { "http://x.railway.internal./", false, _blocked },
        { "http://metadata.google.internal/", false, _blocked },
        { "http://printer.\uFF4C\uFF4F\uFF43\uFF41\uFF4C/", false, _blocked },
        { "http://printer\uFF0Elocal/", false, _blocked },
        // Names without a dot are internal service names: refused before DNS.
        { "http://postgres/", false, _blocked },
        { "http://postgres./", false, _blocked },
        { "http://POSTGRES/", false, _blocked },
        { "http://intranet/", false, _blocked },
        { "https://redis:443/", false, _blocked },
        { "http://postgres/", true, _blocked },
        // Ports.
        { "http://example.com:22/", false, _blocked },
        { "http://example.com:8080/", false, _blocked },
        { "https://example.com:8443/", false, _blocked },
        { "http://example.com:080/", false, null },
        { "https://example.com:443/", false, null },
        { "http://example.com/", false, null },
        { "http://b\u00FCcher.example/", false, null },
        { "http://xn--bcher-kva.example/", false, null },
        // Shape.
        { "http://user:pass@example.com/", false, _invalid },
        { "ftp://example.com/", false, _invalid },
        { "file:///etc/passwd", false, _invalid },
        { "/etc/passwd", false, _invalid },
        // The test flag exempts loopback IP literals only.
        { "http://127.0.0.1:5000/", true, null },
        { "http://127.0.0.1:5000/", false, _blocked },
        { "http://localhost:5000/", true, _blocked },
        { "http://10.0.0.1/", true, _blocked },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void Url_is_judged_correctly(string url, bool allowLoopback, SafeHttpError? expected) =>
        Assert.Equal(expected, UrlRules.Check(new Uri(url, UriKind.Absolute), allowLoopback));
}
