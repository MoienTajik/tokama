using System.Text.RegularExpressions;
using ArchUnitNET.xUnitV3;
using Tokama.Shared.Hosting;
using static ArchUnitNET.Fluent.ArchRuleDefinition;
using ArchLoader = ArchUnitNET.Loader.ArchLoader;

namespace Tokama.Tests.Architecture;

/// <summary>
/// Only the guarded client may touch raw HTTP or sockets. Each later user of HTTP adds one line to
/// <see cref="_allowed"/> in its own PR; a new entry needs a security review.
/// </summary>
public sealed class OutboundHttpTests
{
    private static readonly (string Namespace, string Reason)[] _allowed =
    [
        ("Tokama.Shared.SafeHttp", "guarded client for user-supplied URLs"),
        ("Tokama.Shared.Ai.Providers", "fixed provider endpoints"),
        ("Tokama.Shared.Email", "the owner's own mail server"),
        ("Tokama.Shared.GitHub", "GitHub's API, fixed address"),
    ];

    private static readonly string _forbidden =
        @"^(System\.Net\.Http\.[^.]+|System\.Net\.Sockets\.[^.]+|System\.Net\.WebSockets\.[^.]+|System\.Net\.Quic\.[^.]+|System\.Net\.Mail\.SmtpClient|System\.Net\.NetworkInformation\.Ping|MailKit\..+|System\.Net\.(WebClient|WebRequest|HttpWebRequest|FtpWebRequest|FileWebRequest|Dns))$";

    private static readonly ArchUnitNET.Domain.Architecture _arch = new ArchLoader().LoadAssemblies(
        typeof(TokamaHost).Assembly,
        typeof(Tokama.Web.Program).Assembly).Build();

    [global::Xunit.Fact]
    public void Only_allow_listed_namespaces_depend_on_raw_http_or_sockets() =>
        Types().That().DoNotResideInNamespaceMatching(string.Join('|', _allowed.Select(a => $@"^{Regex.Escape(a.Namespace)}(\..*)?$")))
            .Should().NotDependOnAnyTypesThat().HaveFullNameMatching(_forbidden)
            .Check(_arch);

    [global::Xunit.Fact]
    public void Every_allow_listed_namespace_is_under_Shared() =>
        global::Xunit.Assert.All(_allowed,
            a => global::Xunit.Assert.StartsWith("Tokama.Shared.", a.Namespace, StringComparison.Ordinal));
}
