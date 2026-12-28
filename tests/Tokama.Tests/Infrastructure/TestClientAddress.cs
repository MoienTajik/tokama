using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Tokama.Tests.Infrastructure;

/// <summary>
/// A test server has no connection address. A test that needs one registers <see cref="Register"/>; the address of a
/// request is then the one <see cref="Use"/> put on its client. Only for tests: the app reads no such header.
/// </summary>
public sealed class TestClientAddress : IStartupFilter
{
    private const string _header = "X-Test-Address";

    public static void Register(IServiceCollection services) => services.AddSingleton<IStartupFilter, TestClientAddress>();

    public static void Use(HttpClient client, string address)
    {
        ArgumentNullException.ThrowIfNull(client);
        client.DefaultRequestHeaders.Remove(_header);
        client.DefaultRequestHeaders.Add(_header, address);
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, following) =>
        {
            if (IPAddress.TryParse(context.Request.Headers[_header], out var address))
            {
                context.Connection.RemoteIpAddress = address;
            }

            return following(context);
        });
        next(app);
    };
}
