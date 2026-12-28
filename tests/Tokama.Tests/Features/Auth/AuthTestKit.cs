using Microsoft.AspNetCore.Builder;
using Tokama.Features.Auth;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Tests.Infrastructure;
using Tokama.Tests.NavLinkProbe;
using Tokama.Tests.Probe;

namespace Tokama.Tests.Features.Auth;

/// <summary>Settings that let every log line through, so that what the framework writes is read too.</summary>
internal static class TestLogs
{
    // The host quiets ASP.NET Core by a category of its own, which the default level does not reach.
    public static readonly Dictionary<string, string?> Everything = new()
    {
        ["Logging:LogLevel:Default"] = "Trace",
        ["Logging:LogLevel:Microsoft.AspNetCore"] = "Trace",
    };
}

/// <summary>Hosts, seed data and names that the Auth tests share.</summary>
internal static class AuthTestKit
{
    public static DateTimeOffset Now => TestNames.Now;

    /// <summary>A web host with Auth and the probe endpoints, with the real session cookie.</summary>
    public static Task<WebApplication> StartAsync(TestDb db, params (string Key, string Value)[] settings) =>
        TestHosts.StartWebAsync(
            db.ConnectionString,
            settings.ToDictionary(s => s.Key, s => (string?)s.Value),
            TestSignIn.Cookie,
            Now,
            new AuthFeature(),
            new NavLinkProbeFeature(NavArea.Settings, "clock"),
            new ProbeFeature());

    public static string Unique(string prefix = "user") => TestNames.Unique(prefix);

    public static string UniqueEmail() => TestNames.UniqueEmail();
}
