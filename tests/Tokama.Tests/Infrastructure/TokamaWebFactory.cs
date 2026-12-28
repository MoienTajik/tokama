using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Tokama.Shared.Data;
using Tokama.Tests.Shared.Ai;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// The real web host against a test database, with a fake clock and, by default, header-based sign-in
/// (see <see cref="TestAuthHandler"/>; other modes: <see cref="TestSignIn"/>). Extra settings are passed as
/// configuration, e.g. <c>Auth:Enabled=false</c>. No worker runs.
/// Tests with a real cookie jar pass the real current time as <c>clockStart</c>.
/// </summary>
public sealed class TokamaWebFactory : WebApplicationFactory<Tokama.Web.Program>
{
    private readonly string _connectionString;
    private readonly IReadOnlyDictionary<string, string?>? _settings;
    private readonly TestSignIn _signIn;
    private readonly Action<IServiceCollection>? _testServices;

    /// <param name="testServices">Registered after the app's own, so they win (a fake DNS resolver, loopback for SafeHttp).</param>
    public TokamaWebFactory(
        string connectionString,
        IReadOnlyDictionary<string, string?>? settings = null,
        TestSignIn signIn = TestSignIn.Header,
        DateTimeOffset? clockStart = null,
        Action<IServiceCollection>? testServices = null)
    {
        _connectionString = connectionString;
        _settings = settings;
        _signIn = signIn;
        _testServices = testServices;
        Clock = new FakeTimeProvider(clockStart ?? new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

        // https: antiforgery cookies are Secure, so forms only work over https. Set here, not in ConfigureWebHost:
        // that runs when the first client (or the server) is created, after this value is already needed.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    public FakeTimeProvider Clock { get; }

    /// <summary>Every log line of the host (at the level the host's filters allow).</summary>
    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Tokama", _connectionString);
        builder.UseSetting("Shared:DataFolder", TestDataFolder.For(_connectionString));
        foreach (var (key, value) in _settings ?? new Dictionary<string, string?>())
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            if (_signIn == TestSignIn.Header)
            {
                services.AddAuthentication(TestAuthHandler.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { });
            }

            if (_signIn == TestSignIn.Cookie)
            {
                TestCookieSignIn.Register(services);
            }
        });

        builder.ConfigureTestServices(services =>
        {
            services.ConfigureDbContext<TokamaDbContext>(o => o.AddInterceptors(WaitingWriters.Of(_connectionString)));
            _testServices?.Invoke(services);
            TestHosts.KeepWorkers(services);
        });
    }

    /// <summary>A browser: no automatic redirects (a test follows each hop), cookies kept, https.</summary>
    public HttpClient CreateSignInClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = true,
            BaseAddress = new Uri("https://localhost"),
        });

    /// <summary>A client that is signed in by the test header.</summary>
    public HttpClient CreateSignedInClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.HeaderName, "1");
        return client;
    }
}
