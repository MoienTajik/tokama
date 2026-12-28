using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.SafeHttp;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Shared.SafeHttp;

/// <summary>The one way to the owner's own network, over real sockets: what stays refused matters most.</summary>
public sealed class HomeHostTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Names to addresses, and every allowed connection goes to one server on loopback.</summary>
    private sealed class Net(LocalHttpServer server) : IDnsResolver
    {
        public ConcurrentDictionary<string, IPAddress[]> Names { get; } = new();

        public ConcurrentQueue<string> Connections { get; } = new();

        public ConcurrentQueue<string> Lookups { get; } = new();

        public Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
        {
            Lookups.Enqueue(host);
            return Names.TryGetValue(host, out var found)
                ? Task.FromResult(found)
                : throw new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.HostNotFound);
        }

        public ServiceProvider Services()
        {
            var services = new ServiceCollection();
            services.AddSingleton<IDnsResolver>(this);
            services.AddSingleton(new SafeHttpTestOptions
            {
                RouteForTests = to =>
                {
                    Connections.Enqueue(to.ToString());
                    return new IPEndPoint(IPAddress.Loopback, server.Port);
                },
            });
            services.AddSafeHttp();
            return services.BuildServiceProvider();
        }
    }

    private static Task<LocalHttpServer> ServerAsync() => LocalHttpServer.StartAsync(app => app.Run(context =>
    {
        // "/to?u=…" redirects, everything else answers.
        if (context.Request.Path == "/to")
        {
            context.Response.StatusCode = 301;
            context.Response.Headers.Location = context.Request.Query["u"].ToString();
            return Task.CompletedTask;
        }

        return context.Response.WriteAsync("ok");
    }));

    private static Uri To(string from, string to) => new($"{from}/to?u={Uri.EscapeDataString(to)}");

    private static async Task<(SafeResponse Response, Net Net, LocalHttpServer Server)> GetAsync(
        string url, string? home, params (string Name, string Ip)[] names)
    {
        var server = await ServerAsync();
        var net = new Net(server);
        foreach (var group in names.GroupBy(n => n.Name))
        {
            net.Names[group.Key] = [.. group.Select(n => IPAddress.Parse(n.Ip))];
        }

        using var services = net.Services();
        var response = await services.GetRequiredService<SafeHttpClient>().GetAsync(
            new Uri(url), new SafeRequestOptions { Home = home is null ? null : HomeHost.Of(new Uri(home)) }, Ct);
        return (response, net, server);
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080/feed", "192.168.1.20:8080")]
    [InlineData("http://10.1.2.3/feed", "10.1.2.3:80")]
    [InlineData("http://172.17.0.2:3000/feed", "172.17.0.2:3000")]
    [InlineData("http://100.101.102.103/feed", "100.101.102.103:80")]
    [InlineData("http://[::ffff:192.168.1.20]:8080/feed", "192.168.1.20:8080")]
    [InlineData("http://nas:8080/feed", "192.168.1.20:8080")]
    [InlineData("http://NAS.local.:8080/feed", "192.168.1.20:8080")]
    [InlineData("http://rss.internal/feed", "192.168.1.20:80")]
    [InlineData("http://nas.example:8443/feed", "192.168.1.20:8443")]
    public async Task An_allowed_host_is_read(string url, string connected)
    {
        var (response, net, server) = await GetAsync(
            url, url, ("nas", "192.168.1.20"), ("nas.local", "192.168.1.20"), ("rss.internal", "192.168.1.20"), ("nas.example", "192.168.1.20"));
        await using var _ = server;

        Assert.True(response.IsSuccess, $"{response.Error}");
        Assert.Equal(connected, Assert.Single(net.Connections));
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080/x", null)] // nothing allowed
    [InlineData("http://nas:8080/x", null)]
    [InlineData("http://nas.example/x", null)]
    [InlineData("http://192.168.1.20:8081/x", "http://192.168.1.20:8080")] // another port
    [InlineData("http://192.168.1.20/x", "http://192.168.1.20:8080")]
    [InlineData("https://nas.example/x", "http://nas.example")]
    [InlineData("http://192.168.1.21:8080/x", "http://192.168.1.20:8080")] // another host
    [InlineData("http://192.168.1.20:8080/x", "http://nas.example:8080")] // the same machine under another name
    [InlineData("http://a.nas.example/x", "http://nas.example")]
    [InlineData("http://127.0.0.1:8080/x", "http://127.0.0.1:8080")] // never, even when a row says so
    [InlineData("http://localhost:8080/x", "http://localhost:8080")]
    [InlineData("http://a.localhost:8080/x", "http://a.localhost:8080")]
    [InlineData("http://[::1]:8080/x", "http://[::1]:8080")]
    [InlineData("http://[::ffff:127.0.0.1]:8080/x", "http://[::ffff:127.0.0.1]:8080")]
    [InlineData("http://0.0.0.0:8080/x", "http://0.0.0.0:8080")]
    [InlineData("http://2130706433:8080/x", "http://2130706433:8080")]
    [InlineData("http://169.254.169.254/x", "http://169.254.169.254")]
    [InlineData("http://[fe80::1]/x", "http://[fe80::1]")]
    [InlineData("http://224.0.0.1/x", "http://224.0.0.1")]
    [InlineData("http://[64:ff9b::c0a8:114]/x", "http://[64:ff9b::c0a8:114]")] // NAT64 of 192.168.1.20
    [InlineData("http://[2002:c0a8:114::1]/x", "http://[2002:c0a8:114::1]")] // 6to4 of it
    [InlineData("http://loop.example:8080/x", "http://loop.example:8080")] // names that lead there
    [InlineData("http://meta.example:8080/x", "http://meta.example:8080")]
    [InlineData("http://mapped.example:8080/x", "http://mapped.example:8080")]
    [InlineData("http://public.example:8080/x", "http://public.example:8080")] // the port rule stays for the internet
    public async Task Everything_else_stays_refused(string url, string? allowed)
    {
        var (response, net, server) = await GetAsync(
            url, allowed, ("nas", "192.168.1.20"), ("nas.example", "192.168.1.20"), ("a.nas.example", "192.168.1.20"),
            ("loop.example", "127.0.0.1"), ("meta.example", "169.254.169.254"), ("mapped.example", "::ffff:127.0.0.1"),
            ("public.example", "93.184.215.14"));
        await using var _ = server;

        Assert.Equal(SafeHttpError.Blocked, response.Error);
        Assert.Empty(net.Connections);
        Assert.Equal(0, server.Requests);
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080/x")]
    [InlineData("http://nas.example/x")]
    [InlineData("http://nas:8080/x")]
    [InlineData("http://[::ffff:192.168.1.20]:8080/x")]
    [InlineData("http://[fd00::5]:8080/x")]
    public async Task A_public_feed_cannot_redirect_to_the_own_network(string target)
    {
        var (response, net, server) = await GetAsync(
            To("http://public.example", target).AbsoluteUri, null,
            ("public.example", "93.184.215.14"), ("nas.example", "192.168.1.20"), ("nas", "192.168.1.20"));
        await using var _ = server;

        Assert.Equal(SafeHttpError.Blocked, response.Error);
        Assert.Equal("93.184.215.14:80", Assert.Single(net.Connections));
    }

    [Fact]
    public async Task The_permission_ends_at_the_first_other_host_and_does_not_come_back()
    {
        const string Home = "http://nas.example:8080";
        (string, string)[] names = [("nas.example", "192.168.1.20"), ("public.example", "93.184.215.14")];

        var (same, _, s1) = await GetAsync(To(Home, "/feed").AbsoluteUri, Home, names);
        await using var a = s1;
        Assert.True(same.IsSuccess);

        var (port, n2, s2) = await GetAsync(To(Home, "http://nas.example/feed").AbsoluteUri, Home, names);
        await using var b = s2;
        Assert.Equal(SafeHttpError.Blocked, port.Error);
        Assert.Single(n2.Connections);

        var (away, n3, s3) = await GetAsync(To(Home, "http://public.example/feed").AbsoluteUri, Home, names);
        await using var c = s3;
        Assert.True(away.IsSuccess);
        Assert.Equal(["192.168.1.20:8080", "93.184.215.14:80"], n3.Connections);

        var back = To("http://public.example", Home + "/feed").AbsoluteUri;
        var (returned, n4, s4) = await GetAsync(To(Home, back).AbsoluteUri, Home, names);
        await using var d = s4;
        Assert.Equal(SafeHttpError.Blocked, returned.Error);
        Assert.Equal(2, n4.Connections.Count);
    }

    /// <summary>The address check runs when a connection is made, so a kept connection would skip it.</summary>
    [Fact]
    public async Task A_request_without_the_permission_never_uses_a_connection_made_with_it()
    {
        await using var server = await ServerAsync();
        var net = new Net(server);
        net.Names["nas.example"] = [IPAddress.Parse("192.168.1.20")];
        using var services = net.Services();
        var client = services.GetRequiredService<SafeHttpClient>();
        var url = new Uri("http://nas.example/feed");
        var allowed = new SafeRequestOptions { Home = HomeHost.Of(url) };

        Assert.True((await client.GetAsync(url, allowed, Ct)).IsSuccess);
        Assert.Equal(SafeHttpError.Blocked, (await client.GetAsync(url, new SafeRequestOptions(), Ct)).Error);
        Assert.True((await client.GetAsync(url, allowed, Ct)).IsSuccess);

        Assert.Equal(2, net.Connections.Count);
        Assert.Equal(2, server.Requests);
    }

    [Theory]
    [InlineData("http://nas.example:8080/feed")]
    [InlineData("http://nas.example/feed")]
    public async Task A_name_that_moves_after_it_was_allowed_reaches_no_other_kind_of_address(string address)
    {
        await using var server = await ServerAsync();
        var net = new Net(server);
        using var services = net.Services();
        var client = services.GetRequiredService<SafeHttpClient>();
        var url = new Uri(address);
        var allowed = new SafeRequestOptions { Home = HomeHost.Of(url) };

        net.Names["nas.example"] = [IPAddress.Parse("192.168.1.20")];
        Assert.True((await client.GetAsync(url, allowed, Ct)).IsSuccess);
        net.Names["nas.example"] = [IPAddress.Loopback, IPAddress.Parse("169.254.169.254"), IPAddress.Parse("93.184.215.14")];
        Assert.Equal(SafeHttpError.Blocked, (await client.GetAsync(url, allowed, Ct)).Error);
        Assert.Single(net.Connections);
    }

    [Theory]
    [InlineData("100.100.100.200")]
    [InlineData("::ffff:100.100.100.200")]
    [InlineData("fd00:ec2::254")]
    public async Task A_permission_reaches_no_cloud_metadata_inside_the_private_ranges(string metadata)
    {
        await using var server = await ServerAsync();
        var net = new Net(server);
        net.Names["nas.example"] = [IPAddress.Parse(metadata)];
        using var services = net.Services();
        var url = new Uri("http://nas.example/latest");

        var response = await services.GetRequiredService<SafeHttpClient>().GetAsync(url, new SafeRequestOptions { Home = HomeHost.Of(url) }, Ct);

        Assert.Equal(SafeHttpError.Blocked, response.Error);
        Assert.Empty(net.Connections);
    }

    /// <summary>The server listens on IPv4 only, so here the connection is as far as it goes.</summary>
    [Fact]
    public async Task An_allowed_IPv6_address_of_the_own_network_is_connected_to()
    {
        var (response, net, server) = await GetAsync("http://[fd00::5]:8080/feed", "http://[fd00:0::5]:8080");
        await using var _ = server;

        Assert.Equal(SafeHttpError.Network, response.Error);
        Assert.Equal("[fd00::5]:8080", Assert.Single(net.Connections));
    }

    [Theory]
    [InlineData("http://192.168.1.20:8080/", HostPlace.Home)]
    [InlineData("http://100.101.102.103/", HostPlace.Home)]
    [InlineData("http://[fd7a:115c:a1e0::1]/", HostPlace.Home)]
    [InlineData("http://nas/", HostPlace.Home)]
    [InlineData("https://nas.example/", HostPlace.Home)]
    [InlineData("http://both.example:8080/", HostPlace.Home)]
    [InlineData("http://both.example/", HostPlace.Elsewhere)] // the public address is enough
    [InlineData("https://public.example/", HostPlace.Elsewhere)]
    [InlineData("http://public.example:8080/", HostPlace.Elsewhere)]
    [InlineData("http://unknown.example/", HostPlace.Elsewhere)]
    [InlineData("http://192.0.2.1/", HostPlace.Elsewhere)]
    [InlineData("http://[64:ff9b::c0a8:114]/", HostPlace.Elsewhere)]
    [InlineData("http://100.100.100.200/", HostPlace.Elsewhere)] // cloud metadata: nothing to allow, and blocked without
    [InlineData("http://[fd00:ec2::254]/", HostPlace.Elsewhere)]
    [InlineData("http://localhost:9000/", HostPlace.Never)]
    [InlineData("http://127.0.0.1/", HostPlace.Never)]
    [InlineData("http://[::ffff:127.0.0.1]/", HostPlace.Never)]
    [InlineData("http://169.254.169.254/", HostPlace.Never)]
    [InlineData("http://[fe80::1]/", HostPlace.Never)]
    [InlineData("http://239.1.1.1/", HostPlace.Never)]
    [InlineData("http://loop.example/", HostPlace.Never)]
    public async Task A_typed_address_is_placed(string url, HostPlace expected)
    {
        await using var server = await ServerAsync();
        var net = new Net(server);
        net.Names["nas"] = net.Names["nas.example"] = [IPAddress.Parse("192.168.1.20")];
        net.Names["both.example"] = [IPAddress.Parse("93.184.215.14"), IPAddress.Parse("192.168.1.20")];
        net.Names["public.example"] = [IPAddress.Parse("93.184.215.14")];
        net.Names["loop.example"] = [IPAddress.Loopback];
        using var services = net.Services();

        Assert.Equal(expected, await services.GetRequiredService<HomeHostCheck>().CheckAsync(new Uri(url), Ct));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5000/", HostPlace.Elsewhere)]
    [InlineData("http://localhost:5000/", HostPlace.Never)]
    public async Task With_the_test_switch_only_a_loopback_address_is_an_ordinary_one(string url, HostPlace expected)
    {
        var check = new HomeHostCheck(new FakeDnsResolver([IPAddress.Loopback]), new SafeHttpTestOptions { AllowLoopbackForTests = true });

        Assert.Equal(expected, await check.CheckAsync(new Uri(url), Ct));
    }

    /// <summary>The client drops the permission before this is asked; the rules must not depend on that.</summary>
    [Theory]
    [InlineData("http://192.168.1.21:8080/", "http://192.168.1.20:8080")]
    [InlineData("http://192.168.1.20:8081/", "http://192.168.1.20:8080")]
    [InlineData("http://nas:8080/", "http://other:8080")]
    [InlineData("http://rss.internal/", "http://nas.internal")]
    public void The_address_rules_lift_nothing_for_another_host_or_port(string url, string allowed) =>
        Assert.Equal(SafeHttpError.Blocked, UrlRules.Check(new Uri(url), allowLoopback: false, HomeHost.Of(new Uri(allowed))));

    /// <summary>A second handler must not be a weaker one: whatever one of them is set to, so is the other.</summary>
    [Fact]
    public void The_handler_for_the_own_network_differs_from_the_ordinary_one_only_in_keeping_no_connection()
    {
        var test = new SafeHttpTestOptions();
        using var ordinary = SafeConnector.CreateHandler(new FakeDnsResolver([]), test);
        using var home = SafeConnector.CreateHomeHandler(new FakeDnsResolver([]), test);
        var own = new[] { nameof(SocketsHttpHandler.PooledConnectionLifetime), nameof(SocketsHttpHandler.ConnectCallback) };

        Assert.Equal(Settings(ordinary).Where(s => !own.Contains(s.Key)), Settings(home).Where(s => !own.Contains(s.Key)));
        Assert.Equal(TimeSpan.Zero, home.PooledConnectionLifetime);
        Assert.NotNull(home.ConnectCallback);
    }

    // A value as it is, anything else by whether it is set. The TLS settings are looked into.
    private static SortedDictionary<string, object?> Settings(object of, string prefix = "")
    {
        var settings = new SortedDictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in of.GetType().GetProperties().Where(p => p.GetIndexParameters().Length == 0))
        {
            var value = property.GetValue(of);
            if (value is System.Net.Security.SslClientAuthenticationOptions tls)
            {
                foreach (var (name, inner) in Settings(tls, "Tls."))
                {
                    settings[name] = inner;
                }
            }
            else
            {
                settings[prefix + property.Name] = property.PropertyType.IsValueType || value is string ? value : value is not null;
            }
        }

        return settings;
    }

    [Theory]
    [InlineData("http://NAS.Example.:80/x", "nas.example:80")]
    [InlineData("https://nas.example/x", "nas.example:443")]
    [InlineData("http://[::ffff:192.168.1.20]:8080/", "192.168.1.20:8080")]
    [InlineData("http://3232235796:8080/", "192.168.1.20:8080")]
    [InlineData("http://[FD00:0::5]:8080/", "[fd00::5]:8080")]
    public void One_host_has_one_form(string url, string expected)
    {
        var host = HomeHost.Of(new Uri(url))!;

        Assert.Equal(expected, host.ToString());
        Assert.Equal(host, new HomeHost(host.Host, host.Port)); // what is stored can be read back
    }

    [Theory]
    [InlineData("NAS", 80)]
    [InlineData("nas.", 80)]
    [InlineData("[fd00::5]", 80)]
    [InlineData("FD00::5", 80)]
    [InlineData("::ffff:192.168.1.20", 80)]
    [InlineData("3232235796", 80)]
    [InlineData("nas/x", 80)]
    [InlineData("user@nas", 80)]
    [InlineData("nas:81", 80)]
    [InlineData("nas", 0)]
    [InlineData("nas", 65536)]
    public void A_host_that_could_match_no_address_is_refused(string host, int port) =>
        Assert.ThrowsAny<ArgumentException>(() => new HomeHost(host, port));

    [Fact]
    public void An_address_with_port_zero_has_no_host_to_allow() => Assert.Null(HomeHost.Of(new Uri("http://nas:0/")));
}
